// Playground: mini games + the pet's room + the Steam library.
import { h, holdSmooth } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { popIn, wobble, squish } from '../core/spring.js';
import { toast, segmented, emptyState } from '../ui/components.js';
import * as bridge from '../core/bridge.js';
import { createPet, getPet, onPetChange, petGain, xpFor } from '../pet/pet.js';

const GAMES = [
  { id: 'mines', name: '踩地雷', icon: 'grid', group: 'new', tag: '推理・排雷', desc: '看懂數字，找出每一塊安全的落點。', c1: '#58b4c4', c2: '#a091e9', load: () => import('../games/mines.js') },
  { id: 'blocks', name: '方塊拼盤', icon: 'grid', group: 'new', tag: '益智・連消', desc: '三塊在手，等一場漂亮的大消除。', c1: '#9b7aef', c2: '#ff91ad', load: () => import('../games/blocks.js') },
  { id: 'tower', name: '疊疊高', icon: 'layers', group: 'new', tag: '反應・高分', desc: '對準、落下。挑戰連續完美落點。', c1: '#59c5bc', c2: '#8c92ea', load: () => import('../games/tower.js') },
  { id: 'flood', name: '彩色佔領', icon: 'sparkle', group: 'new', tag: '策略・闖關', desc: '選一個顏色，把整片棋盤變成你的。', c1: '#efb455', c2: '#ed8d9d', load: () => import('../games/flood.js') },
  { id: 'merge', name: '合成大果凍', icon: 'candy', c1: '#ff8fb1', c2: '#ffb36b', motion: true, load: () => import('../games/merge.js') },
  { id: 'bubbles', name: '泡泡紙', icon: 'sparkle', c1: '#6fd6ff', c2: '#a58bff', motion: true, load: () => import('../games/bubbles.js') },
  { id: 'squishy', name: '捏捏果凍', icon: 'hand', c1: '#8fe388', c2: '#4dd4ac', motion: true, load: () => import('../games/squishy.js') },
  { id: 'g2048', name: '2048', icon: 'grid', c1: '#ffd43b', c2: '#ff9f43', load: () => import('../games/g2048.js') },
  { id: 'breakout', name: '果凍打磚塊', icon: 'bars', c1: '#a58bff', c2: '#ff6f91', motion: true, load: () => import('../games/breakout.js') },
  { id: 'whack', name: '戳戳果凍', icon: 'hand', c1: '#ff6f91', c2: '#ffb36b', motion: true, load: () => import('../games/whack.js') },
  { id: 'pet', name: '寵物屋', icon: 'paw', c1: '#ff9ec4', c2: '#ffd56b' },
];

let root, hub, stage, current = null, currentGame = null, collection = 'new', openVersion = 0, smooth = false, activeTab = 'games';

function syncGameMotion(on) {
  const want = !!on && !!currentGame?.motion;
  if (want !== smooth) { holdSmooth(want); smooth = want; }
  live.gameActive = !!on;
}

export function bestOf(id) { return (store.get('best') || {})[id] || 0; }
function saveBest(id, v) {
  const b = store.get('best') || {};
  if (v > (b[id] || 0)) { b[id] = v; store.set('best', b); return true; }
  return false;
}

function previewArt(g) {
  const art = h('div.gc-art.gc-' + g.id, { 'aria-hidden': 'true' });
  const palette = ['#ee749b','#8b74dc','#4eafd4','#55b59e','#e8ac48'];
  if (g.id === 'mines') {
    const board=h('div.gc-mini-board.gc-mine-board');
    const symbols=['','','1','⚑','','','1','2','','','','1','','','','','1','2','','','','','','',''];
    symbols.forEach((text,i)=>board.append(h('i',{class:i<10&&!text.includes('⚑')?'uncovered':''},text)));
    art.append(board,h('span.gc-orbit','FIRST TAP, SAFE'));
  } else if (g.id === 'blocks' || g.id === 'flood') {
    const board = h('div.gc-mini-board');
    for (let i=0;i<36;i++) {
      const empty = g.id==='blocks' && ((i%6>2 && i<24) || i===26 || i===31);
      board.append(h('i', { style: { '--tile': empty ? 'transparent' : palette[(i*7+Math.floor(i/6)*3)%5] }, class: empty ? 'blank' : '' }));
    }
    art.append(board, h('span.gc-orbit', g.id==='blocks'?'+ COMBO':'01 → 100%'));
  } else if (g.id==='tower') {
    art.append(h('div.gc-tower', Array.from({length:7},(_,i)=>h('i', { style: {'--i':i, '--tile':palette[i%5], width:(110-i*8)+'px', marginLeft:(i===6?25:0)+'px'} }))), h('span.gc-orbit','PERFECT!'));
  } else art.append(h('span.gc-symbol', {html:icon(g.icon)}), h('span.gc-orbit',g.id==='pet'?'HELLO, FRIEND':'JUST ONE MORE'));
  return art;
}

function buildHub() {
  const filters = segmented({small:true, value:collection, options:[
    {value:'new',label:'全新挑戰'}, {value:'classic',label:'經典遊戲'}, {value:'relax',label:'放空小物'},
  ], onChange:value=>{collection=value;buildHub();}});
  const selected=GAMES.filter(g=>collection==='new'?g.group==='new':collection==='classic'?['merge','g2048','breakout'].includes(g.id):['bubbles','squishy','whack','pet'].includes(g.id));
  const grid=h('div.arcade-catalog');
  grid.style.setProperty('--games',Math.min(selected.length,4));
  for(const g of selected) {
    const best=g.id==='pet'?`Lv.${getPet().level}`:bestOf(g.id)?`最佳 ${bestOf(g.id)}`:'來創下第一個紀錄';
    const card=h('button.card.game-card',{dataset:{game:g.id}, style:{'--g1':g.c1,'--g2':g.c2}},
      previewArt(g),h('div.gc-copy',h('span.gc-tag',g.tag||'隨時玩一局'),h('h2',g.name),h('p',g.desc||'熟悉的玩法，輕鬆挑戰自己的紀錄。'),
        h('div.gc-bottom',h('span.gc-record',best),h('span.gc-start', {html:icon('play')}))));
    card.addEventListener('click',()=>{sfx.boing();open(g);});grid.append(card);
  }
  hub.replaceChildren(h('div.arcade-hub-heading',h('div',h('span.arcade-eyebrow','A LITTLE BREAK, A NEW CHALLENGE'),h('h1',collection==='new'?'今天，挑戰哪一個？':collection==='classic'?'再來一局經典。':'放空一下，也很好。'),h('p','不用安裝、不用連網。選一款，隨時開玩。')),filters),grid);
}
async function open(g) {
  close(true);
  const version = ++openVersion;
  currentGame = g;
  const scoreEl = h('b.num.gs-score', '0');
  const bestEl = h('span.badge');
  const back = h('button.jbtn', { html: icon('back'), title: '返回' });
  const restart = h('button.jbtn', { html: icon('refresh'), title: '重新開始' });
  const host = h('div.game-host');
  const bar = h('div.page-head.game-bar', back, h('div.gs-name', g.name), h('span.sp'), g.id === 'pet' ? null : h('div.gs-box', h('span.label', '分數'), scoreEl), g.id === 'pet' ? null : bestEl, g.id === 'pet' ? null : restart);
  stage.replaceChildren(bar, host);
  hub.classList.add('hidden');
  stage.classList.remove('hidden');
  popIn(host);
  syncGameMotion(true);
  back.addEventListener('click', () => { sfx.soft(); close(); });
  const setBest = () => { bestEl.textContent = '最佳 ' + bestOf(g.id); };
  setBest();
  let recordThisRun = false;
  const api = {
    setScore(n) { if (version === openVersion) scoreEl.textContent = n; },
    over(score) {
      const isBest = saveBest(g.id, score) || recordThisRun;
      recordThisRun = false;
      setBest();
      if (score > 0) petGain({ xp: Math.min(10, 1 + Math.floor(score / 500)), mood: 4 });
      if (isBest && score > 0) { toast('新紀錄！' + score, 'trophy'); sfx.success(); }
    },
    best: () => bestOf(g.id),
    saveBest: (v) => { const r = saveBest(g.id, v); recordThisRun = recordThisRun || r; setBest(); return r; },
  };
  if (g.id === 'pet') { current = { destroy: petRoom(host) }; return; }
  try {
    const mod = (await g.load()).default;
    if (version !== openVersion || activeTab !== 'games' || !root.classList.contains('on')) return;
    const inst = mod.mount(host, api);
    current = inst;
    restart.addEventListener('click', () => { sfx.whoosh(); inst.restart?.(); });
  } catch (e) {
    if (version === openVersion) { close(); toast('遊戲暫時無法開啟，請再試一次'); }
    console.error(e);
  }
}

function close(silent) {
  openVersion++;
  if (current) { try { current.destroy && current.destroy(); } catch (e) { console.error(e); } current = null; }
  syncGameMotion(false);
  currentGame = null;
  if (!stage) return;
  stage.replaceChildren();
  stage.classList.add('hidden');
  hub.classList.toggle('hidden', activeTab !== 'games');
  if (!silent) buildHub();
}

function petRoom(host) {
  const canvas = h('canvas.room-canvas');
  const name = h('div.room-name');
  const lv = h('div.room-lv');
  const xp = h('div.room-xp', h('i'));
  const mood = h('div.room-bar', h('i'));
  const food = h('div.room-bar.food', h('i'));
  const counts = h('div.room-counts');
  const feed = h('button.gummy', h('span', { html: icon('candy') }), '餵糖果');
  const cheer = h('button.gummy.ghost', h('span', { html: icon('sparkle') }), '加油');
  const room = h('div.room', h('div.card.room-stage', canvas, h('div.room-floor')),
    h('div.card.room-side', name, lv, xp,
      h('div.room-k', h('span', { html: icon('heart') }), '心情'), mood,
      h('div.room-k', h('span', { html: icon('candy') }), '飽足'), food,
      counts, h('div.col.room-btns', feed, cheer)));
  host.appendChild(room);
  const pet = createPet(canvas, { scale: 0.72 });
  feed.addEventListener('click', () => pet.feed());
  cheer.addEventListener('click', () => { pet.cheer(); sfx.giggle(); petGain({ mood: 1 }); });
  const render = (s) => {
    name.textContent = store.get('pet.name');
    lv.textContent = 'Lv.' + s.level;
    xp.firstChild.style.width = Math.min(100, (s.xp / xpFor(s.level)) * 100) + '%';
    mood.firstChild.style.width = s.mood + '%';
    food.firstChild.style.width = s.hunger + '%';
    counts.innerHTML = `<span>${icon('hand')} 摸摸 ${s.pets || 0}</span><span>${icon('candy')} 餵食 ${s.feeds || 0}</span>`;
  };
  render(getPet());
  const off = onPetChange(render);
  return () => off();
}

// ================================================================ soundboard (A3)

let soundGrid = null;

function renderSound() {
  if (!soundGrid) return;
  soundGrid.replaceChildren(h('div.photos-loading', h('div.yt-blob')));
  bridge.call('sounds.list').then((list) => {
    if (!soundGrid) return;
    if (!list.length) { soundGrid.replaceChildren(emptyState('把 mp3 / wav 丟進「音樂\\Jelly Panel 音效」資料夾，這裡就會出現按鈕')); return; }
    soundGrid.replaceChildren(...list.map((s) => {
      const t = h('button.tile.sound-tile', { style: { '--c': 'var(--accent)' } },
        h('span.tile-ic', { html: icon('wave') }),
        h('span.tile-label.ellipsis', s.name));
      t.addEventListener('click', () => { sfx.pop(1.1); wobble(t, 0.18); bridge.call('sounds.play', { file: s.file }).catch(() => {}); });
      return t;
    }));
    [...soundGrid.children].forEach((c, i) => popIn(c, i * 20));
  }).catch(() => soundGrid.replaceChildren(emptyState('音效清單讀取失敗')));
}

// ================================================================ steam (A4)

let steamGrid = null, steamLoaded = false;

function renderSteam(el) {
  if (!steamGrid) return;
  steamGrid.replaceChildren(h('div.photos-loading', h('div.yt-blob')));
  bridge.call('steam.list').then((games) => {
    if (!steamGrid) return;
    if (!games.length) {
      steamGrid.replaceChildren(emptyState('找不到 Steam 或沒有已安裝的遊戲'));
      return;
    }
    steamGrid.replaceChildren(...games.map((g) => {
      const t = h('button.tile.steam-tile', { style: { '--c': 'var(--accent)' } },
        g.cover ? h('img', { src: `https://img.jellypanel/icon?s=192&p=${encodeURIComponent(g.cover)}`, loading: 'lazy' })
                : h('span.tile-ic', { html: icon('gamepad') }),
        h('span.tile-label.ellipsis', g.name));
      t.addEventListener('click', () => { sfx.pop(1.1); wobble(t, 0.15); bridge.call('steam.launch', { appid: g.appid }).catch(() => {}); });
      return t;
    }));
    [...steamGrid.children].forEach((c, i) => popIn(c, i * 20));
  }).catch(() => steamGrid.replaceChildren(emptyState('Steam 讀取失敗')));
}

function openSteam() {
  sfx.tap();
  bridge.call('sys.launch', { target: 'steam://open/games' }).catch(() => {});
}

// ================================================================ page

export default {
  mount(el) {
    root = el;
    el.classList.add('play-page');
    hub = h('div.game-hub');
    stage = h('div.game-stage.hidden');
    soundGrid = h('div.sound-grid.hidden');
    steamGrid = h('div.steam-grid.hidden');
    const saved = store.get('play.tab');
    activeTab = ['steam', 'sound'].includes(saved) ? saved : 'games';
    const tab = segmented({
      options: [{ value: 'games', label: '小遊戲', icon: 'gamepad' }, { value: 'sound', label: '音效', icon: 'wave' }, { value: 'steam', label: 'Steam', icon: 'rocket' }],
      value: activeTab, small: true,
      onChange: (v) => {
        activeTab = v;
        close(true);
        store.set('play.tab', v);
        hub.classList.toggle('hidden', v !== 'games');
        stage.classList.add('hidden');
        soundGrid.classList.toggle('hidden', v !== 'sound');
        steamGrid.classList.toggle('hidden', v !== 'steam');
        if (v === 'games') buildHub();
        if (v === 'sound') renderSound();
        if (v === 'steam') renderSteam(el);
      },
    });
    const steamBtn = h('button.gummy.sm.ghost', h('span', { html: icon('rocket') }), '開啟 Steam');
    steamBtn.addEventListener('click', openSteam);
    el.append(
      h('div.page-head', h('div.ph-title', h('span', { html: icon('gamepad') }), h('b', '遊樂場')), h('span.sp'), steamBtn, tab),
      hub, stage, soundGrid, steamGrid);
    if (saved === 'steam') { hub.classList.add('hidden'); steamGrid.classList.remove('hidden'); renderSteam(el); }
    else if (saved === 'sound') { hub.classList.add('hidden'); soundGrid.classList.remove('hidden'); renderSound(); }
    buildHub();
  },
  show() {
    if (current) { syncGameMotion(true); current.resume?.(); return; }
    if (!soundGrid.classList.contains('hidden')) renderSound();
    else if (!steamGrid.classList.contains('hidden')) renderSteam(root);
    else buildHub();
  },
  hide() { syncGameMotion(false); if (current?.pause) current.pause(); else close(true); },
  reselect() { if (current) { sfx.soft(); close(); } },
};
void wobble;
