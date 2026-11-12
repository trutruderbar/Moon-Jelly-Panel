// 合成大果凍 — drop jellies, two of a kind merge into the next size.
import { h, fitCanvas, loop, rand, clamp, mixHex, canvasPoint } from '../core/util.js';
import { sfx } from '../core/sound.js';

const LEVELS = [
  { r: 1.0, c: '#ff8fb1', pts: 1 }, { r: 1.32, c: '#ffb36b', pts: 3 }, { r: 1.68, c: '#ffe066', pts: 6 },
  { r: 2.05, c: '#8fe388', pts: 10 }, { r: 2.5, c: '#6fd6ff', pts: 15 }, { r: 2.98, c: '#a58bff', pts: 21 },
  { r: 3.5, c: '#ff6f91', pts: 28 }, { r: 4.05, c: '#ff9f43', pts: 36 }, { r: 4.65, c: '#4dd4ac', pts: 45 },
  { r: 5.3, c: '#c06bff', pts: 55 }, { r: 6.0, c: '#ffd43b', pts: 66 },
];

export default {
  mount(host, api) {
    const canvas = h('canvas.game-canvas');
    const next = h('div.merge-next', h('span.label', '下一個'), h('canvas'));
    const over = h('div.game-over.hidden');
    host.append(canvas, next, over);
    const st = fitCanvas(canvas, () => layout());
    const nst = fitCanvas(next.querySelector('canvas'));
    let jar, unit, bodies, parts, score, cur, nxt, aimX, cooldown, dead, danger, t;

    function layout() {
      const W = st.w, H = st.h;
      const jw = Math.min(W * 0.62, H * 0.82);
      jar = { x0: (W - jw) / 2, x1: (W + jw) / 2, y0: H * 0.16, y1: H - 18, line: H * 0.24 };
      unit = jw / 30;
    }
    function reset() {
      layout();
      bodies = []; parts = []; score = 0; cooldown = 0; dead = false; danger = 0; t = 0;
      cur = rand(0, 3) | 0; nxt = rand(0, 3) | 0;
      aimX = (jar.x0 + jar.x1) / 2;
      api.setScore(0);
      over.classList.add('hidden');
    }
    reset();

    const radius = (l) => LEVELS[l].r * unit * 1.3;
    const pos = (e) => canvasPoint(canvas, e, st).x;
    let holding = false;
    canvas.addEventListener('pointerdown', (e) => { if (dead) return; holding = true; aimX = pos(e); });
    canvas.addEventListener('pointermove', (e) => { if (holding || e.pointerType === 'mouse') aimX = pos(e); });
    canvas.addEventListener('pointerup', (e) => {
      if (!holding || dead) return;
      holding = false;
      aimX = pos(e);
      drop();
    });
    function drop() {
      if (cooldown > 0) return;
      const r = radius(cur);
      const x = clamp(aimX, jar.x0 + r, jar.x1 - r);
      bodies.push({ x, y: jar.y0 - r * 0.2, vx: 0, vy: 60, r, l: cur, sq: 0, sv: 0, age: 0, pop: 0 });
      cur = nxt;
      nxt = rand(0, 4) | 0;
      cooldown = 0.45;
      sfx.soft();
    }

    function burst(x, y, c, n = 14) {
      for (let i = 0; i < n; i++) {
        const a = rand(0, Math.PI * 2), s = rand(120, 380);
        parts.push({ x, y, vx: Math.cos(a) * s, vy: Math.sin(a) * s - 120, r: rand(3, 8), c, life: 0, max: rand(0.5, 0.9) });
      }
    }

    function physics(dt) {
      const g = 2200;
      for (const b of bodies) {
        b.vy += g * dt;
        b.x += b.vx * dt;
        b.y += b.vy * dt;
        b.vx *= 0.995;
        b.age += dt;
      }
      for (let it = 0; it < 6; it++) {
        for (let i = 0; i < bodies.length; i++) {
          const a = bodies[i];
          if (a.gone) continue;
          for (let j = i + 1; j < bodies.length; j++) {
            const b = bodies[j];
            if (b.gone) continue;
            if (a.gone) break;
            const dx = b.x - a.x, dy = b.y - a.y;
            const min = a.r + b.r;
            const d2 = dx * dx + dy * dy;
            if (d2 >= min * min) continue;
            const d = Math.sqrt(d2) || 0.01;
            if (a.l === b.l && !a.gone && !b.gone && a.l < LEVELS.length) { merge(a, b); continue; }
            const nx = dx / d, ny = dy / d, ov = (min - d);
            const ma = a.r * a.r, mb = b.r * b.r, tot = ma + mb;
            a.x -= nx * ov * (mb / tot); a.y -= ny * ov * (mb / tot);
            b.x += nx * ov * (ma / tot); b.y += ny * ov * (ma / tot);
            const rv = (b.vx - a.vx) * nx + (b.vy - a.vy) * ny;
            if (rv < 0) {
              const imp = -(1 + 0.12) * rv / (1 / ma + 1 / mb);
              a.vx -= (imp / ma) * nx; a.vy -= (imp / ma) * ny;
              b.vx += (imp / mb) * nx; b.vy += (imp / mb) * ny;
              if (-rv > 160) { a.sv += -rv * 0.0012; b.sv += -rv * 0.0012; }
              const tx = -ny, ty = nx, tv = (b.vx - a.vx) * tx + (b.vy - a.vy) * ty;
              a.vx += tx * tv * 0.05; a.vy += ty * tv * 0.05; b.vx -= tx * tv * 0.05; b.vy -= ty * tv * 0.05;
            }
          }
        }
        for (const b of bodies) {
          if (b.x - b.r < jar.x0) { b.x = jar.x0 + b.r; b.vx = Math.abs(b.vx) * 0.25; }
          if (b.x + b.r > jar.x1) { b.x = jar.x1 - b.r; b.vx = -Math.abs(b.vx) * 0.25; }
          if (b.y + b.r > jar.y1) {
            if (b.vy > 260) { b.sv += b.vy * 0.0011; sfx.bounce(Math.min(1, b.vy / 1400)); }
            b.y = jar.y1 - b.r; b.vy = -b.vy * 0.18; b.vx *= 0.94;
          }
        }
      }
      bodies = bodies.filter((b) => !b.gone);
    }

    function merge(a, b) {
      a.gone = b.gone = true;
      const l = a.l + 1;
      const x = (a.x + b.x) / 2, y = (a.y + b.y) / 2;
      if (l >= LEVELS.length) {
        score += 200;
        burst(x, y, '#ffd43b', 40);
        sfx.success();
      } else {
        const r = radius(l);
        bodies.push({ x, y, vx: (a.vx + b.vx) / 2, vy: Math.min(0, (a.vy + b.vy) / 2) - 120, r, l, sq: 0, sv: 0.25, age: 2, pop: 1 });
        score += LEVELS[l].pts;
        burst(x, y, LEVELS[a.l].c, 10 + l * 2);
        sfx.chime(l);
      }
      api.setScore(score);
    }

    function drawJelly(ctx, x, y, r, l, sq, pop, sleepy) {
      const c = LEVELS[l].c;
      const s = 1 - pop * 0.35;
      ctx.save();
      ctx.translate(x, y);
      ctx.scale((1 + sq * 0.7) * s, (1 - sq) * s);
      const g = ctx.createRadialGradient(-r * 0.35, -r * 0.45, r * 0.1, 0, 0, r * 1.05);
      g.addColorStop(0, mixHex(c, '#ffffff', 0.65));
      g.addColorStop(0.45, c);
      g.addColorStop(1, mixHex(c, '#000000', 0.12));
      ctx.fillStyle = g;
      ctx.beginPath(); ctx.arc(0, 0, r, 0, Math.PI * 2); ctx.fill();
      ctx.fillStyle = 'rgba(255,255,255,.7)';
      ctx.beginPath(); ctx.ellipse(-r * 0.38, -r * 0.48, r * 0.28, r * 0.15, -0.5, 0, Math.PI * 2); ctx.fill();
      const ink = '#4a2840';
      const ex = r * 0.3, ey = r * 0.05, es = Math.max(1.6, r * 0.09);
      ctx.fillStyle = ink; ctx.strokeStyle = ink; ctx.lineWidth = Math.max(1.5, r * 0.06); ctx.lineCap = 'round';
      for (const sx of [-1, 1]) {
        ctx.beginPath();
        if (sleepy || sq > 0.18) { ctx.moveTo(sx * ex - es, ey); ctx.lineTo(sx * ex + es, ey); ctx.stroke(); }
        else { ctx.arc(sx * ex, ey, es, 0, Math.PI * 2); ctx.fill(); }
      }
      ctx.beginPath();
      ctx.arc(0, ey + r * 0.16, r * 0.12, 0.15 * Math.PI, 0.85 * Math.PI);
      ctx.stroke();
      ctx.fillStyle = 'rgba(255,80,120,.28)';
      for (const sx of [-1, 1]) { ctx.beginPath(); ctx.ellipse(sx * r * 0.5, ey + r * 0.2, r * 0.13, r * 0.08, 0, 0, Math.PI * 2); ctx.fill(); }
      ctx.restore();
    }

    const stop = loop((dt) => {
      if (!canvas.isConnected) { stop(); return; }
      t += dt;
      if (!dead) {
        cooldown -= dt;
        for (let i = 0; i < 3; i++) physics(dt / 3);
        for (const b of bodies) {
          b.sv += (-180 * b.sq - 10 * b.sv) * dt;
          b.sq += b.sv * dt;
          b.pop = Math.max(0, b.pop - dt * 4);
        }
        const high = bodies.some((b) => b.age > 1.5 && b.y - b.r < jar.line);
        danger = high ? danger + dt : Math.max(0, danger - dt * 2);
        if (danger > 2.6) {
          dead = true;
          api.over(score);
          sfx.fail();
          over.replaceChildren(h('div.go-card', h('div.go-t', '裝滿了！'), h('div.go-s.num', String(score)), h('button.gummy', { onclick: () => { sfx.boing(); reset(); } }, '再玩一次')));
          over.classList.remove('hidden');
        }
      }
      const { ctx, w, h: H } = st;
      ctx.clearRect(0, 0, w, H);
      // jar
      ctx.save();
      ctx.fillStyle = 'rgba(255,255,255,.28)';
      ctx.strokeStyle = 'rgba(255,255,255,.9)';
      ctx.lineWidth = 3;
      ctx.beginPath();
      ctx.roundRect(jar.x0 - 8, jar.y0 - 30, jar.x1 - jar.x0 + 16, jar.y1 - jar.y0 + 38, [10, 10, 40, 40]);
      ctx.fill(); ctx.stroke();
      ctx.setLineDash([10, 10]);
      ctx.strokeStyle = danger > 0 ? `rgba(255,80,110,${0.4 + 0.6 * Math.abs(Math.sin(t * 8))})` : 'rgba(255,110,160,.35)';
      ctx.beginPath(); ctx.moveTo(jar.x0, jar.line); ctx.lineTo(jar.x1, jar.line); ctx.stroke();
      ctx.restore();
      // aim
      if (!dead) {
        const r = radius(cur);
        const x = clamp(aimX, jar.x0 + r, jar.x1 - r);
        ctx.strokeStyle = 'rgba(255,255,255,.7)';
        ctx.lineWidth = 2;
        ctx.setLineDash([4, 8]);
        ctx.beginPath(); ctx.moveTo(x, jar.y0 + r); ctx.lineTo(x, jar.y1); ctx.stroke();
        ctx.setLineDash([]);
        if (cooldown <= 0) drawJelly(ctx, x, jar.y0 - r * 0.2 + Math.sin(t * 4) * 3, r, cur, Math.sin(t * 5) * 0.04, 0, false);
      }
      for (const b of bodies) drawJelly(ctx, b.x, b.y, b.r, b.l, b.sq, b.pop, false);
      for (let i = parts.length - 1; i >= 0; i--) {
        const p = parts[i];
        p.life += dt;
        if (p.life > p.max) { parts.splice(i, 1); continue; }
        p.vy += 900 * dt; p.x += p.vx * dt; p.y += p.vy * dt;
        ctx.globalAlpha = 1 - p.life / p.max;
        ctx.fillStyle = p.c;
        ctx.beginPath(); ctx.arc(p.x, p.y, p.r, 0, Math.PI * 2); ctx.fill();
        ctx.globalAlpha = 1;
      }
      // next preview
      const n = nst;
      n.ctx.clearRect(0, 0, n.w, n.h);
      drawJelly(n.ctx, n.w / 2, n.h / 2, Math.min(n.w, n.h) * 0.32, nxt, Math.sin(t * 4) * 0.05, 0, false);
    });

    return { destroy() { stop(); }, restart() { reset(); } };
  },
};
