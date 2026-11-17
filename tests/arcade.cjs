const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const ctx=vm.createContext({});
vm.runInContext(fs.readFileSync(path.join(__dirname,'../ui/js/games/arcade-model.js'),'utf8').replace(/export /g,''),ctx);
const rules=vm.runInContext('({BLOCK_SHAPES,blockFits,blockHasMove,placeBlock,blockTray,floodRegion,floodMove,floodPlan,floodPuzzle,stackLanding})',ctx);
const rng=seed=>()=>{seed=(Math.imul(seed,1664525)+1013904223)>>>0;return seed/4294967296;};

test('block placement rejects overlap, wrapping and invalid coordinates without changing the board',()=>{
  const board=Array(64).fill(0);board[9]=1;
  for(const [shape,x,y] of [[[[0,0]],1,1],[[[0,0],[1,0]],7,0],[[[0,0]],0,8],[[[0,0]],-1,0],[[[0,0]],.5,0]])
    assert.equal(rules.placeBlock(board,shape,x,y),null);
  assert.equal(board.reduce((a,b)=>a+b),1);
});
test('crossing row and column clear simultaneously, counting their intersection once',()=>{
  const board=Array(64).fill(0);
  for(let i=1;i<8;i++)board[i]=board[i*8]=1;
  const result=rules.placeBlock(board,[[0,0]],0,0);
  assert.equal(result.lines,2);assert.equal(result.cleared.length,15);assert.equal(result.points,205);
  assert.equal(result.board.filter(Boolean).length,0);assert.equal(board.filter(Boolean).length,14);
});
test('consecutive line clears earn a combo; an ordinary placement resets it',()=>{
  const board=Array(64).fill(0);board.fill(1,0,7);
  const result=rules.placeBlock(board,[[0,0]],7,0,3);
  assert.equal(result.combo,4);assert.equal(result.points,325);
  assert.equal(rules.placeBlock(result.board,[[0,0]],0,1,result.combo).combo,0);
});
test('block game ends only when none of the unused tray pieces can fit',()=>{
  const board=Array(64).fill(1);board[63]=0;
  assert.equal(rules.blockHasMove(board,[null,[[0,0],[1,0]],[[0,0]]]),true);
  assert.equal(rules.blockHasMove(board,[null,[[0,0],[1,0]],null]),false);
  assert.equal(rules.blockHasMove(board,[null,null,null]),false);
  const random=rng(42);
  for(let n=0;n<100;n++)for(const shape of rules.blockTray(random))assert.equal(rules.blockFits(Array(64).fill(0),shape,0,0),true);
});
test('flood expands only orthogonal neighbors and a repeated color costs no move',()=>{
  const board=[0,1,2,1,0,2,2,2,2];
  assert.deepEqual([...rules.floodRegion(board,3)],[0]);
  assert.equal(rules.floodMove(board,3,0),null);
  const next=rules.floodMove(board,3,1);
  assert.equal(rules.floodRegion(next,3).size,3);
  assert.equal(board[0],0);
});
test('each generated difficulty has a verified solution within its actual move budget',()=>{
  for(const cfg of [[7,4,3],[9,5,1],[11,6,0]])for(let seed=0;seed<18;seed++) {
    const [size,colors,extra]=cfg,p=rules.floodPuzzle(size,colors,extra,rng(seed));
    let board=p.board;
    assert.equal(p.limit,p.solution.length+extra);
    for(const color of p.solution){assert.notEqual(color,board[0]);const count=rules.floodRegion(board,size).size;board=rules.floodMove(board,size,color);assert.ok(rules.floodRegion(board,size).size>count);}
    assert.equal(rules.floodRegion(board,size).size,size*size);
    assert.ok(p.solution.length<=p.limit);
  }
  assert.ok(rules.floodPuzzle(7,4,3,()=>0).solution.length>0);
});
test('flood hints produce a route from an arbitrary mid-game board',()=>{
  const p=rules.floodPuzzle(9,5,1,rng(321));let board=p.board;
  for(const color of [1,3,0,2,4])board=rules.floodMove(board,9,color)||board;
  for(const color of rules.floodPlan(board,9,5))board=rules.floodMove(board,9,color);
  assert.equal(rules.floodRegion(board,9).size,81);
});
test('tower cuts only the non-overlapping part and misses do not award points',()=>{
  const base={x:0,width:100};
  assert.equal(rules.stackLanding(base,{x:100,width:100}),null);
  assert.equal(rules.stackLanding(base,{x:-101,width:100}),null);
  for(const x of [-40,40]){
    const r=rules.stackLanding(base,{x,width:100},4);
    assert.equal(r.width,60);assert.equal(r.cut.width,40);assert.equal(r.streak,0);assert.equal(r.points,10);
    assert.equal(r.x,Math.max(0,x));
  }
});
test('perfect tower drops preserve width and a streak restores width within the starting cap',()=>{
  const r=rules.stackLanding({x:0,width:90},{x:2,width:90},2);
  assert.equal(r.perfect,true);assert.equal(r.streak,3);assert.equal(r.width,98);assert.equal(r.x,-4);
  assert.equal(rules.stackLanding({x:0,width:240},{x:1,width:240},8).width,240);
  assert.equal(rules.stackLanding({x:0,width:10},{x:1,width:10}).perfect,false);
});

test('tower consumes animation frames only while playing and requires explicit resume after a pause',()=>{
  const nodes=[],events=new Map(),frames=new Set();let smooth=0,disposed=0;
  const h=(selector,props,...children)=>{
    if(props&&typeof props!=='object'){children.unshift(props);props={};}
    const classes=new Set(selector.split('.').slice(1));
    const node={selector,children,events:{},classList:{add:c=>classes.add(c),remove:c=>classes.delete(c)},
      append(...c){this.children.push(...c);},replaceChildren(...c){this.children=c;},
      addEventListener(e,f){this.events[e]=f;},focus(){},remove(){this.removed=true;}};
    for(const [key,v]of Object.entries(props||{}))if(key.startsWith('on'))node.events[key.slice(2)]=v;
    nodes.push(node);return node;
  };
  const gradient={addColorStop(){}};
  const canvas=new Proxy({}, {get:(_,key)=>key==='createLinearGradient'?()=>gradient:()=>{},set:()=>true});
  const doc={hidden:false,addEventListener:(n,f)=>events.set(n,f),removeEventListener:n=>events.delete(n)};
  const c=vm.createContext({h,stackLanding:rules.stackLanding,document:doc,cssVar:()=>'#eeeeee',
    fitCanvas:()=>({ctx:canvas,w:560,h:600,dispose(){disposed++;}}),
    loop:f=>{frames.add(f);return()=>frames.delete(f);},holdSmooth:on=>{smooth+=on?1:-1;},sfx:{success(){},pop(){},fail(){}},
  });
  const source=fs.readFileSync(path.join(__dirname,'../ui/js/games/tower.js'),'utf8').replace(/^import .*;\r?\n/gm,'').replace('export default','const game =');
  vm.runInContext(source,c);
  const host=h('div'),api={setScore(){},best:()=>0,saveBest(){},over(){}};
  const instance=vm.runInContext('game',c).mount(host,api);
  const click=text=>{const button=nodes.findLast(n=>n.selector.startsWith('button')&&n.children.includes(text));assert.ok(button,text);button.events.click();};
  assert.deepEqual([frames.size,smooth],[0,0]);
  click('開始挑戰');assert.deepEqual([frames.size,smooth],[1,1]);
  instance.pause();assert.deepEqual([frames.size,smooth],[0,0]);
  instance.resume();assert.deepEqual([frames.size,smooth],[0,0]);
  click('繼續疊高');assert.deepEqual([frames.size,smooth],[1,1]);
  instance.restart();assert.deepEqual([frames.size,smooth],[0,0]);
  click('開始挑戰');doc.hidden=true;events.get('visibilitychange')();
  assert.deepEqual([frames.size,smooth],[0,0]);
  instance.destroy();assert.equal(disposed,1);assert.equal(events.size,0);
});
