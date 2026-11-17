using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    static partial class SmokeTests
    {
        static async Task ArcadeUiChecks(WebView2 web)
        {
            var c=web.CoreWebView2;
            await c.ExecuteScriptAsync(@"window.arcadeErrors=[];
window.addEventListener('error',e=>window.arcadeErrors.push(e.message));
window.addEventListener('unhandledrejection',e=>window.arcadeErrors.push(String(e.reason)));
(async()=>{(await import('./js/core/sound.js')).configureSound(false,0);await(await import('./js/core/router.js')).go('play')})()");
            await WaitScript(web,"document.querySelectorAll('.game-card[data-game]').length===4","four new arcade games");
            foreach(var size in new[]{new Size(1280,800),new Size(1080,1920),new Size(480,360)})
            {
                await c.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride","{\"width\":"+size.Width+",\"height\":"+size.Height+",\"deviceScaleFactor\":1,\"mobile\":false}");
                await Task.Delay(650);
                await WaitScript(web,ArcadeLayout,"arcade catalog layout "+size);
                await CaptureMusic(web,"arcade-hub-"+size.Width+".png");
                foreach(string id in new[]{"mines","blocks","flood","tower"})
                {
                    await c.ExecuteScriptAsync("document.querySelector('.game-card[data-game="+id+"]').click()");
                    await WaitScript(web,"!!document.querySelector('."+id+"-game')","mount arcade "+id);
                    await Task.Delay(650);
                    await WaitScript(web,ArcadeLayout,"arcade "+id+" layout "+size);
                    if(size.Height<500 && (id=="blocks"||id=="flood") && await c.ExecuteScriptAsync("(()=>{const selectors=['.arcade-board-wrap',document.querySelector('.blocks-game')?'.block-tray':'.flood-colors'];return selectors.every(s=>document.querySelector(s).getBoundingClientRect().bottom<=innerHeight-2)})()")!="true") {
                        await CaptureMusic(web,"arcade-compact-failure.png");
                        throw new Exception("compact "+id+" board/input: "+await c.ExecuteScriptAsync("JSON.stringify(['.game-host','.arcade-layout','.arcade-main','.arcade-board-wrap','.block-tray','.flood-colors'].map(s=>[s,document.querySelector(s)?.getBoundingClientRect().toJSON()]))"));
                    }
                    if(id=="mines") {
                        await WaitScript(web,"(()=>{return ['.mines-viewport','.mines-tools','.mines-difficulty','.mines-zoom'].every(s=>{const r=document.querySelector(s).getBoundingClientRect();return r.right<=innerWidth+1&&r.bottom<=innerHeight-2})})()","mines board and controls visible together");
                        await MinesZoomChecks(web,size.Width);
                    }
                    if(id=="tower") {
                        await c.ExecuteScriptAsync("document.querySelector('.tower-game .arcade-result .gummy').click()");
                        await Task.Delay(270);
                    }
                    await CaptureMusic(web,"arcade-"+id+"-"+size.Width+".png");
                    if(size.Width==1280) {
                        if(id=="mines") await MinesInputChecks(web);
                        else if(id=="blocks") await BlockInputChecks(web);
                        else if(id=="flood") await FloodInputChecks(web);
                        else await TowerInputChecks(web);
                    }
                    await c.ExecuteScriptAsync("document.querySelector('.game-bar button[title=返回]').click()");
                    await WaitScript(web,"!document.querySelector('.game-hub').classList.contains('hidden') && !document.querySelector('.game-host')","arcade return cleanup");
                }
            }
            await c.ExecuteScriptAsync("document.querySelector('.arcade-hub-heading .seg button:nth-of-type(2)').click()");
            await WaitScript(web,"!!document.querySelector('.game-card[data-game=g2048]') && document.querySelectorAll('.game-card').length===3","classic games retained");
            // Start a lazy load and immediately switch tabs. Its completion must not mount a hidden game.
            await c.ExecuteScriptAsync("document.querySelector('.game-card[data-game=g2048]').click();document.querySelector('.play-page > .page-head .seg button:nth-of-type(2)').click()");
            await Task.Delay(250);
            await WaitScript(web,"document.querySelector('.game-stage').classList.contains('hidden') && document.querySelector('.game-hub').classList.contains('hidden') && !document.querySelector('.game-host') && !document.querySelector('.sound-grid').classList.contains('hidden')","late game import cannot reopen a different tab");
            await c.ExecuteScriptAsync("document.querySelector('.play-page > .page-head .seg button:first-of-type').click();document.querySelector('.arcade-hub-heading .seg button:last-child').click()");
            await WaitScript(web,"!!document.querySelector('.game-card[data-game=pet]') && document.querySelectorAll('.game-card').length===4","relaxation and pet retained");
            await c.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride","{}");
            if(await c.ExecuteScriptAsync("window.arcadeErrors.length===0")!="true")throw new Exception("arcade runtime errors: "+await c.ExecuteScriptAsync("window.arcadeErrors"));
            await c.ExecuteScriptAsync("(async()=>{await(await import('./js/core/router.js')).go('home')})()");
            Console.WriteLine("Arcade UI passed: four offline games, touch placement/drag cancellation, Flood undo/verified win, tower input/pause/resume, mines first-click/long-press/flags/chord/win/loss/paused timer/zoom, stale imports, retained classics, 480/1080/1280px layouts.");
        }

        static async Task BlockInputChecks(WebView2 web)
        {
            var c=web.CoreWebView2;
            await c.ExecuteScriptAsync("document.querySelector('.block-piece').click();document.querySelector('.block-cell').click()");
            if (await c.ExecuteScriptAsync("document.querySelectorAll('.block-cell.filled').length>0")!="true") throw new Exception("block tap state: "+await c.ExecuteScriptAsync("JSON.stringify({score:document.querySelector('.gs-score').textContent,selected:!!document.querySelector('.block-piece.selected'),message:document.querySelector('.arcade-message').textContent,errors:window.arcadeErrors})"));
            await WaitScript(web,"document.querySelectorAll('.block-cell.filled').length>0 && Number(document.querySelector('.gs-score').textContent)>0","block tap placement");
            await c.ExecuteScriptAsync(@"window.blockScore=document.querySelector('.gs-score').textContent;
document.querySelectorAll('.block-piece')[1].click();
(()=>{const cells=[...document.querySelectorAll('.block-cell')],shape=[...document.querySelectorAll('.block-piece')[1].querySelectorAll('.block-mini i')].map(e=>[parseInt(e.style.gridColumn)-1,parseInt(e.style.gridRow)-1]);
const invalid=cells.findIndex((_,i)=>!shape.every(([dx,dy])=>i%8+dx<8&&Math.floor(i/8)+dy<8&&!cells[(Math.floor(i/8)+dy)*8+i%8+dx].classList.contains('filled')));cells[invalid].click()})()");
            await WaitScript(web,"document.querySelector('.gs-score').textContent===window.blockScore","invalid placement preserves score");
            await c.ExecuteScriptAsync("document.querySelector('.game-bar button[title=重新開始]').click()");
            var point=Json.Obj(Json.Parse(await c.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('.block-piece'),r=p.getBoundingClientRect(),b=document.querySelector('.block-board').getBoundingClientRect(),w=Number(p.querySelector('.block-mini').style.getPropertyValue('--cols')),cell=b.width/8;return {x:r.x+r.width/2,y:r.y+r.height/2,dx:b.x+cell*((w-1)/2+.5),dy:b.y+cell*.5+48}})()")));
            await DockTouch(web,Json.Num(point,"x"),Json.Num(point,"y"),Json.Num(point,"dx"),Json.Num(point,"dy"));
            await WaitScript(web,"Number(document.querySelector('.gs-score').textContent)>0","real touch drag placement");
            await c.ExecuteScriptAsync("window.blockScore=document.querySelector('.gs-score').textContent");
            var r=Json.Obj(Json.Parse(await c.ExecuteScriptAsync("(()=>{const r=document.querySelectorAll('.block-piece')[1].getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()")));
            await c.CallDevToolsProtocolMethodAsync("Input.dispatchTouchEvent","{\"type\":\"touchStart\",\"touchPoints\":[{\"x\":"+Json.Num(r,"x")+",\"y\":"+Json.Num(r,"y")+",\"id\":1}]}");
            await c.CallDevToolsProtocolMethodAsync("Input.dispatchTouchEvent","{\"type\":\"touchCancel\",\"touchPoints\":[]}");
            await WaitScript(web,"document.querySelector('.gs-score').textContent===window.blockScore && !document.querySelector('.block-cell.ghost')","cancelled block touch does not place");
        }

        static async Task FloodInputChecks(WebView2 web)
        {
            var c=web.CoreWebView2;
            await c.ExecuteScriptAsync("window.floodBefore=document.querySelector('.flood-board').innerHTML;document.querySelector('.flood-choice:not(:disabled)').click();document.querySelector('.arcade-tools button:first-child').click()");
            await WaitScript(web,"document.querySelector('.flood-board').innerHTML===window.floodBefore","flood undo restores original board");
            await c.ExecuteScriptAsync(@"(async()=>{
try {const rules=await import('./js/games/arcade-model.js'),el=document.querySelector('.flood-board'),palette=['#ee749b','#8b74dc','#4eafd4','#55b59e','#e8ac48','#de8264'];
const board=[...el.children].map(c=>palette.indexOf(c.style.getPropertyValue('--color'))),size=Number(el.style.getPropertyValue('--size'));
for(const color of rules.floodPlan(board,size,5))document.querySelectorAll('.flood-choice')[color].click();window.floodSolved=true;
}catch(e){window.arcadeErrors.push(e.message)}})()");
            await WaitScript(web,"window.floodSolved && !document.querySelector('.flood-game .arcade-overlay').classList.contains('hidden') && Number(document.querySelector('.gs-score').textContent)>0","flood actual UI win within budget");
            await CaptureMusic(web,"arcade-flood-win.png");
        }

        static async Task TowerInputChecks(WebView2 web)
        {
            var c=web.CoreWebView2;
            await c.ExecuteScriptAsync("document.querySelector('.tower-drop').click()");
            await WaitScript(web,"document.querySelector('.tower-facts b').textContent==='1' && Number(document.querySelector('.gs-score').textContent)>0","tower successful platform drop");
            await c.ExecuteScriptAsync("document.querySelector('.tower-bottom .arcade-tool').click();window.towerPaused=document.querySelector('.tower-canvas').toDataURL()");
            await Task.Delay(150);
            await WaitScript(web,"document.querySelector('.tower-canvas').toDataURL()===window.towerPaused && !document.querySelector('.tower-game .arcade-overlay').classList.contains('hidden')","tower paused canvas stops animating");
            await c.ExecuteScriptAsync("(async()=>{const r=await import('./js/core/router.js');await r.go('home');await r.go('play')})()");
            await WaitScript(web,"document.querySelector('.page.on.play-page') && !document.querySelector('.tower-game .arcade-overlay').classList.contains('hidden') && document.querySelector('.tower-facts b').textContent==='1'","tower retained on navigation and requires explicit resume");
            await c.ExecuteScriptAsync("document.querySelector('.tower-game .arcade-result .gummy').click()");
            await WaitScript(web,"document.querySelector('.tower-game .arcade-overlay').classList.contains('hidden')","tower explicit resume");
        }

        const string ArcadeLayout=@"(()=>{
const page=document.querySelector('.page.on'),layout=document.querySelector('.game-host .arcade-layout'),visible=e=>e.getClientRects().length;
return page.getBoundingClientRect().bottom<=innerHeight+1 && page.scrollWidth<=page.clientWidth+1 && (!layout||layout.scrollWidth<=layout.clientWidth+1) &&
[...page.querySelectorAll('.gc-copy,.arcade-hub-heading .seg,.block-tray,.arcade-facts,.flood-colors,.game-bar,.tower-bottom,.mines-tools,.mines-difficulty')].filter(visible).every(e=>e.scrollWidth<=e.clientWidth+1);
})()";
    }
}
