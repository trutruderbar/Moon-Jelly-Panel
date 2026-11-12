// 泡泡紙 — endless bubble wrap. Swipe across to pop many at once.
import { h, fitCanvas, loop, rand, canvasPoint } from '../core/util.js';
import { sfx } from '../core/sound.js';
import { store } from '../core/store.js';
import { cssVar, mixHex } from '../core/util.js';

export default {
  mount(host, api) {
    const canvas = h('canvas.game-canvas');
    const total = h('div.bub-total');
    host.append(canvas, total);
    const st = fitCanvas(canvas, () => build(false));
    let bubbles = [], parts = [], popped = 0, slide = 0, refill = -1, lifetime = store.get('bubbles.total') || 0, accent, accent2;
    const readColors = () => { accent = cssVar('--accent') || '#ff6ea2'; accent2 = cssVar('--accent-2') || '#ff9d6c'; };
    readColors();

    function build(animate) {
      const W = st.w, H = st.h;
      const d = Math.max(64, Math.min(104, Math.min(W / 13, H / 7)));
      const cols = Math.floor((W - 30) / d), rows = Math.floor((H - 30) / (d * 0.88));
      const ox = (W - (cols - 0.5) * d) / 2 + d / 2, oy = (H - (rows - 1) * d * 0.88) / 2;
      bubbles = [];
      const gold = (Math.random() * cols * rows) | 0;
      for (let r = 0; r < rows; r++) {
        for (let c = 0; c < cols; c++) {
          if (r % 2 && c === cols - 1) continue;
          bubbles.push({ x: ox + c * d + (r % 2 ? d / 2 : 0), y: oy + r * d * 0.88, r: d * 0.42, popped: false, t: 0, wob: rand(0, 6), gold: bubbles.length === gold });
        }
      }
      popped = 0;
      api.setScore(0);
      if (animate) slide = W;
    }
    build(false);

    // A fingertip is wider than the gaps between bubbles, so a touch pops the nearest bubble within reach.
    const hit = (x, y) => {
      let best = null, bestD = Infinity;
      for (const b of bubbles) {
        if (b.popped) continue;
        const d = (x - b.x) ** 2 + (y - b.y) ** 2;
        if (d < bestD) { bestD = d; best = b; }
      }
      if (best && bestD < (best.r * 1.35) ** 2) pop(best);
    };
    function pop(b) {
      b.popped = true;
      b.t = 0;
      popped++;
      lifetime++;
      api.setScore(popped);
      sfx.pop(b.gold ? 0.6 : rand(0.8, 1.35));
      const n = b.gold ? 18 : 6;
      for (let i = 0; i < n; i++) {
        const a = rand(0, Math.PI * 2), s = rand(80, b.gold ? 360 : 200);
        parts.push({ x: b.x, y: b.y, vx: Math.cos(a) * s, vy: Math.sin(a) * s, r: rand(2, 5), life: 0, max: rand(0.3, 0.6), gold: b.gold });
      }
      if (popped === bubbles.length) { refill = 0.7; store.set('bubbles.total', lifetime); }
      if (lifetime % 25 === 0) store.set('bubbles.total', lifetime);
    }
    const pos = (e) => { const p = canvasPoint(canvas, e, st); return [p.x + slide, p.y]; };
    const active = new Set();
    canvas.addEventListener('pointerdown', (e) => { try { canvas.setPointerCapture(e.pointerId); } catch { /* pointer already gone */ } active.add(e.pointerId); hit(...pos(e)); });
    canvas.addEventListener('pointermove', (e) => { if (active.has(e.pointerId)) hit(...pos(e)); });
    const up = (e) => active.delete(e.pointerId);
    canvas.addEventListener('pointerup', up);
    canvas.addEventListener('pointercancel', up);

    let t = 0;
    const stop = loop((dt) => {
      if (!canvas.isConnected) { stop(); return; }
      t += dt;
      if (refill >= 0) { refill -= dt; if (refill < 0) { build(true); sfx.whoosh(); } }
      slide += (0 - slide) * Math.min(1, dt * 7);
      const { ctx, w, h: H } = st;
      ctx.clearRect(0, 0, w, H);
      ctx.save();
      ctx.translate(-slide, 0);
      for (const b of bubbles) {
        const base = b.gold ? '#ffd43b' : mixHex(accent, accent2, (b.x / w) * 0.8);
        if (!b.popped) {
          const breathe = 1 + Math.sin(t * 2 + b.wob) * 0.02;
          const r = b.r * breathe;
          const g = ctx.createRadialGradient(b.x - r * 0.35, b.y - r * 0.4, r * 0.1, b.x, b.y, r);
          g.addColorStop(0, 'rgba(255,255,255,.95)');
          g.addColorStop(0.35, mixHex(base, '#ffffff', 0.6) + 'cc');
          g.addColorStop(1, base + '88');
          ctx.fillStyle = g;
          ctx.beginPath(); ctx.arc(b.x, b.y, r, 0, Math.PI * 2); ctx.fill();
          ctx.strokeStyle = 'rgba(255,255,255,.75)';
          ctx.lineWidth = 2;
          ctx.stroke();
          ctx.fillStyle = 'rgba(255,255,255,.85)';
          ctx.beginPath(); ctx.ellipse(b.x - r * 0.32, b.y - r * 0.4, r * 0.24, r * 0.13, -0.5, 0, Math.PI * 2); ctx.fill();
          if (b.gold) { ctx.fillStyle = '#fff'; ctx.font = `${r * 0.6}px Segoe UI Symbol`; ctx.textAlign = 'center'; ctx.textBaseline = 'middle'; ctx.fillText('✦', b.x, b.y + 2); }
        } else {
          b.t += dt;
          const k = Math.min(1, b.t / 0.12);
          const r = b.r * (1 + 0.25 * (1 - k)) ;
          ctx.fillStyle = base + '22';
          ctx.strokeStyle = base + '66';
          ctx.lineWidth = 1.5;
          ctx.beginPath();
          for (let i = 0; i <= 10; i++) {
            const a = (i / 10) * Math.PI * 2;
            const rr = r * (0.82 + 0.1 * Math.sin(a * 5 + b.wob));
            const px = b.x + Math.cos(a) * rr, py = b.y + Math.sin(a) * rr * 0.92;
            if (i === 0) ctx.moveTo(px, py); else ctx.lineTo(px, py);
          }
          ctx.closePath(); ctx.fill(); ctx.stroke();
          ctx.beginPath();
          ctx.moveTo(b.x - r * 0.3, b.y - r * 0.1); ctx.lineTo(b.x + r * 0.1, b.y + r * 0.2); ctx.lineTo(b.x + r * 0.3, b.y - r * 0.05);
          ctx.stroke();
        }
      }
      ctx.restore();
      for (let i = parts.length - 1; i >= 0; i--) {
        const p = parts[i];
        p.life += dt;
        if (p.life > p.max) { parts.splice(i, 1); continue; }
        p.x += p.vx * dt; p.y += p.vy * dt; p.vx *= 0.92; p.vy *= 0.92;
        ctx.globalAlpha = 1 - p.life / p.max;
        ctx.fillStyle = p.gold ? '#ffd43b' : '#ffffff';
        ctx.beginPath(); ctx.arc(p.x - slide, p.y, p.r, 0, Math.PI * 2); ctx.fill();
        ctx.globalAlpha = 1;
      }
      total.textContent = `累計 ${lifetime.toLocaleString()} 顆`;
    });

    return {
      destroy() { stop(); store.set('bubbles.total', lifetime); api.saveBest(lifetime); },
      restart() { build(true); },
    };
  },
};
