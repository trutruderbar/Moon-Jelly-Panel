const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const ctx=vm.createContext({});
vm.runInContext(fs.readFileSync(path.join(__dirname,'../ui/js/games/mines-model.js'),'utf8').replace(/export /g,''),ctx);
const r=vm.runInContext('({newMines,mineNeighbors,revealMine,flagMine,chordMine})',ctx);
const rng=seed=>()=>{seed=(Math.imul(seed,1664525)+1013904223)>>>0;return seed/4294967296;};
const fixture=()=>({...r.newMines(3,3,1),mines:[false,false,false,false,false,false,false,false,true],counts:[0,0,0,0,1,1,0,1,-1],status:'playing'});

test('mines neighbors respect corners and row boundaries',()=>{
  assert.deepEqual([...r.mineNeighbors(0,9,9)],[1,9,10]);
  assert.deepEqual([...r.mineNeighbors(8,9,9)],[7,16,17]);
  assert.equal(r.mineNeighbors(40,9,9).length,8);
});
test('all difficulties defer mine generation and protect the first square and its neighbors',()=>{
  for(const [size,count]of [[9,10],[12,24],[16,40]])for(const first of [0,size-1,size*(size-1),size*size-1,Math.floor(size*size/2)])for(let seed=0;seed<8;seed++){
    const initial=r.newMines(size,size,count);
    assert.equal(initial.mines,null);
    const next=r.revealMine(initial,first,rng(seed));
    assert.equal(next.mines.filter(Boolean).length,count);
    for(const i of [first,...r.mineNeighbors(first,size,size)])assert.equal(next.mines[i],false);
    assert.equal(next.counts[first],0);assert.equal(next.revealed[first],true);
    assert.notEqual(next.status,'lost');assert.equal(initial.mines,null);
  }
});
test('generated counts equal an independent neighboring-mine count',()=>{
  const s=r.revealMine(r.newMines(12,12,24),0,rng(32));
  s.counts.forEach((value,i)=>{
    if(s.mines[i]){assert.equal(value,-1);return;}
    let expected=0;
    for(let y=0;y<12;y++)for(let x=0;x<12;x++)if(Math.abs(i%12-x)<=1&&Math.abs(Math.floor(i/12)-y)<=1&&s.mines[y*12+x])expected++;
    assert.equal(value,expected);
  });
});
test('flags do not start or reveal a board and cannot exceed the mine count',()=>{
  const initial=r.newMines(9,9,10);let s=initial;
  for(let i=0;i<10;i++)s=r.flagMine(s,i);
  assert.equal(s.mines,null);assert.equal(s.status,'ready');
  assert.equal(r.flagMine(s,11),s);assert.equal(r.revealMine(s,0),s);
  s=r.flagMine(s,0);assert.equal(s.flags.filter(Boolean).length,9);
  assert.equal(initial.flags.filter(Boolean).length,0);
});
test('empty-area expansion respects flags; revealing all safe squares wins without guessing flag locations',()=>{
  let s=r.flagMine(fixture(),0);
  s=r.revealMine(s,1);
  assert.equal(s.revealed[0],false);assert.equal(s.revealed[8],false);assert.equal(s.status,'playing');
  s=r.flagMine(s,0);s=r.revealMine(s,0);
  assert.equal(s.status,'won');assert.deepEqual([...s.flags],[false,false,false,false,false,false,false,false,true]);
  assert.equal(s.revealed.filter(Boolean).length,8);
});
test('a mine hit ends the game and future actions are inert',()=>{
  const initial=fixture(),s=r.revealMine(initial,8);
  assert.equal(s.status,'lost');assert.equal(s.hit,8);
  assert.equal(initial.revealed[8],false);
  assert.equal(r.revealMine(s,0),s);assert.equal(r.flagMine(s,0),s);assert.equal(r.chordMine(s,4),s);
});
test('chording requires matching flags, and correct flags can finish the board',()=>{
  let s=r.revealMine(fixture(),4);
  assert.equal(r.chordMine(s,4),s);
  assert.equal(r.flagMine(s,4),s);
  s=r.flagMine(s,8);s=r.chordMine(s,4);
  assert.equal(s.status,'won');assert.equal(s.revealed[8],false);
});
test('a matching count with a misplaced flag can detonate an unflagged mine',()=>{
  let s=r.revealMine(fixture(),4);s=r.flagMine(s,0);s=r.chordMine(s,4);
  assert.equal(s.status,'lost');assert.equal(s.hit,8);assert.equal(s.flags[0],true);
});
test('invalid cells and terminal boards cannot generate, move or reveal mines',()=>{
  const s=r.newMines(9,9,10);
  for(const index of [-1,81,1.5,NaN]){assert.equal(r.revealMine(s,index),s);assert.equal(r.flagMine(s,index),s);assert.equal(r.chordMine(s,index),s);}
  assert.throws(()=>r.newMines(1,9,1));assert.throws(()=>r.newMines(9,9,81));
  const dense=r.revealMine(r.newMines(2,2,3),0,()=>0);
  assert.equal(dense.mines[0],false);assert.equal(dense.status,'won');
  const before=JSON.stringify(dense.mines);r.revealMine(dense,1);assert.equal(JSON.stringify(dense.mines),before);
});
