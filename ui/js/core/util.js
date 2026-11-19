// DOM + math + formatting helpers shared by every page.

export const $ = (sel, root = document) => root.querySelector(sel);
export const $$ = (sel, root = document) => [...root.querySelectorAll(sel)];
export const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
export const lerp = (a, b, t) => a + (b - a) * t;
export const rand = (a, b) => a + Math.random() * (b - a);
export const pick = (arr) => arr[Math.floor(Math.random() * arr.length)];

/** h('div.card.big', {onclick}, child, ...) */
export function h(spec, props, ...children) {
  const m = /^([a-z0-9-]+)?((?:[.#][\w-]+)*)$/i.exec(spec) || [];
  const el = document.createElement(m[1] || 'div');
  for (const part of (m[2] || '').match(/[.#][\w-]+/g) || []) {
    if (part[0] === '.') el.classList.add(part.slice(1));
    else el.id = part.slice(1);
  }
  if (props && (typeof props !== 'object' || props instanceof Node || Array.isArray(props))) {
    children.unshift(props);
    props = null;
  }
  if (props) {
    for (const [k, v] of Object.entries(props)) {
      if (v === undefined || v === null || v === false) continue;
      if (k === 'style' && typeof v === 'object') {
        for (const [sk, sv] of Object.entries(v)) {
          if (sk.startsWith('--')) el.style.setProperty(sk, sv);
          else el.style[sk] = sv;
        }
      }
      else if (k === 'dataset') Object.assign(el.dataset, v);
      else if (k === 'html') el.innerHTML = v;
      else if (k === 'text') el.textContent = v;
      else if (k.startsWith('on') && typeof v === 'function') el.addEventListener(k.slice(2), v);
      else if (k === 'class') el.className += ' ' + v;
      else if (v === true) el.setAttribute(k, '');
      else el.setAttribute(k, v);
    }
  }
  append(el, children);
  return el;
}

function append(el, children) {
  for (const c of children) {
    if (c === null || c === undefined || c === false) continue;
    if (Array.isArray(c)) append(el, c);
    else if (c instanceof Node) el.appendChild(c);
    else el.appendChild(document.createTextNode(String(c)));
  }
}

export function html(str) {
  const t = document.createElement('template');
  t.innerHTML = str.trim();
  return t.content.firstElementChild;
}

// ---------------------------------------------------------------- formatting

export function fmtBytes(n, d = 1) {
  if (!isFinite(n) || n <= 0) return '0 B';
  const u = ['B', 'KB', 'MB', 'GB', 'TB'];
  let i = 0;
  while (n >= 1024 && i < u.length - 1) { n /= 1024; i++; }
  return (n >= 100 || i === 0 ? n.toFixed(0) : n.toFixed(d)) + ' ' + u[i];
}
export function fmtBytesParts(n) {
  const s = fmtBytes(n);
  const i = s.lastIndexOf(' ');
  return [s.slice(0, i), s.slice(i + 1)];
}
export function fmtRate(n) {
  if (!isFinite(n) || n < 1) return '0 B/s';
  return fmtBytes(n) + '/s';
}
export function fmtRateParts(n) {
  const [v, u] = fmtBytesParts(n);
  return [v, u + '/s'];
}
/** Storage counters are bytes/s. Preserve the difference between a missing sample and zero. */
export function fmtIoRate(n) {
  if (!Number.isFinite(n) || n < 0) return '—';
  const [value, unit] = fmtBytesParts(n);
  return value + ' ' + (unit === 'B' ? unit : unit[0] + 'iB') + '/s';
}
export function fmtTime(sec) {
  if (!isFinite(sec) || sec < 0) sec = 0;
  sec = Math.floor(sec);
  const h = Math.floor(sec / 3600), m = Math.floor((sec % 3600) / 60), s = sec % 60;
  return (h ? h + ':' + String(m).padStart(2, '0') : m) + ':' + String(s).padStart(2, '0');
}
export function fmtUptime(sec) {
  const d = Math.floor(sec / 86400), hr = Math.floor((sec % 86400) / 3600), m = Math.floor((sec % 3600) / 60);
  if (d) return `${d} 天 ${hr} 小時`;
  if (hr) return `${hr} 小時 ${m} 分`;
  return `${m} 分鐘`;
}
export const pad2 = (n) => String(n).padStart(2, '0');

// ---------------------------------------------------------------- timing

export function debounce(fn, ms) {
  let t;
  return (...a) => { clearTimeout(t); t = setTimeout(() => fn(...a), ms); };
}
export function throttle(fn, ms) {
  let last = 0, timer = 0, lastArgs;
  return (...a) => {
    lastArgs = a;
    const now = performance.now();
    if (now - last >= ms) { last = now; fn(...a); }
    else if (!timer) timer = setTimeout(() => { timer = 0; last = performance.now(); fn(...lastArgs); }, ms - (now - last));
  };
}
export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/**
 * One shared rAF loop. loop(fn(dt, t)) returns a stop function.
 * A callback returns false when it has nothing to draw; once every callback is idle the loop
 * stops requesting frames and only polls a few times a second, so a still panel costs nearly nothing.
 */
const loops = new Set();
let rafId = 0, lastT = 0, fpsCap = 60, smoothRefs = 0, waitTimer = 0, idleFrames = 0;
function schedule(delay) {
  if (rafId || waitTimer) return;
  if (delay > 0) waitTimer = setTimeout(() => { waitTimer = 0; rafId = requestAnimationFrame(tick); }, delay);
  else rafId = requestAnimationFrame(tick);
}
function tick(t) {
  rafId = 0;
  const dt = Math.min(0.05, (t - (lastT || t)) / 1000);
  lastT = t;
  let busy = false;
  for (const fn of [...loops]) {
    try { if (fn(dt, t) !== false) busy = true; } catch (e) { console.error(e); loops.delete(fn); }
  }
  if (!loops.size) { lastT = 0; return; }
  idleFrames = busy ? 0 : idleFrames + 1;
  if (idleFrames > 3 && !smoothRefs) { lastT = 0; schedule(250); return; }
  schedule(fpsCap >= 55 || smoothRefs > 0 ? 0 : Math.max(0, 1000 / fpsCap - 6));
}
/** Resume full-rate frames right away (e.g. after a touch). */
export function kick() {
  idleFrames = 0;
  if (waitTimer) { clearTimeout(waitTimer); waitTimer = 0; }
  if (loops.size) schedule(0);
}
export function loop(fn) {
  loops.add(fn);
  kick();
  return () => loops.delete(fn);
}
/** Ambient animations run slower while nobody is touching the panel. */
export function setFpsCap(fps) {
  fpsCap = fps;
  if (fps >= 55) kick();
}
/** Things that must stay smooth (visualizers, games) hold this while visible. */
export function holdSmooth(on) {
  smoothRefs = Math.max(0, smoothRefs + (on ? 1 : -1));
  if (smoothRefs) kick();
}

// ---------------------------------------------------------------- canvas

/** Keeps a canvas sized to its box at device resolution. Returns {ctx, w, h, dpr, resize}. */
export function fitCanvas(canvas, onResize) {
  const ctx = canvas.getContext('2d');
  const state = { ctx, w: 0, h: 0, dpr: 1 };
  let ready = false;
  const resize = () => {
    // Layout size, not getBoundingClientRect(): a pop-in/scale animation running at creation time
    // must not shrink the drawing space (that made taps land in the wrong place).
    const dpr = window.devicePixelRatio || 1;
    const w = Math.max(1, canvas.clientWidth), h = Math.max(1, canvas.clientHeight);
    if (w === state.w && h === state.h && dpr === state.dpr) return;
    state.w = w; state.h = h; state.dpr = dpr;
    canvas.width = Math.round(w * dpr);
    canvas.height = Math.round(h * dpr);
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    // The first sizing happens before the caller has finished setting up, so only later resizes notify.
    if (ready && onResize) onResize(state);
  };
  const ro = new ResizeObserver(resize);
  ro.observe(canvas);
  resize();
  ready = true;
  state.resize = resize;
  state.dispose = () => ro.disconnect();
  return state;
}

/** Pointer position in a canvas's drawing space; stays right even while the canvas is being scaled by an animation. */
export function canvasPoint(canvas, e, st) {
  const r = canvas.getBoundingClientRect();
  return {
    x: ((e.clientX - r.left) / (r.width || 1)) * st.w,
    y: ((e.clientY - r.top) / (r.height || 1)) * st.h,
  };
}

export function cssVar(name, el = document.documentElement) {
  return getComputedStyle(el).getPropertyValue(name).trim();
}

export function hexToRgb(hex) {
  const m = /^#?([\da-f]{2})([\da-f]{2})([\da-f]{2})$/i.exec(hex.trim());
  return m ? [parseInt(m[1], 16), parseInt(m[2], 16), parseInt(m[3], 16)] : [255, 110, 162];
}
export function rgba(hex, a) {
  const [r, g, b] = hexToRgb(hex);
  return `rgba(${r},${g},${b},${a})`;
}
export function mixHex(a, b, t) {
  const A = hexToRgb(a), B = hexToRgb(b);
  return '#' + A.map((v, i) => Math.round(lerp(v, B[i], t)).toString(16).padStart(2, '0')).join('');
}
export function shade(hex, amt) {
  return amt >= 0 ? mixHex(hex, '#ffffff', amt) : mixHex(hex, '#000000', -amt);
}

/** Load color for a 0..100 value: accent -> warn -> bad. */
export function loadColor(v, accent, warn, bad) {
  if (v < 60) return accent;
  if (v < 85) return mixHex(accent, warn, (v - 60) / 25);
  return mixHex(warn, bad, Math.min(1, (v - 85) / 15));
}

export function roundRect(ctx, x, y, w, h, r) {
  r = Math.max(0, Math.min(r, w / 2, h / 2));
  ctx.beginPath();
  ctx.moveTo(x + r, y);
  ctx.arcTo(x + w, y, x + w, y + h, r);
  ctx.arcTo(x + w, y + h, x, y + h, r);
  ctx.arcTo(x, y + h, x, y, r);
  ctx.arcTo(x, y, x + w, y, r);
  ctx.closePath();
}

// ---------------------------------------------------------------- gestures

/** Tap that ignores drags/scrolls. */
export function onTap(el, fn, slop = 12) {
  let sx = 0, sy = 0, id = null, t0 = 0;
  el.addEventListener('pointerdown', (e) => { id = e.pointerId; sx = e.clientX; sy = e.clientY; t0 = performance.now(); });
  el.addEventListener('pointerup', (e) => {
    if (e.pointerId !== id) return;
    id = null;
    if (Math.hypot(e.clientX - sx, e.clientY - sy) <= slop && performance.now() - t0 < 900) fn(e);
  });
  el.addEventListener('pointercancel', () => { id = null; });
}

export function onLongPress(el, fn, ms = 520) {
  let timer = 0, sx = 0, sy = 0, fired = false;
  const cancel = () => clearTimeout(timer);
  el.addEventListener('pointerdown', (e) => {
    fired = false; sx = e.clientX; sy = e.clientY;
    timer = setTimeout(() => { fired = true; fn(e); }, ms);
  });
  el.addEventListener('pointermove', (e) => { if (Math.hypot(e.clientX - sx, e.clientY - sy) > 10) cancel(); });
  el.addEventListener('pointerup', cancel);
  el.addEventListener('pointercancel', cancel);
  el.addEventListener('click', (e) => { if (fired) { e.stopPropagation(); e.preventDefault(); fired = false; } }, true);
}

/** Horizontal/vertical swipe detection. */
export function onSwipe(el, handlers, min = 50) {
  let sx = 0, sy = 0, t0 = 0, id = null;
  el.addEventListener('pointerdown', (e) => { id = e.pointerId; sx = e.clientX; sy = e.clientY; t0 = performance.now(); });
  el.addEventListener('pointerup', (e) => {
    if (e.pointerId !== id) return;
    id = null;
    const dx = e.clientX - sx, dy = e.clientY - sy, dt = performance.now() - t0;
    if (dt > 700) return;
    if (Math.abs(dx) > Math.abs(dy) && Math.abs(dx) > min) (dx < 0 ? handlers.left : handlers.right)?.(e);
    else if (Math.abs(dy) > min) (dy < 0 ? handlers.up : handlers.down)?.(e);
  });
}

export function uid() { return Math.random().toString(36).slice(2, 10); }

export const WEEK = ['日', '一', '二', '三', '四', '五', '六'];
