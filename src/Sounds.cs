using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace JellyPanel
{
    /// <summary>
    /// 音效板：Music\Jelly Panel 音效 裡的 mp3/wav 一次一個播放（MCI）。
    /// 點按鈕就播；要加音效就把檔案丟進那個資料夾。
    /// </summary>
    static class Sounds
    {
        static readonly object gate = new object();
        static string alias;

        public static string Folder()
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Jelly Panel 音效");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static readonly HashSet<string> Exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".wma", ".m4a", ".flac", ".ogg" };

        public static List<object> List()
        {
            var list = new List<object>();
            try
            {
                var dir = Folder();
                foreach (var f in Directory.GetFiles(dir).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase))
                    if (Exts.Contains(Path.GetExtension(f)))
                        list.Add(new Dictionary<string, object> { { "name", Path.GetFileNameWithoutExtension(f) }, { "file", f } });
            }
            catch (Exception ex) { Log.Error("sounds-list", ex); }
            return list;
        }

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern int mciSendString(string cmd, StringBuilder ret, int len, IntPtr hwnd);

        public static void Play(string file)
        {
            if (string.IsNullOrEmpty(file)) return;
            var full = Path.Combine(Folder(), file);
            if (!File.Exists(full)) full = file;
            if (!File.Exists(full)) return;
            lock (gate)
            {
                try
                {
                    if (alias != null) { mciSendString("close " + alias, null, 0, IntPtr.Zero); alias = null; }
                    var a = "jellysnd" + (Environment.TickCount & 0xffff);
                    var sb = new StringBuilder(64);
                    if (mciSendString("open \"" + full + "\" type mpegvideo alias " + a, null, 0, IntPtr.Zero) == 0
                        || mciSendString("open \"" + full + "\" alias " + a, null, 0, IntPtr.Zero) == 0)
                    {
                        alias = a;
                        if (mciSendString("play " + a, sb, 64, IntPtr.Zero) != 0) { mciSendString("close " + a, null, 0, IntPtr.Zero); alias = null; }
                    }
                }
                catch (Exception ex) { Log.Error("sounds-play", ex); }
            }
        }

        public static void OpenFolder()
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Folder() + "\"") { UseShellExecute = true }); } catch { }
        }
    }
}
