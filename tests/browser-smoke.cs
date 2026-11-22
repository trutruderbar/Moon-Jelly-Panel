using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Globalization;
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

        /// <summary>
        /// Tabs: a new tab shows the start page without a view, typed addresses get their own view, switching
        /// keeps the previous page alive (hidden and disabled), closing can be undone, and tabs are saved.
        /// </summary>
        static async Task BrowserTabChecks(MainForm form, WebView2 first)
        {
            var command = typeof(MainForm).GetMethod("BrowserCommand", Instance);
            Func<string, Dictionary<string, object>, Task> run = (cmd, args) => (Task)command.Invoke(form, new object[] { cmd, args ?? new Dictionary<string, object>() });
            var ytField = typeof(MainForm).GetField("yt", Instance);
            var tabs = (List<BrowserTab>)typeof(MainForm).GetField("tabs", Instance).GetValue(form);
            var closed = (List<Dictionary<string, object>>)typeof(MainForm).GetField("closedTabs", Instance).GetValue(form);
            var store = (Store)typeof(MainForm).GetField("store", Instance).GetValue(form);
            var web = (WebView2)typeof(MainForm).GetField("web", Instance).GetValue(form);
            if (tabs.Count != 1 || ytField.GetValue(form) != first) throw new Exception("browser did not start with one restored tab");
            await first.CoreWebView2.ExecuteScriptAsync("window.__jellyTab = 'kept'");
            await web.CoreWebView2.ExecuteScriptAsync("(async()=>{await(await import('./js/core/router.js')).go('youtube')})()");
            await run("yt.tabNew", null);
            if (tabs.Count != 2 || ytField.GetValue(form) != null) throw new Exception("a new tab did not open on the start page");
            if (first.Visible || first.Enabled) throw new Exception("background tab view was left visible or enabled");
            await WaitScript(web, "document.querySelectorAll('.br-tab').length===2 && document.querySelector('.br-tab.on .tab-title').textContent==='新分頁' && document.querySelector('.yt-frame').classList.contains('blank') && document.querySelectorAll('.start-tile').length>=3", "tab strip and start page");
            await Task.Delay(400);
            using (var image = File.Create(Path.Combine(Log.Root, "browser-tabs-start.png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
            await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('.br-bar .jbtn[title=\"更多\"]').click()");
            await WaitScript(web, "document.querySelectorAll('.br-menu-item').length>=5 && document.querySelectorAll('.br-menu-item[disabled]').length>=2", "browser menu");
            await Task.Delay(600);
            using (var image = File.Create(Path.Combine(Log.Root, "browser-menu.png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
            await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('.sheet-head .jbtn').click()");
            await WaitScript(web, "!document.querySelector('.scrim')", "browser menu closed");

            const string second = "https://127.0.0.1:1/second-tab"; // Offline sentinel; no website is contacted.
            await run("yt.nav", new Dictionary<string, object> { { "action", "url" }, { "url", second } });
            WebView2 view = null;
            for (int i = 0; i < 160; i++)
            {
                view = (WebView2)ytField.GetValue(form);
                if (view != null && view.CoreWebView2 != null && view.CoreWebView2.Source == second) break;
                await Task.Delay(50);
            }
            if (view == null || view == first || view.CoreWebView2 == null || view.CoreWebView2.Source != second) throw new Exception("the start page did not open the typed address in its own view");
            await WaitScript(web, "document.querySelector('.omni-host').textContent==='127.0.0.1' && !document.querySelector('.yt-frame').classList.contains('blank')", "address bar shows the new tab's host");
            using (var image = File.Create(Path.Combine(Log.Root, "browser-tabs-two.png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);

            // Favicon, title and sound state. The tab is muted before its quiet tone starts, so nothing reaches the speakers.
            const string fixture = "https://tab-fixture.test/page";
            var environment = (CoreWebView2Environment)typeof(MainForm).GetField("env", Instance).GetValue(form);
            EventHandler<CoreWebView2WebResourceRequestedEventArgs> serve = (s, e) =>
            {
                if (e.Request.Uri != fixture) return;
                var html = "<!doctype html><title>Tab fixture</title><link rel='icon' href='data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg=='><body>tab fixture</body>";
                e.Response = environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), 200, "OK", "Content-Type: text/html; charset=utf-8");
            };
            view.CoreWebView2.AddWebResourceRequestedFilter("https://tab-fixture.test/*", CoreWebView2WebResourceContext.All);
            view.CoreWebView2.WebResourceRequested += serve;
            try
            {
                await run("yt.tabMute", new Dictionary<string, object> { { "id", tabs[1].Id }, { "on", true } });
                if (!view.CoreWebView2.IsMuted) throw new Exception("muting a tab did not mute its view");
                await run("yt.nav", new Dictionary<string, object> { { "action", "url" }, { "url", fixture } });
                await WaitScript(view, "document.title==='Tab fixture'", "tab fixture page");
                await view.CoreWebView2.ExecuteScriptAsync("(()=>{const a=new AudioContext(),o=a.createOscillator(),g=a.createGain();g.gain.value=.01;o.connect(g).connect(a.destination);o.start();window.__tone=[a,o]})()");
                for (int i = 0; i < 100 && !(tabs[1].Audible && tabs[1].Icon != null); i++) await Task.Delay(50);
                if (tabs[1].Icon == null) throw new Exception("tab favicon was not captured");
                if (!tabs[1].Audible) throw new Exception("a playing tab was not marked as playing sound");
                Exception tabUi = null;
                try { await WaitScript(web, "(()=>{const t=document.querySelector('.br-tab.on'),img=t.querySelector('.tab-ic img');return t.classList.contains('muted')&&getComputedStyle(t.querySelector('.tab-sound')).display!=='none'&&t.querySelector('.tab-title').textContent==='Tab fixture'&&!!img&&img.complete&&img.naturalWidth>0&&document.querySelector('.omni-host').textContent==='tab-fixture.test'})()", "tab favicon, title and muted sound button"); }
                catch (Exception ex) { tabUi = ex; }
                if (tabUi != null) throw new Exception(tabUi.Message + ": " + await web.CoreWebView2.ExecuteScriptAsync("(()=>{const t=document.querySelector('.br-tab.on'),img=t&&t.querySelector('.tab-ic img');return {cls:t&&t.className,title:t&&t.querySelector('.tab-title').textContent,sound:t&&getComputedStyle(t.querySelector('.tab-sound')).display,img:img&&img.src,complete:img&&img.complete,w:img&&img.naturalWidth,host:document.querySelector('.omni-host').textContent}})()"));
                await view.CoreWebView2.ExecuteScriptAsync("window.__tone[1].stop();window.__tone[0].close()");
                await run("yt.tabMute", new Dictionary<string, object> { { "id", tabs[1].Id }, { "on", false } });
                view.CoreWebView2.Navigate(second);
                for (int i = 0; i < 160 && view.CoreWebView2.Source != second; i++) await Task.Delay(50);
            }
            finally
            {
                view.CoreWebView2.WebResourceRequested -= serve;
                view.CoreWebView2.RemoveWebResourceRequestedFilter("https://tab-fixture.test/*", CoreWebView2WebResourceContext.All);
            }

            await run("yt.tabSelect", new Dictionary<string, object> { { "id", tabs[0].Id } });
            if (ytField.GetValue(form) != first) throw new Exception("selecting the first tab did not show its view");
            if (view.Visible || view.Enabled) throw new Exception("the second tab stayed visible or enabled in the background");
            if (Json.Parse(await first.CoreWebView2.ExecuteScriptAsync("window.__jellyTab")) as string != "kept") throw new Exception("switching tabs reloaded the first page");
            var saved = Json.List(new Dictionary<string, object> { { "t", store.Get("browser.tabs") } }, "t");
            if (saved.Count != 2 || Json.Str(Json.Obj(saved[1]), "u") != second) throw new Exception("open tabs were not saved");

            int firstId = tabs[0].Id;
            int otherId = tabs[1].Id;
            await TabDragChecks(web, firstId, otherId);
            if (ytField.GetValue(form) != first || first.IsDisposed || !first.Visible || view.Visible)
                throw new Exception("reordering changed the active tab or its loaded view: active view matches=" +
                    (ytField.GetValue(form) == first) + ", original visible=" + first.Visible + ", other visible=" + view.Visible);
            var ordered = Json.List(new Dictionary<string, object> { { "t", store.Get("browser.tabs") } }, "t");
            if (Json.Str(Json.Obj(ordered[0]), "u") != second || store.GetNum("browser.tab", -1) != 1)
                throw new Exception("tab order or the new active index was not persisted");
            await run("yt.tabMove", new Dictionary<string, object> { { "id", firstId }, { "before", otherId } });

            int secondId = tabs[1].Id;
            await run("yt.tabClose", new Dictionary<string, object> { { "id", secondId } });
            if (tabs.Count != 1 || !view.IsDisposed || closed.Count == 0 || Json.Str(closed[0], "u") != second) throw new Exception("closing a tab did not release it and remember it");
            await run("yt.tabReopen", new Dictionary<string, object> { { "index", 0 } });
            if (tabs.Count != 2 || tabs[1].Url != second || closed.Count != 0) throw new Exception("a closed tab could not be reopened");
            await run("yt.tabClose", new Dictionary<string, object> { { "id", tabs[1].Id } });
            if (tabs.Count != 1 || ytField.GetValue(form) != first) throw new Exception("closing the active tab did not return to its neighbour");
            for (int i = 0; i < 8; i++) await run("yt.tabNew", null); // Overflowing strip: the active tab and + stay reachable.
            await WaitScript(web, "(()=>{const s=document.querySelector('.br-strip').getBoundingClientRect(),a=document.querySelector('.br-tab.on').getBoundingClientRect(),n=document.querySelector('.br-new').getBoundingClientRect();return document.querySelectorAll('.br-tab').length===9&&a.left>=s.left-1&&a.right<=n.left+1&&n.right<=s.right+1})()", "overflowing tab strip keeps the active tab and + visible");
            using (var image = File.Create(Path.Combine(Log.Root, "browser-tabs-many.png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
            await run("yt.tabCloseOthers", new Dictionary<string, object> { { "id", tabs[0].Id } });
            if (tabs.Count != 1 || ytField.GetValue(form) != first || closed.Count != 1) throw new Exception("closing other tabs did not return to the first page (new tabs are not kept as closed)");
            await web.CoreWebView2.ExecuteScriptAsync("(async()=>{await(await import('./js/core/router.js')).go('home')})()");
            var shown = typeof(MainForm).GetField("browserShown", Instance);
            for (int i = 0; i < 100 && (bool)shown.GetValue(form); i++) await Task.Delay(50);
            if ((bool)shown.GetValue(form) || first.Visible) throw new Exception("leaving the browser page did not hide the tabs");
            Console.WriteLine("Browser tabs passed: independent views, mouse and touch reordering, keyboard reordering, saved active index, close/reopen, overflowing strip.");
        }

        static async Task TabDragChecks(WebView2 web, int first, int second)
        {
            string tab = ".br-tab[data-tab='" + first + "']";
            string secondTab = ".br-tab[data-tab='" + second + "']";
            string firstAtStart = "document.querySelector('.br-tab').dataset.tab==='" + first + "'";
            string secondAtStart = "document.querySelector('.br-tab').dataset.tab==='" + second + "'";
            await WaitScript(web, firstAtStart + " && document.querySelectorAll('.br-tab').length===2", "original tab order");
            await Task.Delay(350);
            var mouse = Json.Obj(Json.Parse(await web.CoreWebView2.ExecuteScriptAsync(@"(()=> {
                const [a,b]=Array.from(document.querySelectorAll('.br-tab'),t=>t.getBoundingClientRect());
                return {x0:a.x+a.width*.42,x1:b.x+b.width*.66,y:a.y+a.height/2};
            })()")));
            string y = Json.Num(mouse, "y").ToString(CultureInfo.InvariantCulture);
            string x0 = Json.Num(mouse, "x0").ToString(CultureInfo.InvariantCulture);
            string x1 = Json.Num(mouse, "x1").ToString(CultureInfo.InvariantCulture);
            var core = web.CoreWebView2;
            await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mousePressed\",\"x\":" + x0 + ",\"y\":" + y + ",\"button\":\"left\",\"buttons\":1,\"clickCount\":1}");
            await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseMoved\",\"x\":" + x1 + ",\"y\":" + y + ",\"buttons\":1}");
            await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseReleased\",\"x\":" + x1 + ",\"y\":" + y + ",\"button\":\"left\",\"clickCount\":1}");
            await WaitScript(web, secondAtStart, "mouse moves a tab right");
            var grip = Json.Obj(Json.Parse(await core.ExecuteScriptAsync(@"(()=> {
                const a=document.querySelector(" + Json.Serialize(tab + " .tab-grip") + @").getBoundingClientRect();
                const b=document.querySelector(" + Json.Serialize(secondTab) + @").getBoundingClientRect();
                return {x0:a.x+a.width/2,y:a.y+a.height/2,x1:b.x+b.width*.26};
            })()")));
            await DockTouch(web, Json.Num(grip, "x0"), Json.Num(grip, "y"), Json.Num(grip, "x1"), Json.Num(grip, "y"));
            await WaitScript(web, firstAtStart, "touch grip moves a tab left");
            await core.ExecuteScriptAsync("document.querySelector(" + Json.Serialize(tab) + ").focus()");
            await VideoKey(web, "ArrowRight", "ArrowRight", 39, 10); // Ctrl + Shift
            await WaitScript(web, secondAtStart + " && document.activeElement.dataset.tab==='" + first + "'", "keyboard moves tab while retaining tab keyboard focus");
        }

        // Opt-in because actual Windows keystrokes are used. Abort if any other window takes focus.
        static async Task NativeKey(MainForm form, byte key, byte modifier = 0)
        {
            if (Native.GetForegroundWindow() != form.Handle) throw new Exception("Test panel lost Windows foreground");
            if (modifier != 0) Native.keybd_event(modifier, 0, 0, UIntPtr.Zero);
            Native.keybd_event(key, 0, 0, UIntPtr.Zero);
            Native.keybd_event(key, 0, 2, UIntPtr.Zero);
            if (modifier != 0) Native.keybd_event(modifier, 0, 2, UIntPtr.Zero);
            await Task.Delay(120);
        }

        static async Task NativeKeyboardChecks(MainForm form, WebView2 web)
        {
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", "{\"width\":1280,\"height\":800,\"deviceScaleFactor\":1,\"mobile\":false}");
            await WaitScript(web, "document.querySelector('.dock-item[data-page=youtube]').offsetHeight>0", "keyboard test dock");
            Native.UnregisterHotKey(form.Handle, 1);
            if (!Native.RegisterHotKey(form.Handle, 1, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x77))
                throw new Exception("Temporary Ctrl+Alt+F8 test shortcut is in use");
            foreach (byte key in new byte[] { 0x11, 0x12, 0x77 }) Native.keybd_event(key, 0, 0, UIntPtr.Zero);
            foreach (byte key in new byte[] { 0x77, 0x12, 0x11 }) Native.keybd_event(key, 0, 2, UIntPtr.Zero);
            await Task.Delay(350);
            if (Native.GetForegroundWindow() != form.Handle)
                throw new Exception("Windows foreground activation failed after the registered test hotkey (before DOM focus)");
            await WaitScript(web, "document.hasFocus() && document.activeElement.dataset.page==='home'", "global shortcut takes native dock focus");
            await NativeKey(form, 0x28); // ArrowDown
            await WaitScript(web, "document.activeElement.dataset.page==='monitor'", "native dock down arrow");
            await NativeKey(form, 0x28);
            await NativeKey(form, 0x28);
            await WaitScript(web, "document.activeElement.dataset.page==='youtube'", "native browser dock button");
            await NativeKey(form, 0x0D); // Enter
            var ytField = typeof(MainForm).GetField("yt", Instance);
            WebView2 browser = null;
            for (int i = 0; i < 100; i++)
            {
                browser = ytField.GetValue(form) as WebView2;
                if (browser != null && browser.ContainsFocus) break;
                await Task.Delay(75);
            }
            if (browser == null || !browser.ContainsFocus) throw new Exception("opening the browser did not hand over native focus");
            browser.CoreWebView2.NavigateToString("<!doctype html><input id=first autocomplete=off><input id=second autocomplete=off>");
            await WaitScript(browser, "document.hasFocus() && !!document.querySelector('#first')", "website received focus without a mouse click");
            await NativeKey(form, 0x09); // Tab
            await WaitScript(browser, "document.activeElement.id==='first'", "native Tab reaches the first webpage field");
            if (Native.GetForegroundWindow() != form.Handle) throw new Exception("Test panel lost Windows foreground before text input");
            SystemControl.SendText("鍵7"); // Windows Unicode input avoids dependence on the active keyboard layout.
            await WaitScript(browser, "document.querySelector('#first').value==='鍵7'", "Windows keyboard text reached the webpage");
            await NativeKey(form, 0x4C, 0x11); // Ctrl+L
            await WaitScript(web, "document.hasFocus() && document.activeElement.classList.contains('omni-input')", "Ctrl+L moves native focus to the address bar");
            await NativeKey(form, 0x75); // F6
            await WaitScript(browser, "document.hasFocus()", "F6 restores native webpage focus");
            Native.SendMessage(form.Handle, Native.WM_HOTKEY, new IntPtr(1), IntPtr.Zero);
            await WaitScript(web, "document.hasFocus() && document.activeElement.dataset.page==='youtube'", "global shortcut returns from browser to dock");
            Console.WriteLine("Native Windows keyboard passed: dock arrows and Enter, browser tabbing and text with no mouse, Ctrl+L, F6 and return to dock.");
        }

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
