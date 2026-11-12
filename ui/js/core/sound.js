// Tiny synthesized sound effects — no audio files needed.
let ctx = null, master = null, enabled = true, volume = 0.5, noiseBuf = null;
const lastPlayed = {};

function ac() {
  if (!enabled) return null;
  if (!ctx) {
    ctx = new AudioContext();
    master = ctx.createGain();
    master.gain.value = volume * 0.7;
    const comp = ctx.createDynamicsCompressor();
    comp.threshold.value = -12;
    master.connect(comp);
    comp.connect(ctx.destination);
  }
  if (ctx.state === 'suspended') ctx.resume();
  return ctx;
}

function tone({ type = 'sine', f0, f1, dur, gain = 0.2, attack = 0.004, delay = 0 }) {
  const c = ac();
  if (!c) return;
  const t = c.currentTime + delay;
  const o = c.createOscillator();
  o.type = type;
  o.frequency.setValueAtTime(f0, t);
  if (f1) o.frequency.exponentialRampToValueAtTime(f1, t + dur);
  const g = c.createGain();
  g.gain.setValueAtTime(0.0001, t);
  g.gain.exponentialRampToValueAtTime(gain, t + attack);
  g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
  o.connect(g);
  g.connect(master);
  o.start(t);
  o.stop(t + dur + 0.03);
}

function noise({ dur = 0.05, gain = 0.2, freq = 2000, q = 1.2, delay = 0, type = 'bandpass' }) {
  const c = ac();
  if (!c) return;
  if (!noiseBuf) {
    noiseBuf = c.createBuffer(1, c.sampleRate * 0.5, c.sampleRate);
    const d = noiseBuf.getChannelData(0);
    for (let i = 0; i < d.length; i++) d[i] = Math.random() * 2 - 1;
  }
  const t = c.currentTime + delay;
  const s = c.createBufferSource();
  s.buffer = noiseBuf;
  const f = c.createBiquadFilter();
  f.type = type;
  f.frequency.value = freq;
  f.Q.value = q;
  const g = c.createGain();
  g.gain.setValueAtTime(gain, t);
  g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
  s.connect(f);
  f.connect(g);
  g.connect(master);
  s.start(t);
  s.stop(t + dur + 0.03);
}

function limit(name, ms) {
  const now = performance.now();
  if (now - (lastPlayed[name] || 0) < ms) return false;
  lastPlayed[name] = now;
  return true;
}

const PENTA = [523.25, 587.33, 659.25, 783.99, 880, 1046.5, 1174.66, 1318.51, 1567.98, 1760, 2093];

export const sfx = {
  tap: () => limit('tap', 40) && tone({ f0: 640, f1: 380, dur: 0.09, gain: 0.13 }),
  soft: () => limit('soft', 40) && tone({ f0: 470, f1: 340, dur: 0.07, gain: 0.07 }),
  tick: () => limit('tick', 28) && tone({ type: 'triangle', f0: 1700, f1: 1300, dur: 0.022, gain: 0.045 }),
  pop: (pitch = 1) => {
    if (!limit('pop', 15)) return;
    noise({ dur: 0.035, gain: 0.3, freq: 1900 * pitch, q: 0.9 });
    tone({ f0: 950 * pitch, f1: 240 * pitch, dur: 0.06, gain: 0.18 });
  },
  boing: () => {
    if (!limit('boing', 120)) return;
    tone({ f0: 170, f1: 520, dur: 0.12, gain: 0.16 });
    tone({ f0: 520, f1: 230, dur: 0.22, gain: 0.11, delay: 0.1 });
  },
  squish: () => {
    if (!limit('squish', 90)) return;
    noise({ dur: 0.12, gain: 0.1, freq: 650, q: 2, type: 'lowpass' });
    tone({ f0: 250, f1: 115, dur: 0.18, gain: 0.13 });
  },
  chime: (n = 0) => {
    const f = PENTA[Math.max(0, n) % PENTA.length];
    tone({ type: 'triangle', f0: f, dur: 0.38, gain: 0.14 });
    tone({ f0: f * 2, dur: 0.26, gain: 0.04, delay: 0.02 });
  },
  success: () => [523, 659, 784, 1047].forEach((f, i) => tone({ type: 'triangle', f0: f, dur: 0.22, gain: 0.11, delay: i * 0.075 })),
  fail: () => { tone({ type: 'sawtooth', f0: 240, f1: 110, dur: 0.32, gain: 0.05 }); tone({ f0: 180, f1: 90, dur: 0.35, gain: 0.08, delay: 0.05 }); },
  whoosh: () => limit('whoosh', 100) && noise({ dur: 0.25, gain: 0.08, freq: 900, q: 0.5 }),
  bonk: () => { tone({ type: 'square', f0: 320, f1: 90, dur: 0.12, gain: 0.06 }); noise({ dur: 0.05, gain: 0.18, freq: 420, q: 1 }); },
  giggle: () => limit('giggle', 400) && [0, 1, 2].forEach((i) => tone({ f0: 720 + i * 110, f1: 940 + i * 110, dur: 0.07, gain: 0.07, delay: i * 0.085 })),
  eat: () => [0, 1, 2].forEach((i) => noise({ dur: 0.05, gain: 0.22, freq: 1000 - i * 120, q: 1.4, delay: i * 0.11 })),
  bounce: (v = 1) => limit('bounce', 50) && tone({ f0: 300 + 200 * v, f1: 160, dur: 0.07, gain: 0.05 + 0.08 * Math.min(1, v) }),
};

export function configureSound(on, vol) {
  enabled = !!on;
  volume = vol;
  if (master) master.gain.value = volume * 0.7;
}
