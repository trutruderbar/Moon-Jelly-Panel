using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    static partial class SmokeTests
    {
        // An isolated host records commands; no playback or volume change reaches Windows.
        static async Task MusicUiChecks(MainForm form)
        {
            var view = new WebView2 { Bounds = new Rectangle(0, 0, form.ClientSize.Width, form.ClientSize.Height) };
            form.Controls.Add(view); view.BringToFront();
            var commands = new List<Dictionary<string, object>>();
            var feeds = new Dictionary<string, object>();
            var audio = new[] {
                new { key = "spotify", name = "Spotify", volume = .65 },
                new { key = "brave", name = "Brave", volume = .42 }
            };
            try
            {
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Log.Root, "music-ui-profile"));
                await view.EnsureCoreWebView2Async(env);
                var c = view.CoreWebView2;
                string ui = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui");
                c.SetVirtualHostNameToFolderMapping("music.jellypanel", ui, CoreWebView2HostResourceAccessKind.Allow);
                c.WebMessageReceived += (sender, e) => {
                    var m = Json.Obj(Json.Parse(e.WebMessageAsJson));
                    string cmd = Json.Str(m, "cmd");
                    commands.Add(m);
                    if (cmd == "sub.set") feeds = Json.Obj(m["args"]);
                    if (!m.ContainsKey("id")) return;
                    object result = true;
                    if (cmd == "audio.sessions") result = audio;
                    else if (cmd == "sys.apps") result = new object[0];
                    c.PostWebMessageAsJson(Json.Serialize(new { id = m["id"], ok = true, result = result }));
                };
                c.AddWebResourceRequestedFilter("https://img.jellypanel/*", CoreWebView2WebResourceContext.All);
                c.WebResourceRequested += (sender, e) => {
                    const string svg = "<svg xmlns='http://www.w3.org/2000/svg' width='600' height='600'><defs><linearGradient id='g' x2='1' y2='1'><stop stop-color='#573ac2'/><stop offset='1' stop-color='#ef9bba'/></linearGradient></defs><rect width='600' height='600' fill='url(#g)'/><circle cx='300' cy='300' r='175' fill='none' stroke='#ffffff44' stroke-width='2'/><circle cx='300' cy='300' r='115' fill='#251a53'/><circle cx='300' cy='300' r='20' fill='#e8c0dd'/><text x='45' y='70' font-family='sans-serif' font-size='24' letter-spacing='6' fill='white'>MIDNIGHT</text><text x='45' y='545' font-family='sans-serif' font-size='18' letter-spacing='4' fill='white'>SLOW DOWN / SIDE A</text></svg>";
                    e.Response = env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(svg)), 200, "OK", "Content-Type: image/svg+xml");
                };
                File.WriteAllText(Path.Combine(ui, "music-smoke.html"), MusicFixture, new UTF8Encoding(false));
                c.Navigate("https://music.jellypanel/music-smoke.html");
                await WaitScript(view, "window.ready===true", "music module initialization");
                await WaitScript(view, "document.querySelectorAll('.music-level-row').length===2", "music audio sources");
                await c.ExecuteScriptAsync("document.querySelector('.music-header .seg button:last-child').click()");
                for (int i = 0; i < 30 && (!Json.Bool(feeds, "meters") || !Json.Bool(feeds, "spectrum")); i++) await Task.Delay(100);
                if (!Json.Bool(feeds, "meters") || !Json.Bool(feeds, "spectrum")) {
                    await CaptureMusic(view, "music-feed-failure.png");
                    throw new Exception("music audio feeds not active: " + Json.Serialize(feeds) + "; " + await c.ExecuteScriptAsync("JSON.stringify({errors:window.errors,mode:store.get('media.tab'),rect:document.querySelector('.music-viz').getBoundingClientRect().toJSON()})"));
                }
                c.PostWebMessageAsJson("{\"evt\":\"meters\",\"data\":{\"l\":0.64,\"r\":0.42,\"sv\":1,\"s\":{\"spotify\":0.55,\"brave\":0.18}}}");
                c.PostWebMessageAsJson("{\"evt\":\"spectrum\",\"data\":{\"b\":[0.25,0.42,0.56,0.8,0.6,0.3,0.5,0.35,0.6,0.9,0.64,0.4,0.2,0.45,0.6,0.7,0.65,0.3,0.4,0.5,0.7,0.4,0.25,0.35,0.5,0.6,0.35,0.2,0.1,0.15,0.3,0.4,0.5,0.4,0.6,0.45,0.3,0.2,0.4,0.5,0.2,0.3,0.45,0.35,0.6,0.4,0.2,0.15,0.35,0.2,0.1,0.15,0.3,0.25,0.2,0.15,0.25,0.1,0.2,0.15,0.1,0.05,0.1,0.05],\"w\":[],\"bass\":0.55,\"rms\":0.42}}");
                await WaitScript(view, "document.querySelector('.music-channel .num').textContent==='64%' && document.querySelector('.music-level-name .num').textContent==='55%'", "channel and app signal levels");
                foreach (var size in new[] { new Size(1280, 800), new Size(1080, 1920), new Size(480, 360) })
                {
                    await c.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", "{\"width\":" + size.Width + ",\"height\":" + size.Height + ",\"deviceScaleFactor\":1,\"mobile\":false}");
                    await Task.Delay(650);
                    await WaitScript(view, MusicLayoutCheck, "music audio layout " + size);
                    if (size.Height < 500) await WaitScript(view, "document.querySelector('.music-viz').getBoundingClientRect().top < document.querySelector('.music-mini').getBoundingClientRect().top-50", "compact visualizer visible above mini controls");
                    await CaptureMusic(view, "music-audio-" + size.Width + ".png");
                    await c.ExecuteScriptAsync("document.querySelector('.music-header .seg button:first-of-type').click()");
                    await Task.Delay(650);
                    await WaitScript(view, MusicLayoutCheck, "music player layout " + size);
                    if (size.Height > size.Width) await WaitScript(view, "document.querySelector('.art-stage').getBoundingClientRect().bottom <= document.querySelector('.media-info').getBoundingClientRect().top", "portrait cover above playback controls");
                    await CaptureMusic(view, "music-player-" + size.Width + ".png");
                    await c.ExecuteScriptAsync("document.querySelector('.music-header .seg button:last-child').click()");
                }
                await c.ExecuteScriptAsync("document.querySelector('.music-viz-tools .seg button:nth-of-type(3)').click()");
                await WaitScript(view, "window.store.get('viz.style')==='ring'", "persisted sound style");
                await c.ExecuteScriptAsync("document.querySelectorAll('.media-chips button')[1].click();document.querySelector('.music-mini-controls .gummy').click()");
                await Task.Delay(60);
                var toggle = commands.LastOrDefault(m => Json.Str(m, "cmd") == "media.cmd");
                if (toggle == null || Json.Str(Json.Obj(toggle["args"]), "id") != "brave.exe") throw new Exception("mini player did not address the selected source");
                await c.ExecuteScriptAsync("document.querySelector('.music-header .seg button:first-of-type').click();document.querySelector('[aria-label=隨機播放]').click();document.querySelector('.media-ctl button:last-child').click();document.querySelector('.seek').dispatchEvent(new PointerEvent('pointerdown',{clientX:200,clientY:100,pointerId:19}));document.querySelector('.seek').dispatchEvent(new PointerEvent('pointerup',{pointerId:19}));document.querySelector('.media-vol .slider').dispatchEvent(new WheelEvent('wheel',{deltaY:10,cancelable:true}));");
                await Task.Delay(330);
                foreach (string action in new[] { "shuffle", "repeat", "seek" })
                    if (!commands.Any(m => Json.Str(m, "cmd") == "media.cmd" && Json.Str(Json.Obj(m["args"]), "action") == action && Json.Str(Json.Obj(m["args"]), "id") == "brave.exe")) throw new Exception("player command missing: " + action);
                if (!commands.Any(m => Json.Str(m, "cmd") == "audio.session" && Json.Str(Json.Obj(m["args"]), "key") == "brave")) throw new Exception("selected app volume command missing");
                await Task.Delay(50);
                if (Json.Bool(feeds, "meters")) throw new Exception("meters retained by player tab");
                await c.ExecuteScriptAsync("window.page.hide()");
                await Task.Delay(80);
                if (Json.Bool(feeds, "meters") || Json.Bool(feeds, "spectrum")) throw new Exception("music feeds retained after hide");
                c.PostWebMessageAsJson("{\"evt\":\"media\",\"data\":{\"sessions\":[]}}");
                await c.ExecuteScriptAsync("window.page.show()");
                await WaitScript(view, "document.querySelector('.media-page').classList.contains('no-session') && !document.querySelector('.media-page').classList.contains('playing') && !document.querySelector('.art-img').style.backgroundImage", "ended session clears player art and state");
                await c.ExecuteScriptAsync("document.querySelector('.music-header .seg button:last-child').click();document.documentElement.dataset.theme='night'");
                await c.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", "{\"width\":1280,\"height\":800,\"deviceScaleFactor\":1,\"mobile\":false}");
                await Task.Delay(650);
                await WaitScript(view, "!document.querySelector('.music-audio').classList.contains('hidden') && document.querySelector('.music-mini .gummy').disabled", "sound visualizer remains usable without media");
                await CaptureMusic(view, "music-audio-night.png");
                if (await c.ExecuteScriptAsync("window.errors.length===0") != "true") throw new Exception("music runtime errors: " + await c.ExecuteScriptAsync("window.errors"));
                await c.ExecuteScriptAsync("window.page.hide()");
                Console.WriteLine("Music UI passed: playback/source commands isolated from Windows, meters/styles, no-session state, subscription cleanup, 480/1080/1280px layouts and night theme.");
            }
            finally { form.Controls.Remove(view); view.Dispose(); }
        }

        static async Task CaptureMusic(WebView2 view, string name)
        {
            string result = await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", "{\"format\":\"png\"}");
            File.WriteAllBytes(Path.Combine(Log.Root, name), Convert.FromBase64String(Json.Str(Json.Obj(Json.Parse(result)), "data")));
        }

        const string MusicLayoutCheck = @"(()=>{
          const page=document.querySelector('.media-page'), body=document.querySelector('.music-body');
          const visible=e=>e.getClientRects().length;
          return page.scrollWidth<=page.clientWidth+1 && body.scrollWidth<=body.clientWidth+1 &&
            [...document.querySelectorAll('.music-header button,.music-viz-tools button,.music-section-heading h2,.music-channel-label,.media-ctl,.music-mini')].filter(visible).every(e=>e.scrollWidth<=e.clientWidth+1);
        })()";

        const string MusicFixture = @"<!doctype html><html data-theme='jelly'><meta charset='utf-8'>
<link rel='stylesheet' href='css/themes.css'><link rel='stylesheet' href='css/base.css'><link rel='stylesheet' href='css/components.css'><link rel='stylesheet' href='css/monitor.css'><link rel='stylesheet' href='css/music.css'>
<style>body{background:var(--bg0)}#pages{position:absolute;inset:0 0 0 88px}.fixture-dock{position:absolute;inset:12px auto 12px 10px;width:68px;border-radius:24px;background:var(--card);display:flex;align-items:center;justify-content:center;color:var(--accent);font-weight:800;writing-mode:vertical-rl;letter-spacing:6px}</style>
<div class='fixture-dock'>音樂</div><div id='pages'><section class='page on'></section></div>
<script>window.errors=[];window.addEventListener('error',e=>errors.push(e.message));window.addEventListener('unhandledrejection',e=>errors.push(String(e.reason)))</script>
<script type='module'>
import page from './js/pages/media.js';import {store} from './js/core/store.js';import {live} from './js/core/live.js';
window.page=page;window.store=store;store.init({sound:false});
live.media={sessions:[
{id:'spotify.exe',app:'Spotify',title:'Midnight, take it slow',artist:'Jelly Sessions',album:'Late Night Radio / Vol. 01',art:'fixture',status:'playing',canPrev:true,canNext:true,canSeek:true,canShuffle:true,canRepeat:true,repeat:'none',dur:240,pos:73},
{id:'brave.exe',app:'Brave',title:'很長的歌名也能好好顯示・A long song title for a quiet evening',artist:'Acoustic Studio',art:'fixture',status:'paused',canPrev:true,canNext:true,canSeek:true,canShuffle:true,canRepeat:true,repeat:'none',dur:180,pos:32}
]};page.mount(document.querySelector('.page'));page.show();window.ready=true;
</script></html>";
    }
}
