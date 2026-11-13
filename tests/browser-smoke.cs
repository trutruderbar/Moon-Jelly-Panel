using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    static partial class SmokeTests
    {
        static async Task OnlineYouTubeProbe(WebView2 browser)
        {
            if (Environment.GetEnvironmentVariable("JELLY_TEST_ONLINE_YOUTUBE") != "1" || !Log.Root.EndsWith("normal")) return;
            var c = browser.CoreWebView2;
            EventHandler<CoreWebView2WebResourceResponseReceivedEventArgs> captionResponse = async (s, e) =>
            {
                if (!e.Request.Uri.Contains("/api/timedtext")) return;
                try
                {
                    using (var stream = await e.Response.GetContentAsync())
                    {
                        var bytes = new byte[1024]; int count = stream == null ? 0 : await stream.ReadAsync(bytes, 0, bytes.Length);
                        Console.WriteLine("YouTube caption response: HTTP " + e.Response.StatusCode + ", first chunk bytes=" + count);
                    }
                }
                catch (Exception ex) { Console.WriteLine("YouTube caption response check: " + ex.Message); }
            };
            c.WebResourceResponseReceived += captionResponse;
            await c.AddScriptToExecuteOnDocumentCreatedAsync("(()=>{const play=HTMLMediaElement.prototype.play;HTMLMediaElement.prototype.play=function(){this.muted=true;return play.apply(this,arguments)}})()");
            c.Navigate("https://www.youtube.com/watch?v=jNQXAC9IVRw&cc_load_policy=1");
            for (int i = 0; i < 120; i++)
            {
                if (await c.ExecuteScriptAsync("!!document.querySelector('video') || !!document.querySelector('.yt-playability-error-supported-renderers')") == "true") break;
                await Task.Delay(100);
            }
            await c.ExecuteScriptAsync("(()=>{const v=document.querySelector('video');if(v){v.muted=true;v.play().catch(()=>{})}const cc=document.querySelector('.ytp-subtitles-button');if(cc&&cc.getAttribute('aria-pressed')!=='true')cc.click()})()");
            for (int i = 0; i < 100; i++)
            {
                if (await c.ExecuteScriptAsync("!!document.querySelector('.ytp-caption-window-container')?.textContent?.trim()") == "true") break;
                await Task.Delay(100);
            }
            Console.WriteLine("Online YouTube probe: " + await c.ExecuteScriptAsync(@"(() => ({
                url:location.href, desktop:!navigator.userAgent.includes('Android'), video:!!document.querySelector('video'),
                cc:document.querySelector('.ytp-subtitles-button')?.getAttribute('aria-pressed'),
                captions:document.querySelector('.ytp-caption-window-container')?.textContent?.slice(0,200),
                time:document.querySelector('video')?.currentTime, paused:document.querySelector('video')?.paused,
                ready:document.querySelector('video')?.readyState,
                tracks:document.getElementById('movie_player')?.getOption?.('captions','tracklist'),
                selected:document.getElementById('movie_player')?.getOption?.('captions','track'),
                available:window.ytInitialPlayerResponse?.captions?.playerCaptionsTracklistRenderer?.captionTracks?.map(t=>t.languageCode),
                error:document.querySelector('.yt-playability-error-supported-renderers')?.textContent?.slice(0,160)
            }))()"));
            if (await c.ExecuteScriptAsync("!!document.querySelector('.ytp-caption-window-container')?.textContent?.trim()") != "true") throw new Exception("online YouTube captions were not rendered before the deadline");
            if (Directory.Exists(Path.Combine(Log.DataDir, "Extensions", AmbientSettings.ExtensionId)))
            {
                await WaitScript(browser, "!!document.querySelector('.ambientlight') && document.documentElement.hasAttribute('data-ambientlight-enabled')", "Ambient light initialized on the real YouTube player");
                Console.WriteLine("Online Ambient light probe: " + await c.ExecuteScriptAsync("JSON.stringify({enabled:document.documentElement.hasAttribute('data-ambientlight-enabled'),canvases:[...document.querySelectorAll('.ambientlight canvas')].map(c=>({width:c.width,height:c.height})),settingsButton:!!document.querySelector('.ytp-ambientlight-settings-button')})"));
            }
            using (var image = File.Create(Path.Combine(Log.Root, "youtube-online-captions.png"))) await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
            await c.ExecuteScriptAsync("document.querySelectorAll('video').forEach(v=>v.pause());document.getElementById('movie_player').focus()");
            double before = Convert.ToDouble(Json.Parse(await c.ExecuteScriptAsync("document.querySelector('video').currentTime")));
            await VideoKey(browser, "ArrowRight", "ArrowRight", 39);
            await WaitScript(browser, "Math.abs(document.querySelector('video').currentTime-" + (before + 5).ToString(System.Globalization.CultureInfo.InvariantCulture) + ")<.8", "YouTube native forward seek exactly once");
            await VideoKey(browser, "ArrowLeft", "ArrowLeft", 37);
            await WaitScript(browser, "Math.abs(document.querySelector('video').currentTime-" + before.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")<.8", "YouTube native backward seek exactly once");
            Console.WriteLine("Online YouTube keyboard passed: native arrow keys seek five seconds without duplicate fallback handling.");
            c.WebResourceResponseReceived -= captionResponse;
        }

        const string BrowserFixture = @"<!doctype html><html><head><meta name='viewport' content='width=device-width,initial-scale=1'><style>
            body{margin:0;font:18px sans-serif;background:#eee;color:#111} #movie_player{position:relative;width:60%;height:150px;background:#222;color:white}
            #movie_player:fullscreen{width:100%;height:100%;background:#222}
            .ytp-caption-window-container{display:none;position:absolute;bottom:20px;left:20px;font-size:24px;background:#000;color:white}
            ytd-backstage-image-renderer{display:block;width:500px} img{width:500px;height:2000px;background:linear-gradient(#e8a,#aef)}
            #comments{position:fixed;right:10px;top:30px;width:200px;height:200px;overflow:auto;background:#cef} #comments div{height:2000px}
            #feed{height:6000px;background:linear-gradient(#fff,#fae)}
        </style></head><body id='jelly-fixture'>
            <div id='movie_player' class='html5-video-player'><button class='ytp-subtitles-button' aria-pressed='true'>CC fixture</button>
            <div class='ytp-caption-window-container'><span class='caption-window'>Caption layout fixture</span></div></div>
            <ytd-backstage-image-renderer><div id='image-container'><img id='post-image' alt='Large post image fixture' src='data:image/svg+xml,%3Csvg%20xmlns=%22http://www.w3.org/2000/svg%22%20width=%22500%22%20height=%222000%22%3E%3Crect%20width=%22500%22%20height=%222000%22%20fill=%22%23ee88aa%22/%3E%3C/svg%3E'></div></ytd-backstage-image-renderer>
            <div id='comments'><div>Nested comments scroll fixture</div></div><div id='feed'>Long feed scroll fixture</div>
        </body></html>";

        static async Task BrowserLayoutChecks(MainForm form, WebView2 browser)
        {
            var c = browser.CoreWebView2;
            if (c.Settings.UserAgent.Contains("Android") || !c.Settings.UserAgent.Contains("Windows")) throw new Exception("browser still spoofs Android on Windows");
            if (c.Settings.IsPinchZoomEnabled || browser.ZoomFactor != 1) throw new Exception("browser permits accidental page magnification");
            var environment = (CoreWebView2Environment)typeof(MainForm).GetField("env", Instance).GetValue(form);
            const string address = "https://www.youtube.com/jelly-smoke";
            var body = new MemoryStream(Encoding.UTF8.GetBytes(BrowserFixture));
            EventHandler<CoreWebView2WebResourceRequestedEventArgs> serve = (s, e) =>
            {
                if (e.Request.Uri == address) e.Response = environment.CreateWebResourceResponse(body, 200, "OK", "Content-Type: text/html; charset=utf-8");
            };
            c.AddWebResourceRequestedFilter(address, CoreWebView2WebResourceContext.All);
            c.WebResourceRequested += serve;
            try
            {
                typeof(MainForm).GetField("ytRect", Instance).SetValue(form, new Rectangle(100, 100, 1000, 600));
                typeof(MainForm).GetField("ytWanted", Instance).SetValue(form, true);
                typeof(MainForm).GetMethod("LayoutYt", Instance).Invoke(form, null);
                c.Navigate("https://m.youtube.com/jelly-smoke");
                await WaitScript(browser, "!!document.getElementById('jelly-fixture') && !!document.getElementById('jelly-youtube-layout')", "browser offline YouTube fixture");
                if (c.Source != address) throw new Exception("old mobile link was not routed to the desktop URL");
                await WaitScript(browser, "document.getElementById('post-image').naturalHeight===2000 && document.getElementById('post-image').getBoundingClientRect().height>100 && document.getElementById('post-image').getBoundingClientRect().height<=Math.min(innerHeight*.48,420)+1", "bounded community post image");
                await DockTouch(browser, 700, 500, 700, 300);
                double settled = Convert.ToDouble(Json.Parse(await c.ExecuteScriptAsync("scrollY")));
                await Task.Delay(600);
                double later = Convert.ToDouble(Json.Parse(await c.ExecuteScriptAsync("scrollY")));
                if (settled < 100 || settled > 300 || Math.Abs(later - settled) > 2) throw new Exception("touch scroll moved after release or jumped to the feed bottom: " + settled + " -> " + later);
                await c.ExecuteScriptAsync("scrollTo({top:0,behavior:'instant'})");
                await DockTouch(browser, 900, 190, 900, 90);
                await WaitScript(browser, "document.getElementById('comments').scrollTop>=80 && scrollY===0", "nested comment scrolling without moving the feed");
                await WaitScript(browser, "getComputedStyle(document.querySelector('.ytp-caption-window-container')).display!=='none'", "enabled captions visible");
                await c.ExecuteScriptAsync("document.querySelector('.ytp-subtitles-button').setAttribute('aria-pressed','false')");
                await WaitScript(browser, "getComputedStyle(document.querySelector('.ytp-caption-window-container')).display==='none'", "disabled captions remain hidden");
                await c.ExecuteScriptAsync("document.querySelector('.ytp-subtitles-button').setAttribute('aria-pressed','true')");
                using (var image = File.Create(Path.Combine(Log.Root, "browser-layout-fixture.png"))) await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
                await c.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", "{\"enabled\":true}");
                var fullscreenResult = await c.CallDevToolsProtocolMethodAsync("Runtime.evaluate", "{\"expression\":\"document.getElementById('movie_player').requestFullscreen().then(()=>true).catch(e=>e.name+': '+e.message)\",\"userGesture\":true,\"awaitPromise\":true,\"returnByValue\":true}");
                bool domFullscreen = Json.Bool(Json.Obj(Json.Obj(Json.Parse(fullscreenResult))["result"]), "value");
                if (!domFullscreen)
                {
                    // Chromium denies fullscreen in this invisible/nonactivating helper. Exercise the
                    // real host's fullscreen bounds separately, without activating a desktop window.
                    typeof(MainForm).GetField("ytFull", Instance).SetValue(form, true);
                    typeof(MainForm).GetMethod("LayoutYt", Instance).Invoke(form, null);
                    await c.ExecuteScriptAsync("Object.assign(document.getElementById('movie_player').style,{position:'fixed',inset:'0',width:'100%',height:'100%'})");
                    Console.WriteLine("Fullscreen API denied in hidden helper; checking native fullscreen-sized layout instead.");
                }
                await Task.Delay(300);
                if (browser.Bounds != form.ClientRectangle) throw new Exception("native fullscreen browser did not fill the form");
                await WaitScript(browser, "document.querySelector('.ytp-caption-window-container').getBoundingClientRect().bottom<=innerHeight && getComputedStyle(document.querySelector('.ytp-caption-window-container')).display!=='none'", "fullscreen-sized caption bounds");
                using (var image = File.Create(Path.Combine(Log.Root, "browser-fullscreen-caption-fixture.png"))) await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
                if (domFullscreen) await c.ExecuteScriptAsync("document.exitFullscreen()");
                typeof(MainForm).GetField("ytFull", Instance).SetValue(form, false);
                typeof(MainForm).GetMethod("LayoutYt", Instance).Invoke(form, null);
                Console.WriteLine("Browser passed: desktop UA/mobile URL migration, bounded post image, direct/nested Chromium touch scrolling, CC toggle and fullscreen-sized caption layout (offline fixtures).");
                await OnlineYouTubeProbe(browser);
            }
            finally
            {
                c.WebResourceRequested -= serve;
                c.RemoveWebResourceRequestedFilter(address, CoreWebView2WebResourceContext.All);
                body.Dispose();
                typeof(MainForm).GetField("ytWanted", Instance).SetValue(form, false);
                typeof(MainForm).GetMethod("LayoutYt", Instance).Invoke(form, null);
            }
        }
    }
}
