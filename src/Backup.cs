using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace JellyPanel
{
    sealed class BackupPackage
    {
        public const int MaxBytes = 64 * 1024 * 1024;
        const string Format = "jelly-panel-backup";
        static readonly HashSet<string> PortableKeys = new HashSet<string>(new[]
        {
            "theme", "accent", "motion", "calm", "sound", "soundVol", "standby.min", "standby.style", "standby.dim",
            "photos.interval", "photos.shuffle", "viz.style", "pet.name", "pet", "best", "bubbles.total", "monitor.tab",
            "control.tab", "media.tab", "procs.sort", "net.pingHost", "media.apps", "note.last", "browser.bookmarks", "browser.keepAlive", "browser.lowDisk",
            "alert.gpuTemp", "alert.mem", "alert.diskGB", "game.auto", "monitor.fps", "play.tab", "dock.pins"
        }, StringComparer.Ordinal);
        static readonly HashSet<string> ActionTypes = new HashSet<string>(new[] { "app", "url", "keys", "text", "media", "power", "page", "winmove", "http", "mic" });
        static readonly HashSet<string> Pages = new HashSet<string>(new[] { "home", "monitor", "media", "youtube", "photos", "draw", "control", "deck", "play" });
        public Dictionary<string, object> Settings;
        public List<object> Deck, Notes;
        public byte[] Drawing;
        public string CreatedUtc, AppVersion;
        public int DrawingWidth, DrawingHeight, IgnoredSettings, IconsSkipped;

        static void Require(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
        static bool ArrayValue(object value) { return value is object[] || value is List<object>; }
        static string Text(Dictionary<string, object> d, string key, int max, bool required = false)
        {
            var value = Json.Get(d, key);
            Require(value == null || value is string, key + " 必須是文字");
            var text = value as string;
            Require((!required || !string.IsNullOrWhiteSpace(text)) && (text == null || text.Length <= max), key + " 內容不完整或過長");
            return text;
        }
        static void JsonValue(object value, int depth)
        {
            Require(depth <= 10, "備份資料層級過深");
            if (value == null || value is bool) return;
            if (value is string) { Require(((string)value).Length <= 1024 * 1024, "備份文字過長"); return; }
            var d = Json.Obj(value);
            if (d != null) { Require(d.Count <= 2000, "備份項目過多"); foreach (var item in d) { Require(item.Key.Length <= 256, "備份鍵值過長"); JsonValue(item.Value, depth + 1); } return; }
            if (ArrayValue(value)) { var a = ((IEnumerable)value).Cast<object>().ToList(); Require(a.Count <= 2000, "備份項目過多"); foreach (var item in a) JsonValue(item, depth + 1); return; }
            Require(value is IConvertible, "備份包含不支援的資料");
            double number = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
            Require(!double.IsNaN(number) && !double.IsInfinity(number), "備份包含無效數值");
        }

        static void ValidateSettings(Dictionary<string, object> settings)
        {
            foreach (var item in settings)
            {
                var value = item.Value;
                JsonValue(value, 0);
                if (new[] { "calm", "sound", "standby.dim", "photos.shuffle", "browser.keepAlive", "browser.lowDisk", "game.auto", "monitor.fps" }.Contains(item.Key))
                    Require(value is bool, item.Key + " 必須是開關值");
                else if (new[] { "pet", "best" }.Contains(item.Key)) Require(value == null || Json.Obj(value) != null, item.Key + " 格式錯誤");
                else if (item.Key == "dock.pins")
                {
                    Require(ArrayValue(value), "常用頁面必須是清單");
                    var pins = ((IEnumerable)value).Cast<object>().Select(v => v as string).ToArray();
                    Require(pins.Length == 3 && pins.Distinct().Count() == 3 && pins.All(Pages.Contains), "請選擇三個不同的常用頁面");
                }
                else if (item.Key == "browser.bookmarks")
                {
                    Require(ArrayValue(value), "書籤格式錯誤");
                    foreach (var mark in ((IEnumerable)value).Cast<object>())
                    {
                        var b = Json.Obj(mark); Require(b != null, "書籤格式錯誤");
                        Text(b, "n", 200, true);
                        Uri url; var address = Text(b, "u", 4096, true);
                        Require(Uri.TryCreate(address, UriKind.Absolute, out url) && (url.Scheme == "http" || url.Scheme == "https"), "書籤只接受 HTTP(S) 網址");
                    }
                }
                else if (item.Key == "media.apps") Require(ArrayValue(value) && ((IEnumerable)value).Cast<object>().All(v => v is string && ((string)v).Length <= 512), "媒體程式清單格式錯誤");
                else if (new[] { "theme", "accent", "standby.style", "viz.style", "pet.name", "monitor.tab", "control.tab", "media.tab", "procs.sort", "net.pingHost", "note.last", "play.tab" }.Contains(item.Key))
                    Require(value == null || value is string && ((string)value).Length <= 512, item.Key + " 格式錯誤");
                else
                {
                    Require(value is IConvertible && !(value is string) && !(value is bool), item.Key + " 必須是數值");
                    double number = Convert.ToDouble(value);
                    double maximum = item.Key == "motion" ? 2 : item.Key == "soundVol" ? 1 : item.Key == "alert.mem" ? 100 : item.Key == "alert.gpuTemp" ? 150 : item.Key == "standby.min" ? 1440 : item.Key == "photos.interval" ? 86400 : 1e12;
                    Require(number >= 0 && number <= maximum && (item.Key != "photos.interval" || number >= 1), item.Key + " 數值超出範圍");
                }
            }
        }

        static void ValidateDeck(List<object> deck)
        {
            if (deck == null) return;
            Require(deck.Count <= 500, "快捷鍵數量超過 500 個");
            var ids = new HashSet<string>();
            foreach (var value in deck)
            {
                var b = Json.Obj(value); Require(b != null, "快捷鍵格式錯誤");
                JsonValue(b, 0);
                var id = Text(b, "id", 128, true); Require(ids.Add(id), "快捷鍵 ID 重複");
                Text(b, "label", 200); Text(b, "icon", 64); Text(b, "app", 512); Text(b, "file", 4096);
                var color = Text(b, "color", 64);
                Require(color == null || Regex.IsMatch(color, @"^#[0-9a-fA-F]{3,8}$"), "快捷鍵顏色必須是十六進位色碼");
                var action = Json.Obj(Json.Get(b, "action")); Require(action != null, "快捷鍵缺少動作");
                var type = Text(action, "type", 32, true); Require(ActionTypes.Contains(type), "不支援的快捷鍵動作：" + type);
                if (type == "app") Text(action, "id", 512, true);
                if (type == "url") Text(action, "url", 4096, true);
                if (type == "text") Text(action, "text", 1024 * 1024, true);
                if (type == "keys")
                {
                    var keys = Json.Get(action, "keys");
                    Require(ArrayValue(keys), "快捷鍵組合格式錯誤");
                    var list = ((IEnumerable)keys).Cast<object>().ToList();
                    Require(list.Count > 0 && list.Count <= 16 && list.All(k => k is string && ((string)k).Length > 0 && ((string)k).Length <= 32), "快捷鍵組合格式錯誤");
                }
                if (type == "http")
                {
                    Uri url; var address = Text(action, "url", 4096, true);
                    Require(Uri.TryCreate(address, UriKind.Absolute, out url) && (url.Scheme == "http" || url.Scheme == "https"), "Webhook 只接受 HTTP(S) 網址");
                    Text(action, "body", 1024 * 1024);
                }
                if (type == "media") Require(new[] { "playpause", "prev", "next", "volup", "voldown", "volmute", "stop" }.Contains(Text(action, "key", 32, true)), "不支援的媒體動作");
                if (type == "power") Require(new[] { "lock", "sleep", "hibernate", "signout", "restart", "shutdown", "displayoff" }.Contains(Text(action, "what", 32, true)), "不支援的電源動作");
                if (type == "page") Require(Pages.Contains(Text(action, "page", 32, true)), "不支援的分頁");
                if (type == "winmove") Require(new[] { "primary", "touch" }.Contains(Json.Str(action, "to", "primary")), "不支援的螢幕選擇");
            }
        }

        static void ValidateNotes(List<object> notes)
        {
            Require(notes != null && notes.Count <= 1000, "便條格式或數量錯誤");
            var ids = new HashSet<string>();
            foreach (var value in notes)
            {
                var n = Json.Obj(value); Require(n != null, "便條格式錯誤"); JsonValue(n, 0);
                var id = Text(n, "id", 128, true); Require(ids.Add(id), "便條 ID 重複");
                Text(n, "text", 1024 * 1024);
                var type = Text(n, "type", 32); Require(type == null || type == "todo", "不支援的便條類型");
                if (type == "todo")
                {
                    Require(ArrayValue(Json.Get(n, "items")), "待辦清單格式錯誤");
                    foreach (var item in Json.List(n, "items"))
                    {
                        var todo = Json.Obj(item); Require(todo != null, "待辦項目格式錯誤");
                        Text(todo, "x", 10000, true); Require(Json.Get(todo, "d") is bool, "待辦狀態格式錯誤");
                    }
                }
            }
        }

        public static BackupPackage Parse(string json)
        {
            Require(json != null && Encoding.UTF8.GetByteCount(json) <= MaxBytes, "備份超過 64 MB，請先將大型畫作另存");
            var d = Json.Obj(Json.Parse(json)); Require(d != null, "備份格式錯誤");
            Require(Json.Str(d, "format") == Format && Json.Num(d, "version") == 1, "不支援的備份格式或版本");
            var rawSettings = Json.Obj(Json.Get(d, "settings")); Require(rawSettings != null, "備份缺少設定");
            Require(d.ContainsKey("deck") && (Json.Get(d, "deck") == null || ArrayValue(Json.Get(d, "deck"))), "備份缺少快捷鍵資料");
            Require(ArrayValue(Json.Get(d, "notes")), "備份缺少便條資料");
            var package = new BackupPackage
            {
                Settings = rawSettings.Where(p => PortableKeys.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value),
                Deck = Json.Get(d, "deck") == null ? null : Json.List(d, "deck"), Notes = Json.List(d, "notes"),
                CreatedUtc = Text(d, "createdUtc", 64), AppVersion = Text(d, "appVersion", 32),
                IgnoredSettings = rawSettings.Count(p => !PortableKeys.Contains(p.Key))
            };
            ValidateSettings(package.Settings); ValidateDeck(package.Deck); ValidateNotes(package.Notes);
            foreach (var value in package.Deck ?? new List<object>())
            {
                var button = Json.Obj(value);
                var file = Json.Str(button, "file");
                if (file != null && !(file.Length >= 3 && char.IsLetter(file[0]) && file[1] == ':' && (file[2] == '\\' || file[2] == '/'))) { button.Remove("file"); package.IconsSkipped++; }
                var app = Json.Str(button, "app");
                if (app != null && app.IndexOfAny(new[] { '\\', '/', ':', '"', '\'' }) >= 0) { button.Remove("app"); package.IconsSkipped++; }
            }
            var drawing = Text(d, "drawing", MaxBytes);
            if (!string.IsNullOrEmpty(drawing))
            {
                package.Drawing = Convert.FromBase64String(drawing);
                var bytes = package.Drawing;
                Require(bytes.Length >= 24 && bytes.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "備份畫作不是有效的 PNG");
                long width = ((long)bytes[16] << 24) | ((long)bytes[17] << 16) | ((long)bytes[18] << 8) | bytes[19];
                long height = ((long)bytes[20] << 24) | ((long)bytes[21] << 16) | ((long)bytes[22] << 8) | bytes[23];
                Require(width > 0 && height > 0 && width <= 8192 && height <= 8192 && width * height <= 16 * 1024 * 1024, "備份畫作尺寸超出限制");
                using (var stream = new MemoryStream(package.Drawing))
                using (var image = Image.FromStream(stream, false, true))
                {
                    Require(image.RawFormat.Guid == System.Drawing.Imaging.ImageFormat.Png.Guid && image.Width <= 8192 && image.Height <= 8192, "備份畫作必須是 8192px 以內的 PNG");
                    package.DrawingWidth = image.Width; package.DrawingHeight = image.Height;
                }
            }
            return package;
        }

        public static string Create(Dictionary<string, object> settings, List<object> notes, string drawing)
        {
            object deck;
            settings.TryGetValue("deck", out deck);
            var json = Json.Serialize(new Dictionary<string, object>
            {
                { "format", Format }, { "version", 1 }, { "appVersion", typeof(BackupPackage).Assembly.GetName().Version.ToString() },
                { "createdUtc", DateTime.UtcNow.ToString("o") },
                { "settings", settings.Where(p => PortableKeys.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value) },
                { "deck", deck }, { "notes", notes }, { "drawing", drawing }
            });
            Parse(json); // Never export a file that this version cannot preview and restore.
            return json;
        }

        public static BackupPackage Read(string path)
        {
            Require(new FileInfo(path).Length <= MaxBytes, "備份檔案超過 64 MB");
            return Parse(File.ReadAllText(path, Encoding.UTF8));
        }

        public Dictionary<string, object> Preview()
        {
            return new Dictionary<string, object>
            {
                { "createdUtc", CreatedUtc }, { "appVersion", AppVersion }, { "settingsCount", Settings.Count },
                { "deckDefault", Deck == null }, { "notesCount", Notes.Count }, { "drawing", Drawing != null },
                { "width", DrawingWidth }, { "height", DrawingHeight }, { "ignoredSettings", IgnoredSettings },
                { "iconsSkipped", IconsSkipped },
                { "buttons", (Deck ?? new List<object>()).Select(b =>
                {
                    var button = Json.Obj(b); var action = Json.Obj(Json.Get(button, "action")); var type = Json.Str(action, "type");
                    string detail = type == "keys" ? string.Join(" + ", Json.List(action, "keys").Select(Convert.ToString))
                        : type == "app" ? Json.Str(action, "id") : type == "url" || type == "http" ? Json.Str(action, "url")
                        : type == "power" ? Json.Str(action, "what") : type == "media" ? Json.Str(action, "key")
                        : type == "page" ? Json.Str(action, "page") : type == "winmove" ? Json.Str(action, "to", "primary")
                        : type == "text" ? Json.Str(action, "text") : "預設麥克風開關";
                    if (detail != null && detail.Length > 300) detail = detail.Substring(0, 300) + "…";
                    return (object)new Dictionary<string, object> { { "label", Json.Str(button, "label", "未命名") }, { "type", type }, { "detail", detail } };
                }).ToList() }
            };
        }

        public Dictionary<string, byte[]> Changes(Dictionary<string, object> current, bool settings, bool deck, bool notes, bool drawing)
        {
            Require(settings || deck || notes || drawing && Drawing != null, "請至少選擇一項還原內容");
            var changes = new Dictionary<string, byte[]>();
            if (settings || deck)
            {
                var merged = new Dictionary<string, object>(current);
                if (settings) { foreach (var key in PortableKeys) merged.Remove(key); foreach (var value in Settings) merged[value.Key] = value.Value; }
                if (deck) { if (Deck == null) merged.Remove("deck"); else merged["deck"] = Deck; }
                changes["settings.json"] = new UTF8Encoding(false).GetBytes(Json.Serialize(merged));
            }
            if (notes) changes["notes.json"] = new UTF8Encoding(false).GetBytes(Json.Serialize(new Dictionary<string, object> { { "notes", Notes } }));
            if (drawing && Drawing != null) changes["doodle.png"] = Drawing;
            return changes;
        }
    }

    static class BackupRestore
    {
        static readonly object gate = new object();
        static readonly HashSet<string> Names = new HashSet<string>(new[] { "settings.json", "notes.json", "doodle.png" });
        const string Journal = "restore-pending.json";
        static string Folder(string root, string id)
        {
            Guid parsed;
            if (!Guid.TryParseExact(id, "N", out parsed)) throw new InvalidDataException("還原紀錄 ID 錯誤");
            var folder = Path.GetFullPath(Path.Combine(root, "restore-history", id));
            if (!folder.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("還原路徑錯誤");
            foreach (var directory in new[] { Path.Combine(root, "restore-history"), folder })
                if (Directory.Exists(directory) && (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("還原紀錄資料夾不可使用目錄連結");
            return folder;
        }

        public static void RecoverPending(string root)
        {
            lock (gate)
            {
                var journal = Path.Combine(root, Journal);
                if (!File.Exists(journal)) return;
                var data = Json.Obj(Json.Parse(File.ReadAllText(journal)));
                if (data == null || !(Json.Get(data, "committed") is bool)) throw new InvalidDataException("還原紀錄損毀，已停止覆寫資料");
                var folder = Folder(root, Json.Str(data, "id"));
                var files = Json.List(data, "files");
                if (files.Count == 0 || files.Any(f => !Names.Contains(Json.Str(Json.Obj(f), "name")) || !(Json.Get(Json.Obj(f), "existed") is bool))
                    || files.Select(f => Json.Str(Json.Obj(f), "name")).Distinct().Count() != files.Count) throw new InvalidDataException("還原紀錄包含不支援的檔案");
                if (!Json.Bool(data, "committed"))
                {
                    foreach (var value in files)
                    {
                        var item = Json.Obj(value);
                        if (Json.Bool(item, "existed") && !File.Exists(Path.Combine(folder, Json.Str(item, "name")))) throw new IOException("還原前的備份檔案不完整：" + folder);
                    }
                    foreach (var value in files)
                    {
                        var item = Json.Obj(value);
                        var name = Json.Str(item, "name");
                        var target = Path.Combine(root, name);
                        if (Json.Bool(item, "existed"))
                        {
                            var original = File.ReadAllBytes(Path.Combine(folder, name));
                            if (!File.Exists(target) || !File.ReadAllBytes(target).SequenceEqual(original)) DataFiles.WriteBytes(target, original);
                        }
                        else if (File.Exists(target)) File.Delete(target);
                    }
                    data["committed"] = true;
                    DataFiles.WriteText(journal, Json.Serialize(data));
                }
                try { File.Delete(journal); } catch (Exception ex) { Log.Error("restore-journal-cleanup", ex); }
            }
        }

        public static string Apply(string root, Dictionary<string, byte[]> changes)
        {
            lock (gate)
            {
                if (changes.Count == 0 || changes.Keys.Any(k => !Names.Contains(k))) throw new InvalidDataException("不支援的還原項目");
                RecoverPending(root);
                var id = Guid.NewGuid().ToString("N");
                var folder = Folder(root, id);
                Directory.CreateDirectory(folder);
                var files = new List<object>();
                foreach (var name in changes.Keys)
                {
                    var target = Path.Combine(root, name);
                    bool existed = File.Exists(target);
                    if (existed) DataFiles.WriteBytes(Path.Combine(folder, name), File.ReadAllBytes(target));
                    files.Add(new Dictionary<string, object> { { "name", name }, { "existed", existed } });
                }
                var record = new Dictionary<string, object> { { "id", id }, { "files", files }, { "committed", false } };
                DataFiles.WriteText(Path.Combine(folder, "manifest.json"), Json.Serialize(record));
                var journal = Path.Combine(root, Journal);
                DataFiles.WriteText(journal, Json.Serialize(record));
                try
                {
                    foreach (var name in changes.Keys.OrderBy(k => k == "settings.json" ? 0 : k == "notes.json" ? 1 : 2)) DataFiles.WriteBytes(Path.Combine(root, name), changes[name]);
                    record["committed"] = true;
                    DataFiles.WriteText(journal, Json.Serialize(record));
                }
                catch (Exception ex)
                {
                    try { RecoverPending(root); }
                    catch (Exception rollback) { throw new IOException("還原中斷，復原紀錄已保留。請勿移除 " + folder + "；修正磁碟問題後重新開啟程式。", new AggregateException(ex, rollback)); }
                    throw new IOException("還原失敗，已恢復原資料；還原前備份保留於 " + folder, ex);
                }
                try { File.Delete(journal); } catch (Exception ex) { Log.Error("restore-journal-cleanup", ex); }
                return folder;
            }
        }
    }
}
