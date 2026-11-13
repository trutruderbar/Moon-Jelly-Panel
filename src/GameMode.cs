using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace JellyPanel
{
    /// <summary>Game settings are journaled before changing Windows, and restored on exit or next launch.</summary>
    static class GameMode
    {
        const string ToastsKey = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";
        const string HighPerf = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        static readonly object gate = new object();
        static bool on, autoByUs, fullscreen, manualOverride, stopping;
        static string prevPlan, prevOverlay;
        static int prevToasts = int.MinValue;
        static bool toastsCaptured;
        static Timer sleepTimer, restoreTimer;
        static DateTime sleepAt = DateTime.MinValue;
        static int sleepMin, sleepGeneration;
        static double fadeBase = -1;

        public static Func<double> VolumeGet;
        public static Action<double> VolumeSet;
        public static volatile bool AutoEnabled;

        static string RecoveryPath { get { return Path.Combine(Log.DataDir, "game-recovery.json"); } }

        public static Dictionary<string, object> Info()
        {
            lock (gate)
            {
                return new Dictionary<string, object>
                {
                    { "on", on },
                    { "sleepAt", sleepAt == DateTime.MinValue ? null : (object)sleepAt.ToString("yyyy-MM-ddTHH:mm:ss") },
                    { "sleepMin", sleepMin }
                };
            }
        }

        public static void Recover()
        {
            lock (gate)
            {
                stopping = false;
                if (!File.Exists(RecoveryPath)) return;
                try { LoadRecovery(); RestorePrevious(); }
                catch (Exception ex) { Log.Error("game-recover", ex); }
            }
        }

        static void LoadRecovery()
        {
            var d = Json.Obj(Json.Parse(File.ReadAllText(RecoveryPath)));
            if (d == null) throw new InvalidDataException("遊戲模式復原紀錄無法讀取");
            prevPlan = Json.Str(d, "plan");
            prevOverlay = Json.Str(d, "overlay");
            prevToasts = (int)Json.Num(d, "toasts", int.MinValue);
            toastsCaptured = Json.Bool(d, "toastsCaptured");
        }

        static void SaveRecovery()
        {
            var p = RecoveryPath;
            var tmp = p + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(new Dictionary<string, object>
            {
                { "plan", prevPlan }, { "overlay", prevOverlay },
                { "toasts", prevToasts }, { "toastsCaptured", toastsCaptured }
            }));
            if (File.Exists(p)) File.Replace(tmp, p, null);
            else File.Move(tmp, p);
        }

        static bool RestorePrevious()
        {
            bool ok = true;
            try { if (prevPlan != null) SystemControl.SetPlan(prevPlan); }
            catch (Exception ex) { ok = false; Log.Error("game-restore-plan", ex); }
            try { if (prevOverlay != null) SystemControl.SetOverlay(prevOverlay); }
            catch (Exception ex) { ok = false; Log.Error("game-restore-overlay", ex); }
            try
            {
                if (toastsCaptured)
                    using (var k = Registry.CurrentUser.CreateSubKey(ToastsKey))
                    {
                        if (prevToasts == int.MinValue) k.DeleteValue("ToastEnabled", false);
                        else k.SetValue("ToastEnabled", prevToasts, RegistryValueKind.DWord);
                    }
            }
            catch (Exception ex) { ok = false; Log.Error("game-restore-toasts", ex); }
            if (ok)
            {
                try { File.Delete(RecoveryPath); }
                catch (Exception ex) { ok = false; Log.Error("game-restore-record", ex); }
            }
            return ok;
        }

        public static Dictionary<string, object> Set(Dictionary<string, object> a)
        {
            lock (gate)
            {
                if (stopping) return Info();
                SetInternal(Json.Bool(a, "on"));
                autoByUs = false;
                manualOverride = fullscreen;
            }
            return Info();
        }

        /// <summary>A manual choice lasts until the current fullscreen session ends.</summary>
        public static void Auto(bool fullscreenGame)
        {
            lock (gate)
            {
                fullscreen = fullscreenGame;
                if (!fullscreen) manualOverride = false;
                if (stopping) return;
                if (!AutoEnabled)
                {
                    if (on && autoByUs) SetInternal(false);
                    autoByUs = false;
                    return;
                }
                if (fullscreen && !on && !manualOverride) { SetInternal(true); autoByUs = true; }
                else if (!fullscreen && on && autoByUs) { SetInternal(false); autoByUs = false; }
            }
        }

        static void SetInternal(bool want)
        {
            if (want && !on)
            {
                if (File.Exists(RecoveryPath))
                {
                    LoadRecovery();
                    if (!RestorePrevious()) throw new InvalidOperationException("上次的遊戲模式設定尚未還原，請稍後再試");
                }
                var state = SystemControl.PowerState();
                prevPlan = Json.Str(state, "active");
                prevOverlay = Json.Str(state, "overlay");
                prevToasts = int.MinValue;
                toastsCaptured = false;
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(ToastsKey))
                    {
                        var v = k == null ? null : k.GetValue("ToastEnabled");
                        prevToasts = v == null ? int.MinValue : Convert.ToInt32(v);
                        toastsCaptured = true;
                    }
                }
                catch (Exception ex) { Log.Error("game-read-toasts", ex); }
                SaveRecovery(); // If this fails, nothing in Windows has been changed.
                on = true;
                if (toastsCaptured)
                {
                    try
                    {
                        using (var k = Registry.CurrentUser.CreateSubKey(ToastsKey))
                            k.SetValue("ToastEnabled", 0, RegistryValueKind.DWord);
                    }
                    catch (Exception ex) { Log.Error("game-toasts", ex); }
                }
                var plans = Json.List(state, "plans");
                bool hasHighPerf = plans.Any(p => string.Equals(Json.Str(Json.Obj(p), "id"), HighPerf, StringComparison.OrdinalIgnoreCase));
                if (prevPlan != null && hasHighPerf)
                    try { SystemControl.SetPlan(HighPerf); } catch (Exception ex) { Log.Error("game-plan", ex); }
                if (prevOverlay != null)
                    try { SystemControl.SetOverlay("performance"); } catch (Exception ex) { Log.Error("game-overlay", ex); }
            }
            else if (!want && (on || File.Exists(RecoveryPath)))
            {
                if (!on) LoadRecovery();
                on = false;
                if (!RestorePrevious()) throw new InvalidOperationException("部分遊戲模式設定未能還原，下次啟動時會再試");
            }
        }

        public static void Stop()
        {
            lock (gate)
            {
                stopping = true;
                AutoEnabled = false;
                CancelSleep();
                try { SetInternal(false); }
                catch (Exception ex) { Log.Error("game-stop", ex); }
            }
        }

        static void RestoreVolume()
        {
            double v = fadeBase;
            fadeBase = -1;
            if (v >= 0 && VolumeSet != null)
                try { VolumeSet(v); } catch (Exception ex) { Log.Error("sleep-volume", ex); }
        }

        static void CancelSleep()
        {
            sleepGeneration++;
            if (sleepTimer != null) { sleepTimer.Dispose(); sleepTimer = null; }
            if (restoreTimer != null) { restoreTimer.Dispose(); restoreTimer = null; }
            sleepAt = DateTime.MinValue;
            sleepMin = 0;
            RestoreVolume();
        }

        /// <summary>Cancel or replace a timer only after restoring its faded volume.</summary>
        public static Dictionary<string, object> SetSleep(int min)
        {
            lock (gate)
            {
                if (stopping) return Info();
                CancelSleep();
                sleepMin = Math.Max(0, Math.Min(720, min));
                if (sleepMin > 0)
                {
                    sleepAt = DateTime.Now.AddMinutes(sleepMin);
                    int generation = sleepGeneration;
                    sleepTimer = new Timer(_ => SleepTick(generation), null, 1000, 1000);
                }
            }
            return Info();
        }

        static void SleepTick(int generation)
        {
            lock (gate)
            {
                if (stopping || generation != sleepGeneration || sleepAt == DateTime.MinValue) return;
                double remain = (sleepAt - DateTime.Now).TotalSeconds;
                if (remain > 0)
                {
                    double duration = Math.Min(120, sleepMin * 60);
                    if (remain < duration)
                    {
                        if (fadeBase < 0)
                            try { fadeBase = VolumeGet != null ? VolumeGet() : 1; } catch { fadeBase = 1; }
                        try { if (VolumeSet != null) VolumeSet(Math.Max(0, fadeBase * remain / duration)); }
                        catch (Exception ex) { Log.Error("sleep-fade", ex); }
                    }
                    return;
                }
                if (sleepTimer != null) { sleepTimer.Dispose(); sleepTimer = null; }
                sleepAt = DateTime.MinValue;
                sleepMin = 0;
            }
            try { SystemControl.Power("sleep", IntPtr.Zero); }
            catch (Exception ex) { Log.Error("sleep-timer", ex); }
            lock (gate)
            {
                if (stopping || generation != sleepGeneration) return;
                restoreTimer = new Timer(_ =>
                {
                    lock (gate)
                    {
                        if (generation != sleepGeneration) return;
                        RestoreVolume();
                        if (restoreTimer != null) { restoreTimer.Dispose(); restoreTimer = null; }
                    }
                }, null, 5000, Timeout.Infinite);
            }
        }
    }
}
