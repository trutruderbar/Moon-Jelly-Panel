import { h } from '../core/util.js';
import { sfx } from '../core/sound.js';
import { segmented } from '../ui/components.js';
import { floodPuzzle, floodMove, floodRegion, floodPlan } from './arcade-model.js';

const PALETTE=['#ee749b','#8b74dc','#4eafd4','#55b59e','#e8ac48','#de8264'];
const NAMES=['粉紅','紫色','藍色','綠色','金黃','橘色'];
const MODES={easy:{size:7,colors:4,extra:3},normal:{size:9,colors:5,extra:1},hard:{size:11,colors:6,extra:0}};
export default {
  mount(host,api) {
    let mode='normal',cfg,board,initial,limit,moves=0,hints=0,history=[],ended=false,paused=false,reported=false;
    const grid=h('div.flood-board', {role:'group','aria-label':'從左上角擴張的彩色棋盤'});
    const choices=h('div.flood-colors'),counter=h('b.num'),territory=h('b.num'),message=h('div.arcade-message',{'aria-live':'polite'});
    const undo=h('button.arcade-tool',{onclick:()=>{
      if(!history.length||ended||paused)return;board=history.pop();moves--;render();message.textContent='回到上一步，換個方向想想。';
    }},'上一步');
    const hint=h('button.arcade-tool',{onclick:()=>{
      if(ended||paused)return;
      const next=floodPlan(board,cfg.size,cfg.colors)[0];
      if(next===undefined)return;hints++;
      [...choices.children].forEach((b,i)=>b.classList.toggle('hint',i===next));
      message.textContent='試試'+NAMES[next]+'，可以擴大目前的區域。';
    }},'給我提示');
    const overlay=h('div.arcade-overlay.hidden');
    const modes=segmented({small:true,value:mode,options:[{value:'easy',label:'輕鬆'},{value:'normal',label:'標準'},{value:'hard',label:'挑戰'}],onChange:v=>{mode=v;restart();}});
    const shell=h('div.arcade-layout.flood-game',h('div.arcade-main',h('div.arcade-board-wrap',grid),choices),
      h('aside.arcade-guide',h('span.arcade-eyebrow','ONE BOARD · ONE COLOR'),h('h2','下一個顏色，\n可以走多遠？'),
        h('p','從左上角開始，選顏色吞下相鄰色塊。在步數用完前，把整盤變成同一色。'),modes,
        h('div.arcade-facts',h('div',h('span','已用／上限'),counter),h('div',h('span','已佔領'),territory)),
        message,h('div.arcade-tools',undo,hint),h('button.arcade-tool',{onclick:()=>resetBoard()},'重試這一盤'),
        h('p.arcade-tip','每盤都確認有解。顏色按鈕也有數字，按鍵盤 1–6 一樣能玩；提示會降低結算分數。')),overlay);
    shell.tabIndex=0;host.append(shell);
    function choose(color) {
      if(ended||paused)return;
      const next=floodMove(board,cfg.size,color);if(!next)return;
      history.push(board);board=next;moves++;message.textContent='再觀察一下外圍，哪個顏色最值得連上？';sfx.pop();render();
      const won=floodRegion(board,cfg.size).size===board.length;
      if(won||moves>=limit) {
        ended=true;
        const score=won?Math.max(100,1000+(limit-moves)*100-hints*80+(mode==='hard'?300:mode==='easy'?-200:0)):0;
        if(won&&!reported){api.over(score);reported=true;sfx.success();}else if(!won)sfx.fail();
        api.setScore(score);
        const stars=won?(hints?1:moves<=limit-2?3:2):0;
        overlay.replaceChildren(h('div.arcade-result',h('span.arcade-stars',won?'★'.repeat(stars)+'☆'.repeat(3-stars):'再試一次'),
          h('h2',won?'整片色彩，都是你的':'差一點就完成了'),h('strong.num',won?String(score):`${moves} 步`),
          h('p',won?`用了 ${moves} 步 · ${hints?'使用 '+hints+' 次提示':'沒有使用提示'}`:'換一個顏色順序，也許就有新路線。'),
          h('button.gummy',{onclick:won?restart:resetBoard},won?'挑戰下一盤':'重試這一盤'),
          h('button.arcade-tool',{onclick:restart},'換一盤')));
        overlay.classList.remove('hidden');undo.disabled=hint.disabled=true;
      }
    }
    function render() {
      const region=floodRegion(board,cfg.size);
      grid.style.setProperty('--size',cfg.size);
      grid.replaceChildren(...board.map((c,i)=>h('span.flood-cell'+(region.has(i)?'.owned':''),{
        style:{'--color':PALETTE[c]},title:NAMES[c],onclick:()=>choose(c),
      },i===0?'⚑':String(c+1))));
      choices.replaceChildren(...PALETTE.slice(0,cfg.colors).map((color,i)=>h('button.flood-choice',{
        style:{'--color':color},title:NAMES[i], 'aria-label':`${i+1} ${NAMES[i]}`,
        disabled:board[0]===i||ended,onclick:()=>choose(i),
      },String(i+1))));
      counter.textContent=moves+' / '+limit;territory.textContent=Math.round(region.size/board.length*100)+'%';
      undo.disabled=!history.length||ended;hint.disabled=ended;
      api.setScore(Math.round(region.size/board.length*100));
    }
    function resetBoard() {
      board=initial.slice();moves=hints=0;history=[];ended=reported=false;overlay.classList.add('hidden');
      message.textContent='從有旗子的左上角開始。';render();
    }
    function restart() {cfg=MODES[mode];const puzzle=floodPuzzle(cfg.size,cfg.colors,cfg.extra);initial=puzzle.board;limit=puzzle.limit;resetBoard();}
    shell.addEventListener('keydown',e=>{if(!e.repeat&&!e.altKey&&!e.ctrlKey&&!e.metaKey&&/^[1-6]$/.test(e.key)){e.preventDefault();const i=Number(e.key)-1;if(i<cfg.colors)choose(i);}});
    restart();
    return {restart,pause(){paused=true;},resume(){paused=false;},destroy(){shell.remove();}};
  },
};
