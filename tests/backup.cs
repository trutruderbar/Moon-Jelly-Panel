using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;

namespace JellyPanel
{
    static partial class NativeTests
    {
        static byte[] Picture()
        {
            using (var image = new Bitmap(4, 4))
            using (var graphics = Graphics.FromImage(image))
            using (var stream = new MemoryStream())
            {
                graphics.Clear(Color.CornflowerBlue);
                image.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }
        static Dictionary<string, object> BackupDocument()
        {
            var settings = new Dictionary<string, object>
            {
                { "theme", "night" }, { "soundVol", .25 }, { "game.auto", false },
                { "dock.pins", new object[] { "youtube", "play", "media" } },
                { "win.screen", "old machine" }, { "weather.cache", "cached" }, { "browser.lastUrl", "https://private.invalid/" }, { "remote.token", "private" },
                { "deck", new List<object> { new Dictionary<string, object> { { "id", "one" }, { "label", "測試按鈕" },
                    { "action", new Dictionary<string, object> { { "type", "keys" }, { "keys", new object[] { "ctrl", "C" } } } } } } }
            };
            var notes = new List<object> { new Dictionary<string, object> { { "id", "note-one" }, { "text", "備份便條" } } };
            return Json.Obj(Json.Parse(BackupPackage.Create(settings, notes, Convert.ToBase64String(Picture()))));
        }
        static void RejectBackup(Action<Dictionary<string, object>> change, string label)
        {
            var document = BackupDocument(); change(document);
            bool failed = false;
            try { BackupPackage.Parse(Json.Serialize(document)); } catch { failed = true; }
            Check(failed, label);
        }
        static string TestFolder(string name)
        {
            var folder = Path.Combine(Log.DataDir, name + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder); return folder;
        }
        static byte[] Bytes(string text) { return new UTF8Encoding(false).GetBytes(text); }

        static void BackupSettings()
        {
            var package = BackupPackage.Parse(Json.Serialize(BackupDocument()));
            Check(Json.Str(package.Settings, "theme") == "night", "portable settings must roundtrip");
            Check(Json.List(package.Settings, "dock.pins").Cast<string>().SequenceEqual(new[] { "youtube", "play", "media" }), "compact pin order must survive export and import");
            RejectBackup(d => Json.Obj(d["settings"])["dock.pins"] = new[] { "home", "home", "media" }, "duplicate dock pins must be rejected");
            RejectBackup(d => Json.Obj(d["settings"])["dock.pins"] = new[] { "home", "invalid", "media" }, "unknown dock page must be rejected");
            Check(!package.Settings.ContainsKey("win.screen") && !package.Settings.ContainsKey("weather.cache") && !package.Settings.ContainsKey("remote.token") && !package.Settings.ContainsKey("browser.lastUrl"), "machine state, caches and pairing data must be excluded");
            Check(package.Deck.Count == 1 && package.Notes.Count == 1 && package.DrawingWidth == 4 && package.DrawingHeight == 4, "all backup sections must roundtrip");
            Check(Json.Str(Json.Obj(Json.List(package.Preview(), "buttons")[0]), "detail") == "ctrl + C", "shortcut preview must expose the action target before restoring");
            Check(Json.Str(Json.Obj(package.Notes[0]), "text") == "備份便條", "backup must preserve Unicode notes");
            var current = new Dictionary<string, object> { { "theme", "jelly" }, { "win.screen", "current machine" }, { "deck", new object[] { "existing" } }, { "weather.cache", "current cache" } };
            var changes = package.Changes(current, true, false, false, false);
            var merged = Json.Obj(Json.Parse(Encoding.UTF8.GetString(changes["settings.json"])));
            Check(changes.Count == 1 && Json.Str(merged, "theme") == "night", "selecting settings must not restore other files");
            Check(Json.Str(merged, "win.screen") == "current machine" && Json.Str(merged, "weather.cache") == "current cache" && Json.List(merged, "deck").Count == 1, "restore must preserve machine settings, caches and unselected shortcuts");
            Check(package.Changes(current, false, false, true, false).Keys.Single() == "notes.json", "notes can be restored independently");
            Check(package.Changes(current, false, false, false, true)["doodle.png"].SequenceEqual(Picture()), "drawing can be restored independently");
            bool failed = false; try { package.Changes(current, false, false, false, false); } catch (InvalidDataException) { failed = true; }
            Check(failed, "an empty restore selection must be rejected");
            var document = BackupDocument(); Json.Obj(document["settings"])["unknown.key"] = "ignored";
            Check(BackupPackage.Parse(Json.Serialize(document)).IgnoredSettings == 1, "unsupported settings must not reach the host store");
            RejectBackup(d => d["version"] = 2, "unsupported backup versions must be rejected");
            RejectBackup(d => d["format"] = "other-app", "foreign backup formats must be rejected");
            RejectBackup(d => Json.Obj(d["settings"])["sound"] = "yes", "boolean settings must keep their type");
            RejectBackup(d => Json.Obj(d["settings"])["motion"] = -1, "unsafe motion values must be rejected");
            RejectBackup(d => Json.Obj(d["settings"])["browser.bookmarks"] = new object[] { new Dictionary<string, object> { { "n", "bad" }, { "u", "javascript:alert(1)" } } }, "bookmark scripts must be rejected");
            RejectBackup(d => Json.Obj(Json.Obj(Json.List(d, "deck")[0])["action"])["type"] = "shell", "unknown shortcut actions must be rejected");
            RejectBackup(d => Json.Obj(Json.Obj(Json.List(d, "deck")[0])["action"])["keys"] = new object[] { 42 }, "invalid key combinations must be rejected");
            RejectBackup(d => Json.Obj(Json.List(d, "deck")[0])["color"] = "url(https://untrusted.invalid/)", "shortcut colors must not load remote images");
            document = BackupDocument(); Json.Obj(Json.List(document, "deck")[0])["file"] = @"\\untrusted.invalid\share\icon.lnk";
            var sanitized = BackupPackage.Parse(Json.Serialize(document));
            Check(sanitized.IconsSkipped == 1 && !Json.Obj(sanitized.Deck[0]).ContainsKey("file"), "imported icons must not trigger network filesystem access");
            RejectBackup(d => { var deck = Json.List(d, "deck"); d["deck"] = new object[] { deck[0], deck[0] }; }, "duplicate shortcut identities must be rejected");
            RejectBackup(d => d["notes"] = "not an array", "invalid note sections must be rejected");
            RejectBackup(d => d["drawing"] = "AQID", "non-PNG backup images must be rejected");
            RejectBackup(d => { var image = Picture(); image[16] = 127; d["drawing"] = Convert.ToBase64String(image); }, "image dimensions must be bounded before decoding");
            RejectBackup(d => { object nested = 1; for (int i = 0; i < 20; i++) nested = new Dictionary<string, object> { { "child", nested } }; Json.Obj(d["settings"])["pet"] = nested; }, "deeply nested settings must be rejected");

            var root = TestFolder("restore-ok");
            DataFiles.WriteText(Path.Combine(root, "settings.json"), "old settings");
            DataFiles.WriteText(Path.Combine(root, "notes.json"), "old notes");
            var folder = BackupRestore.Apply(root, package.Changes(current, true, true, true, true));
            Check(File.ReadAllText(Path.Combine(folder, "settings.json")) == "old settings" && File.ReadAllText(Path.Combine(folder, "notes.json")) == "old notes", "pre-restore raw files must remain available");
            Check(File.Exists(Path.Combine(folder, "manifest.json")) && !File.Exists(Path.Combine(root, "restore-pending.json")), "completed restore must retain history and clear its journal");
            Check(File.ReadAllText(Path.Combine(root, "notes.json")).Contains("備份便條"), "selected notes were not applied");
            Check(File.ReadAllBytes(Path.Combine(root, "doodle.png")).SequenceEqual(Picture()), "selected image was not applied");

            var config = TestFolder("paused-store");
            typeof(DataFiles).GetField("configDir", PrivateStatic).SetValue(null, config);
            var store = new Store(); store.Set("theme", "jelly"); store.Flush(); store.PauseWrites();
            store.Set("theme", "stale UI");
            Check(store.GetString("theme", "") == "jelly", "old-page updates must not mutate a paused store");
            failed = false; try { store.Flush(); } catch (InvalidOperationException) { failed = true; }
            Check(failed && File.ReadAllText(Path.Combine(config, "settings.json")).Contains("jelly"), "old-page flush must not overwrite a restore");
            store.ResumeWrites(); store.Set("theme", "night"); store.Flush();
            Check(new Store().GetString("theme", "") == "night", "failed safe restores must permit normal writes after resuming");
        }

        static void RestoreFailures()
        {
            var root = TestFolder("restore-failure");
            DataFiles.WriteText(Path.Combine(root, "settings.json"), "old settings");
            DataFiles.WriteText(Path.Combine(root, "notes.json"), "old notes");
            Directory.CreateDirectory(Path.Combine(root, "notes.json.tmp"));
            bool failed = false;
            try { BackupRestore.Apply(root, new Dictionary<string, byte[]> { { "settings.json", Bytes("new settings") }, { "notes.json", Bytes("new notes") } }); }
            catch (IOException) { failed = true; }
            Check(failed && File.ReadAllText(Path.Combine(root, "settings.json")) == "old settings" && File.ReadAllText(Path.Combine(root, "notes.json")) == "old notes", "a mid-restore failure must roll back earlier changes");
            Check(!File.Exists(Path.Combine(root, "restore-pending.json")), "successful rollback must clear the pending journal");

            root = TestFolder("restore-crash");
            var id = Guid.NewGuid().ToString("N");
            var folder = Path.Combine(root, "restore-history", id); Directory.CreateDirectory(folder);
            DataFiles.WriteText(Path.Combine(folder, "settings.json"), "{\"theme\":\"jelly\"}");
            DataFiles.WriteText(Path.Combine(root, "settings.json"), "{\"theme\":\"partial\"}");
            DataFiles.WriteText(Path.Combine(root, "notes.json"), "newly created notes");
            var record = new Dictionary<string, object> { { "id", id }, { "committed", false }, { "files", new object[] {
                new Dictionary<string,object>{{"name","settings.json"},{"existed",true}}, new Dictionary<string,object>{{"name","notes.json"},{"existed",false}} } } };
            DataFiles.WriteText(Path.Combine(root, "restore-pending.json"), Json.Serialize(record));
            typeof(DataFiles).GetField("configDir", PrivateStatic).SetValue(null, root);
            Check(new Store().GetString("theme", "") == "jelly", "startup must recover interrupted restores before loading settings");
            Check(!File.Exists(Path.Combine(root, "notes.json")) && !File.Exists(Path.Combine(root, "restore-pending.json")), "rollback must remove files that did not previously exist");
            DataFiles.WriteText(Path.Combine(root, "settings.json"), "{\"theme\":\"new valid\"}");
            record["committed"] = true;
            DataFiles.WriteText(Path.Combine(root, "restore-pending.json"), Json.Serialize(record));
            BackupRestore.RecoverPending(root);
            Check(File.ReadAllText(Path.Combine(root, "settings.json")).Contains("new valid"), "committed restores must not be rolled back at startup");

            root = TestFolder("restore-invalid");
            failed = false;
            try { BackupRestore.Apply(root, new Dictionary<string, byte[]> { { "../outside.json", Bytes("bad") } }); } catch (InvalidDataException) { failed = true; }
            Check(failed, "restore must reject destination traversal");
            DataFiles.WriteText(Path.Combine(root, "settings.json"), "keep me");
            record["id"] = "../outside"; record["committed"] = false;
            DataFiles.WriteText(Path.Combine(root, "restore-pending.json"), Json.Serialize(record));
            failed = false; try { BackupRestore.RecoverPending(root); } catch (InvalidDataException) { failed = true; }
            Check(failed && File.ReadAllText(Path.Combine(root, "settings.json")) == "keep me", "invalid recovery paths must not touch user data");

            root = TestFolder("restore-missing-original"); id = Guid.NewGuid().ToString("N");
            folder = Path.Combine(root, "restore-history", id); Directory.CreateDirectory(folder);
            DataFiles.WriteText(Path.Combine(root, "settings.json"), "keep current settings");
            DataFiles.WriteText(Path.Combine(folder, "settings.json"), "original settings");
            record["id"] = id;
            record["files"] = new object[] { new Dictionary<string, object> { { "name", "settings.json" }, { "existed", true } }, new Dictionary<string, object> { { "name", "notes.json" }, { "existed", true } } };
            DataFiles.WriteText(Path.Combine(root, "restore-pending.json"), Json.Serialize(record));
            failed = false; try { BackupRestore.RecoverPending(root); } catch (IOException) { failed = true; }
            Check(failed && File.ReadAllText(Path.Combine(root, "settings.json")) == "keep current settings", "recovery must validate every original before changing any file");
        }

        static Dictionary<string, object> DiagnosticRow(Dictionary<string, object> report, string id)
        {
            return Json.Obj(Json.List(report, "rows").Single(r => Json.Str(Json.Obj(r), "id") == id));
        }
        static void DiagnosticSettings()
        {
            var snapshot = new DiagnosticSnapshot { Version = "test", Windows = "test Windows", WebView = "test runtime", StorageWritable = true,
                Languages = new[] { "繁體中文" }, AudioReady = true, Outputs = 1, MediaReady = true, MediaSessions = 0, SystemReady = true };
            var report = DiagnosticReport.Build(snapshot);
            Check(Json.Str(DiagnosticRow(report, "media"), "status") == "ok", "no active media session is not a service failure");
            Check(Json.Str(DiagnosticRow(report, "sensors"), "status") == "info", "optional sensor providers must not be reported as broken");
            Check(Json.Str(DiagnosticRow(report, "fps"), "status") == "info" && Json.Str(DiagnosticRow(report, "remote"), "status") == "info", "disabled optional features must have informational status");
            snapshot.StorageWritable = false; snapshot.StorageError = "access denied"; snapshot.AudioReady = false; snapshot.AudioError = "audio unavailable"; snapshot.Languages = new string[0]; snapshot.RemoteOn = true; snapshot.RemoteExpired = true;
            report = DiagnosticReport.Build(snapshot);
            Check(Json.Str(DiagnosticRow(report, "storage"), "status") == "error" && !string.IsNullOrEmpty(Json.Str(DiagnosticRow(report, "storage"), "fix")), "storage failures need a concrete remedy");
            Check(Json.Str(DiagnosticRow(report, "ocr"), "status") == "warn" && Json.Str(DiagnosticRow(report, "audio"), "status") == "error", "missing OCR and failed audio must be distinguished");
            Check(Json.Str(DiagnosticRow(report, "remote"), "status") == "warn", "expired pairing must be visible");
            snapshot.StorageTimedOut = snapshot.AudioTimedOut = true;
            report = DiagnosticReport.Build(snapshot);
            Check(Json.Str(DiagnosticRow(report, "storage"), "status") == "warn" && Json.Str(DiagnosticRow(report, "audio"), "status") == "warn", "timeouts must not claim unsupported hardware or denied permissions");
        }
    }
}
