// Original, DOM-free rules shared by the three arcade games and their regression checks.
export const BLOCK_SHAPES = [
  [[0,0]], [[0,0],[1,0]], [[0,0],[0,1]], [[0,0],[1,0],[2,0]], [[0,0],[0,1],[0,2]],
  [[0,0],[1,0],[2,0],[3,0]], [[0,0],[0,1],[0,2],[0,3]], [[0,0],[1,0],[0,1],[1,1]],
  [[0,0],[0,1],[1,1]], [[0,0],[1,0],[0,1]], [[0,0],[1,0],[1,1]], [[1,0],[0,1],[1,1]],
  [[0,0],[0,1],[0,2],[1,2]], [[0,0],[1,0],[2,0],[1,1]], [[1,0],[2,0],[0,1],[1,1]],
  [[0,0],[1,0],[1,1],[2,1]], [[0,0],[1,0],[2,0],[0,1],[1,1],[2,1]],
];
export function blockFits(board, shape, x, y, size = 8) {
  return !!shape && Number.isInteger(x) && Number.isInteger(y) && shape.every(([dx,dy]) => x+dx>=0 && x+dx<size && y+dy>=0 && y+dy<size && !board[(y+dy)*size+x+dx]);
}
export function blockHasMove(board, shapes, size = 8) {
  return shapes.some(shape => shape && board.some((_,i) => blockFits(board,shape,i%size,Math.floor(i/size),size)));
}
export function placeBlock(board, shape, x, y, combo = 0, color = 1, size = 8) {
  if (!blockFits(board,shape,x,y,size)) return null;
  const next = board.slice(), clear = new Set();
  for (const [dx,dy] of shape) next[(y+dy)*size+x+dx] = color;
  let lines = 0;
  for (let n=0;n<size;n++) {
    if (Array.from({length:size},(_,i)=>next[n*size+i]).every(Boolean)) { lines++; for(let i=0;i<size;i++) clear.add(n*size+i); }
    if (Array.from({length:size},(_,i)=>next[i*size+n]).every(Boolean)) { lines++; for(let i=0;i<size;i++) clear.add(i*size+n); }
  }
  for (const i of clear) next[i] = 0;
  const streak = lines ? combo+1 : 0;
  return { board:next, cleared:[...clear], lines, combo:streak, points:shape.length*5 + lines*80*Math.min(streak,5) + Math.max(0,lines-1)*40 };
}
export function blockTray(random = Math.random) {
  return Array.from({length:3},()=>BLOCK_SHAPES[Math.min(BLOCK_SHAPES.length-1,Math.floor(random()*BLOCK_SHAPES.length))]);
}

export function floodRegion(board, size) {
  const seen = new Set([0]), todo=[0], color=board[0];
  for (let q=0;q<todo.length;q++) {
    const i=todo[q], x=i%size, y=Math.floor(i/size);
    for (const n of [x>0?i-1:-1,x<size-1?i+1:-1,y>0?i-size:-1,y<size-1?i+size:-1])
      if(n>=0 && !seen.has(n) && board[n]===color) { seen.add(n); todo.push(n); }
  }
  return seen;
}
export function floodMove(board, size, color) {
  if (board[0]===color) return null;
  const next=board.slice();
  for(const i of floodRegion(board,size)) next[i]=color;
  return next;
}
export function floodPlan(board, size, colors) {
  let current=board.slice();
  const moves=[];
  while(floodRegion(current,size).size<current.length) {
    let best=null, bestCount=-1, pick=-1;
    for(let c=0;c<colors;c++) {
      const next=floodMove(current,size,c);
      if(!next) continue;
      const count=floodRegion(next,size).size;
      if(count>bestCount) {best=next;bestCount=count;pick=c;}
    }
    if(!best || bestCount<=floodRegion(current,size).size) throw Error('Flood board cannot expand');
    moves.push(pick); current=best;
  }
  return moves;
}
export function floodPuzzle(size, colors, extra, random=Math.random) {
  const board=Array.from({length:size*size},()=>Math.min(colors-1,Math.floor(random()*colors)));
  // A playable starting position, even when a supplied generator returns a constant.
  if(board.every(c=>c===board[0])) board[board.length-1]=(board[0]+1)%colors;
  const solution=floodPlan(board,size,colors);
  return {board,limit:solution.length+extra,solution};
}

export function stackLanding(base, moving, streak = 0) {
  const delta=moving.x-base.x;
  const perfect=Math.abs(delta)<=Math.min(6,base.width*.07);
  const left=Math.max(base.x,moving.x), right=Math.min(base.x+base.width,moving.x+moving.width);
  if(right-left<=0) return null;
  // Three exact drops restore a little width, capped by the original platform.
  const combo=perfect?streak+1:0, grow=combo>=3?8:0;
  const width=perfect?Math.min(240,base.width+grow):right-left;
  const x=perfect?base.x-(width-base.width)/2:left;
  return {x,width,perfect,streak:combo,points:perfect?20+Math.min(combo,10)*5:10,cut:perfect?null:{x:delta>0?right:moving.x,width:moving.width-(right-left)}};
}
