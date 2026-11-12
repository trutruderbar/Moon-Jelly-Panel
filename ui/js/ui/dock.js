// Side dock with a gooey, springy selection blob.
import { h, loop, fitCanvas, kick, canvasPoint, onTap } from '../core/util.js';
import { icon } from '../core/icons.js';
import { sfx } from '../core/sound.js';
import { go } from '../core/router.js';
import { live } from '../core/live.js';
import * as bridge from '../core/bridge.js';
import { SoftBody, paintJelly } from '../fx/softbody.js';
import { cssVar } from '../core/util.js';
export const PAGES = [
  ['home', 'home', '首頁'],
  ['monitor', 'pulse', '監控'],
  ['media', 'music', '音樂'],
  ['youtube', 'globe', '瀏覽器'],
  ['photos', 'photo', '相簿'],
  ['draw', 'brush', '塗鴉'],
  ['control', 'sliders', '控制'],
  ['deck', 'grid', '快捷鍵'],
  ['play', 'gamepad', '遊樂場'],
];

export function initDock({ onSettings }) {
  const dock = document.getElementById('dock');
  const main = h('i.main');
  const drop = h('i.drop');
  const goo = h('div.dock-goo', drop, main);
  const shine = h('div.dock-shine');
  const logo = h('div.dock-logo', { title: 'Jelly' }, h('canvas'));
  const rail = h('div.dock-rail', goo, shine, logo);
  const items = {};
  const tapSfx = () => { try { sfx.tap(); } catch { /* audio unavailable */ } };
  // 觸控診斷：記錄 dock 區域收到的指事件座標（定位「觸控沒反應」的原因用）
  rail.addEventListener('pointerdown', (e) => {
    try { bridge.send('app.log', { msg: 'dock-down x=' + Math.round(e.clientX) + ' y=' + Math.round(e.clientY) + ' type=' + (e.pointerType || '?') }); } catch { }
  }, true);
  // 滑動選取：按住沿著 dock 滑，果凍即時跟著手指預覽，放開切換到該頁（觸控免精準點擊）
  let slideId = null;
  const candidateAt = (e) => {
    const el = document.elementFromPoint(e.clientX, e.clientY);
    return el ? el.closest('.dock-item[data-page]') : null;
  };
  rail.addEventListener('pointerdown', (e) => {
    const b = e.target.closest('.dock-item[data-page]');
    if (!b) { try { bridge.send('app.log', { msg: 'slide: down miss target=' + (e.target.className || '?') }); } catch { } return; }
    slideId = b.dataset.page;
    try { bridge.send('app.log', { msg: 'slide: start ' + slideId }); } catch { }
    try { rail.setPointerCapture(e.pointerId); } catch { /* pointer already gone */ }
    moveTo(slideId);
  });
  rail.addEventListener('pointermove', (e) => {
    if (!slideId) return;
    const b = candidateAt(e);
    if (b && b.dataset.page !== slideId) { slideId = b.dataset.page; try { bridge.send('app.log', { msg: 'slide: cand ' + slideId }); } catch { } sfx.tick(); moveTo(slideId); }
  });
  const commit = () => {
    if (!slideId) { try { bridge.send('app.log', { msg: 'slide: up with no slideId' }); } catch { } return; }
    const id = slideId; slideId = null;
    tapSfx();
    try { bridge.send('app.log', { msg: 'dock-go ' + id }); } catch { }
    go(id);
  };
  rail.addEventListener('pointerup', commit);
  rail.addEventListener('pointercancel', (e) => { try { bridge.send('app.log', { msg: 'slide: CANCEL' }); } catch { } slideId = null; });
  for (const [id, ic, label] of PAGES) {
    const b = h('button.dock-item', { dataset: { page: id }, title: label, html: icon(ic) });
    rail.appendChild(b);
    items[id] = b;
  }
  rail.appendChild(h('div.dock-spacer'));
  const modeBtn = h('button.dock-item', { title: '全螢幕 / 視窗', html: icon('shrink') });
  const setBtn = h('button.dock-item', { title: '設定', html: icon('gear') });
  onTap(modeBtn, async () => {
    tapSfx();
    try { live.win = await bridge.call('win.mode', { mode: 'toggle' }); live.emit('win', live.win); } catch { /* ignore */ }
  });
  onTap(setBtn, () => { tapSfx(); onSettings(); });
  rail.append(h('div.dock-bottom', modeBtn, setBtn));
  dock.appendChild(rail);

  const syncMode = (w) => { modeBtn.innerHTML = icon(w && w.mode === 'window' ? 'expand' : 'shrink'); };
  syncMode(live.win);
  live.on('win', syncMode);

  // ---- goo indicator springs
  const s1 = { y: 0, v: 0 }, s2 = { y: 0, v: 0 };
  let target = 0, running = null, first = true;
  const step = (s, k, c, dt) => { const a = k * (target - s.y) - c * s.v; s.v += a * dt; s.y += s.v * dt; };
  const tick = (dt) => {
    for (let i = 0; i < 2; i++) { step(s1, 420, 26, dt / 2); step(s2, 140, 15, dt / 2); }
    const sv = Math.abs(s1.v);
    main.style.transform = `translateY(${s1.y}px) scale(${1 - Math.min(0.2, sv / 4500)}, ${1 + Math.min(0.32, sv / 2600)})`;
    shine.style.transform = main.style.transform;
    drop.style.transform = `translateY(${s2.y + 9}px)`;
    if (Math.abs(s1.v) + Math.abs(s2.v) < 0.5 && Math.abs(target - s1.y) < 0.3 && Math.abs(target - s2.y) < 0.3) { running(); running = null; }
  };
  const moveTo = (id) => {
    const b = items[id];
    for (const k in items) items[k].classList.toggle('active', k === id);
    if (!b) { goo.style.opacity = shine.style.opacity = '0'; return; }
    goo.style.opacity = shine.style.opacity = '';
    target = b.offsetTop + (b.offsetHeight - 58) / 2;
    if (first) { s1.y = s2.y = target; first = false; }
    if (!running) running = loop(tick);
  };
  live.on('page', moveTo);
  new ResizeObserver(() => { const a = rail.querySelector('.dock-item.active'); if (a) moveTo(a.dataset.page); }).observe(rail);

  initLogo(logo.firstChild);
}

/** The little jelly at the top of the dock: poke it. */
function initLogo(canvas) {
  const st = fitCanvas(canvas);
  let body = null, blink = 0, nextBlink = 2;
  const make = () => {
    body = new SoftBody({ x: st.w / 2, y: st.h / 2 + 4, r: st.w * 0.36, n: 16, pressure: 1.2, shape: 0.04, damping: 0.96, gravity: 0.25, bounce: 0.2 });
    body.bounds = { x0: 3, y0: 0, x1: st.w - 3, y1: st.h - 3 };
  };
  make();
  let c1 = '#ff8fbf', c2 = '#ff9d6c';
  const refreshColors = () => { c1 = cssVar('--accent') || c1; c2 = cssVar('--accent-2') || c2; };
  refreshColors();
  live.on('theme', refreshColors);
  canvas.parentElement.addEventListener('pointerdown', (e) => {
    const p = canvasPoint(canvas, e, st);
    kick();
    body.poke(p.x, p.y, 9);
    body.impulse(0, 5);
    sfx.boing();
    blink = 0.25;
  });
  let beat = 0, drawnBlink = null, dirty = true;
  live.on('spectrum', (d) => { if (d.bass > 0.72 && beat <= 0) { body.impulse(0, 2.5 * d.bass); beat = 0.18; } });
  live.on('theme', () => { dirty = true; });
  let blinkAt = performance.now() + 3000;
  loop((dt) => {
    if (document.hidden) return false;
    beat -= dt;
    body.step(dt);
    const now = performance.now();
    if (now >= blinkAt) { blink = 0.14; blinkAt = now + 2500 + Math.random() * 4500; }
    if (blink > 0) blink -= Math.max(dt, 0.03);
    // Only repaint while the jelly is moving or blinking; a still canvas costs nothing to composite.
    const v = body.velocity();
    const moving = Math.abs(v.x) + Math.abs(v.y) > 0.04;
    if (!moving && !dirty && drawnBlink === blink > 0) return blink > 0 || blinkAt - now < 300 ? undefined : false;
    drawnBlink = blink > 0;
    dirty = moving;
    const { ctx, w, h: hh } = st;
    ctx.clearRect(0, 0, w, hh);
    paintJelly(ctx, body, c1, c2, { shadow: false, gloss: 0.9 });
    const c = body.center(), bb = body.bbox();
    const ex = bb.w * 0.17, ey = c.y + bb.h * 0.04;
    ctx.fillStyle = '#4a2840';
    for (const s of [-1, 1]) {
      ctx.beginPath();
      if (blink > 0) ctx.ellipse(c.x + s * ex, ey, 2.6, 0.9, 0, 0, Math.PI * 2);
      else ctx.ellipse(c.x + s * ex, ey, 2.4, 3.2, 0, 0, Math.PI * 2);
      ctx.fill();
    }
    ctx.strokeStyle = '#4a2840';
    ctx.lineWidth = 1.6;
    ctx.lineCap = 'round';
    ctx.beginPath();
    ctx.arc(c.x, ey + 3, 3, 0.15 * Math.PI, 0.85 * Math.PI);
    ctx.stroke();
  });
}
