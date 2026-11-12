import { h, fmtTime, throttle, clamp } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { sfx } from '../core/sound.js';
import { wobble, squish, popIn } from '../core/spring.js';
import * as bridge from '../core/bridge.js';
import { slider, emptyState, toast } from '../ui/components.js';
import { visualizer } from '../ui/visualizer.js';
import { artUrl, dominantColor, sourceBadge } from '../core/art.js';
import { mediaApps, appIconUrl, runAction } from '../core/actions.js';
import { go } from '../core/router.js';

let els = {}, artKey = null, sessions = [];

function cmd(action, value) {
  const s = live.session();
  return bridge.call('media.cmd', { action, id: s && s.id, value }).catch(() => {});
}

/**
 * Match a media source to its Windows audio session so its volume can be shown — by name and program,
 * with no per-app list. The panel's own YouTube is recognised by process ancestry.
 */
function findAudioSession(s) {
  if (!s) return null;
  if (s.self) return sessions.find((x) => x.self) || null;
  const app = (s.app || '').toLowerCase();
  const first = app.split(/\s+/)[0];
  const base = (s.id || '').toLowerCase().replace(/!.*$/, '').replace(/\.exe$/, '').split(/[\\/]/).pop().replace(/_.*$/, '').split('.').pop();
  return sessions.find((x) => {
    if (x.system || x.self) return false;
    const name = (x.name || '').toLowerCase();
    const exe = (x.path || '').toLowerCase().split('\\').pop().replace(/\.exe$/, '');
    return (first && name.includes(first)) || (base && (exe === base || name.replace(/\s+/g, '').includes(base)));
  }) || null;
}

/** Launchers for the music apps this PC actually uses, plus the built-in YouTube. */
function buildLaunchers(row) {
  mediaApps(4).then((apps) => {
    const items = apps.map((a) => h('button.launch', { onclick: () => { sfx.pop(); runAction({ type: 'app', id: a.id }); } },
      h('img', { src: appIconUrl(a.id, 96) }), h('span.ellipsis', { style: { maxWidth: '180px' } }, a.name)));
    items.push(h('button.launch', { onclick: () => { sfx.pop(); go('youtube'); } }, h('span.launch-ic', { html: icon('youtube') }), h('span', 'YouTube')));
    row.replaceChildren(...items);
  });
}

function render() {
  const s = live.session();
  const { root, title, artist, album, chips, playBtn, prevBtn, nextBtn, shufBtn, repBtn, seek, art, artImg, vol, volRow } = els;
  root.classList.toggle('idle', !s);
  const all = (live.media && live.media.sessions) || [];
  chips.replaceChildren(...(all.length > 1 ? all.map((x) => {
    const c = h('button.chip' + (s && x.id === s.id ? '.on' : ''), sourceBadge(x), x.app,
      x.status === 'playing' ? h('span.eq', h('i'), h('i'), h('i')) : null);
    c.addEventListener('click', () => { live.selectedSession = x.id; sfx.soft(); render(); });
    return c;
  }) : []));
  if (!s) return;
  title.textContent = s.title || '未知的歌曲';
  artist.textContent = s.artist || '';
  album.textContent = s.album || s.app;
  playBtn.innerHTML = icon(s.status === 'playing' ? 'pause' : 'play');
  prevBtn.disabled = !s.canPrev;
  nextBtn.disabled = !s.canNext;
  shufBtn.style.display = s.canShuffle ? '' : 'none';
  repBtn.style.display = s.canRepeat ? '' : 'none';
  shufBtn.classList.toggle('on', !!s.shuffle);
  repBtn.classList.toggle('on', s.repeat && s.repeat !== 'none');
  repBtn.innerHTML = icon(s.repeat === 'track' ? 'repeat1' : 'repeat');
  seek.style.pointerEvents = s.canSeek ? '' : 'none';
  root.classList.toggle('playing', s.status === 'playing');
  if (s.art !== artKey) {
    artKey = s.art;
    const url = artUrl(s.art);
    artImg.style.backgroundImage = url ? `url("${url}")` : '';
    art.classList.toggle('noart', !url);
    els.backdrop.style.backgroundImage = url ? `url("${url}")` : '';
    if (url) dominantColor(url).then((c) => { if (artKey === s.art) root.style.setProperty('--tint', c || 'var(--accent)'); });
    else root.style.removeProperty('--tint');
    squish(art, 0.1);
  }
  const as = findAudioSession(s);
  volRow.style.display = as ? '' : 'none';
  if (as) { vol.setValue(as.volume); vol._key = as.key; }
}

function progress() {
  const s = live.session();
  if (!s || !els.seek) return;
  const p = live.position(s);
  if (!els.seek.isDragging()) {
    els.seek.setValue(s.dur > 0 ? p / s.dur : 0);
    els.cur.textContent = fmtTime(p);
  }
  els.dur.textContent = s.dur > 0 ? fmtTime(s.dur) : '–:–';
}

function mount(el) {
  el.classList.add('media-page');
  const backdrop = h('div.media-backdrop');
  const canvas = h('canvas.media-viz');
  const artImg = h('div.art-img');
  const art = h('div.art', artImg, h('div.art-gloss'));
  const stage = h('div.art-stage', canvas, art);
  visualizer(canvas, { style: 'ring', ringInset: 1, innerRadius: () => art.offsetWidth * 0.46 });
  const title = h('div.media-title');
  const artist = h('div.media-artist');
  const album = h('div.media-album');
  const chips = h('div.row.media-chips');
  const cur = h('span.num'), dur = h('span.num');
  const seek = slider({
    value: 0,
    format: (v) => { const s = live.session(); return s && s.dur ? fmtTime(v * s.dur) : ''; },
    onInput: (v) => { const s = live.session(); if (s && s.dur) cur.textContent = fmtTime(v * s.dur); },
    onChange: (v) => { const s = live.session(); if (s && s.dur) cmd('seek', v * s.dur); },
    ticks: 0,
  });
  seek.classList.add('seek');
  const playBtn = h('button.gummy.round.lg', { html: icon('play') });
  const prevBtn = h('button.jbtn', { html: icon('prev') });
  const nextBtn = h('button.jbtn', { html: icon('next') });
  const shufBtn = h('button.jbtn.sm', { html: icon('shuffle') });
  const repBtn = h('button.jbtn.sm', { html: icon('repeat') });
  playBtn.addEventListener('click', () => { cmd('toggle'); sfx.tap(); squish(art, 0.08); });
  prevBtn.addEventListener('click', () => { cmd('prev'); wobble(art, 0.08); });
  nextBtn.addEventListener('click', () => { cmd('next'); wobble(art, 0.08); });
  shufBtn.addEventListener('click', () => { const s = live.session(); cmd('shuffle', s && s.shuffle ? 0 : 1); });
  repBtn.addEventListener('click', () => { const s = live.session(); const order = ['none', 'list', 'track']; const nxt = order[(order.indexOf((s && s.repeat) || 'none') + 1) % 3]; cmd('repeat', order.indexOf(nxt) === 1 ? 2 : order.indexOf(nxt) === 2 ? 1 : 0); });
  const sendVol = throttle((key, v) => bridge.call('audio.session', { key, volume: v }).catch(() => {}), 60);
  const vol = slider({ value: 1, onInput: (v) => { if (vol._key) sendVol(vol._key, v); } });
  const volRow = h('div.row.media-vol', h('span', { html: icon('volLow') }), h('div.grow', vol), h('span', { html: icon('volume') }));
  const launch = h('div.row.launch-row');
  buildLaunchers(launch);
  const info = h('div.media-info',
    chips,
    h('div.media-text', album, title, artist),
    h('div.media-seek', seek, h('div.row.sp.media-times', cur, dur)),
    h('div.row.media-ctl', shufBtn, prevBtn, playBtn, nextBtn, repBtn),
    volRow);
  const empty = h('div.media-empty', emptyState('打開音樂 App 或 YouTube，這裡就會亮起來'));
  const emptyLaunch = h('div.row.launch-row');
  buildLaunchers(emptyLaunch);
  empty.appendChild(emptyLaunch);
  el.append(backdrop, h('div.media-stage', stage, info), h('div.media-foot', launch), empty);
  els = { root: el, backdrop, title, artist, album, chips, playBtn, prevBtn, nextBtn, shufBtn, repBtn, seek, cur, dur, art, artImg, vol, volRow, launch, emptyLaunch };

  // Album art: tilt toward the finger and squish on press.
  art.addEventListener('pointermove', (e) => {
    const r = art.getBoundingClientRect();
    const x = (e.clientX - r.left) / r.width - 0.5, y = (e.clientY - r.top) / r.height - 0.5;
    art.style.transform = `perspective(900px) rotateY(${x * 14}deg) rotateX(${-y * 14}deg)`;
  });
  art.addEventListener('pointerleave', () => { art.style.transform = ''; });
  art.addEventListener('pointerdown', () => { squish(art, 0.12); sfx.squish(); });
  art.addEventListener('dblclick', () => cmd('toggle'));

  live.on('media', () => { render(); progress(); });
  setInterval(() => { if (el.classList.contains('on')) progress(); }, 250);
  render();
}

let sessTimer = 0;
async function loadSessions() {
  try { sessions = await bridge.call('audio.sessions'); } catch { sessions = []; }
  render();
}

export default {
  mount,
  show() {
    popIn(els.art);
    buildLaunchers(els.launch);
    buildLaunchers(els.emptyLaunch);
    loadSessions();
    sessTimer = setInterval(loadSessions, 4000);
  },
  hide() { clearInterval(sessTimer); },
};
void clamp; void toast;
