// Live data hub: keeps the latest host data plus short histories for charts.
import * as bridge from './bridge.js';

const subs = new Map();
const HIST = 120;

export const live = {
  stats: null,
  static: null,
  media: { sessions: [], current: null },
  audio: null,
  win: null,
  meters: null,
  spectrum: null,
  fps: -1,
  fpsInfo: null,
  gameOn: false,
  sleepAt: null,
  hist: { cpu: [], gpu: [], mem: [], down: [], up: [], gpuTemp: [], ping: [] },

  on(evt, fn) {
    if (!subs.has(evt)) subs.set(evt, new Set());
    subs.get(evt).add(fn);
    return () => subs.get(evt).delete(fn);
  },
  emit(evt, data) {
    for (const fn of [...(subs.get(evt) || [])]) {
      try { fn(data); } catch (e) { console.error(e); }
    }
  },

  /** The media session the panel is showing (current one, or one the user picked). */
  session() {
    const m = live.media;
    if (!m || !m.sessions.length) return null;
    const pick = m.sessions.find((s) => s.id === live.selectedSession);
    if (pick) return pick;
    const cur = m.sessions.find((s) => s.id === m.current);
    const playing = m.sessions.find((s) => s.status === 'playing');
    return playing || cur || m.sessions[0];
  },
  selectedSession: null,

  /** Interpolated playback position in seconds. */
  position(s) {
    if (!s) return 0;
    let p = s.pos;
    if (s.status === 'playing' && s.upd > 0) p += (Date.now() - s.upd) / 1000;
    return Math.max(0, s.dur > 0 ? Math.min(s.dur, p) : p);
  },

  async refreshAudio() {
    try {
      live.audio = await bridge.call('audio.state');
      live.emit('audio', live.audio);
    } catch { /* host busy */ }
  },
};

function push(arr, v) {
  arr.push(v);
  if (arr.length > HIST) arr.shift();
}

bridge.on('stats', (d) => {
  const h = live.hist;
  if (!live.stats) {
    // Start charts as a flat line at the current value instead of empty.
    const fill = (arr, v) => { for (let i = 0; i < 40; i++) arr.push(v); };
    if (d.cpu) fill(h.cpu, d.cpu.total);
    if (d.mem) fill(h.mem, d.mem.pct);
    if (d.gpu && d.gpu[0]) { fill(h.gpu, d.gpu[0].util || 0); fill(h.gpuTemp, d.gpu[0].temp || 0); }
    if (d.net) { fill(h.down, 0); fill(h.up, 0); }
  }
  live.stats = d;
  if (d.cpu) push(h.cpu, d.cpu.total);
  if (d.mem) push(h.mem, d.mem.pct);
  if (d.gpu && d.gpu[0]) { push(h.gpu, d.gpu[0].util || 0); push(h.gpuTemp, d.gpu[0].temp || 0); }
  if (d.net) { push(h.down, d.net.down); push(h.up, d.net.up); if (d.net.ping >= 0) push(h.ping, d.net.ping); }
  live.emit('stats', d);
});

bridge.on('media', (d) => {
  live.media = d;
  if (live.selectedSession && !d.sessions.some((s) => s.id === live.selectedSession)) live.selectedSession = null;
  live.emit('media', d);
});

bridge.on('audio', (d) => {
  if (!live.audio) live.audio = {};
  const devicesChanged = d.devicesChanged || d.defaultRender !== live.audio.defaultRender || d.defaultCapture !== live.audio.defaultCapture;
  Object.assign(live.audio, d);
  if (devicesChanged) live.refreshAudio();
  else live.emit('audio', live.audio);
});

bridge.on('meters', (d) => { live.meters = d; live.emit('meters', d); });
bridge.on('spectrum', (d) => { live.spectrum = d; live.emit('spectrum', d); });
bridge.on('win', (d) => { live.win = d; live.emit('win', d); });
bridge.on('procs', (d) => live.emit('procs', d));
bridge.on('yt', (d) => live.emit('yt', d));
bridge.on('activity', () => live.emit('activity'));
bridge.on('fps', (d) => { live.fpsInfo = d || null; live.fps = d?.source === 'PresentMon' && d.state === 'live' && Number.isFinite(d.f) ? d.f : -1; live.emit('fps', live.fps); });

export async function initLive(init) {
  live.win = init.win || null;
  try { live.media = await bridge.call('media.state'); } catch { /* ignore */ }
  live.refreshAudio();
  bridge.call('sys.static').then((s) => { live.static = s; live.emit('static', s); }).catch(() => {});
}
