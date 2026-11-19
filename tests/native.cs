using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Net;
using System.Net.Sockets;

// Windows operations are replaced with these in-memory objects by run.ps1.
namespace TestPlatform
{
    public enum RegistryValueKind { DWord }
    public static class Registry
    {
        public static readonly Key CurrentUser = new Key();
        public static object ToastValue = 1;
        public sealed class Key : IDisposable
        {
            public Key OpenSubKey(string path) { return this; }
            public Key CreateSubKey(string path) { return this; }
            public object GetValue(string name) { return ToastValue; }
            public void SetValue(string name, object value, RegistryValueKind kind) { JellyPanel.SystemControl.CheckJournal(); ToastValue = value; }
            public void DeleteValue(string name, bool missing) { ToastValue = null; }
            public void Dispose() { }
        }
    }
    public static class Clipboard
    {
        public static string Text;
        public static bool ContainsText() { return Text != null; }
        public static bool ContainsImage() { return false; }
        public static string GetText() { return Text; }
        public static Image GetImage() { return null; }
        public static void SetText(string text) { Text = text; }
        public static void SetImage(Image image) { }
    }
}

namespace JellyPanel
{
    static class Log
    {
        public static string DataDir;
        public static void Info(string message) { }
        public static void Error(string where, Exception ex) { }
    }
    static class SystemControl
    {
        public const string OriginalPlan = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public const string HighPlan = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public static string Plan = OriginalPlan, Overlay = "balanced";
        public static int SleepCalls;
        public static bool FailRestore;
        public static void CheckJournal()
        {
            if (!File.Exists(Path.Combine(Log.DataDir, "game-recovery.json"))) throw new Exception("Windows mutation preceded the recovery journal");
        }
        public static Dictionary<string, object> PowerState()
        {
            return new Dictionary<string, object>
            {
                { "active", Plan }, { "overlay", Overlay },
                { "plans", new List<object> { new Dictionary<string, object> { { "id", HighPlan } } } }
            };
        }
        public static void SetPlan(string id)
        {
            CheckJournal();
            if (FailRestore && id == OriginalPlan) throw new IOException("restore temporarily unavailable");
            Plan = id;
        }
        public static void SetOverlay(string mode) { CheckJournal(); Overlay = mode; }
        public static void Power(string action, IntPtr hwnd) { SleepCalls++; }
    }

    static partial class NativeTests
    {
        static int checks;
        static readonly BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
        static Dictionary<string, object> Want(bool on) { return new Dictionary<string, object> { { "on", on } }; }
        static string Record { get { return Path.Combine(Log.DataDir, "game-recovery.json"); } }
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
            checks++;
        }
        static object Field(string name) { return typeof(GameMode).GetField(name, PrivateStatic).GetValue(null); }
        static void Field(string name, object value) { typeof(GameMode).GetField(name, PrivateStatic).SetValue(null, value); }
        static void Tick(int generation) { typeof(GameMode).GetMethod("SleepTick", PrivateStatic).Invoke(null, new object[] { generation }); }
        static void Original(string context)
        {
            Check(SystemControl.Plan == SystemControl.OriginalPlan, context + ": plan not restored");
            Check(SystemControl.Overlay == "balanced", context + ": balanced overlay not restored");
            Check(!File.Exists(Record), context + ": recovery record not cleared");
        }

        static void GameSettings()
        {
            GameMode.Recover();
            GameMode.Set(Want(true));
            Check(File.Exists(Record), "game mode must have a recovery record");
            var record = Json.Obj(Json.Parse(File.ReadAllText(Record)));
            Check(Json.Str(record, "plan") == SystemControl.OriginalPlan, "journal must preserve the original plan");
            Check(SystemControl.Plan == SystemControl.HighPlan && SystemControl.Overlay == "performance", "game settings not applied");
            Check(Convert.ToInt32(TestPlatform.Registry.ToastValue) == 0, "notifications not disabled");
            GameMode.Set(Want(false));
            Original("toggle off");
            Check(Convert.ToInt32(TestPlatform.Registry.ToastValue) == 1, "notifications not restored");

            TestPlatform.Registry.ToastValue = null;
            GameMode.Set(Want(true)); GameMode.Set(Want(false));
            Check(TestPlatform.Registry.ToastValue == null, "absent notification value must stay absent");
            TestPlatform.Registry.ToastValue = 1;

            GameMode.AutoEnabled = true;
            GameMode.Auto(true);
            GameMode.Set(Want(false));
            GameMode.Auto(true); GameMode.Auto(true);
            Check(!(bool)GameMode.Info()["on"], "manual off must survive repeated fullscreen samples");
            GameMode.Auto(false); GameMode.Auto(true);
            Check((bool)GameMode.Info()["on"], "next fullscreen session should enable automatically");
            GameMode.Auto(false);
            Original("automatic exit");

            GameMode.Set(Want(true));
            GameMode.Auto(true); GameMode.Auto(false);
            Check((bool)GameMode.Info()["on"], "manual on must survive leaving fullscreen");
            GameMode.Set(Want(false));

            GameMode.Auto(true);
            GameMode.AutoEnabled = false;
            GameMode.Auto(true);
            Check(!(bool)GameMode.Info()["on"], "disabling automatic mode must release its settings");
            Original("disable automatic mode");
            GameMode.Auto(false);

            GameMode.Set(Want(true));
            SystemControl.FailRestore = true;
            bool failed = false;
            try { GameMode.Set(Want(false)); } catch (InvalidOperationException) { failed = true; }
            Check(failed && File.Exists(Record), "failed restoration must preserve the journal");
            string saved = File.ReadAllText(Record);
            try { GameMode.Set(Want(true)); } catch (InvalidOperationException) { }
            Check(File.ReadAllText(Record) == saved, "a failed restore must not overwrite original settings");
            SystemControl.FailRestore = false;
            GameMode.Recover();
            Original("retry recovery");

            File.WriteAllText(Record, Json.Serialize(new Dictionary<string, object>
            {
                { "plan", SystemControl.OriginalPlan }, { "overlay", "balanced" }, { "toasts", 1 }, { "toastsCaptured", true }
            }));
            SystemControl.Plan = SystemControl.HighPlan;
            SystemControl.Overlay = "performance";
            TestPlatform.Registry.ToastValue = 0;
            GameMode.Recover();
            Original("recover previous process");
            Check(Convert.ToInt32(TestPlatform.Registry.ToastValue) == 1, "restart recovery must restore notifications");
        }

        static void SleepSettings()
        {
            double volume = .8;
            GameMode.VolumeGet = () => volume;
            GameMode.VolumeSet = v => volume = v;
            GameMode.SetSleep(2);
            int old = (int)Field("sleepGeneration");
            Field("sleepAt", DateTime.Now.AddSeconds(60));
            Tick(old);
            Check(volume > .39 && volume < .41, "volume must fade near the deadline");
            GameMode.SetSleep(0);
            Check(Math.Abs(volume - .8) < .001, "cancel must restore pre-fade volume");
            Tick(old);
            Check(volume == .8 && SystemControl.SleepCalls == 0, "queued callback must not act after cancel");

            GameMode.SetSleep(2);
            Field("sleepAt", DateTime.Now.AddSeconds(60));
            Tick((int)Field("sleepGeneration"));
            GameMode.SetSleep(30);
            Check(volume == .8, "replacing a timer must restore its volume");
            GameMode.SetSleep(1);
            Tick((int)Field("sleepGeneration"));
            Check(volume > .79, "a one-minute timer must not immediately halve volume");
            GameMode.SetSleep(0);

            GameMode.Set(Want(true));
            GameMode.SetSleep(2);
            Field("sleepAt", DateTime.Now.AddSeconds(60));
            Tick((int)Field("sleepGeneration"));
            GameMode.Stop();
            Check(volume == .8, "exit must restore faded volume");
            Check((int)GameMode.Info()["sleepMin"] == 0, "exit must cancel the sleep timer");
            Original("exit");
            GameMode.AutoEnabled = true;
            GameMode.Auto(true);
            Check(!(bool)GameMode.Info()["on"], "late monitor samples must not re-enable game mode during exit");
            GameMode.SetSleep(1);
            Check((int)GameMode.Info()["sleepMin"] == 0, "late commands must not schedule sleep during exit");
        }

        static Dictionary<string, object> First() { return (Dictionary<string, object>)Clip.List()[0]; }
        static void ClipboardSettings()
        {
            int changes = 0;
            Clip.OnChanged = () => changes++;
            Clip.AddText("A"); Clip.AddText("B");
            var shown = First();
            string id = Json.Str(shown, "id");
            TestPlatform.Clipboard.Text = "C";
            Clip.Record();
            Check(changes == 3, "external clipboard changes must notify the UI");
            Check(Clip.Put(id) && TestPlatform.Clipboard.Text == "B", "reordering must not change the selected clipboard item");
            Check(Json.Str(First(), "id") == id, "moving an item must retain its ID");
            Check(Clip.Pin(id), "pin must select by ID");
            Clip.Clear();
            Check(Clip.List().Count == 1 && Json.Str(First(), "id") == id, "clear must preserve pinned items");
            Check(Clip.Delete(id), "delete must select by ID");
            Check(!Clip.Put(id) && !Clip.Delete(id) && !Clip.Pin(id), "stale IDs must not select a replacement item");
            TestPlatform.Clipboard.Text = "B"; Clip.Record();
            Check(Clip.List().Count == 1, "deleted text must be recordable again");
            Clip.Clear();
            TestPlatform.Clipboard.Text = "B"; Clip.Record();
            Check(Clip.List().Count == 1, "cleared text must be recordable again");
            int before = changes;
            Clip.Record();
            Check(Clip.List().Count == 1 && changes == before, "unchanged first text must not duplicate or trigger refresh loops");
            for (int i = 0; i < 25; i++) Clip.AddText("entry " + i);
            Check(Clip.List().Count == Clip.Max, "history must stay within its unpinned limit");
        }

        static void RemoteSettings()
        {
            var page = (string)typeof(Remote).GetMethod("Page", PrivateStatic).Invoke(null, null);
            Check(page.Contains("data-cmd=\"shot\"") && page.Contains("id=\"lock-dialog\""), "remote UI must provide screenshots and confirmed locking");
            var dispatch = typeof(Remote).GetMethod("Dispatch", PrivateStatic);
            string command = null;
            Remote.Handler = (cmd, arg) => command = cmd;
            Check((bool)dispatch.Invoke(null, new object[] { "shot", "" }) && command == "shot", "shot must reach the handler");
            Check((bool)dispatch.Invoke(null, new object[] { "lock", "" }) && command == "lock", "lock must reach the handler");
            foreach (var request in new[] { new[] { "media", "shot" }, new[] { "unknown", "" }, new[] { "volume", "NaN" }, new[] { "volume", "2" }, new[] { "sleep", "-1" }, new[] { "nav", "win" }, new[] { "nav", "ctrl+alt+delete" } })
                Check(!(bool)dispatch.Invoke(null, request), "invalid remote request was accepted: " + request[0]);
            Check((bool)dispatch.Invoke(null, new object[] { "media", "playpause" }), "media control must remain available");
            Check((bool)dispatch.Invoke(null, new object[] { "nav", "ok" }) && command == "nav", "remote navigation must reach its dedicated handler");
            Check(string.Join(",", RemoteCommands.NavigationKeys("ok")) == "enter" && string.Join(",", RemoteCommands.NavigationKeys("back")) == "esc", "remote OK and Back must map to Enter and Escape");
            Check(string.Join(",", RemoteCommands.NavigationKeys("browserback")) == "alt,left" && string.Join(",", RemoteCommands.NavigationKeys("desktop")) == "win,D", "remote browser and desktop actions must map to complete fixed key presses");
            Check(RemoteCommands.NavigationKeys("F4") == null && RemoteCommands.NavigationKeys(null) == null, "remote navigation cannot accept arbitrary keys");
        }

        static void PersistenceSettings()
        {
            var config = Path.Combine(Log.DataDir, "config");
            typeof(DataFiles).GetField("configDir", PrivateStatic).SetValue(null, config);
            Directory.CreateDirectory(config);
            var file = Path.Combine(config, "atomic.txt");
            DataFiles.WriteText(file, "original");
            DataFiles.WriteText(file, "latest");
            Check(File.ReadAllText(file) == "latest", "atomic replacement failed");
            Directory.CreateDirectory(file + ".tmp");
            bool failed = false;
            try { DataFiles.WriteText(file, "lost"); } catch (IOException) { failed = true; } catch (UnauthorizedAccessException) { failed = true; }
            Check(failed && File.ReadAllText(file) == "latest", "failed atomic write must retain original bytes");

            var notes = new List<object> { new Dictionary<string, object> { { "id", "one" }, { "text", "最後的便條" } } };
            NotesStore.Save(notes);
            Check(Json.Str(Json.Obj(NotesStore.List()[0]), "text") == "最後的便條", "notes must roundtrip Unicode");
            File.WriteAllText(Path.Combine(config, "notes.json"), "broken JSON");
            failed = false;
            try { NotesStore.List(); } catch { failed = true; }
            Check(failed, "unreadable notes must report failure instead of a writable empty list");
            File.WriteAllText(Path.Combine(config, "notes.json"), "{\"notes\":\"invalid\"}");
            failed = false;
            try { NotesStore.List(); } catch (InvalidDataException) { failed = true; }
            Check(failed, "invalid note structure must not become a writable empty list");

            DoodleStore.Autosave(Convert.ToBase64String(new byte[] { 1, 2, 3 }));
            Check(DoodleStore.Load() == "AQID", "drawing bytes must roundtrip");
            Directory.CreateDirectory(Path.Combine(config, "doodle.png.tmp"));
            failed = false;
            try { DoodleStore.Autosave("BAUG"); } catch { failed = true; }
            Check(failed && DoodleStore.Load() == "AQID", "drawing write errors must propagate and preserve old data");
            failed = false;
            try { DoodleStore.Autosave("invalid base64"); } catch { failed = true; }
            Check(failed, "invalid drawing payload must not report success");

            var settings = new Store();
            settings.Set("theme", "dark"); settings.Flush();
            Check(new Store().GetString("theme", "") == "dark", "settings must persist before close is acknowledged");
            Directory.CreateDirectory(Path.Combine(config, "settings.json.tmp"));
            settings.Set("theme", "light");
            failed = false;
            try { settings.Flush(); } catch { failed = true; }
            Check(failed && new Store().GetString("theme", "") == "dark", "failed settings flush must preserve disk state and report failure");

            var queue = new SaveQueue();
            var release = new ManualResetEvent(false);
            var order = new List<int>();
            var a = queue.Run(() => { release.WaitOne(); order.Add(1); return true; });
            var b = queue.Run(() => { order.Add(2); return true; });
            Check(!b.IsCompleted, "second save must wait for the first");
            release.Set(); Task.WaitAll(a, b);
            Check(order.Count == 2 && order[0] == 1 && order[1] == 2, "save queue must preserve request order");
            var bad = queue.Run(() => { throw new IOException("disk full"); });
            var retry = queue.Run(() => true);
            try { bad.Wait(); } catch (AggregateException) { }
            Check((bool)retry.Result, "a failed write must not poison future saves");
            queue.Drain().Wait();
        }

        static void UsageSettings()
        {
            var path = Path.Combine(Log.DataDir, "usage-test.json");
            var usage = new UsageStore(path);
            var now = DateTime.Today.AddHours(12).ToUniversalTime();
            usage.Record("app.exe", now.AddSeconds(-5), now);
            usage.Flush();
            var loaded = new UsageStore(path);
            var app = Json.Obj(loaded.ForDay(DateTime.Today)[0]);
            Check(Json.Str(app, "name") == "app" && Json.Num(app, "seconds") == 5, "usage must survive restarting the store");
            loaded.Record("app.exe", now.AddMinutes(-1), now);
            Check(Json.Num(Json.Obj(loaded.ForDay(DateTime.Today)[0]), "seconds") == 5, "suspend or stalled sampling must not count as active use");
            var midnight = DateTime.Today.ToUniversalTime();
            loaded.Record("midnight.exe", midnight.AddSeconds(-2), midnight.AddSeconds(2));
            var yesterday = loaded.ForDay(DateTime.Today.AddDays(-1)).Find(x => Json.Str(Json.Obj(x), "name") == "midnight");
            var today = loaded.ForDay(DateTime.Today).Find(x => Json.Str(Json.Obj(x), "name") == "midnight");
            Check(Json.Num(Json.Obj(yesterday), "seconds") == 2 && Json.Num(Json.Obj(today), "seconds") == 2, "usage must split at local midnight");
            loaded.Flush();
            Check(new UsageStore(path).ForDay(DateTime.Today.AddDays(-1)).Count == 1, "previous days must also persist");
        }

        static void RemotePairing()
        {
            var auth = new RemoteAccess();
            var now = DateTime.UtcNow;
            auth.Issue(now);
            string token = auth.Token;
            Check(token.Length == 43 && !token.Contains("+") && !token.Contains("/"), "pairing must use a URL-safe 256-bit random token");
            Check(auth.Authorize(token, "client", now) == 200, "valid pair must be accepted");
            auth.Issue(now);
            Check(auth.Token != token && auth.Authorize(token, "old-client", now) == 403, "re-pairing must revoke old tokens");
            for (int i = 0; i < 10; i++) Check(auth.Authorize("wrong", "limited", now) == 403, "failed pairing attempt should be rejected");
            Check(auth.Authorize(auth.Token, "limited", now) == 429, "excess attempts must be rate limited");
            Check(auth.Authorize(auth.Token, "limited", now.AddSeconds(61)) == 200, "rate limit must expire");
            Check(auth.Authorize(auth.Token, "expired", now.AddHours(13)) == 403, "pairing must expire");
            token = auth.Token; auth.Revoke();
            Check(auth.Authorize(token, "revoked", now) == 403, "stopping remote access must revoke tokens");

            var body = "cmd=media&arg=playpause";
            var raw = "POST /api HTTP/1.1\r\nAuthorization: Bearer example\r\nContent-Length: " + body.Length + "\r\n\r\n" + body;
            using (var stream = new MemoryStream(Encoding.ASCII.GetBytes(raw)))
            {
                var request = RemoteRequest.Read(stream);
                Check(request.Method == "POST" && request.Args["cmd"] == "media" && request.Args["arg"] == "playpause", "remote POST body must parse correctly");
                Check(request.Headers["authorization"] == "Bearer example", "authorization header matching must be case-insensitive");
            }
            foreach (var invalid in new[]
            {
                "POST /api HTTP/1.1\r\n\r\n", "POST /api HTTP/1.1\r\nContent-Length: 2048\r\n\r\n",
                "POST /api HTTP/1.1\r\nContent-Length: 1\r\ncontent-length: 1\r\n\r\na",
                "POST /api HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n",
                "POST /api HTTP/1.1\r\nContent-Length: 5\r\n\r\na"
            })
            {
                bool failed = false;
                try { using (var stream = new MemoryStream(Encoding.ASCII.GetBytes(invalid))) RemoteRequest.Read(stream); } catch (InvalidDataException) { failed = true; }
                Check(failed, "malformed HTTP request must be rejected");
            }
        }

        static void ArtworkSettings()
        {
            var cache = new ArtworkCache(2, 3);
            cache.Put("a", "art-a", new byte[] { 1 }, "image/png");
            cache.Put("b", "art-b", new byte[] { 2 }, "image/jpeg");
            Check(cache.ForTrack("a") == "art-a", "track lookup failed");
            cache.Put("c", "art-c", new byte[] { 3 }, "image/png");
            Check(cache.ForTrack("b") == null && cache.ImageCount == 2, "old artwork and its metadata must be evicted together");
            for (int i = 0; i < 50; i++) cache.Put("track-" + i, "shared", new byte[] { 4 }, "image/png");
            Check(cache.TrackCount <= 3 && cache.ImageCount <= 2, "shared artwork must not allow unbounded track metadata");
            string type;
            Check(cache.Get("shared", out type)[0] == 4 && type == "image/png", "cached bytes/type must match");
            cache.Clear();
            Check(cache.ImageCount == 0 && cache.TrackCount == 0, "shutdown must clear all artwork metadata");
        }

        static string Request(int port, string raw)
        {
            using (var client = new TcpClient())
            {
                client.ReceiveTimeout = 5000;
                client.Connect(IPAddress.Loopback, port);
                using (var stream = client.GetStream())
                {
                    var bytes = Encoding.ASCII.GetBytes(raw);
                    stream.Write(bytes, 0, bytes.Length);
                    using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
                }
            }
        }

        static void RemoteHttp()
        {
            // Only an ephemeral loopback port is opened. Never bind an actual LAN interface in tests.
            var owner = new TcpListener(IPAddress.Loopback, 0);
            owner.Start();
            int port = ((IPEndPoint)owner.LocalEndpoint).Port;
            typeof(Remote).GetField("listener", PrivateStatic).SetValue(null, owner);
            typeof(Remote).GetField("running", PrivateStatic).SetValue(null, true);
            typeof(Remote).GetField("address", PrivateStatic).SetValue(null, "127.0.0.1");
            var access = (RemoteAccess)typeof(Remote).GetField("access", PrivateStatic).GetValue(null);
            access.Issue(DateTime.UtcNow);
            string token = access.Token, command = null;
            Remote.Handler = (cmd, arg) => command = cmd;
            var worker = new Thread(() => typeof(Remote).GetMethod("AcceptLoop", PrivateStatic).Invoke(null, new object[] { owner })) { IsBackground = true };
            worker.Start();
            Func<string, string, string, string> post = (key, cmd, extra) =>
            {
                var body = "cmd=" + cmd;
                return Request(port, "POST /api HTTP/1.1\r\nHost: local\r\nAuthorization: Bearer " + key + "\r\n" + extra + "Content-Length: " + body.Length + "\r\n\r\n" + body);
            };
            try
            {
                var page = Request(port, "GET / HTTP/1.1\r\nHost: local\r\n\r\n");
                Check(page.StartsWith("HTTP/1.1 200") && !page.Contains(token), "public control page must not contain its pairing secret");
                Check(Request(port, "GET /remote.css HTTP/1.1\r\nHost: local\r\n\r\n").Contains("Content-Type: text/css"), "remote styles must use a browser-loadable MIME type");
                Check(Request(port, "GET /remote.js HTTP/1.1\r\nHost: local\r\n\r\n").Contains("Content-Type: text/javascript"), "remote script must use a browser-loadable MIME type");
                Check(Request(port, "GET /../settings.json HTTP/1.1\r\nHost: local\r\n\r\n").StartsWith("HTTP/1.1 404"), "remote assets must not allow arbitrary file paths");
                command = null;
                var status = post(token, "status", "");
                Check(status.StartsWith("HTTP/1.1 200") && status.Contains("expiresAt") && !status.Contains(token) && command == null, "authenticated connection probes must be read-only and exclude credentials");
                Check(post("invalid", "status", "").StartsWith("HTTP/1.1 403"), "connection probes must require pairing");
                Check(post(token, "shot", "").StartsWith("HTTP/1.1 200") && command == "shot", "authenticated POST must reach the handler");
                command = null;
                Check(post("invalid", "lock", "").StartsWith("HTTP/1.1 403") && command == null, "invalid pairing must not execute a command");
                Check(post(token, "lock", "Origin: http://untrusted.invalid\r\n").StartsWith("HTTP/1.1 403"), "cross-origin commands must be rejected");
                Check(post(token, "unknown", "").StartsWith("HTTP/1.1 400"), "unknown commands must not return success");
                Check(Request(port, "GET /api HTTP/1.1\r\n\r\n").StartsWith("HTTP/1.1 405"), "GET must not perform actions");
                access.Issue(DateTime.UtcNow);
                Check(post(token, "shot", "").StartsWith("HTTP/1.1 403"), "rotation must revoke existing HTTP credentials");
                Check(post(access.Token, "lock", "").StartsWith("HTTP/1.1 200"), "new credentials must work after rotation");
            }
            finally { Remote.Stop(); worker.Join(1000); }
        }

        static int Main(string[] args)
        {
            try
            {
                Log.DataDir = args[0];
                GameSettings(); SleepSettings(); ClipboardSettings(); RemoteSettings();
                PersistenceSettings(); UsageSettings(); RemotePairing(); ArtworkSettings(); RemoteHttp();
                BackupSettings(); RestoreFailures(); DiagnosticSettings();
                FpsSettings();
                AmbientSettingsChecks();
                InputFocusChecks();
                StorageBufferChecks();
                DiskCounterChecks();
                Console.WriteLine("Native regressions passed: " + checks + " checks (Windows operations isolated)");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
