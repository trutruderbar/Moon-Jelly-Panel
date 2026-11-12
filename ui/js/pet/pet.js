// The jelly pet: a soft-body creature that lives in the panel and reacts to the computer and to touch.
import { SoftBody, paintJelly } from '../fx/softbody.js';
import { fitCanvas, loop, rand, clamp, cssVar, mixHex, canvasPoint } from '../core/util.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import * as bridge from '../core/bridge.js';
import { toast } from '../ui/components.js';

const DEFAULT = { xp: 0, level: 1, hunger: 80, mood: 75, last: 0, pets: 0, feeds: 0 };
export const xpFor = (lv) => 20 + (lv - 1) * 15;

export function petState() {
  const s = Object.assign({}, DEFAULT, store.get('pet') || {});
  const now = Date.now();
  if (s.last) {
    const hrs = (now - s.last) / 3.6e6;
    s.hunger = clamp(s.hunger - hrs * 7, 0, 100);
    s.mood = clamp(s.mood - hrs * 3, 0, 100);
  }
  s.last = now;
  return s;
}

const listeners = new Set();
let shared = null;
function state() { if (!shared) shared = petState(); return shared; }
function commit() { shared.last = Date.now(); store.set('pet', shared); for (const fn of listeners) fn(shared); }
export function onPetChange(fn) { listeners.add(fn); return () => listeners.delete(fn); }
export function getPet() { return state(); }

export function petGain({ xp = 0, mood = 0, hunger = 0 } = {}) {
  const s = state();
  s.mood = clamp(s.mood + mood, 0, 100);
  s.hunger = clamp(s.hunger + hunger, 0, 100);
  s.xp += xp;
  let up = false;
  while (s.xp >= xpFor(s.level)) { s.xp -= xpFor(s.level); s.level++; up = true; }
  commit();
  if (up) { toast(`${store.get('pet.name')} 升到 Lv.${s.level}！`, 'sparkle'); sfx.success(); }
  return up;
}

const INK = '#4a2840';

export function createPet(canvas, { scale = 1 } = {}) {
  let body = null, madeW = 0, madeH = 0;
  // Pages mount while hidden, so the body is (re)built once the canvas has a real size.
  const st = fitCanvas(canvas, () => {
    if (st.w < 60 || st.h < 60) return;
    if (!body || Math.abs(st.w - madeW) > 80 || Math.abs(st.h - madeH) > 40) make();
    else setBounds();
  });
  const setBounds = () => { body.bounds = { x0: 4, y0: 4, x1: st.w - 4, y1: st.h - 8 }; };
  const make = () => {
    madeW = st.w; madeH = st.h;
    const r = Math.max(22, Math.min(st.w * 0.2, st.h * 0.34) * scale);
    body = new SoftBody({ x: st.w * rand(0.3, 0.7), y: st.h - r - 12, r, n: 22, pressure: 1.1, shape: 0.035, damping: 0.978, gravity: 0.5, friction: 0.55, bounce: 0.22 });
    setBounds();
    body.onImpact = (v) => { if (v > 7 && visible) sfx.bounce(Math.min(1, v / 22)); };
  };
  if (st.w >= 60 && st.h >= 60) make();

  let visible = false, stop = null, t = 0;
  let expr = 'normal', exprT = 0, blink = 0, nextBlink = 3, hopIn = rand(2, 4), sway = 0;
  let look = { x: 0, y: 0 }, lookTarget = { x: 0, y: 0 }, lookT = 0;
  let lastTouch = performance.now();
  let grab = null, downAt = 0, downX = 0, downY = 0, moved = false, petting = 0;
  let candy = null, beatCd = 0, partCd = 0, unsubSpec = null;
  const parts = [];
  let colors = null;

  const readColors = () => { colors = { a: cssVar('--accent'), b: cssVar('--accent-2'), bad: cssVar('--bad') }; };
  live.on('theme', () => { colors = null; });

  const emit = (type, x, y, n = 1) => {
    for (let i = 0; i < n; i++) parts.push({ type, x: x + rand(-8, 8), y, vx: rand(-25, 25), vy: rand(-70, -35), life: 0, max: rand(1, 1.6), rot: rand(-0.4, 0.4) });
  };
  const setExpr = (e, dur = 1.2) => { expr = e; exprT = dur; };

  const pos = (e) => canvasPoint(canvas, e, st);
  canvas.addEventListener('pointerdown', (e) => {
    if (!body) return;
    try { canvas.setPointerCapture(e.pointerId); } catch { /* pointer already gone */ }
    const p = pos(e);
    lastTouch = performance.now();
    downAt = lastTouch; downX = p.x; downY = p.y; moved = false;
    if (body.contains(p.x, p.y)) {
      grab = body.grab(p.x, p.y, e.pointerId);
      setExpr('surprised', 0.4);
    } else {
      const c = body.center();
      lookTarget = { x: clamp((p.x - c.x) / 80, -1, 1), y: clamp((p.y - c.y) / 80, -1, 1) };
      lookT = 2;
      if (Math.abs(p.x - c.x) > body.r) body.impulse(clamp((p.x - c.x) * 0.025, -6, 6), -7);
      else body.impulse(0, -8);
      sfx.boing();
    }
  });
  canvas.addEventListener('pointermove', (e) => {
    if (!grab || grab.id !== e.pointerId) return;
    const p = pos(e);
    if (Math.hypot(p.x - downX, p.y - downY) > 10) moved = true;
    body.drag(grab, p.x, p.y);
  });
  const up = (e) => {
    if (!grab || grab.id !== e.pointerId) return;
    body.release(grab);
    grab = null;
    const held = performance.now() - downAt;
    if (!moved && held < 450) {
      body.poke(downX, downY, 7);
      setExpr('happy', 1.4);
      sfx.giggle();
      emit('heart', downX, downY - 10, 2);
      petGain({ xp: 1, mood: 2 });
    } else if (moved) {
      const v = body.velocity();
      if (Math.hypot(v.x, v.y) > 12) { setExpr('dizzy', 1.4); sfx.boing(); }
      else setExpr('happy', 0.8);
    }
    petting = 0;
  };
  canvas.addEventListener('pointerup', up);
  canvas.addEventListener('pointercancel', up);

  const drawFace = (ctx, e) => {
    const c = body.center(), bb = body.bbox();
    const squash = clamp(bb.h / Math.max(1, bb.w), 0.55, 1.6);
    const ex = bb.w * 0.17, ey = c.y + bb.h * 0.0;
    const ew = Math.max(2.5, bb.w * 0.065), eh = ew * 1.35 * squash;
    const lx = look.x * bb.w * 0.045, ly = look.y * bb.h * 0.04;
    ctx.fillStyle = INK; ctx.strokeStyle = INK; ctx.lineCap = 'round'; ctx.lineJoin = 'round';
    ctx.lineWidth = Math.max(2, bb.w * 0.026);
    const closed = blink > 0 && (e === 'normal' || e === 'surprised' || e === 'sad');
    for (const s of [-1, 1]) {
      const x = c.x + s * ex + lx, y = ey + ly;
      ctx.beginPath();
      if (closed) { ctx.moveTo(x - ew, y); ctx.lineTo(x + ew, y); ctx.stroke(); continue; }
      switch (e) {
        case 'happy': ctx.arc(x, y + eh * 0.35, ew * 1.05, Math.PI * 1.1, Math.PI * 1.9); ctx.stroke(); break;
        case 'sleep': ctx.arc(x, y - eh * 0.1, ew, Math.PI * 0.12, Math.PI * 0.88); ctx.stroke(); break;
        case 'hot':
          ctx.moveTo(x - s * ew, y - eh * 0.6); ctx.lineTo(x + s * ew * 0.6, y); ctx.lineTo(x - s * ew, y + eh * 0.6); ctx.stroke(); break;
        case 'dizzy':
          ctx.moveTo(x - ew, y - ew); ctx.lineTo(x + ew, y + ew); ctx.moveTo(x + ew, y - ew); ctx.lineTo(x - ew, y + ew); ctx.stroke(); break;
        default: {
          const big = e === 'surprised' ? 1.25 : 1;
          ctx.ellipse(x, y, ew * big, eh * big, 0, 0, Math.PI * 2); ctx.fill();
          ctx.fillStyle = '#fff';
          ctx.beginPath(); ctx.arc(x - ew * 0.3, y - eh * 0.35, ew * 0.38, 0, Math.PI * 2); ctx.fill();
          ctx.fillStyle = INK;
          if (e === 'sad') { ctx.beginPath(); ctx.moveTo(x - ew * 1.2, y - eh * 1.5 - s * 2); ctx.lineTo(x + ew * 1.2, y - eh * 1.5 + s * 2); ctx.stroke(); }
        }
      }
    }
    // cheeks
    ctx.fillStyle = 'rgba(255,90,130,.35)';
    for (const s of [-1, 1]) { ctx.beginPath(); ctx.ellipse(c.x + s * ex * 1.55 + lx, ey + eh * 1.05 + ly, ew * 1.1, ew * 0.6, 0, 0, Math.PI * 2); ctx.fill(); }
    // mouth
    const mx = c.x + lx * 0.6, my = ey + eh * 1.3 + ly;
    const mw = bb.w * 0.07;
    ctx.fillStyle = INK;
    ctx.beginPath();
    if (e === 'eat') { const o = 0.5 + 0.5 * Math.abs(Math.sin(t * 14)); ctx.ellipse(mx, my + 2, mw, mw * o, 0, 0, Math.PI * 2); ctx.fill(); }
    else if (e === 'surprised' || e === 'sleep') { ctx.ellipse(mx, my + 2, mw * 0.45, mw * 0.55, 0, 0, Math.PI * 2); ctx.fill(); }
    else if (e === 'hot') {
      ctx.ellipse(mx, my + 2, mw * 0.8, mw * 0.65, 0, 0, Math.PI * 2); ctx.fill();
      ctx.fillStyle = '#ff7a9a'; ctx.beginPath(); ctx.ellipse(mx, my + mw * 0.75, mw * 0.45, mw * 0.5, 0, 0, Math.PI * 2); ctx.fill();
    } else if (e === 'sad') { ctx.arc(mx, my + mw * 0.9, mw * 0.8, Math.PI * 1.15, Math.PI * 1.85); ctx.stroke(); }
    else if (e === 'happy' || e === 'dance') {
      ctx.arc(mx, my - 1, mw, 0.05 * Math.PI, 0.95 * Math.PI); ctx.closePath(); ctx.fill();
      ctx.fillStyle = '#ff7a9a'; ctx.beginPath(); ctx.arc(mx, my + mw * 0.55, mw * 0.45, 0, Math.PI); ctx.fill();
    } else { ctx.arc(mx, my - mw * 0.3, mw * 0.75, 0.15 * Math.PI, 0.85 * Math.PI); ctx.stroke(); }
  };

  const drawPart = (ctx, p) => {
    const a = 1 - p.life / p.max;
    ctx.save();
    ctx.globalAlpha = Math.max(0, Math.min(1, a * 1.4));
    ctx.translate(p.x, p.y);
    ctx.rotate(p.rot);
    const s = 1 + p.life * 0.4;
    ctx.scale(s, s);
    ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    switch (p.type) {
      case 'heart': ctx.fillStyle = '#ff5c8a'; ctx.font = '700 18px Segoe UI Symbol, Segoe UI'; ctx.fillText('♥', 0, 0); break;
      case 'note': ctx.fillStyle = colors.a; ctx.font = '700 18px Segoe UI Symbol, Segoe UI'; ctx.fillText(Math.random() < 0.5 ? '♪' : '♫', 0, 0); break;
      case 'z': ctx.fillStyle = '#7a6c9c'; ctx.font = '800 15px Segoe UI'; ctx.fillText('z', 0, 0); break;
      case 'spark': ctx.fillStyle = '#ffd34d'; ctx.font = '700 16px Segoe UI Symbol'; ctx.fillText('✦', 0, 0); break;
      case 'sweat':
        ctx.fillStyle = '#7cc8ff';
        ctx.beginPath(); ctx.moveTo(0, -7); ctx.quadraticCurveTo(6, 2, 0, 6); ctx.quadraticCurveTo(-6, 2, 0, -7); ctx.fill(); break;
      case 'crumb': ctx.fillStyle = '#ffb347'; ctx.beginPath(); ctx.arc(0, 0, 2.5, 0, Math.PI * 2); ctx.fill(); break;
    }
    ctx.restore();
  };

  const drawCandy = (ctx) => {
    if (!candy) return;
    ctx.save();
    ctx.translate(candy.x, candy.y);
    ctx.rotate(candy.rot);
    ctx.fillStyle = '#ffd34d';
    ctx.beginPath(); ctx.moveTo(-9, 0); ctx.lineTo(-18, -7); ctx.lineTo(-18, 7); ctx.closePath(); ctx.fill();
    ctx.beginPath(); ctx.moveTo(9, 0); ctx.lineTo(18, -7); ctx.lineTo(18, 7); ctx.closePath(); ctx.fill();
    const g = ctx.createRadialGradient(-3, -3, 1, 0, 0, 10);
    g.addColorStop(0, '#fff'); g.addColorStop(0.3, '#ff9ec4'); g.addColorStop(1, '#ff4f8b');
    ctx.fillStyle = g; ctx.beginPath(); ctx.arc(0, 0, 10, 0, Math.PI * 2); ctx.fill();
    ctx.restore();
  };

  const frame = (dt) => {
    if (!visible || document.hidden || !body) return false;
    if (!colors) readColors();
    t += dt;
    const s = state();
    const now = performance.now();
    const stats = live.stats || {};
    const cpu = stats.cpu ? stats.cpu.total : 0;
    const gpuT = stats.gpu && stats.gpu[0] ? stats.gpu[0].temp || 0 : 0;
    const cpuT = stats.hw && stats.hw.cpuTemp ? stats.hw.cpuTemp : 0;
    const sess = live.session();
    const playing = !!(sess && sess.status === 'playing');
    const hour = new Date().getHours();
    const idleMin = (now - lastTouch) / 60000;
    const hot = cpu > 85 || gpuT > 82 || cpuT > 90;
    const sleepy = !playing && !grab && !candy && ((hour >= 1 && hour < 6) || idleMin > 4);
    let mode = grab ? 'held' : candy ? 'eat' : hot ? 'hot' : playing ? 'dance' : sleepy ? 'sleep' : 'idle';

    if (playing && !unsubSpec) unsubSpec = bridge.subscribe('spectrum');
    if (!playing && unsubSpec) { unsubSpec(); unsubSpec = null; }

    body.inflate = 1;
    if (mode === 'idle') {
      hopIn -= dt;
      if (hopIn <= 0) {
        hopIn = rand(2.2, 6);
        const c = body.center();
        const dir = c.x < st.w * 0.25 ? 1 : c.x > st.w * 0.75 ? -1 : (Math.random() < 0.5 ? -1 : 1);
        if (Math.random() < 0.7) body.impulse(dir * rand(1.5, 4), -rand(6, 10));
        else { lookTarget = { x: rand(-1, 1), y: rand(-0.6, 0.4) }; lookT = 1.6; }
      }
      if (s.hunger < 25 && Math.random() < dt * 0.3) setExpr('sad', 2);
    } else if (mode === 'dance') {
      beatCd -= dt;
      const sp = live.spectrum;
      if (sp && sp.bass > 0.68 && beatCd <= 0) { body.impulse(rand(-1.5, 1.5), -4 - sp.bass * 4); beatCd = 0.22; }
      sway += dt * 3;
      body.impulse(Math.sin(sway) * 0.12, 0);
      partCd -= dt;
      if (partCd <= 0) { const c = body.center(); emit('note', c.x + rand(-body.r, body.r), c.y - body.r, 1); partCd = 0.7; }
      if (exprT <= 0) expr = 'dance';
    } else if (mode === 'hot') {
      partCd -= dt;
      if (partCd <= 0) { const c = body.center(); emit('sweat', c.x + rand(-body.r, body.r) * 0.6, c.y - body.r * 0.6, 1); partCd = 0.5; }
      if (exprT <= 0) expr = 'hot';
    } else if (mode === 'sleep') {
      body.inflate = 1 + Math.sin(t * 1.6) * 0.04;
      partCd -= dt;
      if (partCd <= 0) { const c = body.center(); parts.push({ type: 'z', x: c.x + body.r * 0.6, y: c.y - body.r * 0.8, vx: 12, vy: -22, life: 0, max: 2.2, rot: 0 }); partCd = 1.4; }
      if (exprT <= 0) expr = 'sleep';
    } else if (mode === 'eat' && candy) {
      candy.vy += 600 * dt;
      candy.y += candy.vy * dt;
      candy.rot += dt * 3;
      const c = body.center();
      if (Math.abs(candy.x - c.x) > 8 && Math.random() < dt * 6) body.impulse(clamp((candy.x - c.x) * 0.03, -3, 3), -3);
      lookTarget = { x: clamp((candy.x - c.x) / 60, -1, 1), y: clamp((candy.y - c.y) / 60, -1, 1) }; lookT = 0.5;
      const bb = body.bbox();
      if (candy.x > bb.x0 - 6 && candy.x < bb.x1 + 6 && candy.y > bb.y0 - 4) {
        candy = null;
        setExpr('eat', 1.1);
        sfx.eat();
        emit('crumb', c.x, c.y + body.r * 0.3, 6);
        emit('heart', c.x, c.y - body.r, 2);
        s.feeds = (s.feeds || 0) + 1;
        petGain({ xp: 4, hunger: 25, mood: 5 });
      } else if (candy.y > st.h - 10) { candy.y = st.h - 10; candy.vy *= -0.3; }
    } else if (mode === 'held') {
      if (!moved && performance.now() - downAt > 600) {
        petting += dt;
        if (petting > 0.35) { petting = 0; const c = body.center(); emit('heart', c.x + rand(-body.r, body.r) * 0.5, c.y - body.r, 1); sfx.giggle(); s.pets = (s.pets || 0) + 1; petGain({ mood: 1, xp: 0.5 }); }
        setExpr('happy', 0.3);
      }
    }

    if (exprT > 0) { exprT -= dt; if (exprT <= 0) expr = 'normal'; }
    if (mode === 'idle' && exprT <= 0) expr = 'normal';
    nextBlink -= dt;
    if (nextBlink <= 0) { blink = 0.13; nextBlink = rand(2, 5); }
    if (blink > 0) blink -= dt;
    lookT -= dt;
    if (lookT <= 0) lookTarget = { x: 0, y: 0 };
    look.x += (lookTarget.x - look.x) * Math.min(1, dt * 6);
    look.y += (lookTarget.y - look.y) * Math.min(1, dt * 6);

    body.step(dt);

    const { ctx, w, h } = st;
    ctx.clearRect(0, 0, w, h);
    drawCandy(ctx);
    let c1 = mixHex(colors.a, '#ffffff', 0.15), c2 = colors.b;
    if (mode === 'hot') { c1 = mixHex(c1, colors.bad, 0.45); c2 = mixHex(c2, colors.bad, 0.55); }
    paintJelly(ctx, body, c1, c2, { gloss: 0.85 });
    drawFace(ctx, expr);
    for (let i = parts.length - 1; i >= 0; i--) {
      const p = parts[i];
      p.life += dt;
      if (p.life >= p.max) { parts.splice(i, 1); continue; }
      p.x += p.vx * dt; p.y += p.vy * dt;
      if (p.type === 'sweat' || p.type === 'crumb') p.vy += 260 * dt;
      drawPart(ctx, p);
    }
  };

  const io = new IntersectionObserver((ents) => {
    visible = ents[0].isIntersecting;
    if (visible && !stop) stop = loop(frame);
    if (!visible && stop) { stop(); stop = null; if (unsubSpec) { unsubSpec(); unsubSpec = null; } }
  });
  io.observe(canvas);

  return {
    feed() {
      if (candy || !body) return;
      const c = body.center();
      candy = { x: clamp(c.x + rand(-60, 60), 20, st.w - 20), y: -12, vy: 0, rot: 0 };
      lastTouch = performance.now();
      sfx.whoosh();
    },
    cheer() { if (!body) return; setExpr('happy', 2); const c = body.center(); emit('spark', c.x, c.y - body.r, 5); body.impulse(0, -9); },
    wake() { lastTouch = performance.now(); },
    reset() { make(); },
  };
}
