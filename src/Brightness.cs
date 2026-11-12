using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace JellyPanel
{

    /// <summary>External monitor brightness over DDC/CI. Calls are slow, so they run on their own thread and coalesce.</summary>
    sealed class Brightness
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
        }
        [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMon, out uint count);
        [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMon, uint count, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(IntPtr h, uint value);
        [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitor(IntPtr h);

        sealed class Mon { public string Id; public string Device; public IntPtr Handle; public uint Min, Max, Cur; }

        readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        readonly Dictionary<string, int> pending = new Dictionary<string, int>();
        List<Mon> mons = new List<Mon>();
        DateTime enumAt = DateTime.MinValue;

        public Brightness()
        {
            var t = new Thread(() => { foreach (var a in queue.GetConsumingEnumerable()) { try { a(); } catch (Exception ex) { Log.Error("ddc", ex); } } })
            { IsBackground = true, Name = "ddc" };
            t.Start();
        }

        void Enumerate()
        {
            foreach (var m in mons) DestroyPhysicalMonitor(m.Handle);
            var list = new List<Mon>();
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr hdc, ref Native.RECT r, IntPtr data) =>
            {
                var mi = new Native.MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFOEX));
                Native.GetMonitorInfo(h, ref mi);
                uint n;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(h, out n) || n == 0) return true;
                var arr = new PHYSICAL_MONITOR[n];
                if (!GetPhysicalMonitorsFromHMONITOR(h, n, arr)) return true;
                for (int i = 0; i < arr.Length; i++)
                    list.Add(new Mon { Id = mi.szDevice + "#" + i, Device = mi.szDevice, Handle = arr[i].hPhysicalMonitor });
                return true;
            }, IntPtr.Zero);
            mons = list;
            enumAt = DateTime.UtcNow;
        }

        public Task<object> List()
        {
            var tcs = new TaskCompletionSource<object>();
            queue.Add(() =>
            {
                try
                {
                    if ((DateTime.UtcNow - enumAt).TotalSeconds > 20) Enumerate();
                    var names = SystemControl.MonitorNames();
                    var res = new List<Dictionary<string, object>>();
                    foreach (var m in mons)
                    {
                        uint min, cur, max;
                        bool ok = GetMonitorBrightness(m.Handle, out min, out cur, out max);
                        if (ok) { m.Min = min; m.Max = max; m.Cur = cur; }
                        string n;
                        names.TryGetValue(m.Device, out n);
                        res.Add(new Dictionary<string, object>
                        {
                            { "id", m.Id }, { "device", m.Device }, { "name", n ?? m.Device }, { "supported", ok },
                            { "value", ok && max > min ? Math.Round(100.0 * (cur - min) / (max - min)) : 0 }
                        });
                    }
                    AddLaptopPanels(res, names);
                    tcs.SetResult(res.Cast<object>().ToList());
                }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            return tcs.Task;
        }

        public void Set(string id, int percent)
        {
            bool schedule;
            lock (pending) { schedule = !pending.ContainsKey(id); pending[id] = percent; }
            if (!schedule) return;
            queue.Add(() =>
            {
                int v;
                lock (pending) { v = pending[id]; pending.Remove(id); }
                v = Math.Max(0, Math.Min(100, v));
                if (id.StartsWith("wmi:")) { SetLaptopPanel(id.Substring(4), v); return; }
                var m = mons.FirstOrDefault(x => x.Id == id);
                if (m == null) return;
                if (m.Max <= m.Min) { uint a, b, c; if (!GetMonitorBrightness(m.Handle, out a, out b, out c)) return; m.Min = a; m.Cur = b; m.Max = c; }
                SetMonitorBrightness(m.Handle, (uint)(m.Min + (m.Max - m.Min) * v / 100));
            });
        }

        /// <summary>Built-in laptop/tablet screens don't speak DDC/CI; Windows exposes them through WMI instead.</summary>
        static void AddLaptopPanels(List<Dictionary<string, object>> res, Dictionary<string, string> names)
        {
            try
            {
                var hw = SystemControl.MonitorHardwareIds();
                using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
                    foreach (ManagementObject o in s.Get())
                    {
                        var inst = Convert.ToString(o["InstanceName"]);
                        int value = Convert.ToInt32(o["CurrentBrightness"]);
                        var parts = inst.Split('\\');
                        string device = parts.Length > 1 ? hw.FirstOrDefault(kv => string.Equals(kv.Value, parts[1], StringComparison.OrdinalIgnoreCase)).Key : null;
                        var entry = device == null ? null : res.FirstOrDefault(x => (string)x["device"] == device);
                        if (entry != null && (bool)entry["supported"]) continue;
                        if (entry == null)
                        {
                            string n = null;
                            if (device != null) names.TryGetValue(device, out n);
                            entry = new Dictionary<string, object> { { "device", device ?? "" }, { "name", n ?? "內建螢幕" } };
                            res.Add(entry);
                        }
                        entry["id"] = "wmi:" + inst;
                        entry["supported"] = true;
                        entry["value"] = value;
                    }
            }
            catch { /* no WMI brightness on desktops with external monitors only */ }
        }

        static void SetLaptopPanel(string instance, int value)
        {
            using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods"))
                foreach (ManagementObject o in s.Get())
                    if (string.Equals(Convert.ToString(o["InstanceName"]), instance, StringComparison.OrdinalIgnoreCase))
                        o.InvokeMethod("WmiSetBrightness", new object[] { 1u, (byte)value });
        }
    }
}
