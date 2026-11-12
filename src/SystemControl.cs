using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace JellyPanel
{
    static class SystemControl
    {
        const uint SPIF = 3; // SPIF_UPDATEINIFILE | SPIF_SENDCHANGE

        // ------------------------------------------------------------------ mouse

        public static Dictionary<string, object> GetMouse()
        {
            int speed = 10, lines = 3;
            Native.SystemParametersInfo(0x0070, 0, ref speed, 0);
            var m = new int[3];
            Native.SystemParametersInfo(0x0003, 0, m, 0);
            Native.SystemParametersInfo(0x0068, 0, ref lines, 0);
            return new Dictionary<string, object>
            {
                { "speed", speed }, { "accel", m[2] != 0 }, { "scroll", lines < 0 ? -1 : lines },
                { "dblclick", (int)Native.GetDoubleClickTime() }
            };
        }

        public static void SetMouse(Dictionary<string, object> a)
        {
            if (a.ContainsKey("speed"))
            {
                int s = (int)Math.Max(1, Math.Min(20, Math.Round(Json.Num(a, "speed", 10))));
                Native.SystemParametersInfo(0x0071, 0, new IntPtr(s), SPIF);
            }
            if (a.ContainsKey("accel"))
            {
                var m = Json.Bool(a, "accel") ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 };
                Native.SystemParametersInfo(0x0004, 0, m, SPIF);
            }
            if (a.ContainsKey("scroll"))
            {
                int l = (int)Math.Round(Json.Num(a, "scroll", 3));
                Native.SystemParametersInfo(0x0069, l < 0 ? 0xFFFFFFFF : (uint)Math.Max(1, Math.Min(100, l)), IntPtr.Zero, SPIF);
            }
            if (a.ContainsKey("dblclick"))
            {
                int ms = (int)Math.Max(200, Math.Min(900, Json.Num(a, "dblclick", 500)));
                Native.SystemParametersInfo(0x0020, (uint)ms, IntPtr.Zero, SPIF);
            }
        }

        // ------------------------------------------------------------------ keyboard

        static readonly Dictionary<string, ushort> keys = BuildKeys();
        static readonly HashSet<ushort> extended = new HashSet<ushort> { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0x5C, 0x6F, 0xA3, 0xA5, 0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3 };

        static Dictionary<string, ushort> BuildKeys()
        {
            var k = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
            {
                { "ctrl", 0x11 }, { "shift", 0x10 }, { "alt", 0x12 }, { "win", 0x5B },
                { "esc", 0x1B }, { "tab", 0x09 }, { "enter", 0x0D }, { "space", 0x20 }, { "backspace", 0x08 },
                { "delete", 0x2E }, { "insert", 0x2D }, { "home", 0x24 }, { "end", 0x23 }, { "pageup", 0x21 }, { "pagedown", 0x22 },
                { "left", 0x25 }, { "up", 0x26 }, { "right", 0x27 }, { "down", 0x28 }, { "printscreen", 0x2C }, { "pause", 0x13 },
                { "capslock", 0x14 }, { "volmute", 0xAD }, { "voldown", 0xAE }, { "volup", 0xAF },
                { "next", 0xB0 }, { "prev", 0xB1 }, { "stop", 0xB2 }, { "playpause", 0xB3 },
                { "minus", 0xBD }, { "plus", 0xBB }, { "comma", 0xBC }, { "period", 0xBE }, { "slash", 0xBF },
                { "semicolon", 0xBA }, { "quote", 0xDE }, { "lbracket", 0xDB }, { "rbracket", 0xDD }, { "backslash", 0xDC }, { "backquote", 0xC0 }
            };
            for (char c = 'A'; c <= 'Z'; c++) k[c.ToString()] = (ushort)c;
            for (char c = '0'; c <= '9'; c++) k[c.ToString()] = (ushort)c;
            for (int i = 1; i <= 24; i++) k["F" + i] = (ushort)(0x6F + i);
            return k;
        }

        static Native.INPUT Key(ushort vk, bool up)
        {
            var i = new Native.INPUT { type = 1 };
            i.u.ki.wVk = vk;
            i.u.ki.dwFlags = (up ? Native.KEYEVENTF_KEYUP : 0) | (extended.Contains(vk) ? Native.KEYEVENTF_EXTENDEDKEY : 0);
            return i;
        }

        public static void SendCombo(IEnumerable<object> names)
        {
            var vks = new List<ushort>();
            foreach (var n in names)
            {
                ushort v;
                if (keys.TryGetValue(Convert.ToString(n), out v)) vks.Add(v);
            }
            if (vks.Count == 0) return;
            var inputs = new List<Native.INPUT>();
            foreach (var v in vks) inputs.Add(Key(v, false));
            for (int i = vks.Count - 1; i >= 0; i--) inputs.Add(Key(vks[i], true));
            Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(Native.INPUT)));
        }

        public static void SendText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var inputs = new List<Native.INPUT>();
            foreach (var ch in text.Replace("\r\n", "\n"))
            {
                if (ch == '\n') { inputs.Add(Key(0x0D, false)); inputs.Add(Key(0x0D, true)); continue; }
                foreach (var up in new[] { false, true })
                {
                    var i = new Native.INPUT { type = 1 };
                    i.u.ki.wScan = ch;
                    i.u.ki.dwFlags = Native.KEYEVENTF_UNICODE | (up ? Native.KEYEVENTF_KEYUP : 0);
                    inputs.Add(i);
                }
            }
            Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(Native.INPUT)));
        }

        // ------------------------------------------------------------------ power

        public static void Power(string action, IntPtr hwnd)
        {
            switch (action)
            {
                case "lock": Native.LockWorkStation(); break;
                case "sleep": Native.SetSuspendState(false, false, false); break;
                case "hibernate": Native.SetSuspendState(true, false, false); break;
                case "signout": Native.ExitWindowsEx(0, 0); break;
                case "restart": Run("shutdown.exe", "/r /t 0"); break;
                case "shutdown": Run("shutdown.exe", "/s /hybrid /t 0"); break;
                case "displayoff": Native.PostMessage(hwnd, Native.WM_SYSCOMMAND, new IntPtr(Native.SC_MONITORPOWER), new IntPtr(2)); break;
            }
        }

        static void Run(string exe, string args)
        {
            Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false });
        }

        static readonly Guid OverlayEfficiency = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        static readonly Guid OverlayPerformance = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");

        public static Dictionary<string, object> PowerState()
        {
            var plans = new List<object>();
            string active = null;
            IntPtr ap;
            if (Native.PowerGetActiveScheme(IntPtr.Zero, out ap) == 0)
            {
                active = ((Guid)Marshal.PtrToStructure(ap, typeof(Guid))).ToString();
                Native.LocalFree(ap);
            }
            for (uint i = 0; i < 32; i++)
            {
                var gb = new byte[16];
                uint size = 16;
                if (Native.PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, gb, ref size) != 0) break;
                var g = new Guid(gb);
                uint nsize = 0;
                Native.PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, null, ref nsize);
                string name = g.ToString();
                if (nsize > 0)
                {
                    var nb = new byte[nsize];
                    if (Native.PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, nb, ref nsize) == 0)
                        name = Encoding.Unicode.GetString(nb).TrimEnd('\0');
                }
                plans.Add(new Dictionary<string, object> { { "id", g.ToString() }, { "name", name } });
            }
            string overlay = null;
            Guid og;
            try
            {
                if (Native.PowerGetEffectiveOverlayScheme(out og) == 0)
                    overlay = og == OverlayEfficiency ? "efficiency" : og == OverlayPerformance ? "performance" : "balanced";
            }
            catch { }
            return new Dictionary<string, object> { { "plans", plans }, { "active", active }, { "overlay", overlay } };
        }

        public static void SetPlan(string id)
        {
            var g = new Guid(id);
            Native.PowerSetActiveScheme(IntPtr.Zero, ref g);
        }

        public static void SetOverlay(string mode)
        {
            var g = mode == "efficiency" ? OverlayEfficiency : mode == "performance" ? OverlayPerformance : Guid.Empty;
            Native.PowerSetActiveOverlayScheme(g);
        }

        // ------------------------------------------------------------------ launching

        public static void Launch(string target)
        {
            if (string.IsNullOrWhiteSpace(target)) return;
            target = target.Trim();
            if (target.StartsWith("app:", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + target.Substring(4)) { UseShellExecute = true });
                return;
            }
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }

        /// <summary>把目前的前景視窗搬到另一個螢幕（to: "primary" 或 "touch"），最大化狀態會保留。</summary>
        public static bool MoveForegroundWindow(string to, string touchDevice)
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            string want = to == "touch" ? touchDevice : null;
            foreach (var s in Screen.AllScreens)
            {
                bool match = to == "touch" ? s.DeviceName == touchDevice : (s.Primary && (want == null || s.DeviceName != touchDevice));
                if (!match) continue;
                bool zoomed = Native.IsZoomed(fg);
                if (zoomed) Native.ShowWindow(fg, Native.SW_RESTORE);
                var wa = s.WorkingArea;
                var r = new Native.RECT();
                if (Native.GetWindowRect(fg, out r))
                {
                    int w = Math.Min(r.Right - r.Left, wa.Width), h = Math.Min(r.Bottom - r.Top, wa.Height);
                    Native.SetWindowPos(fg, IntPtr.Zero, wa.X + (wa.Width - w) / 2, wa.Y + Math.Max(0, (wa.Height - h) / 3), w, h, 0x0004 | 0x0014); // NOZORDER | NOACTIVATE|NOOWNERZORDER
                }
                if (zoomed) Native.ShowWindow(fg, Native.SW_MAXIMIZE);
                Native.SetForegroundWindow(fg);
                return true;
            }
            return false;
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool GetAutostart()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue("JellyPanel") != null;
        }

        public static void SetAutostart(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue("JellyPanel", "\"" + Application.ExecutablePath + "\" --autostart");
                else k.DeleteValue("JellyPanel", false);
            }
        }

        // ------------------------------------------------------------------ touch keyboard

        [ComImport, Guid("4ce576fa-83dc-4F88-951c-9d0782b4e376")] class UIHostNoLaunch { }
        [ComImport, Guid("37c994e7-432b-4834-a2f7-dce1f13b834b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITipInvocation { void Toggle(IntPtr hwnd); }
        [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();

        public static void ToggleTouchKeyboard()
        {
            try
            {
                ((ITipInvocation)new UIHostNoLaunch()).Toggle(GetDesktopWindow());
            }
            catch
            {
                var tabtip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), @"microsoft shared\ink\TabTip.exe");
                if (File.Exists(tabtip)) Process.Start(new ProcessStartInfo(tabtip) { UseShellExecute = true });
                Thread.Sleep(400);
                try { ((ITipInvocation)new UIHostNoLaunch()).Toggle(GetDesktopWindow()); } catch { }
            }
        }

        // ------------------------------------------------------------------ displays

        static Dictionary<string, string> friendly;

        /// <summary>Maps \\.\DISPLAYn to the monitor's EDID name (e.g. "XV271U M3").</summary>
        public static Dictionary<string, string> MonitorNames()
        {
            if (friendly != null) return friendly;
            var byHw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID"))
                    foreach (ManagementObject o in s.Get())
                    {
                        var inst = Convert.ToString(o["InstanceName"]);
                        var arr = o["UserFriendlyName"] as ushort[];
                        if (arr == null) continue;
                        var name = new string(arr.Where(c => c != 0).Select(c => (char)c).ToArray()).Trim();
                        var parts = inst.Split('\\');
                        if (parts.Length > 1 && name.Length > 0) byHw[parts[1]] = name;
                    }
            }
            catch { }
            var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var scr in Screen.AllScreens)
            {
                var dd = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(Native.DISPLAY_DEVICE)) };
                if (!Native.EnumDisplayDevices(scr.DeviceName, 0, ref dd, 0)) continue;
                var parts = (dd.DeviceID ?? "").Split('\\');
                string n;
                if (parts.Length > 1 && byHw.TryGetValue(parts[1], out n)) res[scr.DeviceName] = n;
                else if (!string.IsNullOrEmpty(dd.DeviceString)) res[scr.DeviceName] = dd.DeviceString;
            }
            friendly = res;
            return res;
        }

        public static void ResetMonitorNames() { friendly = null; hwIds = null; }

        static Dictionary<string, string> hwIds;

        /// <summary>Maps \\.\DISPLAYn to its EDID hardware id (e.g. "MSI3CA9"), which WMI instance names also contain.</summary>
        public static Dictionary<string, string> MonitorHardwareIds()
        {
            if (hwIds != null) return hwIds;
            var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var scr in Screen.AllScreens)
            {
                var dd = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(Native.DISPLAY_DEVICE)) };
                if (!Native.EnumDisplayDevices(scr.DeviceName, 0, ref dd, 0)) continue;
                var parts = (dd.DeviceID ?? "").Split('\\');
                if (parts.Length > 1) res[scr.DeviceName] = parts[1];
            }
            hwIds = res;
            return res;
        }

        /// <summary>
        /// The programs this user pinned to their taskbar — the starting set for the shortcut deck,
        /// so every PC gets its own apps instead of a fixed list.
        /// </summary>
        public static List<object> TaskbarPins()
        {
            var list = new List<object>();
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            if (!Directory.Exists(dir)) return list;
            foreach (var f in Directory.GetFiles(dir, "*.lnk"))
            {
                var target = Album.ResolveShortcut(f) ?? "";
                list.Add(new Dictionary<string, object> { { "name", Path.GetFileNameWithoutExtension(f) }, { "path", f }, { "target", target } });
            }
            return list;
        }

        /// <summary>Puts a "Jelly Panel" shortcut on this user's desktop, pointing at wherever the app lives now.</summary>
        public static string CreateDesktopShortcut()
        {
            var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Jelly Panel.lnk");
            var exe = Application.ExecutablePath;
            var link = (IShellLinkW)new ShellLinkCo();
            try
            {
                link.SetPath(exe);
                link.SetWorkingDirectory(Path.GetDirectoryName(exe));
                link.SetIconLocation(exe, 0);
                link.SetDescription("Jelly Panel");
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(lnk, true);
            }
            finally { Marshal.ReleaseComObject(link); }
            return lnk;
        }

        /// <summary>The display the first touch digitizer is mapped to, or null.</summary>
        public static string TouchScreenDevice()
        {
            try
            {
                uint n = 0;
                Native.GetPointerDevices(ref n, null);
                if (n == 0) return null;
                var arr = new Native.POINTER_DEVICE_INFO[n];
                if (!Native.GetPointerDevices(ref n, arr)) return null;
                foreach (var d in arr)
                {
                    if (d.pointerDeviceType != 3) continue;
                    var mi = new Native.MONITORINFOEX();
                    mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFOEX));
                    if (Native.GetMonitorInfo(d.monitor, ref mi)) return mi.szDevice;
                }
            }
            catch { }
            return null;
        }
    }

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
