// 捏捏果凍 — a big soft jelly to poke, pinch, stretch and fling. Multi-touch friendly.
import { h, fitCanvas, loop, rand, cssVar, mixHex, canvasPoint } from '../core/util.js';
import { sfx } from '../core/sound.js';
import { SoftBody, paintJelly } from '../fx/softbody.js';

const FLAVORS = [
  ['#ff8fb1', '#ff5c8a'], ['#ffd56b', '#ff9d4d'], ['#8fe388', '#2fbf8f'], ['#7cd6ff', '#5b8cff'], ['#c9a0ff', '#8f5bff'], ['#ffb3a7', '#ff6f61'],
];

export default {
  mount(host, api) {
    const canvas = h('canvas.game-canvas.squish-canvas');
    const flav = h('div.squish-flavors');
    host.append(canvas, flav);
    const st = fitCanvas(canvas, () => { if (body) body.bounds = bounds(); });
    let body = null, flavor = 0, squishes = 0, t = 0, blink = 0, nextBlink = 2, face = 'normal', faceT = 0;
    const bounds = () => ({ x0: 10, y0: 10, x1: st.w - 10, y1: st.h - 14 });
    const make = () => {
      const r = Math.min(st.w, st.h) * 0.24;
      body = new SoftBody({ x: st.w / 2, y: st.h - r - 30, r, n: 40, pressure: 1.25, shape: 0.012, damping: 0.982, gravity: 0.45, friction: 0.6, bounce: 0.3, stiffness: 0.85 });
      body.bounds = bounds();
      body.onImpact = (v) => { if (v > 8) { sfx.bounce(Math.min(1, v / 25)); face = 'surprised'; faceT = 0.4; } };
    };
    make();
    api.setScore(0);

    FLAVORS.forEach((f, i) => {
      const b = h('button.swatch' + (i === 0 ? '.on' : ''), { style: { background: `linear-gradient(160deg, ${f[0]}, ${f[1]})` } });
      b.addEventListener('click', () => { flavor = i; [...flav.children].forEach((c, j) => c.classList.toggle('on', j === i)); body.impulse(0, -10); sfx.boing(); });
      flav.appendChild(b);
    });

    const grabs = new Map();
    const pos = (e) => canvasPoint(canvas, e, st);
    canvas.addEventListener('pointerdown', (e) => {
      try { canvas.setPointerCapture(e.pointerId); } catch { /* pointer already gone */ }
      const p = pos(e);
      if (body.contains(p.x, p.y)) {
        const g = body.grab(p.x, p.y, e.pointerId);
        grabs.set(e.pointerId, { g, x: p.x, y: p.y, t: performance.now(), moved: false });
        face = 'squeeze'; faceT = 10;
        sfx.squish();
      } else {
        body.poke(p.x, p.y, -10, body.r * 1.6);
        body.impulse((p.x - body.center().x) * 0.01, -4);
        sfx.soft();
      }
    });
    canvas.addEventListener('pointermove', (e) => {
      const s = grabs.get(e.pointerId);
      if (!s) return;
      const p = pos(e);
      if (Math.hypot(p.x - s.x, p.y - s.y) > 8) s.moved = true;
      body.drag(s.g, p.x, p.y);
    });
    const up = (e) => {
      const s = grabs.get(e.pointerId);
      if (!s) return;
      grabs.delete(e.pointerId);
      body.release(s.g);
      if (!s.moved && performance.now() - s.t < 350) {
        body.poke(s.x, s.y, 9);
        sfx.giggle();
        face = 'happy'; faceT = 1;
      } else {
        face = grabs.size ? 'squeeze' : 'happy'; faceT = grabs.size ? 10 : 0.8;
        sfx.boing();
      }
      squishes++;
      api.setScore(squishes);
    };
    canvas.addEventListener('pointerup', up);
    canvas.addEventListener('pointercancel', up);
    canvas.addEventListener('dblclick', () => { flavor = (flavor + 1) % FLAVORS.length; [...flav.children].forEach((c, j) => c.classList.toggle('on', j === flavor)); });

    const ink = '#4a2840';
    const drawFace = (ctx) => {
      const c = body.center(), bb = body.bbox();
      const sq = bb.h / bb.w;
      const ex = bb.w * 0.16, ey = c.y - bb.h * 0.02;
      const es = Math.max(4, bb.w * 0.045);
      ctx.fillStyle = ink; ctx.strokeStyle = ink; ctx.lineCap = 'round'; ctx.lineWidth = Math.max(3, bb.w * 0.02);
      const squeezed = face === 'squeeze' || sq < 0.62;
      for (const s of [-1, 1]) {
        const x = c.x + s * ex, y = ey;
        ctx.beginPath();
        if (squeezed) { ctx.moveTo(x - s * es, y - es); ctx.lineTo(x + s * es * 0.6, y); ctx.lineTo(x - s * es, y + es); ctx.stroke(); }
        else if (face === 'happy') { ctx.arc(x, y + es * 0.4, es * 1.1, Math.PI * 1.1, Math.PI * 1.9); ctx.stroke(); }
        else if (blink > 0) { ctx.moveTo(x - es, y); ctx.lineTo(x + es, y); ctx.stroke(); }
        else {
          const big = face === 'surprised' ? 1.3 : 1;
          ctx.ellipse(x, y, es * big, es * 1.3 * big * Math.min(1.3, sq), 0, 0, Math.PI * 2); ctx.fill();
          ctx.fillStyle = '#fff'; ctx.beginPath(); ctx.arc(x - es * 0.3, y - es * 0.45, es * 0.4, 0, Math.PI * 2); ctx.fill(); ctx.fillStyle = ink;
        }
      }
      ctx.fillStyle = 'rgba(255,80,120,.3)';
      for (const s of [-1, 1]) { ctx.beginPath(); ctx.ellipse(c.x + s * ex * 1.6, ey + es * 1.8, es * 1.6, es * 0.9, 0, 0, Math.PI * 2); ctx.fill(); }
      ctx.fillStyle = ink;
      ctx.beginPath();
      if (squeezed || face === 'surprised') { ctx.ellipse(c.x, ey + es * 2.4, es * 0.9, es * (squeezed ? 1.1 : 0.8), 0, 0, Math.PI * 2); ctx.fill(); }
      else { ctx.arc(c.x, ey + es * 1.6, es * 1.2, 0.12 * Math.PI, 0.88 * Math.PI); ctx.stroke(); }
    };

    const stop = loop((dt) => {
      if (!canvas.isConnected) { stop(); return; }
      t += dt;
      if (faceT > 0) { faceT -= dt; if (faceT <= 0) face = 'normal'; }
      nextBlink -= dt;
      if (nextBlink <= 0) { blink = 0.12; nextBlink = rand(2, 5); }
      if (blink > 0) blink -= dt;
      for (let i = 0; i < 2; i++) body.step(dt / 2);
      const { ctx, w, h: H } = st;
      ctx.clearRect(0, 0, w, H);
      const [c1, c2] = FLAVORS[flavor];
      paintJelly(ctx, body, c1, c2, { gloss: 0.9 });
      drawFace(ctx);
    });
    void cssVar; void mixHex;
    return { destroy() { stop(); }, restart() { make(); sfx.boing(); } };
  },
};
