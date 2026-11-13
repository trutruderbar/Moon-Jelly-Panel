using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    // Compile the real host without Program.cs so all test data, caches and logs are temporary.
    static class Program { public static bool AutoStarted = false; }
    static class Log
    {
        public static string Root;
        public static string DataDir { get { var dir = Path.Combine(Root, "local"); Directory.CreateDirectory(dir); return dir; } }
        public static void Info(string message) { }
        public static void Error(string where, Exception ex) { Console.Error.WriteLine(where + ": " + ex.Message); }
    }

    static class SmokeTests
    {
        static Exception failure;
        static readonly BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        static async Task BrowserChecks(MainForm form)
        {
            var ensure = typeof(MainForm).GetMethod("EnsureYt", Instance);
            var ytField = typeof(MainForm).GetField("yt", Instance);
            var store = (Store)typeof(MainForm).GetField("store", Instance).GetValue(form);
            var napLater = typeof(MainForm).GetMethod("NapYtLater", Instance);
            var napNow = typeof(MainForm).GetMethod("NapYtNow", Instance);
            var mediaField = typeof(MainForm).GetField("media", Instance);
            var actualMedia = mediaField.GetValue(form);
            await (Task)ensure.Invoke(form, null);
            var browser = (WebView2)ytField.GetValue(form);
            browser.CoreWebView2.NavigateToString("<!doctype html><input id='draft' value='retained form'>");
            bool ready = false;
            for (int i = 0; i < 100; i++)
            {
                if (await browser.CoreWebView2.ExecuteScriptAsync("!!document.getElementById('draft')") == "true") { ready = true; break; }
                await Task.Delay(50);
            }
            if (!ready) throw new Exception("offline browser form did not load");
            store.Set("browser.keepAlive", true);
            napLater.Invoke(form, null); napNow.Invoke(form, null);
            if (!ReferenceEquals(browser, ytField.GetValue(form))) throw new Exception("retained browser page was destroyed");
            if (Json.Parse(await browser.CoreWebView2.ExecuteScriptAsync("document.getElementById('draft').value")) as string != "retained form") throw new Exception("retained form state changed");
            const string address = "https://127.0.0.1:1/"; // Offline sentinel; no external website is opened.
            browser.CoreWebView2.Navigate(address);
            for (int i = 0; i < 100 && browser.CoreWebView2.Source != address; i++) await Task.Delay(50);
            mediaField.SetValue(form, null); // Other applications' WebView2 media must not affect this offline policy test.
            try
            {
                store.Set("browser.keepAlive", false);
                napLater.Invoke(form, null); napNow.Invoke(form, null);
                if (ytField.GetValue(form) != null) throw new Exception("idle browser was not released after opting out of retention");
                if (store.GetString("browser.lastUrl", "") != address) throw new Exception("last browser URL was not retained");
                await (Task)ensure.Invoke(form, null);
                browser = (WebView2)ytField.GetValue(form);
                for (int i = 0; i < 100 && browser.CoreWebView2.Source != address; i++) await Task.Delay(50);
                if (browser.CoreWebView2.Source != address) throw new Exception("rebuilt browser did not restore its last URL");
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
            var form = new MainForm { Opacity = 0, ShowInTaskbar = false };
            Application.ThreadException += (s, e) => { failure = e.Exception; form.Dispose(); };
            var watchdog = new Timer { Interval = 45000 };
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
                    form.Close(); // Exercise the real native -> UI flush -> native acknowledgement handshake.
                }
                catch (Exception ex) { failure = ex; form.Dispose(); }
            };
            Application.Run(form);
            watchdog.Dispose();
            if (failure != null) { Console.Error.WriteLine(failure); return 1; }
            try
            {
                var saved = Json.Obj(Json.Parse(File.ReadAllText(Path.Combine(config, "settings.json"))));
                if (Json.Str(saved, "smoke.final") != "saved at close") throw new Exception("last settings edit was not saved");
                if (Json.Str(Json.Obj(NotesStore.List()[0]), "text") != "smoke final note") throw new Exception("last note edit was not saved");
                using (var image = new Bitmap(Path.Combine(config, "doodle.png")))
                {
                    var pixel = image.GetPixel(image.Width / 2, image.Height / 2);
                    if (pixel.R == 255 && pixel.G == 255 && pixel.B == 255) throw new Exception("drawing was not saved");
                }
                if (File.Exists(Path.Combine(Log.DataDir, "game-recovery.json"))) throw new Exception("smoke test unexpectedly enabled game mode");
                var media = (MediaService)typeof(MainForm).GetField("media", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                if (media != null)
                {
                    var worker = (System.Threading.Thread)typeof(MediaService).GetField("worker", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(media);
                    var artwork = (ArtworkCache)typeof(MediaService).GetField("artwork", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(media);
                    if (worker.IsAlive || artwork.ImageCount != 0 || artwork.TrackCount != 0) throw new Exception("media resources were not released on exit");
                }
                Console.WriteLine("WebView2 smoke passed: canvas preservation, close-time saves, browser retention/URL restoration, and media cleanup.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
