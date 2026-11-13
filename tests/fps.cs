using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;

namespace JellyPanel
{
    static partial class NativeTests
    {
        static void FpsSettings()
        {
            Check(BrowserPolicy.DesktopUrl("https://m.youtube.com/watch?v=123&list=456#t=10") == "https://www.youtube.com/watch?v=123&list=456#t=10", "mobile YouTube links must preserve video, playlist and fragment in desktop mode");
            foreach (var other in new[] { "https://www.youtube.com/watch?v=x", "https://m.youtube.com.evil.test/", "https://example.com/m.youtube.com", "about:blank" })
                Check(BrowserPolicy.DesktopUrl(other) == other, "desktop routing must not change unrelated addresses");
            var now = DateTime.UtcNow;
            // Exact --v1_metrics header from the pinned PresentMon 2.6.0 collector.
            var realSchema = new PresentFrameReader(42);
            realSchema.Add("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents", now);
            for (int i = 0; i < 5; i++) realSchema.Add("javaw.exe,42,0x1,Other,0,0,0," + (i * .01).ToString(CultureInfo.InvariantCulture) + ",0.1,10", now);
            double realMs;
            Check(realSchema.Read(now, out realMs) == 100 && realSchema.Error == null, "real PresentMon v1 lowercase msBetweenPresents must produce FPS for Minecraft-style Other runtime rows");
            // Captured from Minecraft with the bundled collector; only the PID is normalized.
            var captured = new PresentFrameReader(42);
            foreach (var line in File.ReadLines(Path.Combine(Log.DataDir, "presentmon-minecraft-other.csv"))) captured.Add(line, now);
            Check(captured.Read(now, out realMs) == 167.4, "real Minecraft Other-runtime frames with a zero swap-chain address must produce their measured presentation rate");
            realSchema.Add("\uFEFFprocessid, swapchainaddress ,timeinseconds,MSBETWEENPRESENTS", now);
            for (int i = 0; i < 5; i++) realSchema.Add("42,0x1," + (i * .02).ToString(CultureInfo.InvariantCulture) + ",20", now);
            Check(realSchema.Read(now, out realMs) == 50 && realSchema.Error == null, "header casing, BOM and surrounding whitespace must not hide valid frames");
            var reader = new PresentFrameReader(42);
            reader.Add("Application,ProcessID,SwapChainAddress,TimeInSeconds,MsBetweenPresents", now);
            double ms;
            Check(reader.Read(now, out ms) == -1, "FPS must remain unavailable before events arrive");
            var culture = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            try
            {
                for (int i = 0; i < 120; i++) reader.Add("\"game, \"\"DX12\"\".exe\",42,0x1," + (i / 120.0).ToString(CultureInfo.InvariantCulture) + ",8.333333", now);
                Check(reader.Read(now, out ms) == 120 && Math.Abs(ms - 8.333333) < .001, "frame timing must measure 120 FPS regardless of pipe arrival rate or locale");
                for (int i = 0; i < 30; i++) reader.Add("overlay,42,0x2," + (i / 30.0).ToString(CultureInfo.InvariantCulture) + ",33.33333", now);
                Check(reader.Read(now, out ms) == 120, "multiple swap chains must not be added together");
                for (int i = 0; i < 300; i++) reader.Add("other,99,0x3,1,1", now);
                Check(reader.Read(now, out ms) == 120, "events from another process must not change target FPS");
                foreach (var bad in new[] { "NaN", "Infinity", "0", "-1", "60001" }) reader.Add("game,42,0x1,1," + bad, now);
                reader.Add("\"malformed,42,0x1,1,1", now);
                Check(reader.Read(now, out ms) == 120, "invalid, nonfinite and malformed CSV samples must be ignored");
                Check(reader.Read(now.AddSeconds(4), out ms) == -1, "stale samples must not masquerade as live FPS");
                // New swap chain after the old stream stops: discard old frames in event time.
                for (int i = 0; i < 30; i++) reader.Add("game,42,0x4," + (10 + i / 30.0).ToString(CultureInfo.InvariantCulture) + ",33.333333", now.AddSeconds(10));
                Check(reader.Read(now.AddSeconds(10), out ms) == 30, "new swap chain and changed frame rate must replace stale values");
                reader.Add("MsBetweenPresents,SwapChainAddress,ProcessID,TimeInSeconds", now);
                for (int i = 0; i < 4; i++) reader.Add("20,0x5,42," + (i * .02).ToString(CultureInfo.InvariantCulture), now);
                Check(reader.Read(now, out ms) == 50, "column ordering must not affect FPS");
                reader.Add("Application,ProcessID,TimeInSeconds", now);
                Check(reader.Read(now, out ms) == -1 && reader.Error != null, "unsupported schema must clear FPS and report a reason");
            }
            finally { Thread.CurrentThread.CurrentCulture = culture; }

            var monitor = new FpsMonitor(Path.Combine(Log.DataDir, "pm-live.exe"));
            try
            {
                var sample = monitor.Poll(false, 42, "game.exe");
                Check(Json.Str(sample, "state") == "disabled" && !monitor.Tracking, "disabled FPS must not launch a collector");
                sample = monitor.Poll(true, 0, null);
                Check(Json.Str(sample, "state") == "waiting" && Json.Num(sample, "f") == -1, "no target must not fabricate a refresh-rate FPS");
                for (int i = 0; i < 60; i++)
                {
                    sample = monitor.Poll(true, 42, "game.exe");
                    if (Json.Str(sample, "state") == "live") break;
                    Thread.Sleep(50);
                }
                Check(Json.Num(sample, "f") == 100 && Json.Num(sample, "pid") == 42 && Json.Str(sample, "source") == "PresentMon", "collector integration must consume Present timing rather than stdout frequency");
                var capture = typeof(FpsMonitor).GetField("capture", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(monitor);
                var process = (Process)capture.GetType().GetField("Process").GetValue(capture);
                int child = process.Id;
                sample = monitor.Poll(false, 42, "game.exe");
                bool stopped = false;
                try { using (var check = Process.GetProcessById(child)) stopped = check.HasExited; } catch (ArgumentException) { stopped = true; }
                Check(stopped && !monitor.Tracking && Json.Num(sample, "f") == -1, "disabling must release the owned collector and clear FPS");
            }
            finally { monitor.Stop(); }
            var denied = new FpsMonitor(Path.Combine(Log.DataDir, "pm-denied.exe"));
            try
            {
                var sample = denied.Poll(true, 42, "game.exe");
                for (int i = 0; i < 60 && Json.Str(sample, "state") != "permission"; i++) { Thread.Sleep(50); sample = denied.Poll(true, 42, "game.exe"); }
                Check(Json.Str(sample, "state") == "permission" && Json.Num(sample, "f") == -1 && !denied.Tracking, "ETW access denial must display a permission state instead of Hz");
                Check(Json.Str(denied.Poll(true, 42, "game.exe"), "state") == "permission" && !denied.Tracking, "access denial must back off instead of respawning every sample");
            }
            finally { denied.Stop(); }
            var missing = new FpsMonitor(Path.Combine(Log.DataDir, "missing.exe"));
            Check(Json.Str(missing.Poll(true, 42, "game.exe"), "state") == "unavailable" && missing.LastError.Contains("缺少"), "missing dependencies must be explicit");
            missing.Stop();
        }
    }
}
