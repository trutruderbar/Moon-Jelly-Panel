import { h, pad2, WEEK, fmtUptime, fmtRateParts, throttle, fmtTime } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { wobble, popIn, squish } from '../core/spring.js';
import * as bridge from '../core/bridge.js';
import { jellyCup } from '../ui/gauge.js';
import { spark } from '../ui/chart.js';
import { knob, sheet, toast, emptyState, confirmSheet } from '../ui/components.js';
import { createPet, getPet, onPetChange, xpFor } from '../pet/pet.js';
import { deckButtons, runAction, appIconUrl, buttonImage, mediaApps } from '../core/actions.js';
import { artUrl, dominantColor, sourceBadge } from '../core/art.js';
import { go } from '../core/router.js';
import { showStandby } from '../fx/standby.js';

const unsubs = [];
let parts = null;
let notesFlush = null;

// ---- 天氣 (C3)：ipapi.co 定位 + open-meteo 現在天氣，30 分鐘快取
let weather = null, weatherSubs = [];
function onWeather(fn) { weatherSubs.push(fn); }
const WMO = (c) => (c === 0 ? '☀️' : c <= 2 ? '⛅' : c === 3 ? '☁️' : c <= 48 ? '🌫️' : c <= 57 ? '🌦️' : c <= 67 ? '🌧️' : c <= 77 ? '🌨️' : c <= 82 ? '🌧️' : c <= 86 ? '🌨️' : '⛈️');
async function fetchWeather() {
  try {
    const cache = store.get('weather.cache');
    if (cache && Date.now() - cache.at < 30 * 60000) { weather = cache; weatherSubs.forEach((f) => f(weather)); return; }
    const geo = JSON.parse(await bridge.call('net.get', { url: 'https://ipapi.co/json/' }));
    const data = JSON.parse(await bridge.call('net.get', {
      url: `https://api.open-meteo.com/v1/forecast?latitude=${geo.latitude}&longitude=${geo.longitude}&current_weather=true`,
    }));
    weather = { t: Math.round(data.current_weather.temperature), c: data.current_weather.weathercode, city: geo.city || '', at: Date.now() };
    store.set('weather.cache', weather);
    weatherSubs.forEach((f) => f(weather));
  } catch { /* 離線就沒有天氣 */ }
}

function clockCard() {
  const time = h('div.clock-time.num');
  const sec = h('div.clock-sec.num');
  const date = h('div.clock-date');
  const up = h('div.clock-up');
  const el = h('div.card.clock', { style: { gridArea: 'clock' } },
    h('div.clock-row', time, sec), date, up);
  let lastMin = -1;
  const tick = () => {
    const d = new Date();
    if (d.getMinutes() !== lastMin) {
      lastMin = d.getMinutes();
      time.innerHTML = `${pad2(d.getHours())}<span class="colon">:</span>${pad2(d.getMinutes())}`;
      const hr = d.getHours();
      const greet = hr < 5 ? '夜深了' : hr < 11 ? '早安' : hr < 14 ? '午安' : hr < 18 ? '下午好' : '晚安';
      date.innerHTML = `${d.getMonth() + 1} 月 ${d.getDate()} 日　星期${WEEK[d.getDay()]}<span class="greet">${greet}</span>`;
      if (lastMin % 1 === 0) popIn(time);
    }
    sec.textContent = pad2(d.getSeconds());
    const s = live.stats;
    if (s && s.sys) {
      const b = s.battery;
      const w = weather ? `<span class="clock-batt">${WMO(weather.c)} ${weather.t}°C${weather.city ? '　' + weather.city : ''}</span>` : '';
      up.innerHTML = `${icon('clock')}<span>已開機 ${fmtUptime(s.sys.uptime)}</span>` + w +
        (b ? `<span class="clock-batt${b.pct <= 20 && !b.plugged ? ' low' : ''}">${icon(b.charging ? 'batteryCharge' : 'battery')}${b.pct}%</span>` : '');
    }
  };
  tick();
  onWeather(() => tick());
  const timer = setInterval(tick, 1000);
  el.addEventListener('click', () => { sfx.tap(); showStandby(); });
  el.dispose = () => clearInterval(timer);
  return el;
}

function musicCard() {
  const art = h('div.np-art');
  const title = h('div.np-title');
  const artist = h('div.np-artist');
  const src = h('div.np-src');
  const bar = h('div.np-bar', h('i'));
  const cur = h('span.num'), dur = h('span.num');
  const playBtn = h('button.gummy.round', { html: icon('play') });
  const prevBtn = h('button.jbtn', { html: icon('prev') });
  const nextBtn = h('button.jbtn', { html: icon('next') });
  const body = h('div.np-body', h('div.np-info', src, title, artist), h('div.np-prog', bar, h('div.np-times', cur, dur)), h('div.np-ctl', prevBtn, playBtn, nextBtn));
  const empty = h('div.np-empty');
  const el = h('div.card.np', { style: { gridArea: 'music' } }, h('div.np-tint'), art, body, empty);
  let artKey = null;

  const cmd = (action) => { const s = live.session(); bridge.call('media.cmd', { action, id: s && s.id }).catch(() => {}); };
  playBtn.addEventListener('click', () => { cmd('toggle'); sfx.tap(); });
  prevBtn.addEventListener('click', () => cmd('prev'));
  nextBtn.addEventListener('click', () => cmd('next'));
  art.addEventListener('click', () => go('media'));
  title.addEventListener('click', () => go('media'));

  // Launchers: the music apps this PC actually uses (see mediaApps), plus the built-in YouTube.
  const buildEmpty = async () => {
    const apps = await mediaApps(3);
    const launchers = apps.map((a) => ({ label: a.name, img: appIconUrl(a.id, 48), run: () => runAction({ type: 'app', id: a.id }) }));
    launchers.push({ label: 'YouTube', ic: 'youtube', run: () => go('youtube') });
    empty.replaceChildren(
      emptyState('現在很安靜'),
      h('div.row', { style: { justifyContent: 'center', flexWrap: 'wrap' } }, launchers.map((l) =>
        h('button.chip', { onclick: () => { sfx.tap(); l.run(); } }, l.img ? h('img', { src: l.img }) : h('span', { html: icon(l.ic) }), h('span.ellipsis', { style: { maxWidth: '140px' } }, l.label)))),
    );
  };
  let wasIdle = null;

  const render = () => {
    const s = live.session();
    el.classList.toggle('idle', !s);
    if (!s !== wasIdle) { wasIdle = !s; if (!s) buildEmpty(); }
    if (!s) return;
    title.textContent = s.title || '未知的歌曲';
    artist.textContent = s.artist || s.album || '';
    src.innerHTML = '';
    const badge = sourceBadge(s);
    if (badge) src.append(badge);
    src.append(h('span', s.app));
    playBtn.innerHTML = icon(s.status === 'playing' ? 'pause' : 'play');
    prevBtn.disabled = !s.canPrev; nextBtn.disabled = !s.canNext;
    if (s.art !== artKey) {
      artKey = s.art;
      const url = artUrl(s.art);
      art.style.backgroundImage = url ? `url("${url}")` : '';
      art.classList.toggle('noart', !url);
      art.innerHTML = url ? '' : icon('music');
      if (url) dominantColor(url).then((c) => { if (artKey === s.art && c) el.style.setProperty('--tint', c); });
      else el.style.removeProperty('--tint');
      squish(art, 0.12);
    }
    el.classList.toggle('playing', s.status === 'playing');
  };
  const progress = () => {
    const s = live.session();
    if (!s) return;
    const p = live.position(s);
    bar.firstChild.style.width = s.dur > 0 ? (p / s.dur) * 100 + '%' : '0%';
    cur.textContent = fmtTime(p);
    dur.textContent = s.dur > 0 ? fmtTime(s.dur) : '';
  };
  render();
  const timer = setInterval(progress, 500);
  unsubs.push(live.on('media', () => { render(); progress(); }));
  el.dispose = () => clearInterval(timer);
  return el;
}

function volumeCard() {
  const send = throttle((v) => bridge.call('audio.volume', { value: v }).catch(() => {}), 50);
  const kb = knob({ label: '音量', onInput: (v) => { if (live.audio) live.audio.volume = v; send(v); } });
  const mute = h('button.jbtn', { html: icon('volume'), title: '靜音' });
  const dev = h('button.chip.dev-chip');
  const el = h('div.card.vol', { style: { gridArea: 'vol' } }, h('div.card-title', h('span', { html: icon('volume') }), h('span', '主音量'), h('span.sp'), mute), h('div.vol-knob', kb), dev);
  const render = () => {
    const a = live.audio;
    if (!a) return;
    kb.setValue(a.volume >= 0 ? a.volume : 0);
    mute.innerHTML = icon(a.mute ? 'mute' : 'volume');
    mute.classList.toggle('on', !!a.mute);
    el.classList.toggle('muted', !!a.mute);
    const d = (a.render || []).find((x) => x.id === a.defaultRender);
    dev.innerHTML = `${icon(formIcon(d && d.form))}<span class="ellipsis">${d ? (d.iface || d.name) : '沒有輸出裝置'}</span>${icon('down')}`;
  };
  mute.addEventListener('click', () => {
    const a = live.audio;
    if (!a) return;
    a.mute = !a.mute;
    render();
    bridge.call('audio.mute', { mute: a.mute }).catch(() => {});
    wobble(kb, 0.08);
  });
  dev.addEventListener('click', () => pickOutput());
  unsubs.push(live.on('audio', render));
  unsubs.push(live.on('meters', (m) => kb.setLevel(Math.max(m.l, m.r))));
  render();
  return el;
}

export function formIcon(form) {
  switch (form) {
    case 3: case 5: return 'headphones';
    case 9: return 'display';
    case 4: return 'mic';
    default: return 'speaker';
  }
}

export function pickOutput() {
  const a = live.audio;
  if (!a) return;
  const list = h('div.dev-list');
  const s = sheet({ title: '輸出裝置', body: list });
  for (const d of a.render || []) {
    const b = h('button.dev-card' + (d.id === a.defaultRender ? '.on' : ''),
      h('div.dev-ic', { html: icon(formIcon(d.form)) }),
      h('div.grow', h('div.dev-name.ellipsis', d.iface || d.name), h('div.sub.ellipsis', d.desc || '')),
      d.id === a.defaultRender ? h('span', { html: icon('check') }) : null);
    b.addEventListener('click', async () => {
      sfx.pop();
      wobble(b, 0.12);
      try {
        live.audio = await bridge.call('audio.default', { id: d.id });
        live.emit('audio', live.audio);
        toast('已切換到 ' + (d.iface || d.name), formIcon(d.form));
      } catch { /* ignore */ }
      setTimeout(s.close, 250);
    });
    list.appendChild(b);
  }
}

function cupCard(area, label, ic) {
  const cup = jellyCup({ label, icon: icon(ic) });
  const el = h('div.card.cup-card', { style: { gridArea: area } }, cup);
  el.cup = cup;
  el.addEventListener('dblclick', () => go('monitor'));
  return el;
}

function netCard() {
  const down = h('div.net-v.big-num');
  const up = h('div.net-v.big-num');
  const canvas = h('canvas.net-chart');
  const el = h('div.card.net', { style: { gridArea: 'net' } },
    h('div.card-title', h('span', { html: icon('updown') }), h('span', '網路'), h('span.sp'), h('span.sub.net-name')),
    h('div.net-row', h('div.net-col', h('span.net-k.down', '↓ 下載'), down), h('div.net-col', h('span.net-k.up', '↑ 上傳'), up)),
    canvas);
  const ch = spark(canvas, { colors: ['--accent', '--accent-2'], minMax: 64 * 1024, points: 60 });
  el.update = (s) => {
    if (!s.net) return;
    const [dv, du] = fmtRateParts(s.net.down), [uv, uu] = fmtRateParts(s.net.up);
    down.innerHTML = `${dv}<span class="unit">${du}</span>`;
    up.innerHTML = `${uv}<span class="unit">${uu}</span>`;
    el.querySelector('.net-name').textContent = s.net.ip || '';
    ch.draw([live.hist.down, live.hist.up]);
  };
  return el;
}

function petCard() {
  const canvas = h('canvas.pet-canvas');
  const name = h('div.pet-name');
  const lv = h('span.badge');
  const mood = h('div.pet-meter', h('i'));
  const food = h('div.pet-meter.food', h('i'));
  const feed = h('button.jbtn.sm', { html: icon('candy'), title: '餵食' });
  const el = h('div.card.pet-card', { style: { gridArea: 'pet' } }, canvas,
    h('div.pet-hud', h('div.row', name, lv), h('div.pet-meters', h('span', { html: icon('heart') }), mood, h('span', { html: icon('candy') }), food)),
    h('div.pet-actions', feed));
  const pet = createPet(canvas, { scale: 0.95 });
  feed.addEventListener('click', () => { pet.feed(); wobble(feed, 0.2); });
  const render = (s) => {
    name.textContent = store.get('pet.name');
    lv.textContent = 'Lv.' + s.level;
    mood.firstChild.style.width = s.mood + '%';
    food.firstChild.style.width = s.hunger + '%';
    lv.title = `${Math.floor(s.xp)} / ${xpFor(s.level)}`;
  };
  render(getPet());
  unsubs.push(onPetChange(render));
  unsubs.push(store.on('pet.name', () => render(getPet())));
  return el;
}

function notesCard() {
  const tabs = h('div.note-tabs');
  const area = h('textarea.note-area', { placeholder: '想到什麼就寫下來…' });
  const todoList = h('div.todo-list');
  const todoInput = h('input.todo-input', { placeholder: '加一個待辦，按 Enter…' });
  const todoBox = h('div.todo-box.hidden', todoList, todoInput);
  const addBtn = h('button.jbtn.sm', { title: '新增便條', html: icon('plus') });
  const addTodoBtn = h('button.jbtn.sm', { title: '新增待辦清單', html: icon('check') });
  const delBtn = h('button.jbtn.sm', { title: '刪除這則便條', html: icon('trash') });
  const el = h('div.card.note', { style: { gridArea: 'note' } },
    h('div.card-title', h('span', { html: icon('note') }), h('span', '便條'), h('span.sp'), addBtn, addTodoBtn, delBtn), tabs, area, todoBox);

  let notes = [], sel = 0, saveTimer = 0;
  const isTodo = (n) => n && n.type === 'todo';

  const titleOf = (n) => {
    if (isTodo(n)) {
      const first = (n.items || []).find((x) => x.x && x.x.trim());
      return first ? '✓ ' + (first.x.length > 10 ? first.x.slice(0, 10) + '…' : first.x) : '新待辦';
    }
    const line = (n.text || '').split('\n').map((s) => s.trim()).find(Boolean);
    return line ? (line.length > 12 ? line.slice(0, 12) + '…' : line) : '新便條';
  };

  const renderTabs = () => {
    tabs.replaceChildren(...notes.map((n, i) => {
      const t = h('button.note-tab' + (i === sel ? '.on' : ''), titleOf(n));
      t.addEventListener('click', () => { if (i !== sel) { sfx.tick(); select(i); } });
      return t;
    }));
    const active = tabs.children[sel];
    if (active) tabs.scrollTo({ left: Math.max(0, active.offsetLeft - 8), behavior: 'smooth' });
  };

  /** Notes are saved as a whole; typing debounces, and switching, deleting, blurring or closing flush right away. */
  const saveNow = () => { clearTimeout(saveTimer); bridge.send('notes.save', { notes }); };
  const save = (soon) => { clearTimeout(saveTimer); saveTimer = setTimeout(saveNow, soon ? 500 : 0); };

  const select = (i) => {
    sel = Math.max(0, Math.min(i, notes.length - 1));
    const n = notes[sel];
    const todo = isTodo(n);
    area.classList.toggle('hidden', todo);
    todoBox.classList.toggle('hidden', !todo);
    if (todo) renderTodo(n);
    else area.value = n ? n.text || '' : '';
    renderTabs();
    store.set('note.last', n && n.id);
  };

  const addNote = (kind) => {
    const n = kind === 'todo'
      ? { id: Math.random().toString(36).slice(2, 10), type: 'todo', items: [], t: Date.now() }
      : { id: Math.random().toString(36).slice(2, 10), text: '', t: Date.now() };
    notes.unshift(n);
    select(0);
    save(true);
    sfx.pop(1.2);
    if (kind !== 'todo') try { area.focus(); } catch { /* not focusable right now */ }
    else try { todoInput.focus(); } catch { }
  };

  addBtn.addEventListener('click', () => addNote('note'));
  addTodoBtn.addEventListener('click', () => addNote('todo'));
  delBtn.addEventListener('click', async () => {
    if (!notes.length) return;
    const n = notes[sel];
    if (notes.length === 1) {
      if (isTodo(n) ? !(n.items || []).length : !n.text) return;
      const ok = await confirmSheet({ title: '清空這則便條？', ok: '清空', danger: true });
      if (!ok) return;
      if (isTodo(n)) n.items = []; else n.text = '';
      select(sel);
      save(true);
      return;
    }
    const ok = await confirmSheet({ title: `刪除「${titleOf(n)}」？`, text: '這則便條會被刪掉，救不回來。', ok: '刪除', danger: true });
    if (!ok) return;
    notes.splice(sel, 1);
    select(Math.max(0, sel - 1));
    save(true);
    toast('便條已刪除', 'trash');
  });

  area.addEventListener('input', () => {
    const n = notes[sel];
    if (!n) return;
    n.text = area.value;
    n.t = Date.now();
    const active = tabs.children[sel];
    if (active) active.textContent = titleOf(n);
    save(true);
  });
  area.addEventListener('blur', saveNow);
  window.addEventListener('beforeunload', saveNow);
  el.flushNotes = saveNow;

  // ---- 待辦清單 (B5)：打勾、劃掉、完成的沉底
  const renderTodo = (n) => {
    const items = n.items || [];
    const sorted = items.map((x, i) => ({ x, i })).sort((a, b) => (a.x.d ? 1 : 0) - (b.x.d ? 1 : 0));
    todoList.replaceChildren(...sorted.map(({ x, i }) => {
      const row = h('div.todo-row' + (x.d ? '.done' : ''), h('i.tcheck', { html: icon('check') }), h('span.ellipsis', x.x), h('button.tdel', { html: icon('close') }));
      row.addEventListener('click', (e) => {
        if (e.target.closest('.tdel')) {
          items.splice(i, 1);
          sfx.soft();
        } else {
          x.d = !x.d;
          sfx.tick();
        }
        n.t = Date.now();
        renderTodo(n);
        renderTabs();
        save(true);
      });
      return row;
    }));
    if (!items.length) todoList.appendChild(h('div.todo-empty', '還沒有待辦，下面加一個'));
  };
  todoInput.addEventListener('keydown', (e) => {
    if (e.key !== 'Enter') return;
    const v = todoInput.value.trim();
    if (!v) return;
    const n = notes[sel];
    if (!isTodo(n)) return;
    (n.items = n.items || []).push({ x: v, d: false });
    todoInput.value = '';
    n.t = Date.now();
    renderTodo(n);
    renderTabs();
    save(true);
    sfx.tick();
  });

  bridge.call('notes.list').then((list) => {
    notes = (list || []).map((n) => ({
      id: n.id || Math.random().toString(36).slice(2, 10),
      type: n.type, text: n.text || '', items: Array.isArray(n.items) ? n.items : [], t: n.t || 0,
    }));
    if (!notes.length) notes = [{ id: 'a' + Date.now().toString(36), text: '', t: Date.now() }];
    const lastId = store.get('note.last');
    const idx = notes.findIndex((n) => n.id === lastId);
    sel = idx >= 0 ? idx : 0;
    select(sel);
  }).catch(() => {
    // Running outside the host: keep a local note so typing still works.
    notes = notes.length ? notes : [{ id: 'a' + Date.now().toString(36), text: '', t: Date.now() }];
    sel = 0;
    select(0);
  });

  return el;
}

function deckCard() {
  const grid = h('div.quick-grid');
  const el = h('div.card.quick', { style: { gridArea: 'deck' } },
    h('div.card-title', h('span', { html: icon('grid') }), h('span', '快捷鍵'), h('span.sp'), h('button.chip', { onclick: () => go('deck') }, '全部', h('span', { html: icon('forward') }))), grid);
  const render = async () => {
    const btns = (await deckButtons()).slice(0, 10);
    grid.replaceChildren(...btns.map((b) => {
      const t = h('button.tile', { style: { '--c': b.color || 'var(--accent)' } },
        buttonImage(b, 64) ? h('img', { src: buttonImage(b, 64) }) : h('span.tile-ic', { html: icon(b.icon || 'sparkle') }),
        h('span.tile-label.ellipsis', b.label));
      t.addEventListener('click', () => { sfx.pop(1.2); runAction(b.action).catch(() => toast('動作失敗', 'info')); });
      return t;
    }));
  };
  render();
  unsubs.push(store.on('deck', render));
  return el;
}

function mount(el) {
  el.classList.add('home-page');
  const grid = h('div.home');
  const cpu = cupCard('cpu', 'CPU', 'cpu');
  const gpu = cupCard('gpu', 'GPU', 'gpu');
  const ram = cupCard('ram', '記憶體', 'memory');
  const net = netCard();
  const notes = notesCard();
  notesFlush = notes.flushNotes;
  grid.append(clockCard(), musicCard(), volumeCard(), cpu, gpu, ram, net, notes, petCard(), deckCard());
  el.appendChild(grid);
  parts = { cpu, gpu, ram, net };
  [...grid.children].forEach((c, i) => popIn(c, i * 45));

  // Machines without readable GPU numbers simply don't get a GPU cup; the other cups widen.
  const setGpuVisible = (on) => { gpu.style.display = on ? '' : 'none'; grid.classList.toggle('no-gpu', !on); };
  setGpuVisible(!live.static || live.static.gpuLive !== false);
  unsubs.push(live.on('static', (st) => setGpuVisible(st.gpuLive !== false)));

  const gb = (n) => (n / 1073741824).toFixed(1);
  const onStats = (s) => {
    if (s.cpu) {
      const parts = [];
      if (s.cpu.mhz) parts.push((s.cpu.mhz / 1000).toFixed(2) + ' GHz');
      if (s.hw && s.hw.cpuTemp) parts.push(Math.round(s.hw.cpuTemp) + '°C');
      cpu.cup.set(s.cpu.total, { subText: parts.join(' · ') });
    }
    const g = s.gpu && s.gpu[0];
    if (g) {
      const parts = [];
      if (g.temp != null) parts.push(g.temp + '°C');
      if (g.power != null) parts.push(Math.round(g.power) + ' W');
      if (!parts.length && g.memTotal) parts.push(`${gb(g.memUsed)} / ${gb(g.memTotal)} GB`);
      gpu.cup.set(g.util || 0, { subText: parts.join(' · ') });
    }
    if (s.mem) ram.cup.set(s.mem.pct, { subText: `${gb(s.mem.used)} / ${(s.mem.total / 1073741824).toFixed(0)} GB` });
    net.update(s);
  };
  if (live.stats) onStats(live.stats);
  unsubs.push(live.on('stats', onStats));
  unsubs.push(live.on('theme', () => { cpu.cup.refreshTheme(); gpu.cup.refreshTheme(); ram.cup.refreshTheme(); }));
}

let meterSub = null;
export default {
  mount,
  show() { meterSub = bridge.subscribe('meters'); },
  hide() { if (meterSub) { meterSub(); meterSub = null; } if (notesFlush) notesFlush(); },
};
