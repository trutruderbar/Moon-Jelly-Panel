using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    static partial class SmokeTests
    {
        // A hidden test window can cross real outputs without activating or moving a user's window.
        static void DisplayChecks()
        {
            var monitor = new SysMonitor();
            using (var probe = new Form { StartPosition = FormStartPosition.Manual, Size = new Size(80, 60), ShowInTaskbar = false })
            {
                foreach (var screen in Screen.AllScreens)
                {
                    var bounds = screen.WorkingArea;
                    probe.Location = new Point(bounds.Left + bounds.Width / 2 - 40, bounds.Top + bounds.Height / 2 - 30);
                    string device = screen.DeviceName.TrimEnd('\0');
                    var expected = new Native.DEVMODE { dmSize = (ushort)Marshal.SizeOf(typeof(Native.DEVMODE)) };
                    if (!Native.EnumDisplaySettings(device, Native.ENUM_CURRENT_SETTINGS, ref expected) || expected.dmDisplayFrequency <= 1) continue;
                    monitor.SampleDisplay(probe.Handle, false);
                    string label = device.Replace(@"\\.\DISPLAY", "螢幕 ");
                    if (monitor.DisplayLabel != label || monitor.Hz != expected.dmDisplayFrequency)
                        throw new Exception("Window display mismatch on " + device + ": " + monitor.DisplayLabel + " / " + monitor.Hz);
                    Console.WriteLine("Window display verified: " + device + " = " + monitor.Hz + " Hz");
                }
            }
        }

        static async Task TapHomeControl(WebView2 web, string selector)
        {
            var json = await web.CoreWebView2.ExecuteScriptAsync("(()=>{const el=document.querySelector(" + Json.Serialize(selector) +
                ");el.scrollIntoView({block:'nearest'});const r=el.getBoundingClientRect();return {x:r.left+r.width/2,y:r.top+r.height/2}})()");
            var point = Json.Obj(Json.Parse(json));
            double x = Json.Num(point, "x"), y = Json.Num(point, "y");
            await DockTouch(web, x, y, x, y);
        }

        static async Task HomeChecks(MainForm form, WebView2 web)
        {
            DisplayChecks();
            var c = web.CoreWebView2;
            var media = (MediaService)typeof(MainForm).GetField("media", Instance).GetValue(form);
            var mediaHandler = media == null ? null : media.OnChanged;
            if (media != null) media.OnChanged = null;
            try
            {
                string observation = await c.CallDevToolsProtocolMethodAsync("Runtime.evaluate", Json.Serialize(new Dictionary<string, object> {
                    { "expression", HomeActivity }, { "awaitPromise", true }, { "returnByValue", true }
                }));
                var response = Json.Obj(Json.Parse(observation));
                if (response.ContainsKey("exceptionDetails") || !Json.Bool(Json.Obj(response["result"]), "value"))
                    throw new Exception("Home activity probe failed: " + observation);
                Console.WriteLine("Hidden home after six seconds: clock 0, playback 0, CPU card 0. Media resynced on return.");
            }
            finally { if (media != null) media.OnChanged = mediaHandler; }

            foreach (var size in new[] { new { W=480, H=360, D=1.0 }, new { W=384, H=288, D=1.25 }, new { W=320, H=240, D=1.5 } })
            {
                await c.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", Json.Serialize(new Dictionary<string,object> {
                    { "width",size.W }, { "height", size.H }, { "deviceScaleFactor",size.D }, { "mobile",false }
                }));
                await WaitScript(web, CompactGeometry, "four labeled compact actions with touchable bounds " + size.W);
                await WaitScript(web, @"(()=>{const c=document.querySelector('.home .clock').getBoundingClientRect();
                    const sec=document.querySelector('.clock-sec').getBoundingClientRect();return sec.width>0 && sec.right<=c.right && sec.left>=c.left})()", "compact clock fits");
                if (size.W == 480)
                {
                    await CaptureMusic(web, "home-compact.png");
                    await TapHomeControl(web, ".home .cup-card:last-of-type");
                    await WaitScript(web, @"(()=>{const grid=document.querySelector('.monitor-page.on .mon-grid:not(.hidden)');
                        if(!grid || !grid.scrollTop)return false;const top=grid.getBoundingClientRect().top;
                        return Math.abs(grid.querySelector('[data-hardware=ram]').getBoundingClientRect().top-top)<8})()", "compact memory card scrolled into view");
                    await Task.Delay(550);
                    await CaptureMusic(web, "monitor-compact.png");
                    await TapHomeControl(web, ".dock-item[data-page=home]");
                    await WaitScript(web, "document.querySelector('.home-page.on') && !document.querySelector('.monitor-page.on')", "returned to home");
                }
                await TapHomeControl(web, ".dock-all");
                await WaitScript(web, "document.querySelectorAll('.dock-picker [data-destination]').length===9", "compact page picker");
                await Task.Delay(600);
                if (size.W == 480) await CaptureMusic(web, "home-page-picker.png");
                var edit = ".dock-picker .sheet-head .chip";
                await TapHomeControl(web, edit);
                await WaitScript(web, "document.querySelector('.dock-pin-editor select').offsetHeight>=44", "editable pin slots");
                await c.ExecuteScriptAsync("(()=>{const slots=document.querySelectorAll('.dock-pin-slot select');slots[0].value='youtube';slots[0].dispatchEvent(new Event('change'));slots[2].value='play';slots[2].dispatchEvent(new Event('change'))})()");
                await TapHomeControl(web, edit);
                await TapHomeControl(web, ".dock-picker [data-destination=draw]");
                await WaitScript(web, "document.querySelector('.page.on[data-page=draw]') && document.querySelector('.dock-all.active') && !document.querySelector('.dock-picker')", "open unpinned page");
                await c.ExecuteScriptAsync("document.querySelector('.dock-pinned[data-page=youtube]').focus()");
                await VideoKey(web, "Tab", "Tab", 9);
                await WaitScript(web, "document.activeElement?.dataset.page==='monitor'", "keyboard follows edited pin order");
                await VideoKey(web, "Tab", "Tab", 9);
                await WaitScript(web, "document.activeElement?.dataset.page==='play'", "third pin follows the second");
                await VideoKey(web, "Tab", "Tab", 9);
                await WaitScript(web, "document.activeElement===document.querySelector('.dock-all')", "All follows the last pin");
                await VideoKey(web, "Enter", "Enter", 13);
                await WaitScript(web, "document.activeElement?.dataset.destination==='draw'", "keyboard opens picker on current page");
                await VideoKey(web, "Escape", "Escape", 27);
                await WaitScript(web, "document.activeElement===document.querySelector('.dock-all') && !document.querySelector('.dock-picker')", "Escape restores keyboard focus");
                await TapHomeControl(web, ".dock-item[data-page=play]");
                await WaitScript(web, "document.querySelector('.page.on[data-page=play]') && document.querySelector('.dock-pinned.active')?.dataset.page==='play'", "tap reordered compact pin");
                await c.ExecuteScriptAsync("(async()=>{const {store}=await import('./js/core/store.js');store.set('dock.pins',['home','monitor','youtube']);await(await import('./js/core/router.js')).go('home')})()");
                await WaitScript(web, "document.querySelector('.dock-pinned.active')?.dataset.page==='home'", "restore default compact pins");
            }
            await c.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", "{\"width\":1080,\"height\":1920,\"deviceScaleFactor\":1,\"mobile\":false}");
            await WaitScript(web, "document.querySelector('.dock-all').offsetHeight===0 && [...document.querySelectorAll('.dock-item[data-page]')].every(b=>b.offsetHeight>=44)", "portrait dock");
            await c.ExecuteScriptAsync("(async()=>{const r=await import('./js/core/router.js');await r.go('monitor');document.querySelector('.monitor-page .seg button:last-child').click();await r.go('home')})()");
            await WaitScript(web, "document.querySelector('.page.on[data-page=home]') && !document.querySelector('.page.on[data-page=monitor]')", "home after selecting process list");
            await Task.Delay(560);
            await TapHomeControl(web, ".home .cup-card:last-of-type");
            await WaitScript(web, "document.querySelector('.monitor-page.on .mon-grid:not(.hidden)') && document.querySelector('.monitor-page .seg button.on').textContent==='總覽'", "single hardware tap selects overview");
            await c.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride", "{}");
            Console.WriteLine("Compact and portrait navigation passed, including slot swaps, real touch, overflow navigation and one-tap hardware detail.");
        }

        const string CompactGeometry = @"(()=>{
            const buttons=[...document.querySelectorAll('.dock-item')].filter(b=>b.offsetHeight);
            const across=matchMedia('(max-height:280px)').matches;
            const boxes=buttons.map(b=>b.getBoundingClientRect()).sort((a,b)=>across?a.left-b.left:a.top-b.top);
            return buttons.length===4 && buttons.every(b=>b.querySelector('.dock-label')?.offsetHeight>0) &&
              boxes.every((b,i)=>b.width>=44 && b.height>=44 && b.left>=0 && b.top>=0 && b.right<=innerWidth+1 && b.bottom<=innerHeight+1 &&
                (!i || (across?b.left-boxes[i-1].right:b.top-boxes[i-1].bottom)>=3.9));
        })()";

        const string HomeActivity = @"(async()=>{
            const {go}=await import('./js/core/router.js'), {live}=await import('./js/core/live.js');
            const before=live.media, q=s=>document.querySelector(s), wait=ms=>new Promise(r=>setTimeout(r,ms));
            const fixture=(status,pos)=>({sessions:[{id:'home-test',title:'Test media',app:'Fixture',status,pos,dur:240,upd:Date.now()}],current:'home-test'});
            try {
                await go('home'); live.media=fixture('playing',5); live.emit('media',live.media);
                if(q('.np-times .num').textContent!=='0:05') throw Error('visible home did not show fixture');
                for(let tries=0; tries<20 && q('.np-times .num').textContent==='0:05'; tries++) await wait(100);
                if(!/^0:0[6-9]$/.test(q('.np-times .num').textContent)) throw Error('visible playback did not advance');
                await go('play'); await wait(650);
                const parts=['.clock-sec','.np-times .num','.cup-card .cup-val'];
                if(q('.home-page').getClientRects().length) throw Error('home is visible');
                const counts=parts.map(()=>0);
                const observers=parts.map((s,i)=>{const ob=new MutationObserver(rows=>counts[i]+=rows.length);
                    ob.observe(q(s),{subtree:true,childList:true,characterData:true});return ob;});
                live.media=fixture('paused',77);live.emit('media',live.media);live.emit('stats',live.stats);
                await wait(6000);observers.forEach(o=>o.disconnect());
                if(counts.some(n=>n!==0))throw Error('hidden update counts '+counts);
                await go('home');
                if(q('.np-times .num').textContent!=='1:17')throw Error('stale playback position on return');
                return true;
            } finally {live.media=before;live.emit('media',live.media);}
        })()";
    }
}
