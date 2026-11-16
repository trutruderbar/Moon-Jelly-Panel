// Settings with defaults; persisted by the native host (settings.json).
import { send, call } from './bridge.js';
import { registerFlush } from './persistence.js';

const defaults = {
  theme: 'jelly',
  accent: null,
  motion: 1,
  calm: false,
  sound: true,
  soundVol: 0.5,
  'standby.min': 5,
  'standby.style': 'photos',
  'standby.dim': true,
  'photos.interval': 8,
  'photos.shuffle': true,
  'viz.style': 'bars',
  'media.tab': 'player',
  'pet.name': '噗噗',
  pet: null,
  deck: null,
  best: {},
  'bubbles.total': 0,
  'monitor.tab': 'overview',
  'control.tab': 'audio',
  'procs.sort': 'cpu',
  'net.pingHost': '1.1.1.1',
  'media.apps': [],
  'monitor.fps': true,
  'browser.keepAlive': true,
  'browser.lowDisk': true,
};

let data = {};
const subs = new Map();
const timers = {};
const dirty = new Map();
let revision = 0;

export const store = {
  init(settings) {
    data = { ...(settings || {}) };
    if (data['monitor.tab'] === 'audio') {
      this.set('monitor.tab', 'overview');
      if (!['player', 'audio'].includes(data['media.tab'])) this.set('media.tab', 'audio');
    }
  },
  get(k) {
    const v = k in data ? data[k] : defaults[k];
    return v && typeof v === 'object' ? structuredClone(v) : v;
  },
  set(k, v) {
    data[k] = v;
    dirty.set(k, ++revision);
    clearTimeout(timers[k]);
    timers[k] = setTimeout(() => send('store.set', { key: k, value: data[k] }), 350);
    for (const fn of subs.get(k) || []) fn(v);
    for (const fn of subs.get('*') || []) fn(k, v);
  },
  on(k, fn) {
    if (!subs.has(k)) subs.set(k, new Set());
    subs.get(k).add(fn);
    return () => subs.get(k).delete(fn);
  },
  async flush() {
    const keys = [...dirty];
    for (const [k] of keys) clearTimeout(timers[k]);
    await Promise.all(keys.map(([key]) => call('store.set', { key, value: data[key] })));
    await call('store.flush');
    for (const [k, version] of keys) if (dirty.get(k) === version) dirty.delete(k);
  },
};

registerFlush(() => store.flush());
