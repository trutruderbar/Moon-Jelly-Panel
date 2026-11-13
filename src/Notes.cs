using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace JellyPanel
{
    /// <summary>
    /// The home pad keeps several notes as one JSON file under %APPDATA%\JellyPanel.
    /// The list comes from the panel as-is; here we only load and store it atomically.
    /// </summary>
    static class NotesStore
    {
        static readonly object gate = new object();
        static string path;

        static string FilePath()
        {
            if (path == null)
            {
                var dir = DataFiles.ConfigDir;
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, "notes.json");
            }
            return path;
        }

        public static List<object> List()
        {
            lock (gate)
            {
                try
                {
                    var p = FilePath();
                    if (!File.Exists(p)) return new List<object>();
                    var d = Json.Obj(Json.Parse(File.ReadAllText(p, Encoding.UTF8)));
                    if (d == null || !(Json.Get(d, "notes") is object[])) throw new InvalidDataException("便條資料格式錯誤");
                    return Json.List(d, "notes");
                }
                catch (Exception ex) { Log.Error("notes-load", ex); throw; }
            }
        }

        public static void Save(List<object> notes)
        {
            if (notes == null) return;
            try
            {
                var json = Json.Serialize(new Dictionary<string, object> { { "notes", notes } });
                lock (gate)
                {
                    var p = FilePath();
                    DataFiles.WriteText(p, json);
                }
            }
            catch (Exception ex) { Log.Error("notes-save", ex); throw; }
        }
    }
}
