using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace JellyPanel
{
    /// <summary>
    /// 讀 Steam 的 libraryfolders.vdf + appmanifest_*.acf 列出已安裝遊戲，
    /// 封面用本地 grid 圖（Steam userdata），啟動用 steam://rungameid。
    /// </summary>
    static class Steam
    {
        static readonly object gate = new object();
        static List<object> cache;
        static DateTime cacheAt = DateTime.MinValue;

        static string Root()
        {
            foreach (var pf in new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"C:\Steam" })
            {
                var p = Path.Combine(pf, "Steam", "steamapps", "libraryfolders.vdf");
                if (File.Exists(p)) return Path.Combine(pf, "Steam");
            }
            return null;
        }

        static List<string> Libraries(string root)
        {
            var libs = new List<string> { root };
            try
            {
                var text = File.ReadAllText(Path.Combine(root, "steamapps", "libraryfolders.vdf"));
                foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                {
                    var p = m.Groups[1].Value.Replace("\\\\", "\\");
                    if (Directory.Exists(Path.Combine(p, "steamapps")) && !libs.Contains(p, StringComparer.OrdinalIgnoreCase))
                        libs.Add(p);
                }
            }
            catch { }
            return libs;
        }

        static string Cover(string root, string appid)
        {
            try
            {
                var ud = Path.Combine(root, "userdata");
                if (!Directory.Exists(ud)) return null;
                foreach (var user in Directory.GetDirectories(ud))
                {
                    var grid = Path.Combine(user, "config", "grid");
                    if (!Directory.Exists(grid)) continue;
                    foreach (var name in new[] { appid + ".png", appid + "_logo.png", appid + "p.png", appid + "_hero.png" })
                    {
                        var f = Path.Combine(grid, name);
                        if (File.Exists(f)) return f;
                    }
                }
            }
            catch { }
            return null;
        }

        public static List<object> List()
        {
            lock (gate)
            {
                if (cache != null && (DateTime.UtcNow - cacheAt).TotalMinutes < 5) return cache;
                var list = new List<object>();
                try
                {
                    var root = Root();
                    if (root != null)
                    {
                        foreach (var lib in Libraries(root))
                        {
                            var sa = Path.Combine(lib, "steamapps");
                            if (!Directory.Exists(sa)) continue;
                            foreach (var acf in Directory.GetFiles(sa, "appmanifest_*.acf"))
                            {
                                try
                                {
                                    var text = File.ReadAllText(acf);
                                    string appid = Regex.Match(text, "\"appid\"\\s+\"(\\d+)\"").Groups[1].Value;
                                    string name = Regex.Match(text, "\"name\"\\s+\"([^\"]*)\"").Groups[1].Value;
                                    string state = Regex.Match(text, "\"StateFlags\"\\s+\"(\\d+)\"").Groups[1].Value;
                                    if (string.IsNullOrEmpty(appid) || string.IsNullOrEmpty(name)) continue;
                                    if (state != "4" && state != "2") continue; // 未安裝/更新中不列
                                    list.Add(new Dictionary<string, object>
                                    {
                                        { "appid", appid }, { "name", name }, { "cover", Cover(root, appid) }
                                    });
                                }
                                catch { }
                            }
                        }
                    }
                }
                catch (Exception ex) { Log.Error("steam-list", ex); }
                list = list.OrderBy(x => (string)((Dictionary<string, object>)x)["name"], StringComparer.CurrentCultureIgnoreCase).ToList();
                cache = list;
                cacheAt = DateTime.UtcNow;
                return list;
            }
        }

        public static bool Launch(string appid)
        {
            if (string.IsNullOrEmpty(appid) || !appid.All(char.IsDigit)) return false;
            try
            {
                Process.Start(new ProcessStartInfo("steam://rungameid/" + appid) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex) { Log.Error("steam-launch", ex); return false; }
        }
    }
}
