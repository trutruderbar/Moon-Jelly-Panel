import { h } from '../core/util.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { segmented } from '../ui/components.js';
import { newMines, revealMine, flagMine, chordMine } from './mines-model.js';

const MODES={easy:{name:'入門',size:9,mines:10},normal:{name:'標準',size:12,mines:24},hard:{name:'挑戰',size:16,mines:40}};
const FLAG='<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M6 21V4m0 1c5-4 7 4 13 0v10c-6 4-8-4-13 0M3 21h6"/></svg>';
const MINE='<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><circle cx="12" cy="12" r="5" fill="currentColor"/><path d="M12 2v3m0 14v3M2 12h3m14 0h3M5 5l2 2m10 10 2 2M5 19l2-2M17 7l2-2"/></svg>';
const timeText=ms=>{const seconds=Math.floor(ms/1000);return Math.floor(seconds/60)+':'+String(seconds%60).padStart(2,'0');};

export default {
  mount(host,api) {
    host.classList.add('mines-host');
    let mode='easy',tool='reveal',state,cells=[],paused=false,destroyed=false,elapsed=0,started=null,timer=0,contact=null,suppress=null,large=false;
    const board=h('div.mines-board',{role:'group','aria-label':'踩地雷棋盤'});
    const viewport=h('div.mines-viewport',board);
    const remaining=h('b.num'),clock=h('b.num','0:00'),record=h('b.num','—');
    const message=h('div.arcade-message',{'aria-live':'polite'},'第一格有保護，選個位置開始吧。');
    const tools=segmented({small:true,value:tool,options:[{value:'reveal',label:'翻格',icon:'eye'},{value:'flag',label:'插旗',icon:'pin'}],onChange:v=>{cancelContact();tool=v;message.textContent=v==='flag'?'插旗模式：點一下標記，再點一下取消。':'翻格模式：小心數字周圍的地雷。';}});
    tools.classList.add('mines-tools');
    const modes=segmented({small:true,value:mode,options:Object.entries(MODES).map(([value,c])=>({value,label:c.name})),onChange:v=>{mode=v;restart();}});
    modes.classList.add('mines-difficulty');
    const caption=h('span.mines-board-caption','首格保護 · 翻開全部安全格就獲勝');
    const zoom=h('button.arcade-tool.mines-zoom',{'aria-pressed':'false',onclick:()=>{
      cancelContact();large=!large;viewport.classList.toggle('large',large);zoom.textContent=large?'縮回棋盤':'放大棋盤';zoom.setAttribute('aria-pressed',String(large));
      caption.textContent=large?'棋盤已放大，可滑動或捲動查看其他格子':'首格保護 · 翻開全部安全格就獲勝';
    }},'放大棋盤');
    const overlay=h('div.arcade-overlay.hidden');
    const shell=h('div.arcade-layout.mines-game',h('div.arcade-main',viewport,caption),
      h('aside.arcade-guide.mines-guide',h('span.arcade-eyebrow','THINK BEFORE YOU TAP'),h('h2','每一個數字，\n都是下一步的線索。'),
        h('p','數字是周圍八格的地雷數。用旗子標記可疑位置，翻開所有安全格就過關。'),tools,modes,
        h('div.arcade-facts',h('div',h('span','剩餘旗子'),remaining),h('div',h('span','用時'),clock)),
        h('div.mines-record',h('span','此難度最快'),record),message,zoom,
        h('p.arcade-tip','觸控長按可插旗，也能切換插旗模式；滑動棋盤可捲動。滑鼠右鍵插旗，點已翻開的數字可快速翻開周圍（旗數需相符）。方向鍵移動、Enter 翻格、F 插旗。')),overlay);
    host.append(shell);

    function milliseconds(){return elapsed+(started===null?0:performance.now()-started);}
    function stopClock(){if(started!==null){elapsed+=performance.now()-started;started=null;}clearInterval(timer);timer=0;clock.textContent=timeText(elapsed);}
    function startClock(){if(timer||paused||document.hidden||state.status!=='playing'||destroyed)return;started=performance.now();timer=setInterval(()=>{clock.textContent=timeText(milliseconds());},1000);}
    function bestTime(){const value=(store.get('best')||{})['mines.time.'+mode];return typeof value==='number'&&Number.isFinite(value)&&value>=0?value:null;}
    function render() {
      const done=state.status==='lost'||state.status==='won';
      remaining.textContent=String(state.mineCount-state.flags.filter(Boolean).length);
      const fastest=bestTime();record.textContent=fastest===null?'—':timeText(fastest);
      let opened=0;
      for(let i=0;i<cells.length;i++) {
        const cell=cells[i],open=state.revealed[i],mine=state.mines?.[i],flag=state.flags[i],wrong=state.status==='lost'&&flag&&!mine;
        cell.classList.toggle('open',open);cell.classList.toggle('flagged',flag);cell.classList.toggle('detonated',state.hit===i);cell.classList.toggle('wrong',wrong);
        cell.dataset.number=open&&!mine?String(state.counts[i]):'';
        cell.dataset.open=String(open);cell.dataset.flagged=String(flag);
        cell.innerHTML=wrong?'×':flag?FLAG:(open||done)&&mine?MINE:open&&state.counts[i]>0?String(state.counts[i]):'';
        cell.disabled=done;
        const label=wrong?'旗子放錯了':flag?'已插旗':open?(mine?'地雷':state.counts[i]+' 顆相鄰地雷'):'尚未翻開';
        cell.setAttribute('aria-label',`第 ${Math.floor(i/state.width)+1} 列，第 ${i%state.width+1} 格，${label}`);
        if(open&&!mine)opened++;
      }
      api.setScore(opened*10);
    }
    function finish() {
      stopClock();cancelContact();
      const won=state.status==='won',seconds=Math.floor(elapsed/1000);
      if(won) {
        const times=store.get('best')||{},previous=bestTime();
        if(previous===null||elapsed<previous){times['mines.time.'+mode]=Math.round(elapsed);store.set('best',times);}
        const score=(state.revealed.length-state.mineCount)*10+Math.max(0,2000-seconds*4);
        api.setScore(score);api.over(score);sfx.success();
      } else sfx.fail();
      overlay.replaceChildren(h('div.arcade-result',h('span.arcade-eyebrow',won?'ALL CLEAR':'ONE MORE TRY'),h('h2',won?'安全過關，漂亮！':'踩到地雷了'),
        h('strong.num',timeText(elapsed)),h('p',won?`${MODES[mode].name} · ${state.mineCount} 顆地雷，全部排除。`:'紅色是踩中的地雷，× 是放錯的旗子。下一盤再試一次。'),
        h('button.gummy',{onclick:restart},won?'再挑戰一盤':'重新開始'),
        h('button.arcade-tool',{onclick:()=>overlay.classList.add('hidden')},'查看棋盤')));
      overlay.classList.remove('hidden');
      const fastest=bestTime();record.textContent=fastest===null?'—':timeText(fastest);
    }
    function change(next) {
      if(next===state)return;
      state=next;render();
      if(state.status==='won'||state.status==='lost')finish();
      else {startClock();sfx.soft();}
    }
    function reveal(index){if(paused||destroyed)return;change(state.revealed[index]?chordMine(state,index):revealMine(state,index));}
    function flag(index){if(paused||destroyed)return;const next=flagMine(state,index);if(next===state&&!state.flags[index]&&!state.revealed[index]&&state.status!=='won'&&state.status!=='lost')message.textContent='旗子已用完，先取消一面不確定的旗子。';change(next);}
    function act(index){tool==='flag'?flag(index):reveal(index);}
    function cancelContact(){if(contact){clearTimeout(contact.timer);suppress={index:contact.index,until:performance.now()+800};contact=null;}}
    function buildCells() {
      board.style.setProperty('--cols',state.width);
      cells=Array.from({length:state.revealed.length},(_,index)=>{
        const cell=h('button.mines-cell',{'data-index':index,onclick:e=>{
          if(e.detail>0&&suppress?.index===index&&suppress.until>performance.now()){e.preventDefault();return;}act(index);
        },oncontextmenu:e=>{
          e.preventDefault();if(contact?.index===index||(suppress?.index===index&&suppress.until>performance.now()))return;flag(index);
        }});
        cell.addEventListener('pointerdown',e=>{
          if(!e.isPrimary||e.button!==0||e.pointerType==='mouse'||paused||['won','lost'].includes(state.status))return;
          cancelContact();contact={id:e.pointerId,index,x:e.clientX,y:e.clientY,long:false,moved:false,timer:0};
          cell.setPointerCapture(e.pointerId);
          contact.timer=setTimeout(()=>{if(contact?.id!==e.pointerId||contact.moved)return;contact.long=true;suppress={index,until:performance.now()+800};flag(index);},480);
        });
        cell.addEventListener('pointermove',e=>{
          if(contact?.id!==e.pointerId)return;
          if(Math.hypot(e.clientX-contact.x,e.clientY-contact.y)>12){contact.moved=true;clearTimeout(contact.timer);}
        });
        cell.addEventListener('pointerup',e=>{
          if(contact?.id!==e.pointerId)return;
          const tap=!contact.long&&!contact.moved;clearTimeout(contact.timer);contact=null;suppress={index,until:performance.now()+800};
          if(tap)act(index);
        });
        for(const event of ['pointercancel','lostpointercapture'])cell.addEventListener(event,e=>{if(contact?.id===e.pointerId)cancelContact();});
        cell.addEventListener('keydown',e=>{
          if(e.ctrlKey||e.altKey||e.metaKey)return;
          const delta={ArrowLeft:-1,ArrowRight:1,ArrowUp:-state.width,ArrowDown:state.width}[e.key];
          if(delta){e.preventDefault();let target=index+delta;if(e.key==='ArrowLeft'&&index%state.width===0)target=index;if(e.key==='ArrowRight'&&index%state.width===state.width-1)target=index;cells[Math.max(0,Math.min(cells.length-1,target))].focus();}
          if(e.key.toLowerCase()==='f'&&!e.repeat){e.preventDefault();flag(index);}
          if(e.key==='Enter'){e.preventDefault();if(!e.repeat)reveal(index);}
        });
        return cell;
      });
      board.replaceChildren(...cells);
    }
    function restart(){stopClock();cancelContact();paused=false;elapsed=0;state=newMines(MODES[mode].size,MODES[mode].size,MODES[mode].mines);overlay.classList.add('hidden');clock.textContent='0:00';message.textContent='第一格有保護，選個位置開始吧。';buildCells();viewport.scrollTo(0,0);render();}
    function continueGame(){if(document.hidden)return;paused=false;overlay.classList.add('hidden');startClock();}
    function pause(){
      cancelContact();paused=true;if(state.status!=='playing')return;stopClock();
      overlay.replaceChildren(h('div.arcade-result',h('span.arcade-eyebrow','TAKE YOUR TIME'),h('h2','這一盤先暫停'),h('p','計時已停止，回來後按繼續就能接著玩。'),h('button.gummy',{onclick:continueGame},'繼續排雷')));overlay.classList.remove('hidden');
    }
    const visibility=()=>{if(document.hidden)pause();};document.addEventListener('visibilitychange',visibility);
    restart();
    return {restart,pause,resume(){if(state.status==='ready')paused=false;},destroy(){destroyed=true;cancelContact();stopClock();document.removeEventListener('visibilitychange',visibility);shell.remove();host.classList.remove('mines-host');}};
  },
};
