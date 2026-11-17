using System;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    static partial class SmokeTests
    {
        static async Task MinesZoomChecks(WebView2 web,int width)
        {
            var c=web.CoreWebView2;
            for(int mode=1;mode<=3;mode++) {
                await c.ExecuteScriptAsync("document.querySelector('.mines-difficulty button:nth-of-type("+mode+")').click()");
                await Task.Delay(80);
                await MinesSquareCheck(web,width,mode,"automatic");
                await c.ExecuteScriptAsync(@"(()=>{
const board=document.querySelector('.mines-board'),cells=[...board.children],tool=document.querySelector('.mines-tools button:last-child');
tool.click();cells[cells.length-1].click();document.querySelector('.mines-tools button:first-of-type').click();
window.mineZoomBefore={width:board.getBoundingClientRect().width,cell:cells[0].getBoundingClientRect().width,html:board.innerHTML,viewport:document.querySelector('.mines-viewport').getBoundingClientRect().toJSON()};
document.querySelector('.mines-zoom').click();})()");
                await Task.Delay(80);
                await MinesSquareCheck(web,width,mode,"zoomed");
                await WaitScript(web,"(()=>{const r=document.querySelector('.mines-viewport').getBoundingClientRect();return Math.abs(r.width-window.mineZoomBefore.viewport.width)<=1&&Math.abs(r.height-window.mineZoomBefore.viewport.height)<=1})()","mines zoom preserves the square display frame dimensions");
                if(await c.ExecuteScriptAsync("document.querySelector('.mines-board').getBoundingClientRect().width>window.mineZoomBefore.width*1.35 && document.querySelector('.mines-cell').getBoundingClientRect().width>window.mineZoomBefore.cell*1.35")!="true") {
                    await CaptureMusic(web,"mines-zoom-failure-"+width+".png");
                    throw new Exception("mines zoom did not enlarge board and cells at "+width+", difficulty "+mode+": "+await c.ExecuteScriptAsync("JSON.stringify({before:window.mineZoomBefore.width,after:document.querySelector('.mines-board').getBoundingClientRect().width,cellBefore:window.mineZoomBefore.cell,cellAfter:document.querySelector('.mines-cell').getBoundingClientRect().width})"));
                }
                await c.ExecuteScriptAsync("document.querySelector('.mines-viewport').scrollTo(10000,10000)");
                await WaitScript(web,"(()=>{const v=document.querySelector('.mines-viewport').getBoundingClientRect(),last=document.querySelector('.mines-board').lastChild.getBoundingClientRect();return last.right<=v.right+1&&last.bottom<=v.bottom+1&&last.left>=v.left&&last.top>=v.top})()","zoomed mines far corner remains reachable");
                if(mode==1) await CaptureMusic(web,"arcade-mines-zoom-"+width+".png");
                await c.ExecuteScriptAsync("document.querySelector('.mines-zoom').click()");
                await Task.Delay(80);
                await MinesSquareCheck(web,width,mode,"restored");
                await WaitScript(web,"Math.abs(document.querySelector('.mines-board').getBoundingClientRect().width-window.mineZoomBefore.width)<=1 && document.querySelector('.mines-board').innerHTML===window.mineZoomBefore.html && document.querySelector('.mines-zoom').getAttribute('aria-pressed')==='false'","mines zoom restores size and preserves every cell and flag");
            }
            await c.ExecuteScriptAsync("document.querySelector('.mines-difficulty button:first-of-type').click()");
        }

        static async Task MinesSquareCheck(WebView2 web,int width,int mode,string phase)
        {
            string measure=@"(()=>{const rect=s=>{const r=document.querySelector(s).getBoundingClientRect();return {width:r.width,height:r.height}},result={viewport:rect('.mines-viewport'),board:rect('.mines-board'),cell:rect('.mines-cell')};return result})()";
            if(await web.CoreWebView2.ExecuteScriptAsync("(()=>{const dimensions="+measure+";return Object.values(dimensions).every(r=>Math.abs(r.width-r.height)<=1)})()")!="true") {
                await CaptureMusic(web,"mines-square-failure-"+width+".png");
                throw new Exception("mines display must stay square at "+width+", difficulty "+mode+", "+phase+": "+await web.CoreWebView2.ExecuteScriptAsync(measure));
            }
        }

        static async Task MineTouch(WebView2 web,int index,int duration,bool cancel)
        {
            var c=web.CoreWebView2;
            var p=Json.Obj(Json.Parse(await c.ExecuteScriptAsync("(()=>{const r=document.querySelectorAll('.mines-cell')["+index+"].getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()")));
            await c.CallDevToolsProtocolMethodAsync("Input.dispatchTouchEvent","{\"type\":\"touchStart\",\"touchPoints\":[{\"x\":"+Json.Num(p,"x")+",\"y\":"+Json.Num(p,"y")+",\"id\":1}]}");
            await Task.Delay(duration);
            await c.CallDevToolsProtocolMethodAsync("Input.dispatchTouchEvent","{\"type\":\""+(cancel?"touchCancel":"touchEnd")+"\",\"touchPoints\":[]}");
        }
        static async Task SeedMines(WebView2 web)
        {
            await web.CoreWebView2.ExecuteScriptAsync(@"window.mineSeedReady=false;(async()=>{
try{const m=await import('./js/games/mines-model.js'),factory=()=>{let s=42;return()=>{s=(Math.imul(s,1664525)+1013904223)>>>0;return s/4294967296}};
window.mineExpected=m.revealMine(m.newMines(9,9,10),0,factory());
const original=Math.random;try{Math.random=factory();document.querySelector('.mines-cell').click()}finally{Math.random=original}
window.mineSeedReady=true;}catch(e){window.arcadeErrors.push(e.message)}})()");
            await WaitScript(web,"window.mineSeedReady && document.querySelector('.mines-cell').dataset.open==='true' && document.querySelector('.mines-cell').dataset.number==='0'","mines first click safe empty opening");
        }
        static async Task MinesInputChecks(WebView2 web)
        {
            var c=web.CoreWebView2;
            await MineTouch(web,80,560,false);
            await Task.Delay(80);
            await WaitScript(web,"document.querySelectorAll('.mines-cell')[80].dataset.flagged==='true' && document.querySelectorAll('.mines-cell')[80].dataset.open==='false' && document.querySelector('.mines-guide .arcade-facts > div:last-child b').textContent==='0:00'","long press flags once without revealing or starting timer");
            await MineTouch(web,79,100,true);
            await WaitScript(web,"document.querySelectorAll('.mines-cell')[79].dataset.flagged==='false' && document.querySelectorAll('.mines-cell')[79].dataset.open==='false'","cancelled mines touch remains closed");
            await c.ExecuteScriptAsync("document.querySelector('.mines-tools button:last-child').click();document.querySelectorAll('.mines-cell')[80].click();document.querySelector('.mines-cell').click()");
            await WaitScript(web,"document.querySelector('.mines-cell').dataset.flagged==='true' && document.querySelector('.mines-cell').dataset.open==='false' && document.querySelectorAll('.mines-cell')[80].dataset.flagged==='false'","flag mode toggles flags without revealing");
            await c.ExecuteScriptAsync("document.querySelector('.mines-cell').click();document.querySelector('.mines-tools button:first-of-type').click()");
            await SeedMines(web);
            await c.ExecuteScriptAsync("document.querySelector('.mines-tools button:last-child').click();window.mineKeyboardIndex=[...document.querySelectorAll('.mines-cell')].findIndex((c,i)=>!window.mineExpected.mines[i]&&window.mineExpected.counts[i]>0&&c.dataset.open==='false');document.querySelectorAll('.mines-cell')[window.mineKeyboardIndex].focus()");
            await c.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyDown\",\"key\":\"Enter\",\"code\":\"Enter\",\"windowsVirtualKeyCode\":13}");
            await c.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyUp\",\"key\":\"Enter\",\"code\":\"Enter\",\"windowsVirtualKeyCode\":13}");
            await WaitScript(web,"document.querySelectorAll('.mines-cell')[window.mineKeyboardIndex].dataset.open==='true' && document.querySelectorAll('.mines-cell')[window.mineKeyboardIndex].dataset.flagged==='false'","keyboard Enter reveals even when the touch flagging tool is selected");
            await c.ExecuteScriptAsync("document.querySelector('.mines-tools button:first-of-type').click()");
            await Task.Delay(1100);
            await WaitScript(web,"document.querySelector('.mines-guide .arcade-facts > div:last-child b').textContent!=='0:00'","mines timer starts only after reveal");
            await c.ExecuteScriptAsync("(async()=>{const r=await import('./js/core/router.js');await r.go('home');await r.go('play')})()");
            await WaitScript(web,"document.querySelector('.page.on.play-page') && !document.querySelector('.mines-game .arcade-overlay').classList.contains('hidden')","mines pauses on navigation");
            await c.ExecuteScriptAsync("window.minePausedClock=document.querySelector('.mines-guide .arcade-facts > div:last-child b').textContent");
            await Task.Delay(1150);
            await WaitScript(web,"document.querySelector('.mines-guide .arcade-facts > div:last-child b').textContent===window.minePausedClock","mines paused clock stays stopped");
            await c.ExecuteScriptAsync("document.querySelector('.mines-game .arcade-result .gummy').click()");
            await WaitScript(web,"document.querySelector('.mines-game .arcade-overlay').classList.contains('hidden')","mines explicit resume");
            await c.ExecuteScriptAsync(@"const cells=[...document.querySelectorAll('.mines-cell')];
window.mineExpected.mines.forEach((mine,i)=>{if(mine)cells[i].dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true,button:2}))});
window.mineFlagIndex=window.mineExpected.mines.findIndex(Boolean);cells[window.mineFlagIndex].focus();");
            await WaitScript(web,"document.querySelectorAll('.mines-cell.flagged').length===10","right click flags known mine positions");
            await c.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyDown\",\"key\":\"f\",\"code\":\"KeyF\",\"windowsVirtualKeyCode\":70}");
            await c.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyUp\",\"key\":\"f\",\"code\":\"KeyF\",\"windowsVirtualKeyCode\":70}");
            await WaitScript(web,"document.querySelectorAll('.mines-cell.flagged').length===9","keyboard F toggles one flag");
            await c.ExecuteScriptAsync(@"document.querySelectorAll('.mines-cell')[window.mineFlagIndex].dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true,button:2}));
(async()=>{const m=await import('./js/games/mines-model.js'),cells=[...document.querySelectorAll('.mines-cell')];
const at=cells.findIndex((c,i)=>c.dataset.open==='true'&&Number(c.dataset.number)>0&&m.mineNeighbors(i,9,9).some(n=>!window.mineExpected.mines[n]&&cells[n].dataset.open==='false'));
if(at<0)throw Error('fixture has no available chord');window.mineChordBefore=cells.filter(c=>c.dataset.open==='true').length;cells[at].click();window.mineChordAfter=cells.filter(c=>c.dataset.open==='true').length;
window.mineExpected.mines.forEach((mine,i)=>{if(!mine)cells[i].click()});window.mineSolved=true;
})().catch(e=>window.arcadeErrors.push(e.message));");
            await WaitScript(web,"window.mineSolved && window.mineChordAfter>window.mineChordBefore && document.querySelector('.mines-game .arcade-result h2').textContent.includes('安全過關') && Number(document.querySelector('.gs-score').textContent)>0","mines chord and complete win");
            await CaptureMusic(web,"arcade-mines-win.png");
            await c.ExecuteScriptAsync("document.querySelector('.game-bar button[title=重新開始]').click()");
            await SeedMines(web);
            await c.ExecuteScriptAsync(@"(()=>{const cells=[...document.querySelectorAll('.mines-cell')],safe=cells.findIndex((c,i)=>!window.mineExpected.mines[i]&&c.dataset.open==='false');
cells[safe].dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true,button:2}));cells[window.mineExpected.mines.findIndex(Boolean)].click()})()");
            await WaitScript(web,"!!document.querySelector('.mines-cell.detonated') && !!document.querySelector('.mines-cell.wrong') && document.querySelector('.mines-game .arcade-result h2').textContent.includes('踩到地雷')","mines loss shows the hit and wrong flag");
            await CaptureMusic(web,"arcade-mines-loss.png");
            await c.ExecuteScriptAsync("document.querySelector('.game-bar button[title=重新開始]').click();document.querySelector('.mines-difficulty button:nth-of-type(2)').click()");
            await WaitScript(web,"document.querySelectorAll('.mines-cell').length===144","medium mines difficulty");
            await c.ExecuteScriptAsync("document.querySelector('.mines-difficulty button:last-child').click();document.querySelector('.mines-zoom').click()");
            await WaitScript(web,"document.querySelectorAll('.mines-cell').length===256 && document.querySelector('.mines-viewport').scrollWidth>document.querySelector('.mines-viewport').clientWidth","large mines board scrolls within viewport");
            await c.ExecuteScriptAsync("document.querySelector('.mines-viewport').scrollTo(10000,10000);document.querySelectorAll('.mines-cell')[255].click()");
            await WaitScript(web,"document.querySelectorAll('.mines-cell')[255].dataset.open==='true' && document.querySelectorAll('.mines-cell')[255].dataset.number==='0'","first-click safety also holds at the far corner of a zoomed board");
            await c.ExecuteScriptAsync("document.querySelector('.mines-zoom').click();document.querySelector('.mines-difficulty button:first-of-type').click();document.documentElement.dataset.theme='night'");
            await Task.Delay(200);
            await CaptureMusic(web,"arcade-mines-night.png");
            await c.ExecuteScriptAsync("document.documentElement.dataset.theme='jelly'");
        }
    }
}
