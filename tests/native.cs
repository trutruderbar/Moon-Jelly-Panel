using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;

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

    static class NativeTests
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
            Check(page.Contains("onclick=\"q('shot')\"") && page.Contains("onclick=\"q('lock')\""), "remote buttons must send dedicated commands");
            var dispatch = typeof(Remote).GetMethod("Dispatch", PrivateStatic);
            string command = null;
            Remote.Handler = (cmd, arg) => command = cmd;
            Check((bool)dispatch.Invoke(null, new object[] { "shot", "" }) && command == "shot", "shot must reach the handler");
            Check((bool)dispatch.Invoke(null, new object[] { "lock", "" }) && command == "lock", "lock must reach the handler");
            foreach (var request in new[] { new[] { "media", "shot" }, new[] { "unknown", "" }, new[] { "volume", "NaN" }, new[] { "volume", "2" }, new[] { "sleep", "-1" } })
                Check(!(bool)dispatch.Invoke(null, request), "invalid remote request was accepted: " + request[0]);
            Check((bool)dispatch.Invoke(null, new object[] { "media", "playpause" }), "media control must remain available");
        }

        static int Main(string[] args)
        {
            try
            {
                Log.DataDir = args[0];
                GameSettings(); SleepSettings(); ClipboardSettings(); RemoteSettings();
                Console.WriteLine("Native regressions passed: " + checks + " checks (Windows operations isolated)");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
