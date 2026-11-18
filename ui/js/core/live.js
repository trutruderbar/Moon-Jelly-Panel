// Live data hub: keeps the latest host data plus short histories for charts.
import * as bridge from './bridge.js';

const subs = new Map();
let lastStatsAt = null;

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

// Slots represent sampling intervals. A missing reading occupies time without becoming zero.
export function recordSample(history, values, elapsed, period = 1000, limit = 120) {
  const slots = Math.max(1, Math.round(elapsed / period));
  for (const [key, series] of Object.entries(history)) {
    if (elapsed < 0 || slots >= limit) series.length = 0;
    else {
      const overflow = series.length + slots - limit;
      if (overflow > 0) series.splice(0, overflow);
      for (let i = 1; i < slots; i++) series.push(null);
    }
    const value = values[key];
    series.push(Number.isFinite(value) && value >= 0 ? value : null);
  }
}

bridge.on('stats', (d) => {
  const at = Number.isFinite(d.t) ? d.t : Date.now();
  const gpu = d.gpu?.[0];
  recordSample(live.hist, { cpu: d.cpu?.total, mem: d.mem?.pct, gpu: gpu?.util, gpuTemp: gpu?.temp,
    down: d.net?.down, up: d.net?.up, ping: d.net?.ping }, at - (lastStatsAt ?? at));
  lastStatsAt = at;
  live.stats = d;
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
