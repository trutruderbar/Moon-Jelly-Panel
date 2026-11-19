using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace JellyPanel
{
    static class ProcInfo
    {
        static readonly Dictionary<int, KeyValuePair<DateTime, string>> paths = new Dictionary<int, KeyValuePair<DateTime, string>>();
        static readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string PathOf(int pid)
        {
            lock (paths)
            {
                KeyValuePair<DateTime, string> e;
                if (paths.TryGetValue(pid, out e) && (DateTime.UtcNow - e.Key).TotalSeconds < 60) return e.Value;
            }
            string p = null;
            var h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h != IntPtr.Zero)
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (Native.QueryFullProcessImageName(h, 0, sb, ref size)) p = sb.ToString();
                Native.CloseHandle(h);
            }
            lock (paths) paths[pid] = new KeyValuePair<DateTime, string>(DateTime.UtcNow, p);
            return p;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32W
        {
            public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase; public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32W e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32W e);
        static Dictionary<int, int> parents;
        static DateTime parentsAt;

        /// <summary>True for this app's own process and everything it started (its WebView2 browser and renderers).</summary>
        public static bool IsOwn(int pid)
        {
            Dictionary<int, int> map;
            lock (paths)
            {
                if (parents == null || (DateTime.UtcNow - parentsAt).TotalSeconds > 5)
                {
                    var m = new Dictionary<int, int>();
                    var snap = CreateToolhelp32Snapshot(2, 0);
                    if (snap != new IntPtr(-1))
                    {
                        var e = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W)) };
                        for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                            m[(int)e.th32ProcessID] = (int)e.th32ParentProcessID;
                        Native.CloseHandle(snap);
                    }
                    parents = m;
                    parentsAt = DateTime.UtcNow;
                }
                map = parents;
            }
            int me = Native.GetCurrentProcessId();
            for (int i = 0; i < 8 && pid > 4; i++)
            {
                if (pid == me) return true;
                int p;
                if (!map.TryGetValue(pid, out p) || p == pid) return false;
                pid = p;
            }
            return false;
        }

        public static string Describe(string path, int pid)
        {
            if (string.IsNullOrEmpty(path)) return pid == 4 ? "System" : "PID " + pid;
            lock (names)
            {
                string n;
                if (names.TryGetValue(path, out n)) return n;
            }
            string name = null;
            try
            {
                var vi = FileVersionInfo.GetVersionInfo(path);
                name = vi.FileDescription;
                if (string.IsNullOrWhiteSpace(name) || name.Length > 48) name = vi.ProductName;
            }
            catch { }
            if (string.IsNullOrWhiteSpace(name) || name.Length > 48) name = Path.GetFileNameWithoutExtension(path);
            name = name.Trim();
            lock (names) names[path] = name;
            return name;
        }
    }

    /// <summary>Per-app resource usage, grouped the way Task Manager's "Apps" section does it.</summary>
    sealed class ProcMonitor
    {
        internal struct PInfo
        {
            public int Pid, Parent, Threads, Handles;
            public long Create, Cpu, PrivateWs;
            public TransferBytes? Io, Disk;
            public string Image;
        }

        sealed class AppWin { public IntPtr Hwnd; public string Title; public int WindowPid; }

        readonly object gate = new object();
        Dictionary<int, PInfo> latest = new Dictionary<int, PInfo>();
        long latestAt;
        Dictionary<int, PInfo> prevCollect;
        long prevCollectAt;
        bool prevDiskAvailable;
        static readonly bool hasDiskLayout = IntPtr.Size == 8 && Environment.OSVersion.Version >= new Version(10, 0, 16299);
        readonly Dictionary<string, CounterSample> prevGpu = new Dictionary<string, CounterSample>();
        IntPtr buf = IntPtr.Zero;
        int bufLen;
        static readonly HashSet<string> helpers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "msedgewebview2.exe", "steamwebhelper.exe", "cefsharp.browsersubprocess.exe", "crashpad_handler.exe"
        };

        internal Dictionary<int, PInfo> Snapshot(bool includeTransfers)
        {
            if (buf == IntPtr.Zero) { bufLen = 2 * 1024 * 1024; buf = Marshal.AllocHGlobal(bufLen); }
            int ret, status;
            while ((status = Native.NtQuerySystemInformation(5, buf, bufLen, out ret)) == unchecked((int)0xC0000004))
            {
                Marshal.FreeHGlobal(buf);
                bufLen = Math.Max(bufLen * 2, ret + 65536);
                buf = Marshal.AllocHGlobal(bufLen);
            }
            var d = new Dictionary<int, PInfo>();
            if (status != 0 || ret > bufLen) return d;
            for (int off = 0; ret - off >= 0x100; )
            {
                var p = IntPtr.Add(buf, off);
                int next = Marshal.ReadInt32(p, 0x00);
                int length = next == 0 ? ret - off : next;
                if (length < 0x100 || length > ret - off) break;
                var pi = new PInfo();
                pi.Threads = Marshal.ReadInt32(p, 0x04);
                pi.PrivateWs = Marshal.ReadInt64(p, 0x08);
                pi.Create = Marshal.ReadInt64(p, 0x20);
                pi.Cpu = Marshal.ReadInt64(p, 0x28) + Marshal.ReadInt64(p, 0x30);
                int nameLen = Marshal.ReadInt16(p, 0x38) & 0xFFFF;
                var namePtr = Marshal.ReadIntPtr(p, 0x40);
                long nameOffset = namePtr.ToInt64() - p.ToInt64();
                pi.Image = nameLen > 0 && nameOffset >= 0 && nameOffset <= length - nameLen
                    ? Marshal.PtrToStringUni(namePtr, nameLen / 2) : "";
                pi.Pid = (int)Marshal.ReadIntPtr(p, 0x50).ToInt64();
                pi.Parent = (int)Marshal.ReadIntPtr(p, 0x58).ToInt64();
                pi.Handles = Marshal.ReadInt32(p, 0x60);
                if (includeTransfers)
                {
                    pi.Io = new TransferBytes(Marshal.ReadInt64(p, 0xE8), Marshal.ReadInt64(p, 0xF0));
                    if (hasDiskLayout) pi.Disk = TransferBytes.FromDiskExtension(p, length, pi.Threads, namePtr);
                }
                d[pi.Pid] = pi;
                if (next == 0) break;
                off += next;
            }
            return d;
        }

        /// <summary>Takes a fresh snapshot; returns {processes, threads, handles}.</summary>
        public int[] Counts(bool includeTransfers)
        {
            var s = Snapshot(includeTransfers);
            lock (gate) { latest = s; latestAt = Stopwatch.GetTimestamp(); }
            int procs = 0, threads = 0, handles = 0;
            foreach (var p in s.Values)
            {
                if (p.Pid == 0) continue;
                procs++; threads += p.Threads; handles += p.Handles;
            }
            return new[] { procs, threads, handles };
        }

        Dictionary<int, double> GpuByPid()
        {
            var res = new Dictionary<int, double>();
            try
            {
                var data = new PerformanceCounterCategory("GPU Engine").ReadCategory();
                var util = data["Utilization Percentage"];
                var seen = new HashSet<string>();
                foreach (InstanceData inst in util.Values)
                {
                    var name = inst.InstanceName;
                    seen.Add(name);
                    CounterSample old;
                    bool had = prevGpu.TryGetValue(name, out old);
                    prevGpu[name] = inst.Sample;
                    if (!had) continue;
                    double v;
                    try { v = CounterSample.Calculate(old, inst.Sample); } catch { continue; }
                    if (v <= 0) continue;
                    int a = name.IndexOf("pid_", StringComparison.OrdinalIgnoreCase);
                    if (a < 0) continue;
                    int e = name.IndexOf('_', a + 4);
                    int pid;
                    if (!int.TryParse(name.Substring(a + 4, (e < 0 ? name.Length : e) - a - 4), out pid)) continue;
                    double cur;
                    res.TryGetValue(pid, out cur);
                    if (v > cur) res[pid] = v;
                }
                foreach (var k in prevGpu.Keys.Where(k => !seen.Contains(k)).ToList()) prevGpu.Remove(k);
            }
            catch { }
            return res;
        }

        Dictionary<int, AppWin> TopLevelApps(Dictionary<int, PInfo> snap)
        {
            var apps = new Dictionary<int, AppWin>();
            Native.EnumWindows((h, l) =>
            {
                if (!Native.IsWindowVisible(h)) return true;
                if (Native.GetWindow(h, 4) != IntPtr.Zero) return true; // owned
                int len = Native.GetWindowTextLength(h);
                if (len == 0) return true;
                long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
                if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
                int cloaked;
                if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                var cls = new StringBuilder(64);
                Native.GetClassName(h, cls, 64);
                var c = cls.ToString();
                if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return true;
                int pid;
                Native.GetWindowThreadProcessId(h, out pid);
                PInfo pi;
                if (snap.TryGetValue(pid, out pi) && string.Equals(pi.Image, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                {
                    int inner = 0;
                    Native.EnumChildWindows(h, (ch, l2) =>
                    {
                        int cp; Native.GetWindowThreadProcessId(ch, out cp);
                        if (cp != pid) { inner = cp; return false; }
                        return true;
                    }, IntPtr.Zero);
                    if (inner == 0) return true;
                    pid = inner;
                }
                var sb = new StringBuilder(len + 1);
                Native.GetWindowText(h, sb, sb.Capacity);
                // A helper with a window (e.g. a browser pop-up) still belongs to its app.
                // Normalize before reserving roots, so its I/O is counted once with its siblings.
                PInfo owner;
                int root = pid;
                while (snap.TryGetValue(root, out pi) && helpers.Contains(pi.Image) &&
                    snap.TryGetValue(pi.Parent, out owner) && owner.Pid > 0 && owner.Pid != root && owner.Create <= pi.Create)
                    root = owner.Pid;
                AppWin existing;
                if (!apps.TryGetValue(root, out existing) || (pid == root && existing.WindowPid != root))
                    apps[root] = new AppWin { Hwnd = h, Title = sb.ToString(), WindowPid = pid };
                return true;
            }, IntPtr.Zero);
            return apps;
        }

        public List<object> Collect(int logical)
        {
            Dictionary<int, PInfo> snap; long at;
            lock (gate) { snap = latest; at = latestAt; }
            if (snap.Count == 0) { Counts(true); lock (gate) { snap = latest; at = latestAt; } }
            var gpu = GpuByPid();
            var apps = TopLevelApps(snap);

            var children = new Dictionary<int, List<int>>();
            foreach (var p in snap.Values)
            {
                if (p.Pid == 0 || p.Parent == p.Pid) continue;
                PInfo parent;
                if (!snap.TryGetValue(p.Parent, out parent) || parent.Create > p.Create) continue;
                List<int> l;
                if (!children.TryGetValue(p.Parent, out l)) children[p.Parent] = l = new List<int>();
                l.Add(p.Pid);
            }

            double secs = (at - prevCollectAt) / (double)Stopwatch.Frequency;
            bool comparable = prevCollect != null && secs > 0;
            bool recent = comparable && secs <= 10;
            int panelPid = Native.GetCurrentProcessId();
            // Some Windows configurations return an unpopulated extension for every process.
            bool diskAvailable = snap.Values.Any(p => p.Disk.HasValue && (p.Disk.Value.Read > 0 || p.Disk.Value.Write > 0));
            var claimed = new HashSet<int>(apps.Keys);
            var list = new List<object>();
            foreach (var kv in apps)
            {
                PInfo root;
                if (!snap.TryGetValue(kv.Key, out root)) continue;
                var members = new List<int> { root.Pid };
                if (!string.Equals(root.Image, "explorer.exe", StringComparison.OrdinalIgnoreCase))
                {
                    var stack = new Stack<int>();
                    stack.Push(root.Pid);
                    while (stack.Count > 0)
                    {
                        List<int> ch;
                        if (!children.TryGetValue(stack.Pop(), out ch)) continue;
                        foreach (var c in ch)
                        {
                            if (claimed.Contains(c)) continue;
                            var img = snap[c].Image;
                            if (string.Equals(img, root.Image, StringComparison.OrdinalIgnoreCase) || helpers.Contains(img) ||
                                (root.Pid == panelPid && string.Equals(img, "PresentMon.exe", StringComparison.OrdinalIgnoreCase)))
                            {
                                claimed.Add(c); members.Add(c); stack.Push(c);
                            }
                        }
                    }
                }
                double cpu = 0, g = 0;
                TransferBytes? diskBytes = recent && diskAvailable && prevDiskAvailable ? new TransferBytes() : (TransferBytes?)null;
                TransferBytes? ioBytes = recent ? new TransferBytes() : (TransferBytes?)null;
                long mem = 0;
                foreach (var m in members)
                {
                    var p = snap[m];
                    mem += p.PrivateWs;
                    PInfo old;
                    if (comparable && prevCollect.TryGetValue(m, out old) && old.Create == p.Create)
                    {
                        cpu += (p.Cpu - old.Cpu) / (secs * 1e7 * logical) * 100.0;
                        diskBytes += TransferBytes.Delta(p.Disk, old.Disk);
                        ioBytes += TransferBytes.Delta(p.Io, old.Io);
                    }
                    else { diskBytes = null; ioBytes = null; }
                    double gv;
                    if (gpu.TryGetValue(m, out gv)) g += gv;
                }
                var path = ProcInfo.PathOf(root.Pid);
                var title = kv.Value.Title;
                string name = ProcInfo.Describe(path, root.Pid);
                double? diskRead = diskBytes.HasValue ? (double?)Math.Round(diskBytes.Value.Read / secs) : null;
                double? diskWrite = diskBytes.HasValue ? (double?)Math.Round(diskBytes.Value.Write / secs) : null;
                list.Add(new Dictionary<string, object>
                {
                    { "pid", root.Pid }, { "name", name }, { "title", title }, { "path", path }, { "image", root.Image },
                    { "cpu", Json.R(Math.Max(0, Math.Min(100, cpu)), 1) }, { "mem", mem },
                    { "disk", diskRead + diskWrite }, { "diskRead", diskRead }, { "diskWrite", diskWrite },
                    { "ioRead", ioBytes.HasValue ? (double?)Math.Round(ioBytes.Value.Read / secs) : null },
                    { "ioWrite", ioBytes.HasValue ? (double?)Math.Round(ioBytes.Value.Write / secs) : null },
                    { "gpu", Json.R(Math.Min(100, g), 1) },
                    { "count", members.Count }, { "hwnd", kv.Value.Hwnd.ToInt64() }
                });
            }
            prevCollect = snap;
            prevCollectAt = at;
            prevDiskAvailable = diskAvailable;
            return list;
        }

        // ------------------------------------------------------------------ actions

        public static void Focus(long hwnd)
        {
            var h = new IntPtr(hwnd);
            if (!Native.IsWindow(h)) return;
            if (Native.IsIconic(h)) Native.ShowWindow(h, Native.SW_RESTORE);
            // A synthetic Alt tap lets a background process hand the foreground to another window.
            Native.keybd_event(0x12, 0, 0, UIntPtr.Zero);
            Native.keybd_event(0x12, 0, 2, UIntPtr.Zero);
            Native.SetForegroundWindow(h);
        }

        public static void Close(long hwnd)
        {
            Native.PostMessage(new IntPtr(hwnd), Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        public static void Kill(int pid)
        {
            if (pid == Native.GetCurrentProcessId() || pid <= 4) return;
            var psi = new ProcessStartInfo("taskkill.exe", "/PID " + pid + " /T /F") { CreateNoWindow = true, UseShellExecute = false };
            using (var p = Process.Start(psi)) p.WaitForExit(5000);
        }
    }
}
