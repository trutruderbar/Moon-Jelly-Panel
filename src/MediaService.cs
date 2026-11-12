using System;
using System.Collections.Generic;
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
        readonly HashSet<object> hooked = new HashSet<object>();
        readonly Dictionary<string, string> artByTrack = new Dictionary<string, string>();
        readonly Dictionary<string, byte[]> artStore = new Dictionary<string, byte[]>();
        readonly Dictionary<string, string> artType = new Dictionary<string, string>();
        readonly LinkedList<string> artOrder = new LinkedList<string>();
        string lastJson;

        public async void Start()
        {
            try
            {
                debounce = new Timer(_ => Update(), null, Timeout.Infinite, Timeout.Infinite);
                mgr = await WinRt.AsTask(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
                mgr.CurrentSessionChanged += (s, e) => Schedule();
                mgr.SessionsChanged += (s, e) => { Hook(); Schedule(); };
                Hook();
                poll = new Timer(_ => Schedule(), null, 1000, 1500);
                Schedule();
            }
            catch (Exception ex) { Log.Error("media-start", ex); }
        }

        void Hook()
        {
            try
            {
                foreach (var s in mgr.GetSessions())
                {
                    lock (hooked)
                    {
                        if (hooked.Contains(s)) continue;
                        hooked.Add(s);
                    }
                    s.MediaPropertiesChanged += (a, b) => Schedule();
                    s.PlaybackInfoChanged += (a, b) => Schedule();
                    s.TimelinePropertiesChanged += (a, b) => Schedule();
                }
            }
            catch (Exception ex) { Log.Error("media-hook", ex); }
        }

        void Schedule()
        {
            if (debounce != null) debounce.Change(80, Timeout.Infinite);
        }

        void Update()
        {
            if (Interlocked.Exchange(ref updating, 1) == 1) { again = true; return; }
            UpdateAsync().ContinueWith(t =>
            {
                if (t.Exception != null) Log.Error("media-update", t.Exception);
                Interlocked.Exchange(ref updating, 0);
                if (again) { again = false; Schedule(); }
            });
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

        /// <summary>True while the panel's own YouTube has a video loaded, playing or paused.</summary>
        public bool HasOwnSession()
        {
            var m = mgr;
            if (m == null) return false;
            try { foreach (var s in m.GetSessions()) if (IsSelf(s.SourceAppUserModelId)) return true; }
            catch { }
            return false;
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

        async Task UpdateAsync()
        {
            if (mgr == null) return;
            var list = new List<object>();
            var cur = mgr.GetCurrentSession();
            string curId = cur != null ? cur.SourceAppUserModelId : null;
            foreach (var s in mgr.GetSessions())
            {
                try
                {
                    var id = s.SourceAppUserModelId;
                    var props = await WinRt.AsTask(s.TryGetMediaPropertiesAsync());
                    var pb = s.GetPlaybackInfo();
                    var tl = s.GetTimelineProperties();
                    var c = pb.Controls;
                    string title = props != null ? props.Title : "";
                    string artist = props != null ? props.Artist : "";
                    string album = props != null ? props.AlbumTitle : "";
                    if (string.IsNullOrEmpty(artist) && props != null) artist = props.AlbumArtist;
                    string art = null;
                    if (props != null && props.Thumbnail != null) art = await Art(id, title, artist, album, props.Thumbnail);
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
                catch (Exception ex) { Log.Error("media-session", ex); }
            }
            var state = new Dictionary<string, object> { { "sessions", list }, { "current", curId } };
            var json = Json.Serialize(state);
            if (json == lastJson) return;
            lastJson = json;
            lastState = state;
            if (OnChanged != null) OnChanged(state);
        }

        Dictionary<string, object> lastState;

        public Dictionary<string, object> Current()
        {
            return lastState ?? new Dictionary<string, object> { { "sessions", new List<object>() }, { "current", null } };
        }

        async Task<string> Art(string id, string title, string artist, string album, IRandomAccessStreamReference thumb)
        {
            var trackKey = id + "\u0001" + title + "\u0001" + artist + "\u0001" + album;
            lock (artStore)
            {
                string k;
                if (artByTrack.TryGetValue(trackKey, out k) && artStore.ContainsKey(k)) return k;
            }
            var st = await WinRt.AsTask(thumb.OpenReadAsync());
            var size = (uint)st.Size;
            if (size == 0 || size > 8 * 1024 * 1024) return null;
            var reader = new DataReader(st.GetInputStreamAt(0));
            await WinRt.AsTask(reader.LoadAsync(size));
            var bytes = new byte[size];
            reader.ReadBytes(bytes);
            string key;
            using (var md5 = MD5.Create()) key = BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", "").Substring(0, 16).ToLowerInvariant();
            lock (artStore)
            {
                artByTrack[trackKey] = key;
                if (!artStore.ContainsKey(key))
                {
                    artStore[key] = bytes;
                    artType[key] = string.IsNullOrEmpty(st.ContentType) ? "image/png" : st.ContentType;
                    artOrder.AddLast(key);
                    while (artOrder.Count > 24) { var old = artOrder.First.Value; artOrder.RemoveFirst(); artStore.Remove(old); artType.Remove(old); }
                }
            }
            return key;
        }

        public byte[] GetArt(string key, out string type)
        {
            lock (artStore)
            {
                byte[] b;
                type = null;
                if (key == null || !artStore.TryGetValue(key, out b)) return null;
                type = artType[key];
                return b;
            }
        }

        GlobalSystemMediaTransportControlsSession Find(string id)
        {
            if (mgr == null) return null;
            if (!string.IsNullOrEmpty(id))
                foreach (var s in mgr.GetSessions())
                    if (s.SourceAppUserModelId == id) return s;
            return mgr.GetCurrentSession();
        }

        public async Task<object> Command(string action, string id, double value)
        {
            var s = Find(id);
            if (s == null) return false;
            bool ok = false;
            switch (action)
            {
                case "toggle": ok = await WinRt.AsTask(s.TryTogglePlayPauseAsync()); break;
                case "play": ok = await WinRt.AsTask(s.TryPlayAsync()); break;
                case "pause": ok = await WinRt.AsTask(s.TryPauseAsync()); break;
                case "next": ok = await WinRt.AsTask(s.TrySkipNextAsync()); break;
                case "prev": ok = await WinRt.AsTask(s.TrySkipPreviousAsync()); break;
                case "seek": ok = await WinRt.AsTask(s.TryChangePlaybackPositionAsync((long)(value * 10000000))); break;
                case "shuffle": ok = await WinRt.AsTask(s.TryChangeShuffleActiveAsync(value > 0)); break;
                case "repeat": ok = await WinRt.AsTask(s.TryChangeAutoRepeatModeAsync((MediaPlaybackAutoRepeatMode)(int)value)); break;
            }
            Schedule();
            return ok;
        }
    }
}
