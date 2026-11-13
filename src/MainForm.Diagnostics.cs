using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Media.Ocr;

namespace JellyPanel
{
    sealed partial class MainForm
    {
        static async Task<object> Probe(Task<object> task)
        {
            Observe(task);
            if (await Task.WhenAny(task, Task.Delay(3000)) != task) throw new TimeoutException("檢查逾時，請稍後再試");
            return await task;
        }
        static void Observe(Task task) { task.ContinueWith(t => { var observed = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted); }

        async Task<object> DiagnosticsState()
        {
            var s = new DiagnosticSnapshot
            {
                Version = typeof(MainForm).Assembly.GetName().Version.ToString(), Windows = Environment.OSVersion.VersionString,
                WebView = env == null ? null : env.BrowserVersionString,
                AudioReady = audio.Ready, AudioError = audio.LastError, SystemReady = sys.Running,
                MediaReady = media != null && media.Ready, MediaError = media == null ? "此系統無法啟用媒體服務" : media.LastError,
                MediaSessions = media == null ? 0 : Json.List(media.Current(), "sessions").Count,
                Sensors = sys.SensorProvider, WantFps = sys.WantFps, FpsCapturing = sys.FpsCapturing, FpsError = sys.FpsError
            };
            var remote = Remote.Get();
            s.RemoteOn = Json.Bool(remote, "on"); s.RemoteExpired = Json.Bool(remote, "expired");
            var storage = Task.Run(() =>
            {
                string path = null;
                try
                {
                    path = Path.Combine(DataFiles.ConfigDir, ".diagnostic-" + Guid.NewGuid().ToString("N"));
                    DataFiles.WriteText(path, "Jelly Panel storage probe");
                    File.Delete(path);
                    s.StorageWritable = true;
                }
                catch (Exception ex) { s.StorageError = ex.Message; }
                finally
                {
                    try { if (path != null) { if (File.Exists(path)) File.Delete(path); if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp"); } } catch { }
                }
            });
            var ocr = Task.Run(() =>
            {
                try { s.Languages = OcrEngine.AvailableRecognizerLanguages.Select(l => l.DisplayName + " (" + l.LanguageTag + ")").ToArray(); }
                catch (Exception ex) { s.OcrError = ex.Message; }
            });
            var brightnessProbe = ProbeBrightness(s);
            var audioProbe = ProbeAudio(s);
            var all = Task.WhenAll(storage, ocr, brightnessProbe, audioProbe);
            if (await Task.WhenAny(all, Task.Delay(5000)) == all) await all;
            else
            {
                if (!storage.IsCompleted) s.StorageTimedOut = true;
                if (!ocr.IsCompleted) s.OcrError = "OCR 語言檢查逾時，請稍後再試";
            }
            return DiagnosticReport.Build(s);
        }

        async Task ProbeBrightness(DiagnosticSnapshot s)
        {
            try
            {
                var result = await Probe(brightness.List());
                var list = result as IEnumerable<object>;
                s.BrightScreens = list == null ? 0 : list.Count(m => Json.Bool(Json.Obj(m), "supported"));
            }
            catch (Exception ex) { s.BrightnessError = ex.Message; }
        }

        async Task ProbeAudio(DiagnosticSnapshot s)
        {
            if (!s.AudioReady) return;
            try
            {
                var state = Json.Obj(await Probe(audio.Run(() => audio.FullState())));
                s.Outputs = Json.List(state, "render").Count;
                s.Inputs = Json.List(state, "capture").Count;
            }
            catch (Exception ex) { s.AudioReady = false; s.AudioError = ex.Message; s.AudioTimedOut = ex is TimeoutException; }
        }
    }
}
