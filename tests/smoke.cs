using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Drawing.Imaging;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;

namespace JellyPanel
{
    // Compile the real host without Program.cs so all test data, caches and logs are temporary.
    static class Program { public static bool AutoStarted = false; public static bool RestartRequested; }
    static class Log
    {
        public static string Root;
        public static string DataDir { get { var dir = Path.Combine(Root, "local"); Directory.CreateDirectory(dir); return dir; } }
        public static void Info(string message) { }
        public static void Error(string where, Exception ex) { Console.Error.WriteLine(where + ": " + ex.Message); }
    }

    static partial class SmokeTests
    {
        static Exception failure;
        static readonly BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        static async Task WaitScript(WebView2 web, string expression, string label)
        {
            for (int i = 0; i < 180; i++)
            {
                if (await web.CoreWebView2.ExecuteScriptAsync(expression) == "true") return;
                await Task.Delay(100);
            }
            throw new Exception(label + " did not complete");
        }

        static async Task MaintenanceChecks(MainForm form, WebView2 web, bool restore)
        {
            await web.CoreWebView2.ExecuteScriptAsync("(async()=>{await(await import('./js/pages/settings.js')).openSettings();[...document.querySelectorAll('button')].find(b=>b.textContent==='檢查功能與裝置').click()})()");
            await WaitScript(web, "document.querySelectorAll('.diagnostic-row').length===10", "diagnostic screen");
            await Task.Delay(600);
            using (var image = File.Create(Path.Combine(Log.Root, "diagnostics.png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
            await web.CoreWebView2.ExecuteScriptAsync("[...document.querySelectorAll('.sheet-head button')].pop().click()");
            await Task.Delay(220);
            await web.CoreWebView2.ExecuteScriptAsync("[...document.querySelectorAll('.sheet-head button')].pop().click()");
            await Task.Delay(220);

            var settings = (Store)typeof(MainForm).GetField("store", Instance).GetValue(form);
            var source = settings.All(); source["theme"] = "milk";
            var notes = new List<object> { new Dictionary<string, object> { { "id", "restored-note" }, { "text", "restored note" } } };
            string drawing;
            using (var bitmap = new Bitmap(4, 4))
            using (var graphics = Graphics.FromImage(bitmap))
            using (var stream = new MemoryStream())
            {
                graphics.Clear(Color.CornflowerBlue); bitmap.Save(stream, ImageFormat.Png);
                drawing = Convert.ToBase64String(stream.ToArray());
            }
            var file = Path.Combine(Log.Root, "smoke.jellybackup.json");
            DataFiles.WriteText(file, BackupPackage.Create(source, notes, drawing));
            var package = BackupPackage.Read(file);
            var token = Guid.NewGuid().ToString("N");
            typeof(MainForm).GetField("pendingBackup", Instance).SetValue(form, package);
            typeof(MainForm).GetField("backupToken", Instance).SetValue(form, token);
            var preview = package.Preview(); preview["token"] = token; preview["name"] = Path.GetFileName(file);
            await web.CoreWebView2.ExecuteScriptAsync("(async()=>{(await import('./js/ui/backup.js')).previewRestore(" + Json.Serialize(preview) + ")})()");
            await WaitScript(web, "document.querySelectorAll('.restore-choice input').length===4", "restore preview");
            if (settings.GetString("theme", "jelly") == "milk") throw new Exception("preview applied settings without confirmation");
            if (await web.CoreWebView2.ExecuteScriptAsync("[...document.querySelectorAll('.sheet')].pop().textContent.includes('null')") == "true") throw new Exception("optional preview content rendered a null label");
            await Task.Delay(600);
            using (var image = File.Create(Path.Combine(Log.Root, "restore-preview.png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
            if (restore)
            {
                await web.CoreWebView2.ExecuteScriptAsync("[...document.querySelectorAll('button')].find(b=>b.textContent==='還原並重新開啟').click()");
            }
            else
            {
                await web.CoreWebView2.ExecuteScriptAsync("[...document.querySelectorAll('button')].find(b=>b.textContent==='取消').click()");
                await Task.Delay(250);
                if (typeof(MainForm).GetField("pendingBackup", Instance).GetValue(form) != null) throw new Exception("cancel did not release the prepared backup");
            }
        }
        static async Task DockTouch(WebView2 web, double x0, double y0, double x1, double y1)
        {
            var c = web.CoreWebView2;
            int steps = x0 == x1 && y0 == y1 ? 1 : 8;
            for (int i = 0; i <= steps; i++)
            {
                var point = new Dictionary<string, object> { { "x", x0 + (x1 - x0) * i / steps }, { "y", y0 + (y1 - y0) * i / steps }, { "id", 1 } };
                await c.CallDevToolsProtocolMethodAsync("Input.dispatchTouchEvent", Json.Serialize(new Dictionary<string, object> {
                    { "type", i == 0 ? "touchStart" : "touchMove" }, { "touchPoints", new object[] { point } }
                }));
                await Task.Delay(20);
            }
            await c.CallDevToolsProtocolMethodAsync("Input.dispatchTouchEvent", "{\"type\":\"touchEnd\",\"touchPoints\":[]}");
        }

        static async Task DockChecks(WebView2 web)
        {
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", "{\"width\":1280,\"height\":800,\"deviceScaleFactor\":1,\"mobile\":false}");
            await web.CoreWebView2.ExecuteScriptAsync("(async()=>{await(await import('./js/core/router.js')).go('home')})()");
            await WaitScript(web, "document.querySelector('.dock-item.active')?.dataset.page==='home'", "dock home");
            var points = Json.Obj(Json.Parse(await web.CoreWebView2.ExecuteScriptAsync(@"(() => {
                const a=document.querySelector('.dock-item[data-page=home]').getBoundingClientRect();
                const b=document.querySelector('.dock-item[data-page=draw]').getBoundingClientRect();
                return {x:a.x+a.width/2,y0:a.y+a.height/2,y1:b.y+b.height/2};
            })()")));
            await DockTouch(web, Json.Num(points, "x"), Json.Num(points, "y0"), Json.Num(points, "x"), Json.Num(points, "y1"));
            await WaitScript(web, "document.querySelector('.page.on[data-page=draw]')!==null && document.querySelector('.dock-item.active')?.dataset.page==='draw'", "touch slide from home to draw");
            // A real Chromium gesture, rather than dispatchEvent: catches touch-action panning/cancellation.
            var gap = Json.Obj(Json.Parse(await web.CoreWebView2.ExecuteScriptAsync(@"(() => {
                const rail=document.querySelector('.dock-rail').getBoundingClientRect();
                const a=document.querySelector('.dock-item[data-page=monitor]').getBoundingClientRect();
                const b=document.querySelector('.dock-item[data-page=media]').getBoundingClientRect();
                return {x:rail.left+3,y:a.bottom+(b.top-a.bottom)*.2};
            })()")));
            await DockTouch(web, Json.Num(gap, "x"), Json.Num(gap, "y"), Json.Num(gap, "x"), Json.Num(gap, "y"));
            await WaitScript(web, "document.querySelector('.dock-item.active')?.dataset.page==='monitor'", "dock gap tap");
            for (int i = 0; i < 6; i++)
            {
                string id = i % 2 == 0 ? "home" : "draw";
                double y = Json.Num(points, i % 2 == 0 ? "y0" : "y1");
                await DockTouch(web, Json.Num(points, "x"), y, Json.Num(points, "x"), y);
                await WaitScript(web, "document.querySelector('.dock-item.active')?.dataset.page==='" + id + "'", "repeated dock touch " + id);
            }
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride", "{}");
            Console.WriteLine("Dock touch passed: Chromium drag, gap/padding hit target, and six alternating taps with a retained secondary WebView2.");
        }

        static async Task FpsChecks(MainForm form, WebView2 web)
        {
            var monitor = new FpsMonitor();
            try
            {
                // Exercise the real pinned CLI against this helper only; never request elevation.
                var result = monitor.Poll(true, System.Diagnostics.Process.GetCurrentProcess().Id, "SmokeTests.exe");
                await Task.Delay(700);
                result = monitor.Poll(true, System.Diagnostics.Process.GetCurrentProcess().Id, "SmokeTests.exe");
                if (Json.Str(result, "state") == "unavailable") throw new Exception("PresentMon probe failed: " + Json.Str(result, "detail"));
                Console.WriteLine("Real PresentMon probe: " + Json.Str(result, "state"));
            }
            finally { monitor.Stop(); }
            // Hold background feeds while applying deterministic UI fixtures.
            var sys = (SysMonitor)typeof(MainForm).GetField("sys", Instance).GetValue(form);
            var statsHandler = sys.OnStats; var fpsHandler = sys.OnFps;
            sys.OnStats = null; sys.OnFps = null;
            try
            {
            await Task.Delay(200);
            await web.CoreWebView2.ExecuteScriptAsync(@"(async()=>{
                const {live}=await import('./js/core/live.js');
                await(await import('./js/core/router.js')).go('home');
                live.stats.hz=144; live.stats.display='螢幕 2'; live.fps=-1;
                live.fpsInfo={source:'PresentMon',state:'permission',detail:'test permission denied'};
            })()");
            typeof(MainForm).GetMethod("PostEvent", Instance).Invoke(form, new object[] { "fps", new Dictionary<string, object> { { "source", "PresentMon" }, { "state", "permission" }, { "f", -1 }, { "detail", "test permission denied" } } });
            await WaitScript(web, "document.querySelector('.clock-fps').textContent.includes('需要權限') && document.querySelector('.clock-fps b').textContent==='—' && document.querySelector('.clock-fps small').textContent==='螢幕 2 · 144 Hz'", "separate unavailable FPS and target monitor refresh rate");
            using (var image = File.Create(Path.Combine(Log.Root, "fps-permission.png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
            typeof(MainForm).GetMethod("PostEvent", Instance).Invoke(form, new object[] { "fps", new Dictionary<string, object> { { "source", "PresentMon" }, { "state", "live" }, { "f", 83 }, { "name", "game.exe" }, { "detail", "fixture: 83 FPS" } } });
            await WaitScript(web, "document.querySelector('.clock-fps b').textContent==='83' && document.querySelector('.clock-fps').textContent.includes('程式 FPS')", "live process FPS distinct from Hz");
            using (var image = File.Create(Path.Combine(Log.Root, "fps-live-fixture.png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
            await web.CoreWebView2.ExecuteScriptAsync("(async()=>{const {live}=await import('./js/core/live.js');live.fps=-1;live.fpsInfo={state:'disabled'}})()");
            }
            finally { sys.OnStats = statsHandler; sys.OnFps = fpsHandler; }
        }

        static async Task BrowserChecks(MainForm form)
        {
            var ensure = typeof(MainForm).GetMethod("EnsureYt", Instance);
            var ytField = typeof(MainForm).GetField("yt", Instance);
            var store = (Store)typeof(MainForm).GetField("store", Instance).GetValue(form);
            var napLater = typeof(MainForm).GetMethod("NapYtLater", Instance);
            var napNow = typeof(MainForm).GetMethod("NapYtNow", Instance);
            var mediaField = typeof(MainForm).GetField("media", Instance);
            var actualMedia = mediaField.GetValue(form);
            var firstInit = (Task)ensure.Invoke(form, null);
            var secondInit = (Task)ensure.Invoke(form, null);
            if (!firstInit.IsCompleted && secondInit.IsCompleted) throw new Exception("concurrent browser initialization returned before readiness");
            await Task.WhenAll(firstInit, secondInit);
            var browser = (WebView2)ytField.GetValue(form);
            if (Directory.Exists(Path.Combine(Log.DataDir, "Extensions", AmbientSettings.ExtensionId)))
            {
                var ambient = Json.Obj(typeof(MainForm).GetField("ambientState", Instance).GetValue(form));
                if (Json.Str(ambient, "state") != "ready") throw new Exception("Ambient installation/import failed: " + Json.Str(ambient, "error"));
                var expected = AmbientSettings.Read(Path.Combine(Log.DataDir, "Extensions", AmbientSettings.ExtensionId, "brave-settings.json"));
                if (Json.Num(ambient, "settings") != expected.Expected.Count) throw new Exception("Ambient did not verify every supplied setting");
                Console.WriteLine("Ambient enabled; all " + expected.Expected.Count + " Brave settings imported and verified.");
            }
            browser.CoreWebView2.NavigateToString("<!doctype html><input id='draft' value='retained form'>");
            bool ready = false;
            for (int i = 0; i < 100; i++)
            {
                if (await browser.CoreWebView2.ExecuteScriptAsync("!!document.getElementById('draft')") == "true") { ready = true; break; }
                await Task.Delay(50);
            }
            if (!ready) throw new Exception("offline browser form did not load");
            store.Set("browser.keepAlive", true);
            napLater.Invoke(form, null); await (Task)napNow.Invoke(form, null);
            if (!ReferenceEquals(browser, ytField.GetValue(form))) throw new Exception("retained browser page was destroyed");
            if (Json.Parse(await browser.CoreWebView2.ExecuteScriptAsync("document.getElementById('draft').value")) as string != "retained form") throw new Exception("retained form state changed");
            await BrowserLayoutChecks(form, browser);
            await BrowserTabChecks(form, browser);
            await BrowserStorageChecks(form, browser);
            await VideoKeyboardChecks(browser);
            await BrowserIdleMediaChecks(form, browser);
            await AmbientBeforeRelease(form, browser);
            const string address = "https://127.0.0.1:1/"; // Offline sentinel; no external website is opened.
            browser.CoreWebView2.Navigate(address);
            for (int i = 0; i < 100 && browser.CoreWebView2.Source != address; i++) await Task.Delay(50);
            await WaitScript(browser, "!document.querySelector('video')", "offline navigation leaving the online video");
            for (int i = 0; i < 50 && browser.CoreWebView2.IsDocumentPlayingAudio; i++) await Task.Delay(50);
            mediaField.SetValue(form, null); // Other applications' WebView2 media must not affect this offline policy test.
            try
            {
                store.Set("browser.keepAlive", false);
                napLater.Invoke(form, null); await (Task)napNow.Invoke(form, null);
                if (ytField.GetValue(form) != null) throw new Exception("idle browser was not released after opting out of retention");
                if (store.GetString("browser.lastUrl", "") != address) throw new Exception("last browser URL was not retained");
                await (Task)ensure.Invoke(form, null);
                browser = (WebView2)ytField.GetValue(form);
                for (int i = 0; i < 100 && browser.CoreWebView2.Source != address; i++) await Task.Delay(50);
                if (browser.CoreWebView2.Source != address) throw new Exception("rebuilt browser did not restore its last URL");
                await AmbientAfterRelease(form, browser);
            }
            finally { mediaField.SetValue(form, actualMedia); }
        }
        const string Exercise = @"(async () => {
  const pause = ms => new Promise(r => setTimeout(r,ms));
  const store = (await import('./js/core/store.js')).store;
  const router = await import('./js/core/router.js');
  let note;
  for(let i=0;i<150;i++){note=document.querySelector('.note-area');if(note&&!note.disabled)break;await pause(100)}
  if(!note||note.disabled)throw Error('notes did not load');
  note.value='smoke final note';note.dispatchEvent(new Event('input',{bubbles:true}));
  await router.go('draw');
  const canvas=document.querySelector('.draw-canvas');
  let painted=false;
  for(let i=0;i<100;i++){
    const r=canvas.getBoundingClientRect();
    const data={isPrimary:true,pointerId:1,clientX:r.left+r.width/2,clientY:r.top+r.height/2,bubbles:true};
    canvas.dispatchEvent(new PointerEvent('pointerdown',data));canvas.dispatchEvent(new PointerEvent('pointerup',data));
    const pixel=canvas.getContext('2d').getImageData(Math.floor(canvas.width/2),Math.floor(canvas.height/2),1,1).data;
    if(pixel[3]===255&&(pixel[0]!==255||pixel[1]!==255||pixel[2]!==255)){painted=true;break}
    await pause(100);
  }
  if(!painted)throw Error('drawing input was not applied');
  const bitmap=canvas.toDataURL(), width=canvas.width, height=canvas.height;
  await router.go('home');await pause(300);await router.go('draw');await pause(300);
  const page=canvas.closest('.page');page.style.width='300px';page.style.height='250px';
  await pause(200);
  if(canvas.width!==width||canvas.height!==height||canvas.toDataURL()!==bitmap)throw Error('drawing changed after hiding/resizing: '+width+'x'+height+' -> '+canvas.width+'x'+canvas.height+', PNG lengths '+bitmap.length+' -> '+canvas.toDataURL().length);
  store.set('smoke.final','saved at close');
  note.value='smoke final note';note.dispatchEvent(new Event('input',{bubbles:true}));
  document.documentElement.dataset.smoke='passed';
})().catch(e=>{document.documentElement.dataset.smoke='failed: '+e.message});";

        [STAThread]
        static int Main(string[] args)
        {
            Log.Root = args[0];
            bool restoring = args.Length > 1 && args[1] == "restore";
            bool arcadeOnly = args.Length > 1 && args[1] == "arcade";
            bool diskAudit = args.Length > 1 && args[1] == "disk-audit";
            bool keyboardFocus = args.Length > 1 && args[1] == "keyboard-focus";
            var config = Path.Combine(Log.Root, "config");
            Directory.CreateDirectory(config);
            typeof(DataFiles).GetField("configDir", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, config);
            DataFiles.WriteText(Path.Combine(config, "settings.json"), Json.Serialize(new Dictionary<string, object>
            {
                { "game.auto", false }, { "monitor.fps", false }, { "sound", false }, { "standby.min", 0 },
                { "browser.lastUrl", "https://127.0.0.1:1/" },
                { "win.noactivate", true }, { "win.mode", "window" }, { "win.topmost", false },
                { "weather.cache", new Dictionary<string,object>{{"at",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()},{"t",20},{"c",0},{"city",""}} }
            }));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form = new MainForm { Opacity = keyboardFocus ? 1 : 0, ShowInTaskbar = keyboardFocus };
            Application.ThreadException += (s, e) => { failure = e.Exception; form.Dispose(); };
            // The full normal run includes the music/arcade viewport captures; the focused run is shorter.
            var watchdog = new Timer { Interval = Environment.GetEnvironmentVariable("JELLY_TEST_ONLINE_YOUTUBE") == "1" ? 115000 : arcadeOnly ? 45000 : 100000 };
            watchdog.Tick += (s, e) => { failure = new TimeoutException("WebView2 smoke test timed out"); form.Dispose(); };
            watchdog.Start();
            form.Shown += async (s, e) =>
            {
                try
                {
                    var web = (WebView2)typeof(MainForm).GetField("web", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                    for (int i = 0; i < 200 && web.CoreWebView2 == null; i++) await Task.Delay(100);
                    if (web.CoreWebView2 == null) throw new Exception("WebView2 did not initialize");
                    bool ready = false;
                    for (int i = 0; i < 200; i++)
                    {
                        if (await web.CoreWebView2.ExecuteScriptAsync("!!document.querySelector('.page.on')") == "true") { ready = true; break; }
                        await Task.Delay(100);
                    }
                    if (!ready) throw new Exception("UI did not boot");
                    if (diskAudit) { await DiskAudit(form, web); form.Close(); return; }
                    if (keyboardFocus) { await NativeKeyboardChecks(form, web); form.Close(); return; }
                    if (arcadeOnly) { await ArcadeUiChecks(web); form.Close(); return; }
                    await web.CoreWebView2.ExecuteScriptAsync(Exercise);
                    string status = "";
                    for (int i = 0; i < 200; i++)
                    {
                        status = Json.Parse(await web.CoreWebView2.ExecuteScriptAsync("document.documentElement.dataset.smoke || ''")) as string;
                        if (!string.IsNullOrEmpty(status)) break;
                        await Task.Delay(100);
                    }
                    if (status != "passed") throw new Exception(status.Length == 0 ? "UI exercise did not finish" : status);
                    await BrowserChecks(form);
                    await DockChecks(web);
                    await FpsChecks(form, web);
                    if (!restoring) { await HomeChecks(form, web); await DiskUiChecks(form, web); await RemoteUiChecks(form); await MusicUiChecks(form); await ArcadeUiChecks(web); }
                    await MaintenanceChecks(form, web, restoring);
                    if (!restoring) form.Close(); // The restore branch closes itself without flushing stale buffers.
                }
                catch (Exception ex) { failure = ex; form.Dispose(); }
            };
            Application.Run(form);
            watchdog.Dispose();
            if (failure != null) { Console.Error.WriteLine(failure); return 1; }
            if (diskAudit || keyboardFocus) return 0;
            if (arcadeOnly) { Console.WriteLine("Visual checks: " + Log.Root); return 0; }
            try
            {
                var saved = Json.Obj(Json.Parse(File.ReadAllText(Path.Combine(config, "settings.json"))));
                if (Json.Str(saved, "smoke.final") != "saved at close") throw new Exception("last settings edit was not saved");
                if (Json.Str(Json.Obj(NotesStore.List()[0]), "text") != (restoring ? "restored note" : "smoke final note")) throw new Exception("note contents did not survive closing");
                using (var image = new Bitmap(Path.Combine(config, "doodle.png")))
                {
                    var pixel = image.GetPixel(image.Width / 2, image.Height / 2);
                    if (pixel.R == 255 && pixel.G == 255 && pixel.B == 255) throw new Exception("drawing was not saved");
                    if (restoring && (image.Width != 4 || pixel.ToArgb() != Color.CornflowerBlue.ToArgb())) throw new Exception("old UI overwrote the restored drawing");
                }
                if (File.Exists(Path.Combine(Log.DataDir, "game-recovery.json"))) throw new Exception("smoke test unexpectedly enabled game mode");
                var media = (MediaService)typeof(MainForm).GetField("media", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                if (media != null)
                {
                    var worker = (System.Threading.Thread)typeof(MediaService).GetField("worker", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(media);
                    var artwork = (ArtworkCache)typeof(MediaService).GetField("artwork", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(media);
                    if (worker.IsAlive || artwork.ImageCount != 0 || artwork.TrackCount != 0) throw new Exception("media resources were not released on exit");
                }
                if (restoring && (!Program.RestartRequested || Json.Str(saved, "theme") != "milk")) throw new Exception("restore did not preserve settings or request restart");
                Console.WriteLine("WebView2 " + (restoring ? "restore" : "normal-close") + " smoke passed: real UI, dock touch gestures, persistence, browser state, diagnostics, backup preview, and cleanup.");
                Console.WriteLine("Visual checks: " + Log.Root);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
