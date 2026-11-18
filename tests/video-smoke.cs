using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    static partial class SmokeTests
    {
        static async Task VideoKey(WebView2 browser, string key, string code, int virtualKey, int modifiers = 0)
        {
            foreach (string type in new[] { "keyDown", "keyUp" })
            {
                var args = new Dictionary<string, object> { { "type", type }, { "key", key }, { "code", code },
                    { "windowsVirtualKeyCode", virtualKey }, { "nativeVirtualKeyCode", virtualKey }, { "modifiers", modifiers } };
                // Enter activates a native Chromium button on the character event produced by keydown.
                if (type == "keyDown" && key == "Enter") args["text"] = "\r";
                await browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", Json.Serialize(args));
            }
        }

        static async Task VideoKeyboardChecks(WebView2 browser)
        {
            var c = browser.CoreWebView2;
            c.NavigateToString("<!doctype html><a id='one-click' style='display:block;width:300px;height:80px' href='#opened'>Open video with one click</a>");
            await WaitScript(browser, "!!document.getElementById('one-click')", "single-click video link fixture");
            await c.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mousePressed\",\"button\":\"left\",\"buttons\":1,\"clickCount\":1,\"x\":70,\"y\":40}");
            await c.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseReleased\",\"button\":\"left\",\"buttons\":0,\"clickCount\":1,\"x\":70,\"y\":40}");
            await WaitScript(browser, "location.hash==='#opened'", "first mouse click opens the selected video link");
            Console.WriteLine("Browser mouse passed: a single press/release opens the link while keyboard activation is deferred until after the click.");
            c.NavigateToString("<!doctype html><style>body{margin:0}video{width:640px;height:360px}</style><video id='keys-video' tabindex='0' muted controls></video><input id='keys-text'>");
            await WaitScript(browser, "!!document.getElementById('keys-video')", "generic video fixture");
            await c.ExecuteScriptAsync(@"(async()=>{
                const canvas=document.createElement('canvas');canvas.width=320;canvas.height=180;
                const ctx=canvas.getContext('2d');ctx.fillStyle='green';ctx.fillRect(0,0,320,180);
                const stream=canvas.captureStream(10), chunks=[];
                const recorder=new MediaRecorder(stream,{mimeType:'video/webm;codecs=vp8'});
                const stopped=new Promise(resolve=>{recorder.onstop=resolve});recorder.ondataavailable=e=>chunks.push(e.data);recorder.start();
                for(let i=0;i<20;i++){ctx.fillStyle=i%2?'green':'blue';ctx.fillRect(0,0,320,180);await new Promise(r=>setTimeout(r,50))}
                recorder.stop();await stopped;stream.getTracks().forEach(t=>t.stop());
                const video=document.getElementById('keys-video');video.src=URL.createObjectURL(new Blob(chunks,{type:'video/webm'}));
                await new Promise(r=>video.onloadeddata=r);video.currentTime=1e6;
                await new Promise(r=>video.onseeked=r);video.currentTime=.2;video.focus();
                document.documentElement.dataset.videoKeysReady='true';
            })().catch(e=>{document.documentElement.dataset.videoKeysError=String(e)})");
            await WaitScript(browser, "document.documentElement.dataset.videoKeysReady==='true'", "recorded synthetic video ready");
            await VideoKey(browser, "ArrowRight", "ArrowRight", 39);
            await WaitScript(browser, "document.getElementById('keys-video').currentTime>.5", "generic video forward seek");
            await VideoKey(browser, "ArrowLeft", "ArrowLeft", 37);
            await WaitScript(browser, "document.getElementById('keys-video').currentTime<.1", "generic video backward seek");
            await VideoKey(browser, ">", "Period", 190, 8);
            await WaitScript(browser, "document.getElementById('keys-video').playbackRate===1.25", "generic video speed shortcut");
            await VideoKey(browser, "k", "KeyK", 75);
            await WaitScript(browser, "!document.getElementById('keys-video').paused", "generic video play shortcut");
            await VideoKey(browser, "k", "KeyK", 75);
            await WaitScript(browser, "document.getElementById('keys-video').paused", "generic video pause shortcut");
            double beforeInput = Convert.ToDouble(Json.Parse(await c.ExecuteScriptAsync("document.getElementById('keys-video').currentTime")));
            await c.ExecuteScriptAsync("document.getElementById('keys-text').focus()");
            await VideoKey(browser, "ArrowRight", "ArrowRight", 39);
            await WaitScript(browser, "Math.abs(document.getElementById('keys-video').currentTime-" + beforeInput.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")<.01", "text input preserves video position");
            Console.WriteLine("Video keyboard passed: trusted Chromium key events seek/play/pause/change speed on a real synthetic video, and text input stays protected.");
        }

        static async Task BrowserIdleMediaChecks(MainForm form, WebView2 browser)
        {
            var probe = typeof(MainForm).GetMethod("BrowserHasPlayback", Instance);
            var c = browser.CoreWebView2;
            if (await (Task<bool>)probe.Invoke(form, new object[] { browser })) throw new Exception("paused media must be eligible for idle release");
            await c.ExecuteScriptAsync("const v=document.getElementById('keys-video');v.loop=true;v.currentTime=0;v.play()");
            await WaitScript(browser, "!document.getElementById('keys-video').paused", "muted top-level video playing");
            if (!await (Task<bool>)probe.Invoke(form, new object[] { browser })) throw new Exception("playing muted top-level media was not protected");
            await c.ExecuteScriptAsync("document.getElementById('keys-video').pause()");
            const string address = "https://frame.jelly.test/player";
            var environment = (CoreWebView2Environment)typeof(MainForm).GetField("env", Instance).GetValue(form);
            EventHandler<CoreWebView2WebResourceRequestedEventArgs> serve = (sender, e) =>
            {
                if (e.Request.Uri != address) return;
                var html = "<!doctype html><video id='frame-video' muted autoplay></video><script>const v=document.getElementById('frame-video'),canvas=document.createElement('canvas');canvas.width=100;canvas.height=100;canvas.getContext('2d').fillRect(0,0,100,100);v.srcObject=canvas.captureStream(1);v.play().then(()=>document.documentElement.dataset.ready='yes')</script>";
                e.Response = environment.CreateWebResourceResponse(new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(html)), 200, "OK", "Content-Type: text/html");
            };
            c.AddWebResourceRequestedFilter(address, CoreWebView2WebResourceContext.Document);
            c.WebResourceRequested += serve;
            try
            {
                await c.ExecuteScriptAsync("const frame=document.createElement('iframe');frame.name='media-check';frame.src='" + address + "';document.body.appendChild(frame)");
                CoreWebView2Frame child = null;
                for (int i = 0; i < 40; i++)
                {
                    var frames = (HashSet<CoreWebView2Frame>)typeof(MainForm).GetField("browserFrames", Instance).GetValue(form);
                    foreach (var frame in frames) if (frame.Name == "media-check") child = frame;
                    if (child != null && await child.ExecuteScriptAsync("document.documentElement.dataset.ready==='yes'") == "true") break;
                    await Task.Delay(50);
                }
                if (child == null || await child.ExecuteScriptAsync("document.documentElement.dataset.ready==='yes'") != "true") throw new Exception("cross-origin synthetic frame media did not play");
                if (!await (Task<bool>)probe.Invoke(form, new object[] { browser })) throw new Exception("muted cross-origin media was not protected from idle release");
                await child.ExecuteScriptAsync("(()=>{const v=document.getElementById('frame-video');v.pause();v.srcObject.getTracks().forEach(t=>t.stop())})()");
                if (await (Task<bool>)probe.Invoke(form, new object[] { browser })) throw new Exception("paused frame media pinned an idle browser");
                await c.ExecuteScriptAsync("document.querySelector('iframe[name=media-check]').remove()");
            }
            finally { c.WebResourceRequested -= serve; c.RemoveWebResourceRequestedFilter(address, CoreWebView2WebResourceContext.Document); }
            Console.WriteLine("Browser idle media passed: paused pages can release; active muted video in top-level and cross-origin frames stays protected.");
        }
    }
}
