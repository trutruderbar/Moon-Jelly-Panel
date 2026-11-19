using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace JellyPanel
{
    static partial class NativeTests
    {
        static void DiskCounterChecks()
        {
            const int threads = 2, offset = 0x100 + threads * 0x50, size = offset + 72;
            var p = Marshal.AllocHGlobal(size);
            try
            {
                var name = IntPtr.Add(p, offset + 40);
                Marshal.WriteInt64(p, 0xe8, 999999); Marshal.WriteInt64(p, 0xf0, 1234567);
                Marshal.WriteInt64(p, offset, 42); Marshal.WriteInt64(p, offset + 8, 0);
                var counters = TransferBytes.FromDiskExtension(p, size, threads, name);
                Check(counters.HasValue && counters.Value.Read == 42 && counters.Value.Write == 0, "disk counters must exclude general transfers and preserve zero");
                Check(!TransferBytes.FromDiskExtension(p, offset + 39, threads, IntPtr.Zero).HasValue, "truncated disk extension");
                Check(!TransferBytes.FromDiskExtension(p, size, int.MaxValue, name).HasValue, "invalid thread count");
                Check(!TransferBytes.FromDiskExtension(p, size, threads, IntPtr.Add(p, offset)).HasValue, "an image name is not counter data");
                Marshal.WriteInt64(p, offset, -1);
                Check(!TransferBytes.FromDiskExtension(p, size, threads, name).HasValue, "invalid cumulative disk reading");
            }
            finally { Marshal.FreeHGlobal(p); }
            var before = new TransferBytes(400, 500);
            var after = new TransferBytes(420, 500);
            var delta = TransferBytes.Delta(after, before);
            Check(delta.HasValue && delta.Value.Read == 20 && delta.Value.Write == 0, "separate read and write deltas");
            Check(!TransferBytes.Delta(before, after).HasValue && !TransferBytes.Delta(after, null).HasValue, "reset and missing baseline must remain unavailable");
            Check(!(delta + (TransferBytes?)null).HasValue, "a missing group member must not turn into a measured zero");
        }

        static void StorageBufferChecks()
        {
            Check(BrowserStoragePolicy.OfflineWorker("https://www.youtube.com/sw.js?version=1") && BrowserStoragePolicy.OfflineWorker("https://youtube.com/sw.js"), "YouTube's offline worker must be recognized with query strings and its bare host");
            Check(!BrowserStoragePolicy.OfflineWorker("https://www.youtube.com/watch?v=test") && !BrowserStoragePolicy.OfflineWorker("https://www.youtube.com/other-worker.js"), "normal video requests and other scripts must remain available");
            Check(!BrowserStoragePolicy.Youtube("https://youtube.com.example.test/sw.js") && !BrowserStoragePolicy.Youtube("https://example.test/?next=youtube.com"), "lookalike hosts must not receive the YouTube cache policy");
            Check(!BrowserStoragePolicy.OfflineWorker("chrome-extension://paponcgjfojgemddooebbgniglhkajkj/sw.js") && !BrowserStoragePolicy.Youtube("invalid"), "extension workers and invalid URLs must not be blocked");
            var preferences = BackupPackage.Parse(BackupPackage.Create(new Dictionary<string, object> { { "browser.lowDisk", false } }, new List<object>(), null));
            Check(preferences.Settings.ContainsKey("browser.lowDisk") && !Json.Bool(preferences.Settings, "browser.lowDisk"), "the normal-cache opt-out must survive portable backup and restore");
            var music = BackupPackage.Parse(BackupPackage.Create(new Dictionary<string, object> { { "media.tab", "audio" }, { "viz.style", "ring" } }, new List<object>(), null));
            Check(Json.Str(music.Settings, "media.tab") == "audio" && Json.Str(music.Settings, "viz.style") == "ring", "music mode and visual style must survive portable backup and restore");
            Throws<InvalidDataException>(() => BackupPackage.Parse(BackupPackage.Create(new Dictionary<string, object> { { "media.tab", new object[0] } }, new List<object>(), null)), "music mode must be a string preference");
            Throws<InvalidDataException>(() => BackupPackage.Parse(BackupPackage.Create(new Dictionary<string, object> { { "browser.lowDisk", "false" } }, new List<object>(), null)), "imported cache policy must be a boolean");
            var writes = new List<string>();
            var log = new BufferedLog(text => writes.Add(text));
            for (int i = 0; i < 200; i++) log.Write("entry " + i + "\n");
            Check(writes.Count == 0, "routine logs must stay in memory until a batch flush");
            Check(log.Flush() && writes.Count == 1 && writes[0].Contains("entry 199"), "a log batch must retain all pending entries in one append");
            log.Flush();
            Check(writes.Count == 1, "an empty log flush must not touch disk");
            log.Write("context\n"); log.Write("error\n", true);
            Check(writes.Count == 2 && writes[1] == "context\nerror\n", "error logs must immediately flush their preceding context");
            var full = new BufferedLog(text => writes.Add(text), 16);
            full.Write("old record\n"); full.Write("new record\n"); full.Flush();
            Check(writes[writes.Count - 2] == "old record\n" && writes[writes.Count - 1] == "new record\n", "a full healthy log buffer must flush before dropping older entries");
            bool blocked = true;
            var retry = new BufferedLog(text => { if (blocked) throw new IOException("disk unavailable"); writes.Add(text); }, 64);
            for (int i = 0; i < 200; i++) retry.Write("failed entry " + i + "\n");
            Check(retry.PendingCharacters <= 64, "failed logging must keep a bounded memory tail");
            blocked = false;
            Check(retry.Flush() && writes[writes.Count - 1].Contains("199") && retry.PendingCharacters == 0, "a later log flush must retry retained data and release the buffer");

            var field = typeof(DataFiles).GetField("configDir", PrivateStatic);
            var original = field.GetValue(null);
            string root = Path.Combine(Log.DataDir, "buffered-storage"); Directory.CreateDirectory(root);
            field.SetValue(null, root);
            try
            {
                var store = new Store();
                store.Set("theme", "dark"); store.Set("nested", Json.Parse("{\"value\":[1,true]}")); store.Flush();
                string path = Path.Combine(root, "settings.json");
                Directory.CreateDirectory(path + ".tmp");
                for (int i = 0; i < 100; i++) { store.Set("theme", "dark"); store.Set("nested", Json.Parse("{\"value\":[1,true]}")); store.Set("absent", null); }
                store.Flush();
                Check(new Store().GetString("theme", "") == "dark", "unchanged primitives, nested values and absent removals must not attempt another disk write");
                store.Set("theme", "light"); store.Set("theme", "dark"); store.Flush();
                Check(new Store().GetString("theme", "") == "dark", "changes reverted to the committed state must not rewrite the same checkpoint");
                store.Set("theme", "light");
                bool failed = false; try { store.Flush(); } catch { failed = true; }
                Check(failed && new Store().GetString("theme", "") == "dark", "a failed buffered checkpoint must preserve committed data and report failure");
                Directory.Delete(path + ".tmp"); store.Flush();
                Check(new Store().GetString("theme", "") == "light", "retrying a failed checkpoint must persist the pending memory state");
                store.Set("continuous", 1);
                typeof(Store).GetField("dirtySince", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(store, Stopwatch.GetTimestamp() - Stopwatch.Frequency * 20);
                store.Set("continuous", 2);
                var dirty = typeof(Store).GetField("dirty", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                for (int i = 0; i < 100 && (bool)dirty.GetValue(store); i++) Thread.Sleep(10);
                Check(Json.Num(Json.Obj(Json.Parse(File.ReadAllText(path))), "continuous") == 2, "continuous edits past the checkpoint limit must flush without waiting for another quiet period");
                store.Set("resume", true); store.PauseWrites();
                typeof(Store).GetField("dirtySince", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(store, Stopwatch.GetTimestamp() - Stopwatch.Frequency * 20);
                store.ResumeWrites();
                for (int i = 0; i < 100 && (bool)dirty.GetValue(store); i++) Thread.Sleep(10);
                Check(Json.Bool(Json.Obj(Json.Parse(File.ReadAllText(path))), "resume"), "resuming after a cancelled restore must re-arm pending checkpoints");

                string usagePath = Path.Combine(root, "usage-test.json");
                var usage = new UsageStore(usagePath);
                var now = DateTime.UtcNow; usage.Record("app.exe", now.AddSeconds(-2), now);
                var savedAt = typeof(UsageStore).GetField("savedAt", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                savedAt.SetValue(usage, now.AddMinutes(-1)); usage.FlushIfDue();
                Check(!File.Exists(usagePath), "one minute of usage telemetry must stay in the memory buffer");
                savedAt.SetValue(usage, now.AddMinutes(-6)); usage.FlushIfDue();
                Check(File.Exists(usagePath), "five-minute usage checkpoints must persist accumulated telemetry");
                usage.Record("another.exe", now.AddSeconds(-1), now); usage.Flush();
                Check(File.ReadAllText(usagePath).Contains("another.exe"), "an explicit close-time flush must persist telemetry before the periodic deadline");
            }
            finally { field.SetValue(null, original); }
        }
    }
}
