using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace JellyPanel
{
    // PresentMon reports the target process's Present() timing, independent of monitor Hz.
    // Lifecycle methods run on the sysmon worker; callbacks only touch their own capture.
    sealed class FpsMonitor
    {
        sealed class Capture
        {
            public Process Process;
            public PresentFrameReader Reader;
            public string Session;
            public readonly StringBuilder Error = new StringBuilder();
        }
        Capture capture;
        int target;
        int reportedPid = -1;
        string reportedState;
        DateTime retryAfter;
        public volatile string LastError;
        public volatile bool Tracking;
        readonly string executable;
        public FpsMonitor() : this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "presentmon", "PresentMon.exe")) { }
        internal FpsMonitor(string executable) { this.executable = executable; }

        public Dictionary<string, object> Poll(bool enabled, int pid, string name)
        {
            if (!enabled) { Stop(); LastError = null; retryAfter = DateTime.MinValue; return Reading(-1, 0, 0, null, "disabled", "已關閉 FPS 追蹤"); }
            if (pid <= 4) { Stop(); return Reading(-1, 0, 0, null, "waiting", "等待遊戲或前景程式"); }
            if (capture != null && target != pid) Stop();
            if (capture != null && capture.Process.HasExited)
            {
                string error;
                lock (capture.Error) error = capture.Error.ToString();
                bool denied = capture.Process.ExitCode == 6 || error.IndexOf("access denied", StringComparison.OrdinalIgnoreCase) >= 0;
                LastError = denied ? "PresentMon 需要權限：請以系統管理員執行面板，或將帳號加入 Performance Log Users 後重新登入。" : "PresentMon 已停止，未取得 FPS。" + (string.IsNullOrWhiteSpace(error) ? "" : " " + error.Trim());
                Stop(); retryAfter = DateTime.UtcNow.AddSeconds(60);
            }
            if (capture == null && DateTime.UtcNow >= retryAfter)
            {
                try
                {
                    if (!File.Exists(executable)) throw new FileNotFoundException("缺少 presentmon/PresentMon.exe，請重新編譯或使用完整發行版。");
                    var c = new Capture { Reader = new PresentFrameReader(pid), Session = "JellyPanel-" + Guid.NewGuid().ToString("N") };
                    // Minecraft's observed Other-runtime path emits no frames without display ETW
                    // events. Keep those events, but calculate FPS from Present timing, not display Hz.
                    var info = new ProcessStartInfo(executable, "--process_id " + pid + " --output_stdout --v1_metrics --no_track_gpu --no_track_input --session_name " + c.Session + " --terminate_on_proc_exit")
                    { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(executable) };
                    c.Process = new Process { StartInfo = info };
                    c.Process.OutputDataReceived += (s, e) => { if (e.Data != null) c.Reader.Add(e.Data, DateTime.UtcNow); };
                    c.Process.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (c.Error) { if (c.Error.Length < 4096) c.Error.AppendLine(e.Data); } };
                    capture = c; target = pid;
                    c.Process.Start(); c.Process.BeginOutputReadLine(); c.Process.BeginErrorReadLine();
                    Tracking = true; LastError = null;
                }
                catch (Exception ex) { Stop(); LastError = ex.Message; retryAfter = DateTime.UtcNow.AddSeconds(60); Log.Error("fps-start", ex); }
            }
            if (capture == null) return Reading(-1, 0, pid, name, LastError != null && LastError.Contains("需要權限") ? "permission" : "unavailable", LastError);
            if (capture.Reader.Error != null) { LastError = capture.Reader.Error; return Reading(-1, 0, pid, name, "unsupported", LastError); }
            LastError = null;
            double frameMs;
            double fps = capture.Reader.Read(DateTime.UtcNow, out frameMs);
            return Reading(fps, frameMs, pid, name, fps > 0 ? "live" : "sampling", fps > 0 ? "PresentMon：指定程式的呈現幀率（非螢幕更新率）" : capture.Reader.Error ?? "尚未收到足夠的呈現事件；遊戲暫停、最小化或不支援時不會顯示數字。");
        }

        Dictionary<string, object> Reading(double fps, double ms, int pid, string name, string state, string detail)
        {
            if (state != reportedState || pid != reportedPid)
            {
                reportedState = state; reportedPid = pid;
                Log.Info("fps: " + state + " pid=" + pid + " name=" + name + " f=" + fps.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + detail);
            }
            return new Dictionary<string, object> { { "f", fps }, { "frameMs", ms }, { "pid", pid }, { "name", name }, { "source", "PresentMon" }, { "state", state }, { "detail", detail } };
        }

        public void Stop()
        {
            var c = capture; capture = null; target = 0; Tracking = false;
            if (c == null) return;
            try
            {
                if (!c.Process.HasExited)
                {
                    // Stop only our unique ETW session; never disturb another overlay's PresentMon.
                    using (var stop = Process.Start(new ProcessStartInfo(executable, "--session_name " + c.Session + " --terminate_existing_session --no_csv")
                    { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden }))
                    { if (!stop.WaitForExit(1000)) stop.Kill(); }
                    if (!c.Process.WaitForExit(1000)) { c.Process.Kill(); c.Process.WaitForExit(500); }
                }
            }
            catch (InvalidOperationException) { /* process did not start or already exited */ }
            catch (Exception ex)
            {
                Log.Error("fps-stop", ex);
                try { if (!c.Process.HasExited) c.Process.Kill(); } catch { }
            }
            finally { c.Process.Dispose(); }
        }
    }
}
