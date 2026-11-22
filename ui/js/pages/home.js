import { h, pad2, WEEK, fmtUptime, fmtRateParts, throttle, fmtTime } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { notesCard } from '../ui/notes.js';
import { WMO, weatherNow, onWeather, fetchWeather } from '../ui/weather.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { wobble, popIn, squish } from '../core/spring.js';
import * as bridge from '../core/bridge.js';
import { jellyCup } from '../ui/gauge.js';
import { spark } from '../ui/chart.js';
import { knob, sheet, toast, emptyState } from '../ui/components.js';
import { createPet, getPet, onPetChange, xpFor } from '../pet/pet.js';
import { deckButtons, runAction, appIconUrl, buttonImage, mediaApps } from '../core/actions.js';
import { artUrl, dominantColor, sourceBadge } from '../core/art.js';
import { go } from '../core/router.js';
import { showStandby } from '../fx/standby.js';
import { fpsView } from '../ui/fps.js';

const visibleTasks = [];
let cleanups = [], shown = false, active = false;
let notesFlush = null;

function syncActivity() {
  const next = shown && !document.hidden && !(live.overlays > 0);
  if (active === next) return;
  active = next;
  if (active) cleanups = visibleTasks.flatMap(start => start());
  else for (const stop of cleanups.splice(0)) stop();
}

function clockCard() {
  const time = h('div.clock-time.num');
  const sec = h('div.clock-sec.num');
  const date = h('div.clock-date');
  const value = h('b'), label = h('span'), refresh = h('small');
  const fps = h('div.clock-fps', { html: icon('gamepad') }, value, label, refresh);
  const uptime = h('span'), weather = h('span.clock-batt'), battery = h('span.clock-batt');
  const up = h('div.clock-up', { html: icon('clock') }, uptime, weather, battery);
  const el = h('div.card.clock', { style: { gridArea: 'clock' } },
    h('div.clock-row', time, sec), date, fps, up);
  let lastMin = -1, nextWeatherAt = 0, batteryIcon = null;
  const batteryMark = h('span'), batteryValue = h('span');
  battery.append(batteryMark, batteryValue);
  const setText = (node, text) => { if (node.textContent !== text) node.textContent = text; };
  const tick = () => {
    const d = new Date();
    const minute = Math.floor(d.getTime() / 60000);
    if (minute !== lastMin) {
      lastMin = minute;
      time.innerHTML = `${pad2(d.getHours())}<span class="colon">:</span>${pad2(d.getMinutes())}`;
      const hr = d.getHours();
      const greet = hr < 5 ? '夜深了' : hr < 11 ? '早安' : hr < 14 ? '午安' : hr < 18 ? '下午好' : '晚安';
      date.innerHTML = `${d.getMonth() + 1} 月 ${d.getDate()} 日　星期${WEEK[d.getDay()]}<span class="greet">${greet}</span>`;
      popIn(time);
    }
    sec.textContent = pad2(d.getSeconds());
    if (d.getTime() >= nextWeatherAt) {
      nextWeatherAt = d.getTime() + 30 * 60000;
      fetchWeather();
    }
  };
  const renderFrame = () => {
    const frame = fpsView(live.fps, live.fpsInfo, live.stats?.hz, live.stats?.display);
    setText(value, frame.value);
    setText(label, frame.label);
    setText(refresh, frame.refresh);
    fps.classList.toggle('on', frame.active);
    if (fps.title !== frame.title) fps.title = frame.title;
  };
  const renderInfo = () => {
    const s = live.stats;
    const b = s?.battery, wx = weatherNow();
    up.hidden = !s?.sys;
    if (s?.sys) setText(uptime, '已開機 ' + fmtUptime(s.sys.uptime));
    weather.hidden = !wx;
    if (wx) setText(weather, `${WMO(wx.c)} ${wx.t}°C${wx.city ? '　' + wx.city : ''}`);
    battery.hidden = !b;
    if (b) {
      battery.classList.toggle('low', b.pct <= 20 && !b.plugged);
      const mark = b.charging ? 'batteryCharge' : 'battery';
      if (batteryIcon !== mark) { batteryMark.innerHTML = icon(mark); batteryIcon = mark; }
      setText(batteryValue, b.pct + '%');
    }
  };
  visibleTasks.push(() => {
    tick(); renderFrame(); renderInfo();
    const timer = setInterval(tick, 1000);
    return [() => clearInterval(timer), live.on('fps', renderFrame),
      live.on('stats', () => { renderInfo(); renderFrame(); }), onWeather(renderInfo)];
  });
  el.addEventListener('click', () => { sfx.tap(); showStandby(); });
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
  const unsetArt = Symbol('unrendered artwork');
  let artKey = unsetArt;

  const cmd = (action) => { const s = live.session(); bridge.call('media.cmd', { action, id: s && s.id }).catch(() => {}); };
  playBtn.addEventListener('click', () => { cmd('toggle'); sfx.tap(); });
  prevBtn.addEventListener('click', () => cmd('prev'));
  nextBtn.addEventListener('click', () => cmd('next'));
  art.addEventListener('click', () => go('media'));
  title.addEventListener('click', () => go('media'));

  // Launchers: the music apps this PC actually uses (see mediaApps), plus the built-in YouTube.
  const buildEmpty = async () => {
    const apps = await mediaApps(3);
    if (!active || live.session()) return;
    const launchers = apps.map((a) => ({ label: a.name, img: appIconUrl(a.id, 48), run: () => runAction({ type: 'app', id: a.id }) }));
    launchers.push({ label: 'YouTube', ic: 'youtube', run: () => go('youtube', { focus: true }) });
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
      if (url) dominantColor(url).then((c) => { if (active && artKey === s.art && c) el.style.setProperty('--tint', c); });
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
  visibleTasks.push(() => {
    let timer = 0;
    const sync = () => {
      render(); progress();
      if (live.session()?.status === 'playing') {
        if (!timer) timer = setInterval(progress, 500);
      } else { clearInterval(timer); timer = 0; }
    };
    sync();
    return [live.on('media', sync), () => { clearInterval(timer); wasIdle = null; artKey = unsetArt; }];
  });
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
  visibleTasks.push(() => {
    render();
    return [live.on('audio', render), live.on('meters', m => kb.setLevel(Math.max(m.l, m.r))), bridge.subscribe('meters')];
  });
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
  const el = h('button.card.cup-card', { type: 'button', title: label + ' 詳細監控', style: { gridArea: area } }, cup);
  el.cup = cup;
  el.addEventListener('click', () => go('monitor', { hardware: area }));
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
  visibleTasks.push(() => {
    render(getPet());
    return [onPetChange(render), store.on('pet.name', () => render(getPet()))];
  });
  return el;
}


function deckCard() {
  const grid = h('div.quick-grid');
  const el = h('div.card.quick', { style: { gridArea: 'deck' } },
    h('div.card-title', h('span', { html: icon('grid') }), h('span', '快捷鍵'), h('span.sp'), h('button.chip', { onclick: () => go('deck') }, '全部', h('span', { html: icon('forward') }))), grid);
  let revision = 0;
  const render = async () => {
    const requested = ++revision;
    const btns = (await deckButtons()).slice(0, 10);
    if (requested !== revision) return;
    grid.replaceChildren(...btns.map((b) => {
      const t = h('button.tile', { style: { '--c': b.color || 'var(--accent)' } },
        buttonImage(b, 64) ? h('img', { src: buttonImage(b, 64) }) : h('span.tile-ic', { html: icon(b.icon || 'sparkle') }),
        h('span.tile-label.ellipsis', b.label));
      t.addEventListener('click', () => { sfx.pop(1.2); runAction(b.action).catch(() => toast('動作失敗', 'info')); });
      return t;
    }));
  };
  visibleTasks.push(() => {
    render();
    return [store.on('deck', render), () => { revision++; }];
  });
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
  [...grid.children].forEach((c, i) => popIn(c, i * 45));

  // Machines without readable GPU numbers simply don't get a GPU cup; the other cups widen.
  const setGpuVisible = (on) => { gpu.style.display = on ? '' : 'none'; grid.classList.toggle('no-gpu', !on); };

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
      if (live.fps > 0) parts.push(live.fps + ' FPS'); // PresentMon process presentation rate
      if (!parts.length && g.memTotal) parts.push(`${gb(g.memUsed)} / ${gb(g.memTotal)} GB`);
      gpu.cup.set(g.util || 0, { subText: parts.join(' · ') });
    }
    if (s.mem) ram.cup.set(s.mem.pct, { subText: `${gb(s.mem.used)} / ${(s.mem.total / 1073741824).toFixed(0)} GB` });
    net.update(s);
  };
  const refreshTheme = () => { cpu.cup.refreshTheme(); gpu.cup.refreshTheme(); ram.cup.refreshTheme(); };
  visibleTasks.push(() => {
    refreshTheme();
    setGpuVisible(live.static?.gpuLive !== false);
    if (live.stats) onStats(live.stats);
    return [live.on('stats', onStats), live.on('theme', refreshTheme), live.on('static', st => setGpuVisible(st.gpuLive !== false))];
  });
  document.addEventListener('visibilitychange', syncActivity);
  live.on('overlay', syncActivity);
}

export default {
  mount,
  show() { shown = true; syncActivity(); },
  hide() { shown = false; syncActivity(); if (notesFlush) notesFlush(); },
};
