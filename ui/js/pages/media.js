import { h, fmtTime, throttle } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { wobble, squish, popIn } from '../core/spring.js';
import * as bridge from '../core/bridge.js';
import { slider, segmented } from '../ui/components.js';
import { visualizer } from '../ui/visualizer.js';
import { musicVisuals } from '../ui/music-visuals.js';
import { artUrl, dominantColor, sourceBadge } from '../core/art.js';
import { mediaApps, appIconUrl, runAction } from '../core/actions.js';
import { go } from '../core/router.js';

let els = {}, artKey = null, sessions = [], active = false, tab = 'player';
let sessTimer = 0, progressTimer = 0, generation = 0, loading = null;

function cmd(action, value) {
  const s = live.session();
  if (!s) return;
  return bridge.call('media.cmd', { action, id: s.id, value }).catch(() => {});
}

// Match the selected media source to its Core Audio session, including the embedded browser.
function findAudioSession(s) {
  if (!s) return null;
  if (s.self) return sessions.find(x => x.self) || null;
  const first = (s.app || '').toLowerCase().split(/\s+/)[0];
  const base = (s.id || '').toLowerCase().replace(/!.*$/, '').replace(/\.exe$/, '').split(/[\\/]/).pop().replace(/_.*$/, '').split('.').pop();
  return sessions.find(x => {
    if (x.system || x.self) return false;
    const name = (x.name || '').toLowerCase();
    const exe = (x.path || '').toLowerCase().split('\\').pop().replace(/\.exe$/, '');
    return (first && name.includes(first)) || (base && (exe === base || name.replace(/\s+/g, '').includes(base)));
  }) || null;
}

function buildLaunchers() {
  mediaApps(4).then(apps => {
    const items = apps.map(a => h('button.launch', { title: a.name, onclick: () => { sfx.pop(); runAction({ type: 'app', id: a.id }); } },
      h('img', { src: appIconUrl(a.id, 96), alt: '' }), h('span.ellipsis', a.name)));
    items.push(h('button.launch', { onclick: () => { sfx.pop(); go('youtube', { focus: true }); } }, h('span.launch-ic', { html: icon('youtube') }), h('span', 'YouTube')));
    els.launch.replaceChildren(...items);
  });
}

function button(name, label, action, classes = 'jbtn') {
  return h('button.' + classes.replace(/ /g, '.'), { title: label, 'aria-label': label, html: icon(name), onclick: action });
}

function syncVisuals() {
  els.viz.setActive(active && tab === 'player');
  els.audio.setActive(active && tab === 'audio');
}

function setTab(value) {
  tab = value === 'audio' ? 'audio' : 'player';
  store.set('media.tab', tab);
  els.player.classList.toggle('hidden', tab !== 'player');
  els.audioPane.classList.toggle('hidden', tab !== 'audio');
  syncVisuals();
  if (active) popIn(tab === 'player' ? els.player : els.audioPane);
}

function render() {
  if (!els.root) return;
  const s = live.session(), playing = s?.status === 'playing';
  els.root.classList.toggle('playing', playing);
  els.root.classList.toggle('no-session', !s);
  els.empty.classList.toggle('hidden', !!s);
  els.info.classList.toggle('hidden', !s);
  const all = live.media?.sessions || [];
  els.chips.replaceChildren(...all.map(x => h('button.chip' + (x.id === s?.id ? '.on' : ''), {
    title: x.app || '媒體來源', 'aria-pressed': String(x.id === s?.id),
    onclick: () => { live.selectedSession = x.id; sfx.soft(); render(); },
  }, sourceBadge(x), h('span.ellipsis', x.app || '媒體來源'), x.status === 'playing' ? h('span.eq', h('i'), h('i'), h('i')) : null)));
  els.title.textContent = s?.title || '等待下一首好歌';
  els.title.title = s?.title || '';
  els.artist.textContent = s?.artist || '';
  els.album.textContent = s?.album || s?.app || '';
  els.status.textContent = !s ? '尚未播放' : playing ? '正在播放' : '已暫停';
  els.status.classList.toggle('playing', playing);
  els.miniTitle.textContent = s?.title || '尚無播放中的媒體';
  els.miniTitle.title = s?.title || '';
  els.miniArtist.textContent = s ? [s.artist, s.app].filter(Boolean).join(' · ') : '在任意 App 播放音樂，這裡就能控制';
  for (const play of [els.playBtn, els.miniPlay]) {
    play.innerHTML = icon(playing ? 'pause' : 'play');
    play.title = playing ? '暫停' : '播放'; play.setAttribute('aria-label', play.title); play.disabled = !s;
  }
  for (const b of [els.prevBtn, els.miniPrev]) b.disabled = !s?.canPrev;
  for (const b of [els.nextBtn, els.miniNext]) b.disabled = !s?.canNext;
  els.shufBtn.disabled = !s?.canShuffle;
  els.repBtn.disabled = !s?.canRepeat;
  els.shufBtn.classList.toggle('on', !!s?.shuffle);
  els.shufBtn.setAttribute('aria-pressed', String(!!s?.shuffle));
  els.repBtn.classList.toggle('on', !!s?.repeat && s.repeat !== 'none');
  els.repBtn.innerHTML = icon(s?.repeat === 'track' ? 'repeat1' : 'repeat');
  els.repBtn.title = s?.repeat === 'track' ? '單曲循環' : s?.repeat === 'list' ? '清單循環' : '循環已關閉';
  els.seek.classList.toggle('unavailable', !s?.canSeek);
  els.seek.inert = !s?.canSeek;
  const key = s?.art || null;
  if (key !== artKey) {
    artKey = key;
    const url = artUrl(key);
    els.artImg.style.backgroundImage = url ? `url("${url}")` : '';
    els.art.classList.toggle('noart', !url);
    els.backdrop.style.backgroundImage = url ? `url("${url}")` : '';
    els.root.style.removeProperty('--tint');
    if (url) dominantColor(url).then(c => { if (artKey === key) els.root.style.setProperty('--tint', c || 'var(--accent)'); });
  }
  const audioSession = findAudioSession(s);
  els.volRow.classList.toggle('hidden', !audioSession);
  els.vol._key = audioSession?.key || null;
  if (audioSession) els.vol.setValue(audioSession.volume);
  progress();
}

function progress() {
  const s = live.session();
  if (!els.seek) return;
  const p = s ? live.position(s) : 0;
  if (!els.seek.isDragging()) {
    els.seek.setValue(s?.dur > 0 ? p / s.dur : 0);
    els.cur.textContent = fmtTime(p);
  }
  els.dur.textContent = s?.dur > 0 ? fmtTime(s.dur) : '–:–';
}

async function loadSessions() {
  if (!active || loading !== null) return;
  const token = generation;
  loading = token;
  let result;
  try { result = await bridge.call('audio.sessions'); } catch { result = null; }
  if (token !== generation) return;
  loading = null;
  if (!active || !Array.isArray(result)) return;
  sessions = result;
  els.audio.setSessions(sessions);
  render();
}

function mount(el) {
  el.classList.add('media-page');
  tab = store.get('media.tab') === 'audio' ? 'audio' : 'player';
  const modes = segmented({ options: [{ value: 'player', label: '播放器', icon: 'music' }, { value: 'audio', label: '音浪', icon: 'wave' }], value: tab, onChange: setTab });
  const backdrop = h('div.media-backdrop');
  const canvas = h('canvas.media-viz', { 'aria-hidden': 'true' });
  const artImg = h('div.art-img'), art = h('div.art.noart', artImg, h('div.art-gloss'));
  const viz = visualizer(canvas, { style: 'ring', ringInset: 1, innerRadius: () => art.offsetWidth * .46 });
  viz.setActive(false);
  const stage = h('div.art-stage', canvas, art);
  const title = h('h2.media-title'), artist = h('p.media-artist'), album = h('p.media-album');
  const chips = h('div.media-chips'), status = h('span.music-play-status');
  const cur = h('span.num', '0:00'), dur = h('span.num', '–:–');
  const seek = slider({ value: 0, ticks: 0,
    format: v => live.session()?.dur ? fmtTime(v * live.session().dur) : '',
    onInput: v => { if (live.session()?.dur) cur.textContent = fmtTime(v * live.session().dur); },
    onChange: v => { if (live.session()?.canSeek && live.session().dur) cmd('seek', v * live.session().dur); },
  });
  seek.classList.add('seek');
  const playBtn = button('play', '播放', () => { cmd('toggle'); sfx.tap(); squish(art, .08); }, 'gummy round music-play');
  const prevBtn = button('prev', '上一首', () => { cmd('prev'); wobble(art, .08); });
  const nextBtn = button('next', '下一首', () => { cmd('next'); wobble(art, .08); });
  const shufBtn = button('shuffle', '隨機播放', () => cmd('shuffle', live.session()?.shuffle ? 0 : 1), 'jbtn sm');
  const repBtn = button('repeat', '循環播放', () => {
    const order = ['none', 'list', 'track'], next = order[(order.indexOf(live.session()?.repeat || 'none') + 1) % 3];
    cmd('repeat', next === 'list' ? 2 : next === 'track' ? 1 : 0);
  }, 'jbtn sm');
  const sendVol = throttle((key, volume) => {
    // A delayed input must still belong to the selected source.
    if (active && key === findAudioSession(live.session())?.key) bridge.call('audio.session', { key, volume }).catch(() => {});
  }, 60);
  const vol = slider({ value: 1, onInput: v => { if (vol._key) sendVol(vol._key, v); } });
  const volRow = h('div.media-vol', h('span', { title: '此程式音量', html: icon('volLow') }), vol, h('span', { html: icon('volume') }));
  const info = h('div.media-info', h('div.media-text', album, title, artist),
    h('div.media-seek', seek, h('div.row.sp.media-times', cur, dur)),
    h('div.media-ctl', shufBtn, prevBtn, playBtn, nextBtn, repBtn), volRow);
  const empty = h('div.music-empty', h('span.music-eyebrow', 'YOUR MUSIC, YOUR MOOD'), h('h2', '讓音樂，填滿這一刻。'),
    h('p', '打開音樂 App 或 YouTube，曲目與播放控制就會出現在這裡。'),
    h('span.music-empty-tip', '想看看聲音的形狀？切到上方「音浪」。'));
  const launch = h('div.launch-row');
  const player = h('div.music-player.scroll-y', h('section.card.media-stage', stage, info, empty),
    h('section.music-launchers', h('span', '快速開啟'), launch));
  const audio = musicVisuals(loadSessions);
  const miniTitle = h('b.ellipsis'), miniArtist = h('span.ellipsis');
  const miniPlay = button('play', '播放', () => cmd('toggle'), 'gummy round');
  const miniPrev = button('prev', '上一首', () => cmd('prev'));
  const miniNext = button('next', '下一首', () => cmd('next'));
  const audioPane = h('div.music-audio', h('div.music-audio-scroll.scroll-y', audio.el),
    h('div.card.music-mini', h('span.music-mini-icon', { html: icon('music') }), h('div.music-mini-text', miniTitle, miniArtist),
      h('div.music-mini-controls', miniPrev, miniPlay, miniNext)));
  el.append(backdrop, h('header.music-header', h('div', h('h1', '音樂'), h('p', '播放控制・系統音浪')), modes),
    h('div.music-sources', status, chips), h('div.music-body', player, audioPane));
  els = { root: el, backdrop, player, audioPane, audio, viz, title, artist, album, chips, status, playBtn, prevBtn, nextBtn, shufBtn, repBtn, seek, cur, dur, art, artImg, vol, volRow, launch, info, empty, miniTitle, miniArtist, miniPlay, miniPrev, miniNext };
  art.addEventListener('pointerdown', () => { if (live.session()) { squish(art, .12); sfx.squish(); } });
  art.addEventListener('dblclick', () => cmd('toggle'));
  live.on('media', () => { if (active) render(); });
  setTab(tab); render();
}

export default {
  mount,
  show() {
    active = true; generation++; loading = null;
    clearInterval(sessTimer); clearInterval(progressTimer);
    render(); syncVisuals(); buildLaunchers(); loadSessions();
    sessTimer = setInterval(loadSessions, 4000);
    progressTimer = setInterval(progress, 250);
  },
  hide() {
    active = false; generation++; loading = null;
    clearInterval(sessTimer); clearInterval(progressTimer); syncVisuals();
  },
};
