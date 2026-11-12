// Bridge to the native host (WebView2 <-> C#).
const wv = window.chrome && window.chrome.webview;
const pending = new Map();
const listeners = new Map();
let seq = 0;

export const native = !!wv;

if (wv) {
  wv.addEventListener('message', (e) => {
    const m = e.data;
    if (!m) return;
    if (m.id !== undefined && pending.has(m.id)) {
      const p = pending.get(m.id);
      pending.delete(m.id);
      clearTimeout(p.timer);
      if (m.ok) p.resolve(m.result);
      else p.reject(new Error(m.error || 'error'));
      return;
    }
    if (m.evt) {
      const set = listeners.get(m.evt);
      if (set) for (const fn of [...set]) {
        try { fn(m.data); } catch (err) { console.error(err); }
      }
    }
  });
}

export function call(cmd, args = {}) {
  if (!wv) return Promise.reject(new Error('offline'));
  const id = ++seq;
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => {
      if (pending.delete(id)) reject(new Error('timeout: ' + cmd));
    }, 30000);
    pending.set(id, { resolve, reject, timer });
    wv.postMessage({ id, cmd, args });
  });
}

/** Fire-and-forget command. */
export function send(cmd, args = {}) {
  if (wv) wv.postMessage({ cmd, args });
}

export function on(evt, fn) {
  if (!listeners.has(evt)) listeners.set(evt, new Set());
  listeners.get(evt).add(fn);
  return () => listeners.get(evt).delete(fn);
}

/** Emit a local event through the same channel (used for UI-originated events). */
export function emit(evt, data) {
  const set = listeners.get(evt);
  if (set) for (const fn of [...set]) fn(data);
}

// Reference-counted data feeds the host only produces while someone is watching.
const subs = { procs: 0, ping: 0, meters: 0, spectrum: 0, mic: 0 };
let paused = false;
let flushTimer = 0;

function flush() {
  clearTimeout(flushTimer);
  flushTimer = setTimeout(() => {
    const a = {};
    for (const k in subs) a[k] = !paused && subs[k] > 0;
    send('sub.set', a);
  }, 20);
}

export function subscribe(topic) {
  subs[topic] = (subs[topic] || 0) + 1;
  flush();
  let done = false;
  return () => {
    if (done) return;
    done = true;
    subs[topic]--;
    flush();
  };
}

/** Stop every feed while the panel is hidden or asleep. */
export function pauseFeeds(p) {
  if (paused === p) return;
  paused = p;
  flush();
}
