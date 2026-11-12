using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace JellyPanel
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLinkCo { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr findData, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string rel, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    /// <summary>
    /// The photo album is a folder inside the project. Pictures can be put there directly, or linked in
    /// without copying: folders become directory junctions, single pictures become .lnk shortcuts.
    /// </summary>
    sealed class Album
    {
        public readonly string Root;
        readonly object gate = new object();
        Dictionary<string, Entry> map = new Dictionary<string, Entry>();
        Dictionary<string, int> sources = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int hiddenCount;

        /// <summary>
        /// Kind: "file" = lives in the album folder itself, "link" = single-picture shortcut,
        /// "linked" = comes from a linked folder (Source = the junction or folder shortcut it came through).
        /// </summary>
        sealed class Entry { public string Path; public string Kind; public string Shortcut; public string Source; }

        string HiddenFile { get { return Path.Combine(Root, ".hidden.json"); } }

        public static readonly HashSet<string> Exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".webp", ".bmp", ".avif" };

        public Album(string root)
        {
            Root = Path.GetFullPath(root).TrimEnd('\\');
            Directory.CreateDirectory(Root);
        }

        /// <summary>
        /// The album sits next to the app (in the project folder when running from the dev build output).
        /// If that folder is not writable — e.g. the app was put under Program Files — it moves to the user's Pictures.
        /// </summary>
        public static string DefaultRoot()
        {
            var exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            var parent = Path.GetFullPath(Path.Combine(exeDir, ".."));
            var preferred = File.Exists(Path.Combine(parent, "build.ps1")) ? Path.Combine(parent, "album") : Path.Combine(exeDir, "album");
            if (Writable(preferred)) return preferred;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Jelly Panel 相簿");
        }

        static bool Writable(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------ listing

        sealed class Walker
        {
            public List<object> Res = new List<object>();
            public Dictionary<string, Entry> Map = new Dictionary<string, Entry>();
            public Dictionary<string, int> Sources = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Hidden;
            public int HiddenCount, Max;
        }

        public Dictionary<string, object> List(int max)
        {
            var w = new Walker { Max = max, Hidden = LoadHidden() };
            Walk(Root, 0, w, null);
            lock (gate) { map = w.Map; sources = w.Sources; hiddenCount = w.HiddenCount; }
            return new Dictionary<string, object> { { "root", Root }, { "files", w.Res }, { "hidden", w.HiddenCount } };
        }

        /// <param name="src">The link (junction or folder shortcut) we are inside of, or null for the album's own content.</param>
        void Walk(string dir, int depth, Walker w, string src)
        {
            if (depth > 12 || w.Res.Count >= w.Max) return;
            if (src != null && !w.Sources.ContainsKey(src)) w.Sources[src] = 0;
            if (!w.Visited.Add(RealPath(dir))) return;
            List<string> files, dirs;
            try
            {
                files = Directory.EnumerateFiles(dir).ToList();
                dirs = Directory.EnumerateDirectories(dir).ToList();
            }
            catch { return; }
            foreach (var f in files)
            {
                if (w.Res.Count >= w.Max) return;
                var name = Path.GetFileName(f);
                if (name.StartsWith(".")) continue;
                var ext = Path.GetExtension(f);
                if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    var target = ResolveShortcut(f);
                    if (!string.IsNullOrEmpty(target) && Directory.Exists(target)) Walk(target, depth + 1, w, src ?? f);
                    else if (!string.IsNullOrEmpty(target) && Exts.Contains(Path.GetExtension(target)) && File.Exists(target))
                        Add(w, target, src == null ? "link" : "linked", src == null ? f : null, src);
                    else if (src == null) w.Sources[f] = 0; // broken shortcut: listed so it can still be removed
                    continue;
                }
                if (Exts.Contains(ext)) Add(w, f, src == null ? "file" : "linked", null, src);
            }
            foreach (var d in dirs)
            {
                var name = Path.GetFileName(d);
                if (name.StartsWith(".")) continue;
                FileAttributes attr;
                try { attr = new DirectoryInfo(d).Attributes; } catch { continue; }
                if ((attr & FileAttributes.Hidden) != 0) continue;
                bool isLink = (attr & FileAttributes.ReparsePoint) != 0;
                Walk(d, depth + 1, w, src ?? (isLink ? d : null));
            }
        }

        void Add(Walker w, string path, string kind, string shortcut, string src)
        {
            FileInfo fi;
            try { fi = new FileInfo(path); if (!fi.Exists || fi.Length < 4096 || (fi.Attributes & FileAttributes.Hidden) != 0) return; }
            catch { return; }
            if (w.Hidden.Contains(fi.FullName)) { w.HiddenCount++; return; }
            var key = Hash(fi.FullName.ToLowerInvariant() + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length);
            if (w.Map.ContainsKey(key)) return;
            w.Map[key] = new Entry { Path = fi.FullName, Kind = kind, Shortcut = shortcut, Source = src };
            if (src != null) w.Sources[src] = w.Sources[src] + 1;
            w.Res.Add(new Dictionary<string, object>
            {
                { "k", key }, { "t", (long)(fi.LastWriteTimeUtc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds },
                { "n", fi.Name }, { "kind", kind }, { "src", src == null ? null : Hash(src.ToLowerInvariant()) }
            });
        }

        static string Hash(string s)
        {
            using (var md5 = MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").Substring(0, 20).ToLowerInvariant();
        }

        public string Resolve(string key)
        {
            if (key == null) return null;
            lock (gate)
            {
                Entry e;
                return map.TryGetValue(key, out e) ? e.Path : null;
            }
        }

        // ------------------------------------------------------------------ removing

        /// <summary>
        /// Takes pictures out of the album. Links are removed and pictures from linked folders are hidden — the
        /// originals are never touched. Pictures that live in the album folder itself go to the Recycle Bin.
        /// </summary>
        public Dictionary<string, object> Remove(IEnumerable<string> keys)
        {
            int unlinked = 0, hidden = 0, recycled = 0, failed = 0;
            var hide = LoadHidden();
            foreach (var key in keys)
            {
                Entry e;
                lock (gate) map.TryGetValue(key ?? "", out e);
                if (e == null) { failed++; continue; }
                try
                {
                    if (e.Kind == "link" && e.Shortcut != null && IsInside(e.Shortcut, Root) && File.Exists(e.Shortcut))
                    {
                        File.Delete(e.Shortcut);
                        unlinked++;
                    }
                    else if (e.Kind == "linked")
                    {
                        hide.Add(e.Path);
                        hidden++;
                    }
                    else if (e.Kind == "file" && IsPhysicallyInAlbum(e.Path) && Recycle(e.Path)) recycled++;
                    else failed++;
                }
                catch (Exception ex) { Log.Error("album-remove", ex); failed++; }
            }
            if (hidden > 0) SaveHidden(hide);
            return new Dictionary<string, object> { { "unlinked", unlinked }, { "hidden", hidden }, { "recycled", recycled }, { "failed", failed } };
        }

        /// <summary>Linked folders (and broken folder shortcuts) with how many pictures each brings in.</summary>
        public List<object> Sources()
        {
            Dictionary<string, int> s;
            lock (gate) s = new Dictionary<string, int>(sources, StringComparer.OrdinalIgnoreCase);
            var list = new List<object>();
            foreach (var kv in s)
            {
                bool shortcut = kv.Key.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
                string target = shortcut ? ResolveShortcut(kv.Key) : RealPath(kv.Key);
                if (!shortcut && target != null && target.StartsWith(@"\\?\")) target = target.Substring(4);
                var name = Path.GetFileName(kv.Key);
                if (shortcut) name = Path.GetFileNameWithoutExtension(kv.Key);
                list.Add(new Dictionary<string, object>
                {
                    { "id", Hash(kv.Key.ToLowerInvariant()) }, { "name", name }, { "target", target },
                    { "count", kv.Value }, { "broken", string.IsNullOrEmpty(target) || !Directory.Exists(target) }
                });
            }
            return list.OrderBy(x => (string)((Dictionary<string, object>)x)["name"], StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Removes a linked folder from the album. Only the link is deleted, never the folder it points to.</summary>
        public bool RemoveSource(string id)
        {
            string path = null;
            lock (gate)
                foreach (var k in sources.Keys)
                    if (Hash(k.ToLowerInvariant()) == id) { path = k; break; }
            if (path == null || !IsInside(path, Root)) return false;
            if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                if (!File.Exists(path)) return false;
                File.Delete(path);
                return true;
            }
            var di = new DirectoryInfo(path);
            if (!di.Exists || (di.Attributes & FileAttributes.ReparsePoint) == 0) return false;
            return RemoveDirectory(path); // removes the junction itself; the target folder is untouched
        }

        public int Unhide()
        {
            int n = LoadHidden().Count;
            try { if (File.Exists(HiddenFile)) { File.SetAttributes(HiddenFile, FileAttributes.Normal); File.Delete(HiddenFile); } } catch { }
            return n;
        }

        HashSet<string> LoadHidden()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(HiddenFile))
                {
                    var arr = Json.Parse(File.ReadAllText(HiddenFile, Encoding.UTF8)) as object[];
                    if (arr != null) foreach (var o in arr) if (o != null) set.Add(Convert.ToString(o));
                }
            }
            catch (Exception ex) { Log.Error("album-hidden-load", ex); }
            return set;
        }

        void SaveHidden(HashSet<string> set)
        {
            try
            {
                if (File.Exists(HiddenFile)) File.SetAttributes(HiddenFile, FileAttributes.Normal);
                File.WriteAllText(HiddenFile, Json.Serialize(set.ToArray()), new UTF8Encoding(false));
                File.SetAttributes(HiddenFile, FileAttributes.Hidden);
            }
            catch (Exception ex) { Log.Error("album-hidden-save", ex); }
        }

        /// <summary>True only for a file whose real location is inside the album, not reached through a link.</summary>
        bool IsPhysicallyInAlbum(string path)
        {
            if (!IsInside(path, Root)) return false;
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            while (dir != null && dir.Length > Root.Length)
            {
                try { if ((new DirectoryInfo(dir).Attributes & FileAttributes.ReparsePoint) != 0) return false; } catch { return false; }
                dir = Path.GetDirectoryName(dir);
            }
            var real = RealPath(Path.GetDirectoryName(Path.GetFullPath(path))).Replace(@"\\?\", "");
            var root = RealPath(Root).Replace(@"\\?\", "");
            return IsInside(real, root);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags;
            public bool fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        static bool Recycle(string path)
        {
            // FO_DELETE with FOF_ALLOWUNDO sends the file to the Recycle Bin; no confirmation or error UI.
            var op = new SHFILEOPSTRUCT { wFunc = 3, pFrom = path + "\0", fFlags = 0x40 | 0x10 | 0x4 | 0x400 };
            return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted && !File.Exists(path);
        }

        // ------------------------------------------------------------------ linking

        public int AddPaths(IEnumerable<string> paths)
        {
            int n = 0;
            foreach (var p in paths)
            {
                try
                {
                    if (Directory.Exists(p)) { if (LinkFolder(p)) n++; }
                    else if (File.Exists(p) && Exts.Contains(Path.GetExtension(p))) { if (LinkFile(p)) n++; }
                }
                catch (Exception ex) { Log.Error("album-add " + p, ex); }
            }
            return n;
        }

        bool LinkFile(string target)
        {
            var full = Path.GetFullPath(target);
            if (IsInside(full, Root)) return false;
            var lnk = Unique(Path.Combine(Root, Path.GetFileName(full)), ".lnk");
            CreateShortcut(lnk, full);
            return true;
        }

        bool LinkFolder(string target)
        {
            var full = Path.GetFullPath(target).TrimEnd('\\');
            if (full.Length == 2 && full[1] == ':') full += "\\";
            if (IsInside(full, Root) || IsInside(Root, full)) return false; // would loop
            var name = new DirectoryInfo(full).Name.TrimEnd('\\', ':');
            if (string.IsNullOrEmpty(name)) name = "linked";
            var link = Unique(Path.Combine(Root, name), "");
            if (!full.StartsWith(@"\\"))
            {
                try { CreateJunction(link, full); return true; }
                catch (Exception ex)
                {
                    Log.Error("junction", ex);
                    try { if (Directory.Exists(link)) RemoveDirectory(link); } catch { }
                }
            }
            CreateShortcut(Unique(Path.Combine(Root, name), ".lnk"), full);
            return true;
        }

        static bool IsInside(string path, string root)
        {
            var p = Path.GetFullPath(path).TrimEnd('\\') + "\\";
            var r = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            return p.StartsWith(r, StringComparison.OrdinalIgnoreCase);
        }

        static string Unique(string basePath, string suffix)
        {
            var candidate = basePath + suffix;
            for (int i = 2; File.Exists(candidate) || Directory.Exists(candidate); i++)
                candidate = basePath + " (" + i + ")" + suffix;
            return candidate;
        }

        public static string ResolveShortcut(string lnk)
        {
            var link = (IShellLinkW)new ShellLinkCo();
            try
            {
                ((IPersistFile)link).Load(lnk, 0);
                var sb = new StringBuilder(1024);
                link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                return sb.Length > 0 ? sb.ToString() : null;
            }
            catch { return null; }
            finally { Marshal.ReleaseComObject(link); }
        }

        static void CreateShortcut(string lnk, string target)
        {
            var link = (IShellLinkW)new ShellLinkCo();
            try
            {
                link.SetPath(target);
                var dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) link.SetWorkingDirectory(dir);
                ((IPersistFile)link).Save(lnk, true);
            }
            finally { Marshal.ReleaseComObject(link); }
        }

        // ------------------------------------------------------------------ junctions (no admin rights needed)

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inBuf, int inSize, IntPtr outBuf, int outSize, out int returned, IntPtr overlapped);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int GetFinalPathNameByHandle(IntPtr h, StringBuilder buf, int len, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool RemoveDirectory(string path);
        static readonly IntPtr Invalid = new IntPtr(-1);

        static void CreateJunction(string link, string target)
        {
            Directory.CreateDirectory(link);
            var sub = Encoding.Unicode.GetBytes(@"\??\" + target);
            var prn = Encoding.Unicode.GetBytes(target);
            int pathBytes = sub.Length + 2 + prn.Length + 2;
            int dataLen = 8 + pathBytes;
            var buf = new byte[8 + dataLen];
            BitConverter.GetBytes(0xA0000003u).CopyTo(buf, 0);              // IO_REPARSE_TAG_MOUNT_POINT
            BitConverter.GetBytes((ushort)dataLen).CopyTo(buf, 4);
            BitConverter.GetBytes((ushort)0).CopyTo(buf, 8);                 // substitute name offset
            BitConverter.GetBytes((ushort)sub.Length).CopyTo(buf, 10);       // substitute name length
            BitConverter.GetBytes((ushort)(sub.Length + 2)).CopyTo(buf, 12); // print name offset
            BitConverter.GetBytes((ushort)prn.Length).CopyTo(buf, 14);       // print name length
            sub.CopyTo(buf, 16);
            prn.CopyTo(buf, 16 + sub.Length + 2);
            var h = CreateFile(link, 0x40000000, 7, IntPtr.Zero, 3, 0x02000000 | 0x00200000, IntPtr.Zero);
            if (h == Invalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                int ret;
                if (!DeviceIoControl(h, 0x000900A4, buf, buf.Length, IntPtr.Zero, 0, out ret, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { Native.CloseHandle(h); }
        }

        static string RealPath(string dir)
        {
            var h = CreateFile(dir, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
            if (h == Invalid) return dir;
            try
            {
                var sb = new StringBuilder(1024);
                int n = GetFinalPathNameByHandle(h, sb, sb.Capacity, 0);
                return n > 0 && n < sb.Capacity ? sb.ToString() : dir;
            }
            finally { Native.CloseHandle(h); }
        }
    }
}
