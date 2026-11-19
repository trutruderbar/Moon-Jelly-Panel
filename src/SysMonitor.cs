using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace JellyPanel
{
    sealed class SysMonitor
    {
        public Action<Dictionary<string, object>> OnStats;
        public Action<List<object>> OnProcs;
        public volatile bool WantProcs, WantPing;
        public volatile string PingHost = "1.1.1.1";
        volatile bool running;
        public volatile bool WantFps = true;
        Thread worker;
        readonly ManualResetEvent stopSignal = new ManualResetEvent(false);
        readonly UsageStore usage = new UsageStore();

        public Dictionary<string, object> StaticInfo = new Dictionary<string, object>();
        readonly ManualResetEvent staticReady = new ManualResetEvent(false);

        readonly Dictionary<string, CounterSample> prev = new Dictionary<string, CounterSample>();
        InstanceDataCollectionCollection previousDisks;
        Dictionary<char, Dictionary<string, object>> volumeCache;
        string volumeInstances;
        long volumeSampleAt;
        int logical;
        int[] effClass = new int[0];
        Nvml nvml;
        GenericGpu ggpu;
        readonly ProcMonitor procs = new ProcMonitor();
        readonly FpsMonitor fps = new FpsMonitor();
        public ProcMonitor Procs { get { return procs; } }
        public Action<Dictionary<string, object>> OnFps;

        // network
        NetworkInterface[] nics = new NetworkInterface[0];
        DateTime nicsAt = DateTime.MinValue;
        long prevRx = -1, prevTx = -1;
        DateTime prevNetAt;
        volatile int pingMs = -1;
        DateTime pingAt = DateTime.MinValue;
        int pinging;

        // libre/open hardware monitor
        string hwNamespace;
        DateTime hwCheckAt = DateTime.MinValue, hwReadAt = DateTime.MinValue;
        Dictionary<string, object> hwCache;

        public void Start()
        {
            running = true;
            worker = new Thread(Loop) { IsBackground = true, Name = "sysmon" };
            worker.Start();
        }

        public void Stop()
        {
            running = false;
            stopSignal.Set();
            if (worker != null) worker.Join(3000);
            usage.Flush();
        }
        public void FlushUsage() { usage.Flush(); }
        public bool Running { get { return running && worker != null && worker.IsAlive; } }
        public string SensorProvider { get { return hwNamespace == null ? null : hwNamespace.IndexOf("Libre", StringComparison.OrdinalIgnoreCase) >= 0 ? "已連接 LibreHardwareMonitor 感測器來源" : "已連接 OpenHardwareMonitor 感測器來源"; } }
        public bool FpsCapturing { get { return fps.Tracking; } }
        public string FpsError { get { return fps.LastError; } }

        // ------------------------------------------------------------------ foreground usage (A7)

        string fgLast;
        DateTime fgSince = DateTime.UtcNow;

        /// <summary>每一秒記一次前景視窗屬於哪個程式；按天統計，排除自己與桌面。</summary>
        void TrackForeground(IntPtr fg)
        {
            try
            {
                string img = null, path = null;
                if (fg != IntPtr.Zero)
                {
                    int pid;
                    Native.GetWindowThreadProcessId(fg, out pid);
                    if (pid > 4 && !ProcInfo.IsOwn(pid))
                    {
                        path = ProcInfo.PathOf(pid);
                        if (!string.IsNullOrEmpty(path))
                        {
                            img = Path.GetFileName(path);
                            if (string.Equals(img, "explorer.exe", StringComparison.OrdinalIgnoreCase)) { img = null; path = null; }
                        }
                    }
                }
                var now = DateTime.UtcNow;
                if (!string.IsNullOrEmpty(fgLast))
                {
                    var secs = (now - fgSince).TotalSeconds;
                    if (secs > 0 && secs < 10)
                    {
                        usage.Record(fgLast, fgSince, now);
                    }
                }
                fgLast = img;
                fgSince = now;
                usage.FlushIfDue();
            }
            catch { }
        }

        /// <summary>今日前景使用時間，最長的在前（分鐘）。</summary>
        public List<object> UsageToday()
        {
            return usage.ForDay(DateTime.Today);
        }

        // ------------------------------------------------------------------ 螢幕更新率 (Hz)

        string displayDevice;
        internal string DisplayLabel { get; private set; }
        internal int Hz { get; private set; }

        internal void SampleDisplay(IntPtr window, bool refresh)
        {
            try
            {
                var screen = window == IntPtr.Zero ? System.Windows.Forms.Screen.PrimaryScreen : System.Windows.Forms.Screen.FromHandle(window);
                string device = screen == null ? null : screen.DeviceName.TrimEnd('\0');
                if (!refresh && device == displayDevice) return;
                displayDevice = device;
                Hz = 0;
                DisplayLabel = null;
                if (string.IsNullOrEmpty(device)) return;
                var dm = new Native.DEVMODE();
                dm.dmSize = (ushort)Marshal.SizeOf(typeof(Native.DEVMODE));
                if (!Native.EnumDisplaySettings(device, Native.ENUM_CURRENT_SETTINGS, ref dm) || dm.dmDisplayFrequency <= 1) return;
                const string prefix = @"\\.\DISPLAY";
                DisplayLabel = device.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? "螢幕 " + device.Substring(prefix.Length) : device;
                Hz = (int)dm.dmDisplayFrequency;
            }
            catch { displayDevice = null; DisplayLabel = null; Hz = 0; }
        }

        public Dictionary<string, object> GetStatic()
        {
            staticReady.WaitOne(8000);
            return StaticInfo;
        }

        void Loop()
        {
            try { BuildStatic(); } catch (Exception ex) { Log.Error("static", ex); }
            staticReady.Set();
            // The first read of the GPU engine counters can take seconds; take that hit before the first frame of stats.
            if (ggpu != null) try { ggpu.Sample(null); } catch { }
            var sw = Stopwatch.StartNew();
            int tick = 0;
            while (running)
            {
                long t0 = sw.ElapsedMilliseconds;
                try
                {
                    var foreground = Native.GetForegroundWindow();
                    SampleDisplay(foreground, tick % 15 == 0);
                    var stats = Collect(tick);
                    if (!running) break;
                    if (OnStats != null) OnStats(stats);
                    if (WantProcs && tick % 2 == 0 && OnProcs != null) OnProcs(procs.Collect(logical));
                    TrackForeground(foreground);
                    // Fullscreen detection controls game mode only. FPS also supports windowed games.
                    int quns;
                    bool fsGame = Native.SHQueryUserNotificationState(out quns) == 0 && quns == 3; // QUNS_RUNNING_D3D_FULL_SCREEN
                    GameMode.Auto(fsGame);
                    int fpsPid = 0;
                    Native.GetWindowThreadProcessId(foreground, out fpsPid);
                    if (fpsPid <= 4 || ProcInfo.IsOwn(fpsPid)) fpsPid = 0;
                    string fpsName = fpsPid > 4 ? Path.GetFileName(ProcInfo.PathOf(fpsPid)) ?? ("PID " + fpsPid) : null;
                    if (new[] { "explorer.exe", "dwm.exe", "StartMenuExperienceHost.exe", "SearchHost.exe", "LockApp.exe", "TextInputHost.exe" }.Contains(fpsName, StringComparer.OrdinalIgnoreCase)) fpsPid = 0;
                    var fpsReading = fps.Poll(WantFps, fpsPid, fpsName);
                    if (OnFps != null) OnFps(fpsReading);
                }
                catch (Exception ex) { Log.Error("sysmon", ex); }
                tick++;
                int wait = 1000 - (int)(sw.ElapsedMilliseconds - t0);
                if (wait > 0) stopSignal.WaitOne(wait);
            }
            fps.Stop();
            try { usage.Flush(); } catch (Exception ex) { Log.Error("usage-save", ex); }
        }

        // ------------------------------------------------------------------ static

        void BuildStatic()
        {
            var d = new Dictionary<string, object>();
            logical = Environment.ProcessorCount;
            using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
            {
                if (k != null)
                {
                    d["cpuName"] = Convert.ToString(k.GetValue("ProcessorNameString", "")).Trim();
                    d["cpuBaseMhz"] = k.GetValue("~MHz", 0);
                }
            }
            int cores;
            effClass = ReadCoreClasses(out cores);
            d["threads"] = logical;
            d["cores"] = cores;
            d["coreClass"] = effClass;

            var ms = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX)) };
            Native.GlobalMemoryStatusEx(ref ms);
            d["memTotal"] = (long)ms.ullTotalPhys;
            try
            {
                int sticks = 0, speed = 0, type = 0;
                using (var s = new ManagementObjectSearcher("SELECT ConfiguredClockSpeed, Speed, SMBIOSMemoryType FROM Win32_PhysicalMemory"))
                    foreach (ManagementObject o in s.Get())
                    {
                        sticks++;
                        var cs = o["ConfiguredClockSpeed"] ?? o["Speed"];
                        if (cs != null) speed = Math.Max(speed, Convert.ToInt32(cs));
                        if (o["SMBIOSMemoryType"] != null) type = Convert.ToInt32(o["SMBIOSMemoryType"]);
                    }
                d["memSticks"] = sticks;
                d["memSpeed"] = speed;
                d["memType"] = type == 34 ? "DDR5" : type == 26 ? "DDR4" : type == 24 ? "DDR3" : "";
            }
            catch (Exception ex) { Log.Error("wmi-mem", ex); }

            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
                    foreach (ManagementObject o in s.Get())
                        d["board"] = (Convert.ToString(o["Manufacturer"]) + " " + Convert.ToString(o["Product"])).Trim();
            }
            catch { }

            var disks = new List<object>();
            try
            {
                var kinds = new Dictionary<string, string>();
                try
                {
                    using (var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, MediaType, BusType FROM MSFT_PhysicalDisk"))
                        foreach (ManagementObject o in s.Get())
                        {
                            int bus = Convert.ToInt32(o["BusType"] ?? 0), media = Convert.ToInt32(o["MediaType"] ?? 0);
                            kinds[Convert.ToString(o["DeviceId"])] = bus == 17 ? "NVMe" : media == 4 ? "SSD" : media == 3 ? "HDD" : bus == 7 ? "USB" : "";
                        }
                }
                catch { }
                using (var s = new ManagementObjectSearcher("SELECT Index, Model, Size FROM Win32_DiskDrive"))
                    foreach (ManagementObject o in s.Get())
                    {
                        var idx = Convert.ToString(o["Index"]);
                        string kind;
                        kinds.TryGetValue(idx, out kind);
                        disks.Add(new Dictionary<string, object> {
                            { "index", Convert.ToInt32(o["Index"]) }, { "model", Convert.ToString(o["Model"]).Trim() },
                            { "size", Convert.ToInt64(o["Size"] ?? 0L) }, { "kind", kind ?? "" } });
                    }
            }
            catch (Exception ex) { Log.Error("wmi-disk", ex); }
            d["disks"] = disks;

            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                if (k != null)
                {
                    var name = Convert.ToString(k.GetValue("ProductName", "Windows"));
                    int build; int.TryParse(Convert.ToString(k.GetValue("CurrentBuild", "0")), out build);
                    if (build >= 22000) name = name.Replace("Windows 10", "Windows 11");
                    d["os"] = name;
                    d["osVersion"] = Convert.ToString(k.GetValue("DisplayVersion", ""));
                    d["osBuild"] = build + "." + Convert.ToString(k.GetValue("UBR", "0"));
                }
            }
            d["host"] = Environment.MachineName;
            d["user"] = Environment.UserName;

            try
            {
                nvml = Nvml.TryCreate();
                if (nvml != null)
                {
                    var gpus = new List<object>();
                    for (int i = 0; i < nvml.Count; i++)
                        gpus.Add(new Dictionary<string, object> { { "name", nvml.Name(i) }, { "vram", (long)nvml.MemTotal(i) } });
                    d["gpus"] = gpus;
                    d["gpuDriver"] = nvml.Driver();
                }
            }
            catch (Exception ex) { Log.Error("nvml", ex); nvml = null; }
            if (nvml == null)
            {
                try
                {
                    ggpu = GenericGpu.TryCreate();
                    if (ggpu != null)
                        d["gpus"] = new List<object> { new Dictionary<string, object> { { "name", ggpu.Name }, { "vram", ggpu.Vram } } };
                }
                catch (Exception ex) { Log.Error("dxgi", ex); ggpu = null; }
            }
            if (!d.ContainsKey("gpus"))
            {
                var gpus = new List<object>();
                try
                {
                    using (var s = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController"))
                        foreach (ManagementObject o in s.Get())
                            gpus.Add(new Dictionary<string, object> { { "name", Convert.ToString(o["Name"]) }, { "vram", Convert.ToInt64(o["AdapterRAM"] ?? 0L) } });
                }
                catch { }
                d["gpus"] = gpus;
            }
            // The UI only shows GPU panels when live numbers are available.
            d["gpuLive"] = nvml != null || ggpu != null;
            StaticInfo = d;
        }

        int[] ReadCoreClasses(out int cores)
        {
            var result = new int[logical];
            cores = 0;
            int len = 0;
            Native.GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref len);
            if (len <= 0) { cores = logical; return result; }
            var buf = Marshal.AllocHGlobal(len);
            try
            {
                if (!Native.GetLogicalProcessorInformationEx(0, buf, ref len)) { cores = logical; return result; }
                int off = 0;
                while (off < len)
                {
                    var p = new IntPtr(buf.ToInt64() + off);
                    int rel = Marshal.ReadInt32(p, 0), size = Marshal.ReadInt32(p, 4);
                    if (rel == 0)
                    {
                        cores++;
                        int eff = Marshal.ReadByte(p, 9);
                        long mask = Marshal.ReadInt64(p, 32);
                        int group = Marshal.ReadInt16(p, 40);
                        for (int b = 0; b < 64; b++)
                            if (((mask >> b) & 1) != 0)
                            {
                                int idx = group * 64 + b;
                                if (idx < result.Length) result[idx] = eff;
                            }
                    }
                    if (size <= 0) break;
                    off += size;
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return result;
        }

        // ------------------------------------------------------------------ live

        static InstanceData Inst(InstanceDataCollection c, string name)
        {
            if (c == null) return null;
            foreach (InstanceData i in c.Values)
                if (string.Equals(i.InstanceName, name, StringComparison.OrdinalIgnoreCase)) return i;
            return null;
        }

        float Rate(string key, CounterSample cur)
        {
            CounterSample old;
            bool had = prev.TryGetValue(key, out old);
            prev[key] = cur;
            if (!had) return 0;
            try { return CounterSample.Calculate(old, cur); } catch { return 0; }
        }

        static double? DiskRate(InstanceData current, InstanceDataCollectionCollection previous, string counter)
        {
            if (current == null || previous == null) return null;
            var old = Inst(previous[counter], current.InstanceName);
            if (old == null) return null;
            var a = old.Sample;
            var b = current.Sample;
            if (a.CounterType != b.CounterType || b.RawValue < a.RawValue || b.TimeStamp <= a.TimeStamp ||
                b.SystemFrequency <= 0 || (b.TimeStamp - a.TimeStamp) / (double)b.SystemFrequency > 10) return null;
            try
            {
                double rate = CounterSample.Calculate(a, b);
                return double.IsNaN(rate) || double.IsInfinity(rate) || rate < 0 ? (double?)null : rate;
            }
            catch (InvalidOperationException) { return null; }
        }

        Dictionary<string, object> Collect(int tick)
        {
            var d = new Dictionary<string, object>();
            d["t"] = DateTime.UtcNow.Subtract(new DateTime(1970, 1, 1)).TotalMilliseconds;

            // CPU
            try
            {
                var data = new PerformanceCounterCategory("Processor Information").ReadCategory();
                var util = data["% Processor Utility"];
                var perf = data["% Processor Performance"];
                var freq = data["Processor Frequency"];
                var cores = new double[logical];
                double total = 0;
                foreach (InstanceData inst in util.Values)
                {
                    var name = inst.InstanceName.ToLowerInvariant();
                    float v = Rate("cpu|" + name, inst.Sample);
                    if (name == "_total") total = v;
                    else
                    {
                        int comma = name.IndexOf(',');
                        int g, i;
                        if (comma > 0 && int.TryParse(name.Substring(0, comma), out g) && int.TryParse(name.Substring(comma + 1), out i))
                        {
                            int idx = g * 64 + i;
                            if (idx < cores.Length) cores[idx] = Math.Min(100, v);
                        }
                    }
                }
                double mhz = 0;
                var perfTotal = Inst(perf, "_total");
                var freqTotal = Inst(freq, "_total");
                if (perfTotal != null && freqTotal != null)
                {
                    float p = Rate("perf|_total", perfTotal.Sample);
                    mhz = freqTotal.RawValue * p / 100.0;
                }
                d["cpu"] = new Dictionary<string, object> {
                    { "total", Json.R(Math.Min(100, total), 1) },
                    { "cores", cores.Select(x => Json.R(x, 0)).ToArray() },
                    { "mhz", Json.R(mhz, 0) } };
            }
            catch (Exception ex)
            {
                // Performance counters can be disabled or corrupt on some PCs: fall back to plain system times.
                if (tick < 3) Log.Error("cpu", ex);
                d["cpu"] = new Dictionary<string, object> { { "total", Json.R(CpuFromSystemTimes(), 1) }, { "cores", new double[0] }, { "mhz", 0 } };
            }

            // memory
            var ms = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX)) };
            Native.GlobalMemoryStatusEx(ref ms);
            d["mem"] = new Dictionary<string, object> {
                { "total", (long)ms.ullTotalPhys }, { "used", (long)(ms.ullTotalPhys - ms.ullAvailPhys) },
                { "pct", ms.dwMemoryLoad },
                { "commitTotal", (long)ms.ullTotalPageFile }, { "commitUsed", (long)(ms.ullTotalPageFile - ms.ullAvailPageFile) } };

            d["hz"] = Hz;
            d["display"] = DisplayLabel;

            // temperatures / fans from Libre/Open Hardware Monitor when available
            var hw = HardwareSensors();
            if (hw != null) d["hw"] = hw;

            // GPU
            if (nvml != null)
            {
                var gl = new List<object>();
                for (int i = 0; i < nvml.Count; i++) gl.Add(nvml.Sample(i));
                d["gpu"] = gl;
            }
            else if (ggpu != null)
                d["gpu"] = new List<object> { ggpu.Sample(hw != null ? hw["gpuTemp"] : null) };

            // laptop battery
            try
            {
                var ps = System.Windows.Forms.SystemInformation.PowerStatus;
                var cs = ps.BatteryChargeStatus;
                if ((cs & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0 && cs != System.Windows.Forms.BatteryChargeStatus.Unknown)
                    d["battery"] = new Dictionary<string, object>
                    {
                        { "pct", (int)Math.Round(ps.BatteryLifePercent * 100) },
                        { "charging", (cs & System.Windows.Forms.BatteryChargeStatus.Charging) != 0 },
                        { "plugged", ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online },
                        { "mins", ps.BatteryLifeRemaining > 0 ? ps.BatteryLifeRemaining / 60 : -1 }
                    };
            }
            catch { }

            // disks
            try
            {
                var data = new PerformanceCounterCategory("PhysicalDisk").ReadCategory();
                var rd = data["Disk Read Bytes/sec"]; var wr = data["Disk Write Bytes/sec"]; var idle = data["% Idle Time"];
                var list = new List<object>();
                var driveKey = string.Join("|", rd.Keys.Cast<string>().OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
                var drives = VolumesFor(driveKey, Stopwatch.GetTimestamp());
                foreach (InstanceData inst in rd.Values)
                {
                    var name = inst.InstanceName;
                    if (string.Equals(name, "_total", StringComparison.OrdinalIgnoreCase)) continue;
                    int sp = name.IndexOf(' ');
                    int index;
                    if (!int.TryParse(sp > 0 ? name.Substring(0, sp) : name, out index)) continue;
                    double? r = DiskRate(inst, previousDisks, "Disk Read Bytes/sec");
                    double? w = DiskRate(Inst(wr, name), previousDisks, "Disk Write Bytes/sec");
                    double? act = 100 - DiskRate(Inst(idle, name), previousDisks, "% Idle Time");
                    var vols = new List<object>();
                    foreach (var part in (sp > 0 ? name.Substring(sp + 1) : "").Split(' '))
                    {
                        if (part.Length < 2 || part[1] != ':') continue;
                        Dictionary<string, object> dv;
                        if (drives.TryGetValue(char.ToUpperInvariant(part[0]), out dv)) vols.Add(dv);
                    }
                    list.Add(new Dictionary<string, object> {
                        { "index", index }, { "read", r.HasValue ? (double?)Math.Round(r.Value) : null },
                        { "write", w.HasValue ? (double?)Math.Round(w.Value) : null },
                        { "active", act.HasValue ? (double?)Math.Round(Math.Max(0, Math.Min(100, act.Value)), 1) : null }, { "volumes", vols } });
                }
                d["disks"] = list;
                previousDisks = data;
            }
            catch (Exception ex) { previousDisks = null; if (tick < 3) Log.Error("disk", ex); }

            // network
            try { d["net"] = Network(); } catch (Exception ex) { if (tick < 3) Log.Error("net", ex); }

            // system
            var snap = procs.Counts(WantProcs && tick % 2 == 0);
            d["sys"] = new Dictionary<string, object> {
                { "uptime", (long)(Native.GetTickCount64() / 1000) },
                { "procs", snap[0] }, { "threads", snap[1] }, { "handles", snap[2] } };

            return d;
        }

        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        long stIdle, stKernel, stUser;

        double CpuFromSystemTimes()
        {
            long i, k, u;
            if (!GetSystemTimes(out i, out k, out u)) return 0;
            double busy = (k - stKernel) + (u - stUser), idle = i - stIdle;
            bool first = stKernel == 0;
            stIdle = i; stKernel = k; stUser = u;
            return first || busy <= 0 ? 0 : Math.Max(0, Math.Min(100, (busy - idle) / busy * 100));
        }

        // Volume labels and free space do not need disk-speed sampling frequency.
        internal Dictionary<char, Dictionary<string, object>> VolumesFor(string instances, long now)
        {
            if (volumeCache != null && instances == volumeInstances && now >= volumeSampleAt &&
                (now - volumeSampleAt) / (double)Stopwatch.Frequency < 30) return volumeCache;
            var m = new Dictionary<char, Dictionary<string, object>>();
            foreach (var di in DriveInfo.GetDrives())
            {
                try
                {
                    if (di.DriveType != DriveType.Fixed || !di.IsReady) continue;
                    m[char.ToUpperInvariant(di.Name[0])] = new Dictionary<string, object> {
                        { "letter", di.Name.Substring(0, 2) }, { "label", di.VolumeLabel }, { "total", di.TotalSize }, { "free", di.AvailableFreeSpace } };
                }
                catch { }
            }
            volumeCache = m;
            volumeInstances = instances;
            volumeSampleAt = now;
            return m;
        }

        Dictionary<string, object> Network()
        {
            if ((DateTime.UtcNow - nicsAt).TotalSeconds > 10)
            {
                nicsAt = DateTime.UtcNow;
                nics = NetworkInterface.GetAllNetworkInterfaces().Where(n =>
                    n.OperationalStatus == OperationalStatus.Up &&
                    n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    n.NetworkInterfaceType != NetworkInterfaceType.Tunnel &&
                    n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !g.Address.ToString().StartsWith("0."))).ToArray();
            }
            long rx = 0, tx = 0;
            string name = null, desc = null, ip = null, kind = null;
            long speed = 0;
            foreach (var n in nics)
            {
                try
                {
                    var st = n.GetIPv4Statistics();
                    rx += st.BytesReceived; tx += st.BytesSent;
                    if (name == null)
                    {
                        name = n.Name; desc = n.Description; speed = n.Speed;
                        kind = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "wifi" : "ethernet";
                        foreach (var a in n.GetIPProperties().UnicastAddresses)
                            if (a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) { ip = a.Address.ToString(); break; }
                    }
                }
                catch { }
            }
            var now = DateTime.UtcNow;
            double down = 0, up = 0;
            if (prevRx >= 0)
            {
                double secs = Math.Max(0.2, (now - prevNetAt).TotalSeconds);
                down = Math.Max(0, (rx - prevRx) / secs);
                up = Math.Max(0, (tx - prevTx) / secs);
            }
            prevRx = rx; prevTx = tx; prevNetAt = now;

            if (WantPing && (now - pingAt).TotalSeconds >= 3 && Interlocked.Exchange(ref pinging, 1) == 0)
            {
                pingAt = now;
                var p = new Ping();
                p.SendPingAsync(string.IsNullOrWhiteSpace(PingHost) ? "1.1.1.1" : PingHost.Trim(), 1500).ContinueWith(t =>
                {
                    pingMs = (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result.Status == IPStatus.Success) ? (int)t.Result.RoundtripTime : -1;
                    p.Dispose();
                    Interlocked.Exchange(ref pinging, 0);
                });
            }
            return new Dictionary<string, object> {
                { "down", Json.R(down, 0) }, { "up", Json.R(up, 0) }, { "name", name }, { "desc", desc },
                { "ip", ip }, { "kind", kind }, { "speed", speed }, { "ping", WantPing ? pingMs : -1 } };
        }

        Dictionary<string, object> HardwareSensors()
        {
            var now = DateTime.UtcNow;
            if (hwNamespace == null)
            {
                if ((now - hwCheckAt).TotalSeconds < 30) return null;
                hwCheckAt = now;
                foreach (var ns in new[] { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" })
                {
                    try
                    {
                        using (var s = new ManagementObjectSearcher(ns, "SELECT Name FROM Sensor WHERE SensorType='Temperature'"))
                            if (s.Get().Count > 0) { hwNamespace = ns; break; }
                    }
                    catch { }
                }
                if (hwNamespace == null) return null;
            }
            if ((now - hwReadAt).TotalSeconds < 2 && hwCache != null) return hwCache;
            hwReadAt = now;
            try
            {
                double cpuTemp = double.NaN, boardTemp = double.NaN, gpuTemp = double.NaN;
                var fans = new List<object>();
                using (var s = new ManagementObjectSearcher(hwNamespace, "SELECT Name, SensorType, Value, Identifier FROM Sensor WHERE SensorType='Temperature' OR SensorType='Fan'"))
                    foreach (ManagementObject o in s.Get())
                    {
                        var type = Convert.ToString(o["SensorType"]);
                        var name = Convert.ToString(o["Name"]);
                        var id = Convert.ToString(o["Identifier"]).ToLowerInvariant();
                        double v = Convert.ToDouble(o["Value"] ?? 0.0);
                        if (type == "Temperature")
                        {
                            if (id.Contains("cpu") && (name.Contains("Package") || name.Contains("Tctl") || name.Contains("Tdie") || name == "Core Max"))
                                cpuTemp = double.IsNaN(cpuTemp) ? v : Math.Max(cpuTemp, v);
                            else if (id.Contains("lpc") || id.Contains("motherboard") || id.Contains("mainboard"))
                                boardTemp = double.IsNaN(boardTemp) ? v : Math.Max(boardTemp, v);
                            else if (id.Contains("gpu") && name.Contains("Core") && !name.Contains("Hot"))
                                gpuTemp = double.IsNaN(gpuTemp) ? v : Math.Max(gpuTemp, v);
                        }
                        else if (type == "Fan" && v > 0)
                            fans.Add(new Dictionary<string, object> { { "name", name }, { "rpm", Json.R(v, 0) } });
                    }
                hwCache = new Dictionary<string, object> {
                    { "cpuTemp", double.IsNaN(cpuTemp) ? null : (object)Json.R(cpuTemp, 1) },
                    { "boardTemp", double.IsNaN(boardTemp) ? null : (object)Json.R(boardTemp, 1) },
                    { "gpuTemp", double.IsNaN(gpuTemp) ? null : (object)Json.R(gpuTemp, 0) },
                    { "fans", fans } };
                return hwCache;
            }
            catch
            {
                hwNamespace = null; hwCache = null;
                return null;
            }
        }
    }
}
