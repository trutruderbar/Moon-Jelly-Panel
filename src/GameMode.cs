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
        static bool autoByUs;
        static double fadeBase = -1;

        /// <summary>由 Main 程式掛上來的音量存取（給音量漸弱用）。</summary>
        public static Func<double> VolumeGet;
        public static Action<double> VolumeSet;

        /// <summary>使用者有沒有允許「全螢幕遊戲時自動進入遊戲模式」。</summary>
        public static bool AutoEnabled;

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
            lock (gate)
            {
                SetInternal(Json.Bool(a, "on"));
                autoByUs = false; // 手動切換後，這輪全螢幕狀態交給使用者
            }
            return Info();
        }

        /// <summary>F1：全螢幕遊戲開始/結束時的自動開關（只在 AutoEnabled 時作用，且不覆蓋手動切換）。</summary>
        public static void Auto(bool fullscreenGame)
        {
            if (!AutoEnabled) return;
            lock (gate)
            {
                if (fullscreenGame && !on) { SetInternal(true); autoByUs = true; }
                else if (!fullscreenGame && on && autoByUs) { SetInternal(false); autoByUs = false; }
            }
        }

        static void SetInternal(bool want)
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

        static string ActivePlan()
        {
            Guid g;
            if (Native.PowerReadActiveScheme(IntPtr.Zero, out g) != 0) return null;
            return g.ToString();
        }

        /// <summary>睡眠計時器：min = 0 取消。最後兩分鐘音量漸弱到 0（F5）。</summary>
        public static Dictionary<string, object> SetSleep(int min)
        {
            lock (gate)
            {
                sleepMin = Math.Max(0, Math.Min(720, min));
                if (sleepTimer != null) { sleepTimer.Dispose(); sleepTimer = null; }
                fadeBase = -1;
                if (sleepMin > 0)
                {
                    sleepAt = DateTime.Now.AddMinutes(sleepMin);
                    sleepTimer = new Timer(_ => SleepTick(), null, 1000, 1000);
                }
                else sleepAt = DateTime.MinValue;
            }
            return Info();
        }

        static void SleepTick()
        {
            double remain;
            lock (gate) remain = (sleepAt - DateTime.Now).TotalSeconds;
            if (remain <= 0)
            {
                lock (gate)
                {
                    if (sleepTimer != null) { sleepTimer.Dispose(); sleepTimer = null; }
                    sleepAt = DateTime.MinValue;
                    sleepMin = 0;
                }
                try { SystemControl.Power("sleep", IntPtr.Zero); } catch (Exception ex) { Log.Error("sleep-timer", ex); }
                // 醒來之後把音量還原
                double v = fadeBase;
                if (v >= 0)
                {
                    fadeBase = -1;
                    new Timer(_ => { try { if (VolumeSet != null) VolumeSet(v); } catch { } }, null, 5000, Timeout.Infinite);
                }
                return;
            }
            if (remain < 120)
            {
                if (fadeBase < 0) { try { fadeBase = VolumeGet != null ? VolumeGet() : 1; } catch { fadeBase = 1; } }
                try { if (VolumeSet != null) VolumeSet(Math.Max(0, fadeBase * remain / 120.0)); } catch { }
            }
        }
    }
}
