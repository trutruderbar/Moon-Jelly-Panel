// "Jelly cup": a glass of wobbly liquid whose level is the value. Tap it to splash.
import { h, fitCanvas, loop, clamp, rand, cssVar, mixHex, loadColor, roundRect, canvasPoint } from '../core/util.js';
import { sfx } from '../core/sound.js';
import { getIntensity } from '../core/spring.js';

const COLS = 26;

export function jellyCup({ label = '', icon: ic = '' } = {}) {
  const canvas = h('canvas');
  const val = h('div.cup-val.big-num');
  const sub = h('div.cup-sub');
  const el = h('div.cup', canvas, h('div.cup-text', h('div.cup-label', { html: ic }, h('span', label)), val, sub));
  const st = fitCanvas(canvas);
  const hgt = new Float32Array(COLS), vel = new Float32Array(COLS);
  let level = 0, levelV = 0, target = 0, color = '#ff6ea2', t = 0, stop = null, visible = false;
  const bubbles = [], drops = [];
  let colors = null;

  const readColors = () => {
    colors = { accent: cssVar('--accent'), accent2: cssVar('--accent-2'), warn: cssVar('--warn'), bad: cssVar('--bad'), line: cssVar('--card-line'), track: cssVar('--track') };
  };

  const cup = (ctx, w, hh) => roundRect(ctx, 5, 5, w - 10, hh - 10, Math.min(30, w * 0.18));

  const frame = (dt) => {
    if (!visible || document.hidden) return;
    if (!colors) readColors();
    t += dt;
    const k = getIntensity();
    // level spring (sloshes on change)
    const a = 90 * (target - level) - 9 * levelV;
    const prevV = levelV;
    levelV += a * dt;
    level += levelV * dt;
    const accel = (levelV - prevV) / Math.max(dt, 0.001);
    if (Math.abs(accel) > 0.6) { vel[0] += accel * 0.4 * k; vel[COLS - 1] -= accel * 0.4 * k; }
    for (let i = 0; i < COLS; i++) {
      const f = -60 * hgt[i] - 3.2 * vel[i];
      vel[i] += f * dt;
    }
    for (let pass = 0; pass < 2; pass++) {
      for (let i = 0; i < COLS; i++) {
        if (i > 0) vel[i - 1] += (hgt[i] - hgt[i - 1]) * 6 * dt * 10;
        if (i < COLS - 1) vel[i + 1] += (hgt[i] - hgt[i + 1]) * 6 * dt * 10;
      }
    }
    for (let i = 0; i < COLS; i++) hgt[i] += vel[i] * dt;

    const { ctx, w, h: H } = st;
    ctx.clearRect(0, 0, w, H);
    const inner = { x: 5, y: 5, w: w - 10, h: H - 10 };
    const lv = clamp(level, 0, 1);
    const baseY = inner.y + inner.h - lv * (inner.h - 8) - 4;
    const c1 = mixHex(color, '#ffffff', 0.35), c2 = color;

    ctx.save();
    cup(ctx, w, H);
    ctx.clip();
    ctx.fillStyle = colors.track;
    ctx.fillRect(0, 0, w, H);
    // liquid body
    const sy = (i) => baseY + hgt[i] * 1 + Math.sin(t * 1.7 + i * 0.55) * 1.8 * k + Math.sin(t * 0.9 - i * 0.3) * 1.2 * k;
    ctx.beginPath();
    ctx.moveTo(0, H);
    ctx.lineTo(0, sy(0));
    const step = w / (COLS - 1);
    for (let i = 1; i < COLS; i++) {
      const x0 = (i - 1) * step, x1 = i * step;
      ctx.quadraticCurveTo(x0, sy(i - 1), (x0 + x1) / 2, (sy(i - 1) + sy(i)) / 2);
    }
    ctx.lineTo(w, sy(COLS - 1));
    ctx.lineTo(w, H);
    ctx.closePath();
    const g = ctx.createLinearGradient(0, baseY - 10, 0, H);
    g.addColorStop(0, c1);
    g.addColorStop(1, c2);
    ctx.fillStyle = g;
    ctx.fill();
    // surface shine
    ctx.beginPath();
    ctx.moveTo(0, sy(0) + 2);
    for (let i = 1; i < COLS; i++) ctx.lineTo(i * step, sy(i) + 2);
    ctx.strokeStyle = 'rgba(255,255,255,.55)';
    ctx.lineWidth = 3;
    ctx.stroke();
    // bubbles
    if (lv > 0.04 && Math.random() < dt * (1 + lv * 4)) bubbles.push({ x: rand(12, w - 12), y: H - 6, r: rand(1.5, 4.5), v: rand(18, 50), wob: rand(0, 6) });
    ctx.fillStyle = 'rgba(255,255,255,.55)';
    for (let i = bubbles.length - 1; i >= 0; i--) {
      const b = bubbles[i];
      b.y -= b.v * dt;
      b.x += Math.sin(t * 3 + b.wob) * 0.3;
      if (b.y < baseY + 4) { bubbles.splice(i, 1); continue; }
      ctx.beginPath();
      ctx.arc(b.x, b.y, b.r, 0, Math.PI * 2);
      ctx.fill();
    }
    // droplets from splashes
    for (let i = drops.length - 1; i >= 0; i--) {
      const d = drops[i];
      d.vy += 900 * dt;
      d.x += d.vx * dt;
      d.y += d.vy * dt;
      if (d.y > baseY && d.vy > 0) { drops.splice(i, 1); const ci = clamp(Math.round(d.x / step), 0, COLS - 1); vel[ci] += 30; continue; }
      ctx.fillStyle = c1;
      ctx.beginPath();
      ctx.arc(d.x, d.y, d.r, 0, Math.PI * 2);
      ctx.fill();
    }
    ctx.restore();
    // glass
    ctx.save();
    cup(ctx, w, H);
    ctx.strokeStyle = colors.line;
    ctx.lineWidth = 2;
    ctx.stroke();
    const sh = ctx.createLinearGradient(inner.x, 0, inner.x + inner.w * 0.3, 0);
    sh.addColorStop(0, 'rgba(255,255,255,.45)');
    sh.addColorStop(1, 'rgba(255,255,255,0)');
    ctx.fillStyle = sh;
    roundRect(ctx, inner.x + 8, inner.y + 10, inner.w * 0.16, inner.h - 24, 10);
    ctx.fill();
    ctx.restore();
  };

  canvas.addEventListener('pointerdown', (e) => {
    const { x } = canvasPoint(canvas, e, st);
    const step = st.w / (COLS - 1);
    const ci = clamp(Math.round(x / step), 0, COLS - 1);
    for (let i = 0; i < COLS; i++) vel[i] += -260 * Math.exp(-Math.abs(i - ci) / 2.2);
    const lv = clamp(level, 0, 1);
    const baseY = 5 + (st.h - 10) - lv * (st.h - 18) - 4;
    for (let i = 0; i < 7; i++) drops.push({ x: x + rand(-8, 8), y: baseY - 4, vx: rand(-90, 90), vy: rand(-380, -180), r: rand(2, 4.5) });
    sfx.pop(0.55);
  });

  const io = new IntersectionObserver((ents) => {
    visible = ents[0].isIntersecting;
    if (visible && !stop) stop = loop(frame);
    if (!visible && stop) { stop(); stop = null; }
  });
  io.observe(el);

  el.set = (pct, { text, unit = '%', subText, colorOverride } = {}) => {
    target = clamp(pct / 100, 0, 1);
    if (!colors) readColors();
    color = colorOverride || loadColor(pct, colors.accent, colors.warn, colors.bad);
    val.innerHTML = `${text ?? Math.round(pct)}<span class="unit">${unit}</span>`;
    sub.textContent = subText || '';
  };
  el.refreshTheme = () => { colors = null; };
  return el;
}
