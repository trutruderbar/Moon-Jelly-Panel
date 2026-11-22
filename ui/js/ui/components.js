// Jelly UI building blocks.
import { h, clamp } from '../core/util.js';
import { icon } from '../core/icons.js';
import { sfx } from '../core/sound.js';
import { wobble, squish, popIn } from '../core/spring.js';
import { live } from '../core/live.js';

// ---------------------------------------------------------------- slider

export function slider({ value = 0.5, min = 0, max = 1, step = 0, vertical = false, format, onInput, onChange, ticks = 20 } = {}) {
  const fmt = format || ((v) => Math.round(((v - min) / (max - min)) * 100) + '%');
  const thumb = h('div.thumb');
  const tip = h('div.tip');
  const meter = h('div.meter');
  const el = h('div.slider' + (vertical ? '.vertical' : ''), {
    role: 'slider', tabindex: '0', 'aria-valuemin': min, 'aria-valuemax': max,
    'aria-orientation': vertical ? 'vertical' : 'horizontal',
  }, h('div.track', h('div.fill'), meter), thumb, tip);
  let v = value, dragging = false, last = 0, lastTick = null;

  const render = () => {
    el.style.setProperty('--v', clamp((v - min) / (max - min), 0, 1));
    tip.textContent = fmt(v);
    el.setAttribute('aria-valuenow', v);
    el.setAttribute('aria-valuetext', tip.textContent);
  };
  const fromEvent = (e) => {
    const r = el.getBoundingClientRect();
    const t = vertical ? 1 - (e.clientY - r.top - 17) / (r.height - 34) : (e.clientX - r.left - 17) / (r.width - 34);
    let nv = min + clamp(t, 0, 1) * (max - min);
    if (step) nv = Math.round(nv / step) * step;
    return clamp(nv, min, max);
  };
  const userSet = (nv) => {
    if (nv === v) return;
    v = nv;
    render();
    const bucket = Math.round(((v - min) / (max - min)) * ticks);
    if (bucket !== lastTick) { lastTick = bucket; sfx.tick(); }
    onInput && onInput(v);
  };
  el.addEventListener('pointerdown', (e) => {
    try { el.setPointerCapture(e.pointerId); } catch { /* pointer already gone */ }
    dragging = true;
    el.classList.add('drag');
    last = vertical ? e.clientY : e.clientX;
    userSet(fromEvent(e));
  });
  el.addEventListener('pointermove', (e) => {
    if (!dragging) return;
    const p = vertical ? e.clientY : e.clientX;
    const vel = Math.min(1, Math.abs(p - last) / 30);
    last = p;
    thumb.style.scale = vertical ? `${1 - vel * 0.25} ${1 + vel * 0.45}` : `${1 + vel * 0.45} ${1 - vel * 0.25}`;
    userSet(fromEvent(e));
  });
  const end = () => {
    if (!dragging) return;
    dragging = false;
    el.classList.remove('drag');
    thumb.style.scale = '';
    wobble(thumb, 0.2);
    onChange && onChange(v);
  };
  el.addEventListener('pointerup', end);
  el.addEventListener('pointercancel', end);
  el.addEventListener('keydown', e => {
    if (e.altKey || e.ctrlKey || e.metaKey || e.isComposing) return;
    const increment = step || (max - min) / 50;
    const old = v;
    let next;
    switch (e.key) {
      case 'ArrowLeft': case 'ArrowDown': next = v - increment; break;
      case 'ArrowRight': case 'ArrowUp': next = v + increment; break;
      case 'Home': next = min; break;
      case 'End': next = max; break;
      default: return;
    }
    e.preventDefault();
    userSet(clamp(next, min, max));
    if (v !== old) onChange?.(v);
  });
  el.addEventListener('wheel', (e) => {
    e.preventDefault();
    const s = step || (max - min) / 50;
    userSet(clamp(v + (e.deltaY < 0 ? s : -s), min, max));
    clearTimeout(el._wt);
    el._wt = setTimeout(() => onChange && onChange(v), 250);
  }, { passive: false });
  render();
  el.setValue = (nv) => { if (!dragging && nv !== undefined && nv !== null) { v = nv; render(); } };
  el.getValue = () => v;
  el.setMeter = (m) => { meter.style[vertical ? 'height' : 'width'] = clamp(m, 0, 1) * 100 + '%'; };
  el.isDragging = () => dragging;
  return el;
}

// ---------------------------------------------------------------- toggle

export function toggle({ value = false, onChange } = {}) {
  const el = h('button.toggle', { 'data-jelly': 'off' }, h('i'));
  let v = !!value;
  const render = () => el.classList.toggle('on', v);
  el.addEventListener('click', () => {
    v = !v;
    render();
    sfx.tap();
    squish(el.firstChild, 0.25);
    onChange && onChange(v);
  });
  render();
  el.setValue = (nv) => { v = !!nv; render(); };
  el.getValue = () => v;
  return el;
}

// ---------------------------------------------------------------- segmented

export function segmented({ options, value, onChange, small = false, wide = false } = {}) {
  const pill = h('div.seg-pill');
  const el = h('div.seg' + (small ? '.sm' : '') + (wide ? '.wide' : ''), pill);
  let v = value;
  const btns = options.map((o) => {
    const b = h('button', { html: (o.icon ? icon(o.icon) : '') + (o.label ? `<span>${o.label}</span>` : ''), title: o.title || o.label || '' });
    b.addEventListener('click', () => {
      if (v === o.value) return;
      v = o.value;
      sfx.soft();
      place(true);
      onChange && onChange(v);
    });
    el.appendChild(b);
    return b;
  });
  const place = (animate) => {
    const i = options.findIndex((o) => o.value === v);
    btns.forEach((b, j) => b.classList.toggle('on', j === i));
    const b = btns[i];
    if (!b || !b.offsetWidth) { pill.style.opacity = i < 0 ? '0' : ''; return; }
    pill.style.opacity = '';
    const from = pill._x ?? b.offsetLeft;
    const fromW = pill._w ?? b.offsetWidth;
    pill._x = b.offsetLeft;
    pill._w = b.offsetWidth;
    pill.style.width = b.offsetWidth + 'px';
    pill.style.transform = `translateX(${b.offsetLeft}px)`;
    if (animate && from !== b.offsetLeft) {
      const mid = (from + b.offsetLeft) / 2;
      const stretch = Math.max(fromW, b.offsetWidth) + Math.abs(b.offsetLeft - from) * 0.35;
      pill.animate([
        { transform: `translateX(${from}px)`, width: fromW + 'px' },
        { transform: `translateX(${Math.min(from, b.offsetLeft) + (b.offsetLeft > from ? Math.abs(b.offsetLeft - from) * 0.25 : 0)}px)`, width: stretch + 'px', offset: 0.45 },
        { transform: `translateX(${b.offsetLeft + (b.offsetLeft > from ? 4 : -4)}px)`, width: b.offsetWidth + 'px', offset: 0.78 },
        { transform: `translateX(${b.offsetLeft}px)`, width: b.offsetWidth + 'px' },
      ], { duration: 460, easing: 'cubic-bezier(.3,.9,.4,1)' });
      void mid;
    }
  };
  new ResizeObserver(() => place(false)).observe(el);
  el.setValue = (nv) => { if (nv !== v) { v = nv; place(true); } };
  el.getValue = () => v;
  return el;
}

// ---------------------------------------------------------------- knob

export function knob({ value = 0.5, label = '', onInput, onChange, format } = {}) {
  const fmt = format || ((v) => Math.round(v * 100));
  const el = h('div.knob', {
    html: `<svg viewBox="0 0 200 200">
      <circle class="k-track" cx="100" cy="100" r="86" fill="none" stroke-width="18" stroke-linecap="round" pathLength="100" stroke-dasharray="75 100" transform="rotate(135 100 100)"/>
      <circle class="k-fill" cx="100" cy="100" r="86" fill="none" stroke-width="18" stroke-linecap="round" pathLength="100" stroke-dasharray="0 100" transform="rotate(135 100 100)"/>
      <circle class="k-level" cx="100" cy="100" r="66" fill="none" stroke-width="5" stroke-linecap="round" pathLength="100" stroke-dasharray="0 100" transform="rotate(135 100 100)"/>
    </svg>`,
  });
  const cap = h('div.k-cap', h('div.k-dot'), h('div', h('div.k-val'), h('div.k-label', label)));
  el.appendChild(cap);
  const fill = el.querySelector('.k-fill');
  const level = el.querySelector('.k-level');
  const val = cap.querySelector('.k-val');
  const dot = cap.querySelector('.k-dot');
  let v = value, dragging = false, lastAngle = 0, lastTick = -1;

  const render = () => {
    fill.setAttribute('stroke-dasharray', `${(75 * v).toFixed(2)} 100`);
    val.textContent = fmt(v);
    dot.style.transform = `rotate(${-135 + 270 * v}deg)`;
    dot.style.transformOrigin = `50% ${cap.offsetHeight / 2 - cap.offsetHeight * 0.09 + 6}px`;
  };
  const angleOf = (e) => {
    const r = el.getBoundingClientRect();
    return Math.atan2(e.clientY - (r.top + r.height / 2), e.clientX - (r.left + r.width / 2));
  };
  const set = (nv) => {
    nv = clamp(nv, 0, 1);
    if (nv === v) return;
    v = nv;
    render();
    const b = Math.round(v * 50);
    if (b !== lastTick) { lastTick = b; sfx.tick(); }
    onInput && onInput(v);
  };
  el.addEventListener('pointerdown', (e) => {
    try { el.setPointerCapture(e.pointerId); } catch { /* pointer already gone */ }
    dragging = true;
    lastAngle = angleOf(e);
    cap.animate([{ scale: '1' }, { scale: '.94' }], { duration: 120, fill: 'forwards' });
  });
  el.addEventListener('pointermove', (e) => {
    if (!dragging) return;
    const a = angleOf(e);
    let d = a - lastAngle;
    if (d > Math.PI) d -= Math.PI * 2;
    if (d < -Math.PI) d += Math.PI * 2;
    lastAngle = a;
    set(v + d / ((Math.PI * 2) * 0.75));
  });
  const end = () => {
    if (!dragging) return;
    dragging = false;
    cap.getAnimations().forEach((x) => x.cancel());
    wobble(cap, 0.16);
    onChange && onChange(v);
  };
  el.addEventListener('pointerup', end);
  el.addEventListener('pointercancel', end);
  el.addEventListener('wheel', (e) => {
    e.preventDefault();
    set(v + (e.deltaY < 0 ? 0.02 : -0.02));
    clearTimeout(el._wt);
    el._wt = setTimeout(() => onChange && onChange(v), 200);
  }, { passive: false });
  new ResizeObserver(render).observe(cap);
  render();
  el.setValue = (nv) => { if (!dragging && nv >= 0) { v = nv; render(); } };
  el.setLevel = (l) => {
    level.style.opacity = l > 0.005 ? '' : '0';
    level.setAttribute('stroke-dasharray', `${(75 * clamp(l, 0, 1)).toFixed(2)} 100`);
  };
  el.setLevel(0);
  el.setLabel = (t) => { cap.querySelector('.k-label').textContent = t; };
  el.isDragging = () => dragging;
  return el;
}

// ---------------------------------------------------------------- overlays

function overlayCount(d) {
  live.overlays = Math.max(0, (live.overlays || 0) + d);
  live.emit('overlay', live.overlays);
}

export function sheet({ title = '', body, wide = false, onClose, head } = {}) {
  const previousFocus = document.activeElement;
  const closeBtn = h('button.jbtn.sm', { html: icon('close'), title: '關閉' });
  const content = h('div.sheet-body');
  if (body) content.append(...[].concat(body).filter(node => node != null && node !== false));
  const panel = h('div.sheet' + (wide ? '.wide' : ''), { role: 'dialog', 'aria-modal': 'true', 'aria-label': title || '對話框' },
    h('div.sheet-head', h('h2', title), head || null, closeBtn), content);
  const scrim = h('div.scrim', panel);
  document.getElementById('overlays').appendChild(scrim);
  closeBtn.focus({ preventScroll: true });
  overlayCount(1);
  requestAnimationFrame(() => scrim.classList.add('on'));
  panel.animate([
    { scale: '.82', opacity: 0, transform: 'translateY(40px)' },
    { scale: '1.025 .985', opacity: 1, transform: 'translateY(-6px)', offset: 0.55 },
    { scale: '.995 1.01', transform: 'translateY(2px)', offset: 0.8 },
    { scale: '1', transform: 'none' },
  ], { duration: 520, easing: 'ease-out' });
  sfx.boing();
  let closed = false;
  const close = () => {
    if (closed) return;
    closed = true;
    if (scrim.contains(document.activeElement) && previousFocus?.isConnected) previousFocus.focus({ preventScroll: true });
    scrim.inert = true;
    scrim.classList.remove('on');
    const a = panel.animate([{ scale: '1', opacity: 1 }, { scale: '.9', opacity: 0 }], { duration: 170, easing: 'ease-in' });
    a.onfinish = () => { scrim.remove(); overlayCount(-1); };
    onClose && onClose();
  };
  closeBtn.addEventListener('click', close);
  panel.addEventListener('keydown', e => {
    if (e.defaultPrevented || e.isComposing) return;
    if (e.key === 'Escape') { e.preventDefault(); close(); return; }
    if (e.key !== 'Tab') return;
    const controls = [...panel.querySelectorAll('button, select, input, textarea, a[href], [tabindex]')]
      .filter(control => control.tabIndex >= 0 && !control.disabled && control.getClientRects().length);
    const boundary = e.shiftKey ? controls[0] : controls.at(-1);
    if (e.target === boundary) {
      e.preventDefault();
      (e.shiftKey ? controls.at(-1) : controls[0])?.focus();
    }
  });
  scrim.addEventListener('pointerdown', (e) => { if (e.target === scrim) close(); });
  return { el: panel, body: content, close };
}

/** Short notice at the top. `action` ({ label, run }) adds one button, e.g. 復原. */
export function toast(text, ic = 'sparkle', ms = 2200, action = null) {
  const t = h('div.toast', h('div.ti', { html: icon(ic) }), h('span', text));
  let gone = false;
  const dismiss = () => {
    if (gone) return;
    gone = true;
    const a = t.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'translateY(-12px) scale(.9)' }], { duration: 220 });
    a.onfinish = () => t.remove();
  };
  if (action) {
    const b = h('button.toast-act', action.label);
    b.addEventListener('click', () => { dismiss(); action.run(); });
    t.append(b);
  }
  document.getElementById('toasts').appendChild(t);
  popIn(t);
  setTimeout(dismiss, ms);
}

export function confirmSheet({ title, text, ok = '確定', danger = false }) {
  return new Promise((resolve) => {
    let result = false;
    const okBtn = h('button.gummy', { style: danger ? { '--c': 'var(--bad)' } : null }, ok);
    const cancel = h('button.gummy.ghost', '取消');
    const s = sheet({
      title,
      body: [
        text ? h('p.sub', { style: { fontSize: '15px', margin: '0 0 20px', whiteSpace: 'pre-line', lineHeight: '1.6' } }, text) : null,
        h('div.row', { style: { justifyContent: 'flex-end' } }, cancel, okBtn),
      ],
      onClose: () => resolve(result),
    });
    s.el.style.width = 'min(520px, 92vw)';
    okBtn.onclick = () => { result = true; s.close(); };
    cancel.onclick = () => s.close();
  });
}

/** Press and hold to confirm (for restart / shutdown / kill). */
export function holdButton({ label, ic, color = 'var(--bad)', ms = 1000, onConfirm, cls = '' } = {}) {
  const fill = h('i.hold-fill');
  const b = h('button.gummy.hold' + (cls ? '.' + cls : ''), { style: { '--c': color } }, fill, ic ? h('span', { html: icon(ic) }) : null, label ? h('span', label) : null);
  let anim = null, t0 = 0, done = false;
  b.addEventListener('pointerdown', () => {
    done = false;
    t0 = performance.now();
    anim = fill.animate([{ transform: 'scaleX(0)' }, { transform: 'scaleX(1)' }], { duration: ms, easing: 'linear', fill: 'forwards' });
    anim.onfinish = () => {
      done = true;
      sfx.success();
      wobble(b, 0.2);
      onConfirm && onConfirm();
      setTimeout(() => fill.getAnimations().forEach((a) => a.cancel()), 300);
    };
  });
  const cancel = () => {
    if (!anim || done) return;
    const progress = Math.min(1, (performance.now() - t0) / ms);
    anim.cancel();
    anim = null;
    if (progress > 0.05) {
      fill.animate([{ transform: `scaleX(${progress})` }, { transform: 'scaleX(0)' }], { duration: 250, easing: 'ease-out' });
      squish(b, 0.08);
    }
  };
  b.addEventListener('pointerup', cancel);
  b.addEventListener('pointerleave', cancel);
  b.addEventListener('pointercancel', cancel);
  return b;
}

/** A small sleepy jelly face for empty states. */
export function emptyState(text, mood = 'sleepy') {
  const gid = 'emg' + Math.random().toString(36).slice(2, 8); // 每個實例唯一漸層 ID：多頁面同時掛載時 url(#id) 才不會互相污染
  const eyes = mood === 'sad'
    ? '<path d="M30 44q6-5 12 0M58 44q6-5 12 0" stroke="#4a2840" stroke-width="4" fill="none" stroke-linecap="round"/>'
    : '<path d="M30 46q6 4 12 0M58 46q6 4 12 0" stroke="#4a2840" stroke-width="4" fill="none" stroke-linecap="round"/>';
  const face = h('div.em-face', {
    html: `<svg viewBox="0 0 100 86"><defs><linearGradient id="${gid}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" style="stop-color:var(--accent)"/><stop offset="1" style="stop-color:var(--accent-2)"/></linearGradient></defs>
      <path d="M8 72C5 40 22 10 50 10s45 30 42 62c-1 9-18 11-42 11S9 81 8 72z" fill="url(#${gid})" opacity=".9"/>
      <ellipse cx="34" cy="26" rx="12" ry="7" fill="#fff" opacity=".55"/>${eyes}
      <path d="M44 60q6 4 12 0" stroke="#4a2840" stroke-width="4" fill="none" stroke-linecap="round"/></svg>`,
  });
  const el = h('div.empty', face, h('div', text));
  face.addEventListener('pointerdown', () => { squish(face, 0.25); sfx.squish(); });
  return el;
}

export function bar(cls = '') {
  const i = h('i');
  const el = h('div.bar' + (cls ? '.' + cls : ''), i);
  el.set = (v) => { i.style.width = clamp(v, 0, 1) * 100 + '%'; };
  return el;
}

export function card(cls, ...children) {
  return h('div.card' + (cls ? '.' + cls : ''), ...children);
}

export function cardTitle(ic, text, ...extra) {
  return h('div.card-title', ic ? h('span', { html: icon(ic) }) : null, h('span', text), h('span.sp'), ...extra);
}
