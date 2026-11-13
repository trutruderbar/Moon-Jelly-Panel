using System;
using System.IO;

namespace JellyPanel
{
    /// <summary>
    /// The doodle board keeps its current picture as a PNG under %APPDATA%\JellyPanel so a drawing
    /// survives a restart, and exports finished pictures to 「圖片\Jelly Panel 塗鴉」. Pictures are
    /// sent from the panel as base64 (usually a data URL).
    /// </summary>
    static class DoodleStore
    {
        static readonly object gate = new object();

        static string AutoPath()
        {
            var dir = DataFiles.ConfigDir;
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "doodle.png");
        }

        /// <summary>Base64 of the last autosaved picture, or null.</summary>
        public static string Load()
        {
            try
            {
                lock (gate)
                {
                    var p = AutoPath();
                    return File.Exists(p) ? Convert.ToBase64String(File.ReadAllBytes(p)) : null;
                }
            }
            catch (Exception ex) { Log.Error("doodle-load", ex); throw; }
        }

        public static void Autosave(string base64)
        {
            var bytes = Decode(base64);
            if (bytes == null) throw new InvalidOperationException("沒有收到有效的圖片資料");
            try
            {
                lock (gate) DataFiles.WriteBytes(AutoPath(), bytes);
            }
            catch (Exception ex) { Log.Error("doodle-autosave", ex); throw; }
        }

        /// <summary>Writes a PNG into the user's Pictures folder and returns the full path.</summary>
        public static string Save(string base64)
        {
            var bytes = Decode(base64);
            if (bytes == null) throw new InvalidOperationException("沒有收到圖片資料");
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Jelly Panel 塗鴉");
            Directory.CreateDirectory(dir);
            lock (gate)
            {
                var stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
                var path = Path.Combine(dir, "塗鴉_" + stamp + ".png");
                for (int n = 2; File.Exists(path); n++)
                    path = Path.Combine(dir, "塗鴉_" + stamp + "_" + n + ".png");
                File.WriteAllBytes(path, bytes);
                return path;
            }
        }

        static byte[] Decode(string base64)
        {
            if (string.IsNullOrEmpty(base64)) return null;
            if (base64.StartsWith("data:"))
            {
                var i = base64.IndexOf(',');
                if (i < 0) return null;
                base64 = base64.Substring(i + 1);
            }
            try { return Convert.FromBase64String(base64); }
            catch { return null; }
        }
    }
}
