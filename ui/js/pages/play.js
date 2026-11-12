// Playground: mini games + the pet's room + the Steam library.
import { h, fitCanvas, loop, rand, holdSmooth } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { popIn, wobble, squish } from '../core/spring.js';
import { toast, segmented, emptyState } from '../ui/components.js';
import * as bridge from '../core/bridge.js';
import { createPet, getPet, onPetChange, petGain, xpFor } from '../pet/pet.js';

const GAMES = [
  { id: 'merge', name: '合成大果凍', icon: 'candy', c1: '#ff8fb1', c2: '#ffb36b', load: () => import('../games/merge.js') },
  { id: 'bubbles', name: '泡泡紙', icon: 'sparkle', c1: '#6fd6ff', c2: '#a58bff', load: () => import('../games/bubbles.js') },
  { id: 'squishy', name: '捏捏果凍', icon: 'hand', c1: '#8fe388', c2: '#4dd4ac', load: () => import('../games/squishy.js') },
  { id: 'g2048', name: '2048', icon: 'grid', c1: '#ffd43b', c2: '#ff9f43', load: () => import('../games/g2048.js') },
  { id: 'breakout', name: '果凍打磚塊', icon: 'bars', c1: '#a58bff', c2: '#ff6f91', load: () => import('../games/breakout.js') },
  { id: 'whack', name: '戳戳果凍', icon: 'hand', c1: '#ff6f91', c2: '#ffb36b', load: () => import('../games/whack.js') },
  { id: 'pet', name: '寵物屋', icon: 'paw', c1: '#ff9ec4', c2: '#ffd56b' },
];

let root, hub, stage, current = null;

export function bestOf(id) { return (store.get('best') || {})[id] || 0; }
function saveBest(id, v) {
  const b = store.get('best') || {};
  if (v > (b[id] || 0)) { b[id] = v; store.set('best', b); return true; }
  return false;
}

function previewArt(g) {
  const c = h('canvas.gc-art');
  requestAnimationFrame(() => {
    const st = fitCanvas(c);
    const { ctx, w, h: H } = st;
    const blobs = Array.from({ length: 5 }, (_, i) => ({ x: rand(0.15, 0.85) * w, y: rand(0.3, 0.8) * H, r: rand(0.12, 0.24) * H, c: i % 2 ? g.c1 : g.c2 }));
    let t = 0;
    const stop = loop((dt) => {
      if (!c.isConnected) { stop(); return false; }
      if (!root.classList.contains('on') || current) return false;
      t += dt;
      ctx.clearRect(0, 0, w, H);
      blobs.forEach((b, i) => {
        const y = b.y + Math.sin(t * 1.6 + i) * 6;
        const sq = Math.sin(t * 3 + i * 2) * 0.06;
        ctx.save();
        ctx.translate(b.x, y);
        ctx.scale(1 + sq, 1 - sq);
        const gr = ctx.createRadialGradient(-b.r * 0.35, -b.r * 0.4, b.r * 0.1, 0, 0, b.r);
        gr.addColorStop(0, '#fff');
        gr.addColorStop(0.25, b.c);
        gr.addColorStop(1, b.c);
        ctx.fillStyle = gr;
        ctx.globalAlpha = 0.92;
        ctx.beginPath();
        ctx.arc(0, 0, b.r, 0, Math.PI * 2);
        ctx.fill();
        ctx.restore();
      });
    });
  });
  return c;
}

function buildHub() {
  hub.replaceChildren(...GAMES.map((g) => {
    const best = g.id === 'pet' ? `Lv.${getPet().level}` : bestOf(g.id) ? `最佳 ${bestOf(g.id)}` : '';
    const card = h('button.card.game-card', { style: { '--g1': g.c1, '--g2': g.c2 } },
      previewArt(g),
      h('div.gc-bottom', h('span.gc-ic', { html: icon(g.icon) }), h('b', g.name), h('span.sp'), best ? h('span.badge', best) : null));
    card.addEventListener('click', () => { sfx.boing(); open(g); });
    return card;
  }));
  [...hub.children].forEach((c, i) => popIn(c, i * 50));
}

async function open(g) {
  close(true);
  const scoreEl = h('b.num.gs-score');
  const bestEl = h('span.badge');
  const back = h('button.jbtn', { html: icon('back'), title: '返回' });
  const restart = h('button.jbtn', { html: icon('refresh'), title: '重新開始' });
  const host = h('div.game-host');
  const bar = h('div.page-head.game-bar', back, h('div.gs-name', g.name), h('span.sp'), g.id === 'pet' ? null : h('div.gs-box', h('span.label', '分數'), scoreEl), g.id === 'pet' ? null : bestEl, g.id === 'pet' ? null : restart);
  stage.replaceChildren(bar, host);
  hub.classList.add('hidden');
  stage.classList.remove('hidden');
  popIn(host);
  if (!live.gameActive) holdSmooth(true);
  live.gameActive = true;
  back.addEventListener('click', () => { sfx.soft(); close(); });
  const setBest = () => { bestEl.textContent = '最佳 ' + bestOf(g.id); };
  setBest();
  const api = {
    setScore(n) { scoreEl.textContent = n; },
    over(score) {
      const isBest = saveBest(g.id, score);
      setBest();
      if (score > 0) petGain({ xp: Math.min(10, 1 + Math.floor(score / 500)), mood: 4 });
      if (isBest && score > 0) { toast('新紀錄！' + score, 'trophy'); sfx.success(); }
    },
    best: () => bestOf(g.id),
    saveBest: (v) => { const r = saveBest(g.id, v); setBest(); return r; },
  };
  if (g.id === 'pet') { current = { destroy: petRoom(host) }; return; }
  const mod = (await g.load()).default;
  const inst = mod.mount(host, api);
  current = inst;
  restart.addEventListener('click', () => { sfx.whoosh(); squish(host, 0.05); inst.restart ? inst.restart() : null; });
}

function close(silent) {
  if (current) { try { current.destroy && current.destroy(); } catch (e) { console.error(e); } current = null; }
  if (live.gameActive) holdSmooth(false);
  live.gameActive = false;
  if (!stage) return;
  stage.replaceChildren();
  stage.classList.add('hidden');
  hub.classList.remove('hidden');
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
    const tab = segmented({
      options: [{ value: 'games', label: '小遊戲', icon: 'gamepad' }, { value: 'sound', label: '音效', icon: 'wave' }, { value: 'steam', label: 'Steam', icon: 'rocket' }],
      value: 'games', small: true,
      onChange: (v) => {
        store.set('play.tab', v);
        hub.classList.toggle('hidden', v !== 'games');
        stage.classList.add('hidden');
        soundGrid.classList.toggle('hidden', v !== 'sound');
        steamGrid.classList.toggle('hidden', v !== 'steam');
        if (current) close();
        if (v === 'sound') renderSound();
        if (v === 'steam') renderSteam(el);
      },
    });
    const steamBtn = h('button.gummy.sm.ghost', h('span', { html: icon('rocket') }), '開啟 Steam');
    steamBtn.addEventListener('click', openSteam);
    el.append(
      h('div.page-head', h('div.ph-title', h('span', { html: icon('gamepad') }), h('b', '遊樂場')), h('span.sp'), steamBtn, tab),
      hub, stage, soundGrid, steamGrid);
    const saved = store.get('play.tab');
    if (saved === 'steam') { hub.classList.add('hidden'); steamGrid.classList.remove('hidden'); renderSteam(el); }
    else if (saved === 'sound') { hub.classList.add('hidden'); soundGrid.classList.remove('hidden'); renderSound(); }
    buildHub();
  },
  show() {
    if (current) { if (!live.gameActive) { live.gameActive = true; holdSmooth(true); } return; }
    if (!soundGrid.classList.contains('hidden')) renderSound();
    else if (!steamGrid.classList.contains('hidden')) renderSteam(root);
    else buildHub();
  },
  hide() { if (live.gameActive) holdSmooth(false); live.gameActive = false; if (current && current.pause) current.pause(); },
  reselect() { if (current) { sfx.soft(); close(); } },
};
void wobble;
