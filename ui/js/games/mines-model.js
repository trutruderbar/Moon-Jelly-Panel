// Mines are generated only on the first reveal. Flags never disclose or move a mine.
export function mineNeighbors(index, width, height) {
  const x=index%width,y=Math.floor(index/width),result=[];
  for(let dy=-1;dy<=1;dy++)for(let dx=-1;dx<=1;dx++)
    if((dx||dy)&&x+dx>=0&&x+dx<width&&y+dy>=0&&y+dy<height)result.push((y+dy)*width+x+dx);
  return result;
}
export function newMines(width, height, mineCount) {
  const size=width*height;
  if(!Number.isInteger(width)||!Number.isInteger(height)||width<2||height<2||size>4096||!Number.isInteger(mineCount)||mineCount<1||mineCount>=size)throw Error('Invalid mines board');
  return {width,height,mineCount,mines:null,counts:Array(size).fill(0),revealed:Array(size).fill(false),flags:Array(size).fill(false),status:'ready',hit:-1};
}
function seeded(state, first, random) {
  let excluded=new Set([first,...mineNeighbors(first,state.width,state.height)]);
  // Dense custom boards still protect the first square; normal difficulties protect its neighbors too.
  if(state.revealed.length-excluded.size<state.mineCount)excluded=new Set([first]);
  const candidates=state.revealed.map((_,i)=>i).filter(i=>!excluded.has(i));
  const mines=state.revealed.map(()=>false);
  for(let i=0;i<state.mineCount;i++){
    const offset=Math.max(0,Math.min(candidates.length-i-1,Math.floor(random()*(candidates.length-i))));
    const j=i+offset;[candidates[i],candidates[j]]=[candidates[j],candidates[i]];mines[candidates[i]]=true;
  }
  const counts=mines.map((mine,i)=>mine?-1:mineNeighbors(i,state.width,state.height).filter(n=>mines[n]).length);
  return {...state,mines,counts,status:'playing'};
}
function valid(state,index) {return Number.isInteger(index)&&index>=0&&index<state.revealed.length&&!['won','lost'].includes(state.status);}
function revealMany(state,indices) {
  const revealed=state.revealed.slice(),todo=indices.slice();let hit=-1;
  for(let q=0;q<todo.length;q++) {
    const i=todo[q];if(revealed[i]||state.flags[i])continue;
    revealed[i]=true;
    if(state.mines[i]){if(hit<0)hit=i;continue;}
    if(state.counts[i]===0)for(const n of mineNeighbors(i,state.width,state.height))if(!revealed[n]&&!state.flags[n])todo.push(n);
  }
  const won=hit<0&&revealed.every((open,i)=>open||state.mines[i]);
  return {...state,revealed,hit,status:hit>=0?'lost':won?'won':'playing',flags:won?state.mines.slice():state.flags};
}
export function revealMine(state,index,random=Math.random) {
  if(!valid(state,index)||state.flags[index]||state.revealed[index])return state;
  const next=state.mines?state:seeded(state,index,random);
  return revealMany(next,[index]);
}
export function flagMine(state,index) {
  if(!valid(state,index)||state.revealed[index])return state;
  if(!state.flags[index]&&state.flags.filter(Boolean).length>=state.mineCount)return state;
  const flags=state.flags.slice();flags[index]=!flags[index];return {...state,flags};
}
export function chordMine(state,index) {
  if(!valid(state,index)||!state.mines||!state.revealed[index]||state.counts[index]<=0)return state;
  const neighbors=mineNeighbors(index,state.width,state.height);
  if(neighbors.filter(i=>state.flags[i]).length!==state.counts[index])return state;
  const targets=neighbors.filter(i=>!state.revealed[i]&&!state.flags[i]);
  return targets.length?revealMany(state,targets):state;
}
