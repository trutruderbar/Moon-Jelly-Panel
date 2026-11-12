using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace JellyPanel
{
    /// <summary>
    /// 遊戲模式：靜音 Windows 通知（PushNotifications\ToastEnabled）、電源切高效能、
    /// 恢復時還原所有設定。睡眠計時器也在這裡：時間到就讓電腦睡眠。
    /// </summary>
    static class GameMode
    {
        const string ToastsKey = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";
        const string HighPerf = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"; // 標準「高效能」計畫 GUID
        static readonly object gate = new object();
        static bool on;
        static string prevPlan, prevOverlay;
        static int prevToasts = int.MinValue;
        static Timer sleepTimer;
        static DateTime sleepAt = DateTime.MinValue;
        static int sleepMin;

        public static Dictionary<string, object> Info()
        {
            lock (gate)
            {
                return new Dictionary<string, object>
                {
                    { "on", on },
                    { "sleepAt", sleepAt == DateTime.MinValue ? null : (object)sleepAt.ToString("yyyy-MM-ddTHH:mm:ss") },
                    { "sleepMin", sleepMin },
                };
            }
        }

        public static Dictionary<string, object> Set(Dictionary<string, object> a)
        {
            bool want = Json.Bool(a, "on");
            lock (gate)
            {
                if (want && !on)
                {
                    try { prevPlan = ActivePlan(); } catch { prevPlan = null; }
                    try { prevOverlay = SystemControl.PowerState()["overlay"] as string; } catch { prevOverlay = null; }
                    try
                    {
                        using (var k = Registry.CurrentUser.CreateSubKey(ToastsKey))
                        {
                            var v = k.GetValue("ToastEnabled");
                            prevToasts = v == null ? int.MinValue : Convert.ToInt32(v);
                            k.SetValue("ToastEnabled", 0, RegistryValueKind.DWord);
                        }
                    }
                    catch (Exception ex) { Log.Error("game-toasts", ex); }
                    bool hasHighPerf = false;
                    try
                    {
                        var plans = SystemControl.PowerState()["plans"] as IEnumerable<object>;
                        hasHighPerf = plans != null && plans.Cast<Dictionary<string, object>>()
                            .Any(p => string.Equals(Convert.ToString(p["id"]), HighPerf, StringComparison.OrdinalIgnoreCase));
                    }
                    catch { }
                    if (hasHighPerf) { try { SystemControl.SetPlan(HighPerf); } catch { } }
                    try { SystemControl.SetOverlay("performance"); } catch { }
                    on = true;
                }
                else if (!want && on)
                {
                    if (prevPlan != null) { try { SystemControl.SetPlan(prevPlan); } catch { } }
                    if (prevOverlay != null && prevOverlay != "balanced") { try { SystemControl.SetOverlay(prevOverlay); } catch { } }
                    try
                    {
                        using (var k = Registry.CurrentUser.CreateSubKey(ToastsKey))
                        {
                            if (prevToasts == int.MinValue) k.DeleteValue("ToastEnabled", false);
                            else k.SetValue("ToastEnabled", prevToasts, RegistryValueKind.DWord);
                        }
                    }
                    catch (Exception ex) { Log.Error("game-toasts", ex); }
                    on = false;
                }
            }
            return Info();
        }

        static string ActivePlan()
        {
            Guid g;
            if (Native.PowerReadActiveScheme(IntPtr.Zero, out g) != 0) return null;
            return g.ToString();
        }

        /// <summary>睡眠計時器：min = 0 取消。</summary>
        public static Dictionary<string, object> SetSleep(int min)
        {
            lock (gate)
            {
                sleepMin = Math.Max(0, Math.Min(720, min));
                if (sleepTimer != null) { sleepTimer.Dispose(); sleepTimer = null; }
                if (sleepMin > 0)
                {
                    sleepAt = DateTime.Now.AddMinutes(sleepMin);
                    var m = sleepMin;
                    sleepTimer = new Timer(_ => { try { SystemControl.Power("sleep", IntPtr.Zero); } catch (Exception ex) { Log.Error("sleep-timer", ex); } }, null, m * 60000L, Timeout.Infinite);
                }
                else sleepAt = DateTime.MinValue;
            }
            return Info();
        }
    }
}
