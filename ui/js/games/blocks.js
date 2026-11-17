import { h } from '../core/util.js';
import { sfx } from '../core/sound.js';
import { blockFits, blockHasMove, placeBlock, blockTray } from './arcade-model.js';

const COLORS=['#9b7aef','#ff849e','#59c7b7'];
export default {
  mount(host,api) {
    let board, tray, selected=-1, score=0, combo=0, ended=false, paused=false, drag=null, target=null, reported=false;
    const status=h('div.arcade-message',{'aria-live':'polite'},'先選一塊，再點棋盤放下。');
    const chain=h('b','自由擺放'), cleared=h('b.num','0');
    let totalLines=0;
    const boardEl=h('div.block-board',{role:'group','aria-label':'8 乘 8 方塊棋盤'});
    const cells=Array.from({length:64},(_,i)=>h('button.block-cell',{
      'aria-label':`第 ${Math.floor(i/8)+1} 列，第 ${i%8+1} 格`,
      'data-cell':i, onclick:()=>place(i%8,Math.floor(i/8)),
      onpointerenter:()=>preview(i%8,Math.floor(i/8)),
    }));
    boardEl.append(...cells);
    const trayEl=h('div.block-tray');
    const overlay=h('div.arcade-overlay.hidden');
    const shell=h('div.arcade-layout.blocks-game',
      h('div.arcade-main',h('div.arcade-board-wrap',boardEl),trayEl),
      h('aside.arcade-guide',h('span.arcade-eyebrow','PLAN · PLACE · COMBO'),h('h2','留一點空間，\n等一次大消除。'),
        h('p','每次給你三塊。填滿整行或整列就會消除，連續消除能拿更多分。'),
        h('div.arcade-facts',h('div',h('span','連擊'),chain),h('div',h('span','已消除'),cleared)),
        status,h('p.arcade-tip','點選方塊後，點棋盤的左上落點。也可以直接拖進棋盤。鍵盤 1–3 選塊，方向鍵移動，Enter 放下。')),
      overlay);
    host.append(shell);
    function preview(x,y) {
      target={x,y};
      cells.forEach(c=>c.classList.remove('ghost','invalid'));
      const shape=tray[selected];
      if(!shape || ended || paused) return;
      const ok=blockFits(board,shape,x,y);
      for(const [dx,dy] of shape) if(x+dx>=0&&x+dx<8&&y+dy>=0&&y+dy<8) cells[(y+dy)*8+x+dx].classList.add(ok?'ghost':'invalid');
    }
    function render() {
      board.forEach((value,i)=>{
        cells[i].classList.toggle('filled',!!value);
        cells[i].style.setProperty('--piece',COLORS[(value-1)%3]||'transparent');
        cells[i].setAttribute('aria-label',`第 ${Math.floor(i/8)+1} 列，第 ${i%8+1} 格${value?'，已佔用':''}`);
      });
      trayEl.replaceChildren(...tray.map((shape,i)=>{
        const piece=h('button.block-piece'+(selected===i?'.selected':''),{
          disabled:!shape, 'aria-label':`第 ${i+1} 塊${shape?'，'+shape.length+' 格':'，已放置'}`,
          'aria-pressed':String(selected===i), style:{'--piece':COLORS[i]},
        });
        if(shape) {
          const w=Math.max(...shape.map(p=>p[0]))+1, height=Math.max(...shape.map(p=>p[1]))+1;
          const mini=h('span.block-mini',{style:{'--cols':w,'--rows':height}});
          for(const [x,y] of shape) mini.append(h('i',{style:{gridColumn:x+1,gridRow:y+1}}));
          piece.append(mini,h('span.block-piece-number',String(i+1)));
          piece.addEventListener('pointerdown',e=>{
            if(ended||paused||e.button!==0||!e.isPrimary) return;
            selected=i; target=null;
            [...trayEl.children].forEach((p,j)=>{p.classList.toggle('selected',j===i);p.setAttribute('aria-pressed',String(j===i));});
            drag={id:e.pointerId,x:e.clientX,y:e.clientY,moved:false};
            piece.setPointerCapture(e.pointerId);
          });
          piece.addEventListener('pointermove',e=>{
            if(!drag||drag.id!==e.pointerId) return;
            if(Math.hypot(e.clientX-drag.x,e.clientY-drag.y)>8) drag.moved=true;
            if(!drag.moved) return;
            const r=boardEl.getBoundingClientRect(), cell=r.width/8;
            preview(Math.floor((e.clientX-r.left)/cell-(w-1)/2),Math.floor((e.clientY-r.top-(e.pointerType==='touch'?48:8))/cell));
          });
          piece.addEventListener('pointerup',e=>{
            if(!drag||drag.id!==e.pointerId) return;
            const moved=drag.moved; drag=null;
            if(moved&&target) place(target.x,target.y);
          });
          const cancel=()=>{drag=null;target=null;cells.forEach(c=>c.classList.remove('ghost','invalid'));};
          piece.addEventListener('pointercancel',cancel);
          piece.addEventListener('lostpointercapture',()=>{if(drag)cancel();});
          piece.addEventListener('click',()=>{
            if(ended||paused||!tray[i]) return;
            selected=i; render(); shell.focus({preventScroll:true});
          });
        } else piece.append(h('span.block-used','✓'));
        return piece;
      }));
      chain.textContent=combo?'×'+combo+' 連消':'等待連消'; cleared.textContent=String(totalLines);
      api.setScore(score);
      if(score>api.best()) api.saveBest(score);
    }
    function place(x,y) {
      if(ended||paused||selected<0) return;
      const result=placeBlock(board,tray[selected],x,y,combo,selected+1);
      if(!result) {status.textContent='這裡放不下，換個落點試試。';sfx.soft();return;}
      board=result.board;score+=result.points;combo=result.combo;totalLines+=result.lines;
      tray[selected]=null;selected=-1;target=null;
      cells.forEach(c=>c.classList.remove('ghost','invalid'));
      if(result.lines) {
        status.textContent=`${result.lines>1?'漂亮！同時消除 '+result.lines+' 條':'消除成功'} · +${result.points} 分`;
        result.cleared.forEach(i=>cells[i].animate([{background:COLORS[0],scale:1.12},{scale:1}],{duration:350}));
        sfx.success();
      } else {status.textContent='+'+result.points+' 分 · 想想下一塊要留在哪。';sfx.pop();}
      if(tray.every(p=>!p)) tray=blockTray();
      render();
      if(!blockHasMove(board,tray)) {
        ended=true; finish();
        overlay.replaceChildren(h('div.arcade-result',h('span.arcade-eyebrow','NICE RUN'),h('h2','這盤拼得很精彩'),h('strong.num',String(score)),h('p',`消除 ${totalLines} 條，剩下的方塊都放不下了。`),h('button.gummy',{onclick:restart},'再挑戰一次')));
        overlay.classList.remove('hidden');
      }
    }
    function finish() {if(!reported&&score>0){reported=true;api.over(score);}}
    function restart() {
      finish();board=Array(64).fill(0);tray=blockTray();selected=-1;score=combo=totalLines=0;ended=reported=false;
      drag=target=null;overlay.classList.add('hidden');status.textContent='先選一塊，再點棋盤放下。';render();
    }
    shell.addEventListener('keydown',e=>{
      if(ended||paused||e.altKey||e.ctrlKey||e.metaKey)return;
      if(/^[123]$/.test(e.key)&&tray[Number(e.key)-1]) {selected=Number(e.key)-1;render();shell.focus({preventScroll:true});e.preventDefault();}
      const delta={ArrowLeft:[-1,0],ArrowRight:[1,0],ArrowUp:[0,-1],ArrowDown:[0,1]}[e.key];
      if(delta){const t=target||{x:0,y:0};preview(Math.max(0,Math.min(7,t.x+delta[0])),Math.max(0,Math.min(7,t.y+delta[1])));shell.focus({preventScroll:true});e.preventDefault();}
      if(e.key==='Enter'&&target&&e.target===shell){e.preventDefault();place(target.x,target.y);}
    });
    shell.tabIndex=0;
    restart();
    return {restart,pause(){paused=true;drag=target=null;cells.forEach(c=>c.classList.remove('ghost','invalid'));},resume(){paused=false;},destroy(){finish();shell.remove();}};
  },
};
