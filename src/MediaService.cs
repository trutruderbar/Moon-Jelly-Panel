using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace JellyPanel
{
    static class WinRt
    {
        public static T Wait<T>(IAsyncOperation<T> op, CancellationToken cancellation)
        {
            var task = AsTask(op);
            try
            {
                if (!task.Wait(5000, cancellation)) { op.Cancel(); throw new TimeoutException("媒體服務要求逾時"); }
            }
            catch (OperationCanceledException) { op.Cancel(); throw; }
            return task.GetAwaiter().GetResult();
        }
        public static Task<T> AsTask<T>(IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (info, status) =>
            {
                try
                {
                    if (status == AsyncStatus.Completed) tcs.TrySetResult(info.GetResults());
                    else if (status == AsyncStatus.Error) tcs.TrySetException(info.ErrorCode);
                    else tcs.TrySetCanceled();
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            };
            return tcs.Task;
        }
    }

    /// <summary>System-wide "now playing" via Windows global media transport controls (Spotify, Apple Music, browsers...).</summary>
    sealed class MediaService
    {
        GlobalSystemMediaTransportControlsSessionManager mgr;
        public Action<Dictionary<string, object>> OnChanged;
        Timer debounce, poll;
        int updating;
        volatile bool again;
        readonly HashSet<GlobalSystemMediaTransportControlsSession> hooked = new HashSet<GlobalSystemMediaTransportControlsSession>();
        readonly ArtworkCache artwork = new ArtworkCache();
        Thread worker;
        volatile bool initialized;
        readonly CancellationTokenSource stopping = new CancellationTokenSource();
        T AwaitResult<T>(IAsyncOperation<T> op) { return WinRt.Wait(op, stopping.Token); }
        string lastJson;

        readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();

        public void Start()
        {
            // 所有 WinRT 呼叫都固定在同一個 MTA 執行緒上：媒體 session 物件不是 agile，
            // 跨執行緒呼叫會丟 RPC_E_WRONG_THREAD（播放資訊會卡住不更新）。
            worker = new Thread(Loop) { IsBackground = true, Name = "media" };
            worker.SetApartmentState(ApartmentState.MTA);
            workerAlive = true;
            worker.Start();
            queue.Add(Init);
        }

        void Loop()
        {
            foreach (var a in queue.GetConsumingEnumerable())
            {
                try { a(); }
                catch (Exception ex) { Log.Error("media", ex); }
            }
            Cleanup();
        }

        bool Enqueue(Action action)
        {
            if (!workerAlive) return false;
            try { return queue.TryAdd(action); } catch (InvalidOperationException) { return false; }
        }

        public void Stop()
        {
            workerAlive = false;
            stopping.Cancel();
            OnChanged = null;
            var d = debounce; if (d != null) d.Dispose();
            var p = poll; if (p != null) p.Dispose();
            queue.CompleteAdding();
            if (worker != null) worker.Join(2000);
        }

        void Cleanup()
        {
            if (debounce != null) { debounce.Dispose(); debounce = null; }
            if (poll != null) { poll.Dispose(); poll = null; }
            if (mgr != null)
            {
                try { mgr.CurrentSessionChanged -= ManagerChanged; } catch { }
                try { mgr.SessionsChanged -= ManagerChanged; } catch { }
            }
            foreach (var s in hooked.ToArray()) Unhook(s);
            mgr = null;
            artwork.Clear();
        }

        void ManagerChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args) { Schedule(); }
        void SessionChanged(GlobalSystemMediaTransportControlsSession sender, object args) { Schedule(); }
        void Unhook(GlobalSystemMediaTransportControlsSession s)
        {
            try { s.MediaPropertiesChanged -= SessionChanged; } catch { }
            try { s.PlaybackInfoChanged -= SessionChanged; } catch { }
            try { s.TimelinePropertiesChanged -= SessionChanged; } catch { }
            hooked.Remove(s);
        }

        void Init()
        {
            try
            {
                debounce = new Timer(_ => Update(), null, Timeout.Infinite, Timeout.Infinite);
                mgr = AwaitResult(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
                if (!workerAlive) return;
                mgr.CurrentSessionChanged += ManagerChanged;
                mgr.SessionsChanged += ManagerChanged;
                Hook();
                poll = new Timer(_ => Schedule(), null, 1000, 1500);
                initialized = true;
                Schedule();
            }
            catch (Exception ex) { if (workerAlive) { LastError = ex.Message; Log.Error("media-start", ex); } }
        }

        void Update()
        {
            if (Interlocked.Exchange(ref updating, 1) == 1) { again = true; return; }
            if (!Enqueue(() =>
            {
                try { if (workerAlive) UpdateCore(); }
                catch (Exception ex) { if (workerAlive) { LastError = ex.Message; Log.Error("media-update", ex); } }
                Interlocked.Exchange(ref updating, 0);
                if (again) { again = false; Schedule(); }
            })) Interlocked.Exchange(ref updating, 0);
        }

        void Hook()
        {
            try
            {
                var sessions = new HashSet<GlobalSystemMediaTransportControlsSession>(mgr.GetSessions());
                foreach (var old in hooked.Where(s => !sessions.Contains(s)).ToArray()) Unhook(old);
                foreach (var s in sessions)
                {
                    if (!hooked.Add(s)) continue;
                    s.MediaPropertiesChanged += SessionChanged;
                    s.PlaybackInfoChanged += SessionChanged;
                    s.TimelinePropertiesChanged += SessionChanged;
                }
            }
            catch (Exception ex) { Log.Error("media-hook", ex); }
        }

        void Schedule()
        {
            if (!workerAlive) return;
            try { if (debounce != null) debounce.Change(80, Timeout.Infinite); } catch (ObjectDisposedException) { }
        }

        /// <summary>Looks up an app's display name (set by the host; resolves through the Start menu).</summary>
        public Func<string, string> ResolveName;
        readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Set once the panel has opened its own YouTube view.</summary>
        public static volatile bool OwnWebMedia;

        public static bool IsSelf(string aumid)
        {
            if (aumid == null) return false;
            if (aumid.IndexOf("JellyPanel", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            // The embedded YouTube plays through the WebView2 runtime, which reports itself to Windows instead of the panel.
            return OwnWebMedia && aumid.Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True while the panel has its own YouTube session (queried on the media thread).</summary>
        public bool HasOwnSession(bool playingOnly = false)
        {
            if (mgr == null || !workerAlive) return false;
            return WorkerAsk(() =>
            {
                try
                {
                    foreach (var s in mgr.GetSessions())
                    {
                        if (!IsSelf(s.SourceAppUserModelId)) continue;
                        if (!playingOnly) return true;
                        var playback = s.GetPlaybackInfo();
                        if (playback == null || playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing || playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing) return true;
                    }
                }
                catch { return playingOnly; }
                return false;
            });
        }

        volatile bool workerAlive;
        public bool Ready { get { return workerAlive && initialized; } }
        public volatile string LastError;

        /// <summary>把工作丟到媒體執行緒同步等結果（短查詢用，2 秒逾時）。</summary>
        T WorkerAsk<T>(Func<T> f)
        {
            var tcs = new TaskCompletionSource<T>();
            if (!Enqueue(() => { try { tcs.SetResult(f()); } catch (Exception ex) { tcs.SetException(ex); } })) return default(T);
            try { return tcs.Task.Wait(2000) ? tcs.Task.Result : default(T); }
            catch { return default(T); }
        }

        /// <summary>
        /// Friendly name for whatever app owns a media session — no built-in list of apps:
        /// the Start menu name for registered apps, the running program's description for plain .exe ids.
        /// </summary>
        string AppName(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return "";
            if (IsSelf(aumid)) return "YouTube"; // the panel's own embedded YouTube
            lock (names) { string n; if (names.TryGetValue(aumid, out n)) return n; }
            string name = null;
            if (ResolveName != null)
                try { name = ResolveName("shell:AppsFolder\\" + aumid); } catch { }
            if (string.IsNullOrEmpty(name) && aumid.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                var procs = System.Diagnostics.Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(aumid));
                foreach (var p in procs)
                {
                    var path = ProcInfo.PathOf(p.Id);
                    if (!string.IsNullOrEmpty(path)) { name = ProcInfo.Describe(path, p.Id); break; }
                }
            }
            if (string.IsNullOrEmpty(name)) name = Simplify(aumid);
            lock (names) names[aumid] = name;
            return name;
        }

        static string Simplify(string aumid)
        {
            var s = aumid;
            int bang = s.IndexOf('!'); if (bang > 0) s = s.Substring(0, bang);
            int us = s.IndexOf('_'); if (us > 0) s = s.Substring(0, us);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            int dot = s.LastIndexOf('.'); if (dot > 0 && dot < s.Length - 1) s = s.Substring(dot + 1);
            return s;
        }

        static string Status(GlobalSystemMediaTransportControlsSessionPlaybackStatus st)
        {
            switch (st)
            {
                case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing: return "playing";
                case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused: return "paused";
                case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped: return "stopped";
                case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing: return "changing";
                case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened: return "opened";
                default: return "closed";
            }
        }

        void UpdateCore()
        {
            if (mgr == null) return;
            Hook();
            string sessionError = null;
            var list = new List<object>();
            var cur = mgr.GetCurrentSession();
            string curId = cur != null ? cur.SourceAppUserModelId : null;
            foreach (var s in mgr.GetSessions())
            {
                if (!workerAlive) return;
                try
                {
                    var id = s.SourceAppUserModelId;
                    var props = AwaitResult(s.TryGetMediaPropertiesAsync());
                    var pb = s.GetPlaybackInfo();
                    var tl = s.GetTimelineProperties();
                    var c = pb.Controls;
                    string title = props != null ? props.Title : "";
                    string artist = props != null ? props.Artist : "";
                    string album = props != null ? props.AlbumTitle : "";
                    if (string.IsNullOrEmpty(artist) && props != null) artist = props.AlbumArtist;
                    string art = null;
                    if (props != null && props.Thumbnail != null) art = Art(id, title, artist, album, props.Thumbnail);
                    string repeat = null;
                    if (pb.AutoRepeatMode.HasValue)
                        repeat = pb.AutoRepeatMode.Value == MediaPlaybackAutoRepeatMode.Track ? "track" : (pb.AutoRepeatMode.Value == MediaPlaybackAutoRepeatMode.List ? "list" : "none");
                    list.Add(new Dictionary<string, object>
                    {
                        { "id", id }, { "app", AppName(id) }, { "self", IsSelf(id) }, { "title", title ?? "" }, { "artist", artist ?? "" }, { "album", album ?? "" },
                        { "status", Status(pb.PlaybackStatus) },
                        { "pos", Json.R(tl.Position.TotalSeconds, 2) },
                        { "dur", Json.R((tl.EndTime - tl.StartTime).TotalSeconds, 2) },
                        { "upd", tl.LastUpdatedTime.ToUnixTimeMilliseconds() },
                        { "canPlay", c.IsPlayEnabled }, { "canPause", c.IsPauseEnabled },
                        { "canNext", c.IsNextEnabled }, { "canPrev", c.IsPreviousEnabled },
                        { "canSeek", c.IsPlaybackPositionEnabled }, { "canShuffle", c.IsShuffleEnabled }, { "canRepeat", c.IsRepeatEnabled },
                        { "shuffle", pb.IsShuffleActive.HasValue ? (object)pb.IsShuffleActive.Value : null },
                        { "repeat", repeat }, { "art", art }
                    });
                }
                catch (Exception ex) { sessionError = ex.Message; Log.Error("media-session", ex); }
            }
            LastError = sessionError;
            var state = new Dictionary<string, object> { { "sessions", list }, { "current", curId } };
            var json = Json.Serialize(state);
            if (json == lastJson) return;
            lastJson = json;
            lastState = state;
            if (OnChanged != null) OnChanged(state);
        }

        volatile Dictionary<string, object> lastState;

        public Dictionary<string, object> Current()
        {
            return lastState ?? new Dictionary<string, object> { { "sessions", new List<object>() }, { "current", null } };
        }

        string Art(string id, string title, string artist, string album, IRandomAccessStreamReference thumb)
        {
            var trackKey = id + "\u0001" + title + "\u0001" + artist + "\u0001" + album;
            var cached = artwork.ForTrack(trackKey);
            if (cached != null) return cached;
            using (var st = AwaitResult(thumb.OpenReadAsync()))
            {
                if (st.Size == 0 || st.Size > 8 * 1024 * 1024) return null;
                var size = (uint)st.Size;
                using (var reader = new DataReader(st.GetInputStreamAt(0)))
                {
                    if (AwaitResult(reader.LoadAsync(size)) != size) return null;
                    var bytes = new byte[size];
                    reader.ReadBytes(bytes);
                    string key;
                    using (var md5 = MD5.Create()) key = BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", "").Substring(0, 16).ToLowerInvariant();
                    artwork.Put(trackKey, key, bytes, string.IsNullOrEmpty(st.ContentType) ? "image/png" : st.ContentType);
                    return key;
                }
            }
        }

        public byte[] GetArt(string key, out string type)
        {
            return artwork.Get(key, out type);
        }

        GlobalSystemMediaTransportControlsSession Find(string id)
        {
            if (mgr == null) return null;
            if (!string.IsNullOrEmpty(id))
                foreach (var s in mgr.GetSessions())
                    if (s.SourceAppUserModelId == id) return s;
            return mgr.GetCurrentSession();
        }

        public Task<object> Command(string action, string id, double value)
        {
            var tcs = new TaskCompletionSource<object>();
            if (!Enqueue(() =>
            {
                try { if (!workerAlive) throw new OperationCanceledException(); tcs.SetResult(CommandCore(action, id, value)); }
                catch (Exception ex) { tcs.SetException(ex); }
            })) tcs.SetException(new OperationCanceledException("媒體服務已停止"));
            return tcs.Task;
        }

        object CommandCore(string action, string id, double value)
        {
            var s = Find(id);
            if (s == null) return false;
            bool ok = false;
            switch (action)
            {
                case "toggle": ok = AwaitResult(s.TryTogglePlayPauseAsync()); break;
                case "play": ok = AwaitResult(s.TryPlayAsync()); break;
                case "pause": ok = AwaitResult(s.TryPauseAsync()); break;
                case "next": ok = AwaitResult(s.TrySkipNextAsync()); break;
                case "prev": ok = AwaitResult(s.TrySkipPreviousAsync()); break;
                case "seek": ok = AwaitResult(s.TryChangePlaybackPositionAsync((long)(value * 10000000))); break;
                case "shuffle": ok = AwaitResult(s.TryChangeShuffleActiveAsync(value > 0)); break;
                case "repeat": ok = AwaitResult(s.TryChangeAutoRepeatModeAsync((MediaPlaybackAutoRepeatMode)(int)value)); break;
            }
            Schedule();
            return ok;
        }
    }
}
