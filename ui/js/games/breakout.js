// 果凍打磚塊 — a wobbly paddle, a squishy ball and jelly bricks.
import { h, fitCanvas, loop, rand, clamp, mixHex, canvasPoint } from '../core/util.js';
import { sfx } from '../core/sound.js';

const ROWC = ['#ff6f91', '#ff9f43', '#ffd43b', '#8fe388', '#6fd6ff', '#a58bff'];

export default {
  mount(host, api) {
    const canvas = h('canvas.game-canvas');
    const over = h('div.game-over.hidden');
    host.append(canvas, over);
    const st = fitCanvas(canvas, () => { if (paddle) paddle.y = st.h - 46; });
    let paddle, balls, bricks, parts, drops, score, lives, level, held, t = 0, wide = 0;

    function layoutBricks() {
      bricks = [];
      const cols = 11, rows = 5 + Math.min(3, level - 1);
      const m = 30, gap = 8;
      const bw = (st.w - m * 2 - gap * (cols - 1)) / cols, bh = Math.min(34, st.h * 0.045);
      for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) {
        if (level > 1 && (r + c + level) % 7 === 0) continue;
        bricks.push({ x: m + c * (bw + gap), y: 60 + r * (bh + gap), w: bw, h: bh, c: ROWC[r % ROWC.length], hp: r < level - 1 ? 2 : 1, sq: 0, sv: 0 });
      }
    }
    function newBall() { return { x: paddle.x, y: paddle.y - 22, vx: 0, vy: 0, r: 13, sq: 0, sv: 0, stuck: true }; }
    function reset() {
      paddle = { x: st.w / 2, y: st.h - 46, w: 170, vx: 0, sq: 0, sv: 0 };
      score = 0; lives = 3; level = 1; parts = []; drops = []; wide = 0;
      layoutBricks();
      balls = [newBall()];
      api.setScore(0);
      over.classList.add('hidden');
    }
    reset();

    const launch = () => {
      for (const b of balls) if (b.stuck) {
        b.stuck = false;
        const sp = 620 + level * 40;
        b.vx = rand(-0.4, 0.4) * sp; b.vy = -sp;
        sfx.boing();
      }
    };
    let lastX = null;
    const setX = (e) => {
      const x = canvasPoint(canvas, e, st).x;
      if (lastX != null) paddle.vx = (x - lastX) * 60;
      lastX = x;
      paddle.x = clamp(x, paddle.w / 2 + 6, st.w - paddle.w / 2 - 6);
    };
    canvas.addEventListener('pointerdown', (e) => { held = true; lastX = null; setX(e); });
    canvas.addEventListener('pointermove', (e) => { if (held || e.pointerType === 'mouse') setX(e); });
    canvas.addEventListener('pointerup', () => { held = false; launch(); });

    function burst(x, y, c, n) {
      for (let i = 0; i < n; i++) {
        const a = rand(0, Math.PI * 2), s = rand(80, 300);
        parts.push({ x, y, vx: Math.cos(a) * s, vy: Math.sin(a) * s, r: rand(3, 7), c, life: 0, max: rand(0.4, 0.8) });
      }
    }

    function step(dt) {
      const pw = paddle.w * (wide > 0 ? 1.5 : 1);
      wide -= dt;
      paddle.vx *= 0.85;
      paddle.sv += (-260 * paddle.sq - 14 * paddle.sv) * dt;
      paddle.sq += paddle.sv * dt;
      for (const b of balls) {
        b.sv += (-300 * b.sq - 12 * b.sv) * dt;
        b.sq += b.sv * dt;
        if (b.stuck) { b.x = paddle.x; b.y = paddle.y - 24; continue; }
        b.x += b.vx * dt; b.y += b.vy * dt;
        if (b.x < b.r) { b.x = b.r; b.vx = Math.abs(b.vx); b.sv += 2; sfx.bounce(0.3); }
        if (b.x > st.w - b.r) { b.x = st.w - b.r; b.vx = -Math.abs(b.vx); b.sv += 2; sfx.bounce(0.3); }
        if (b.y < b.r) { b.y = b.r; b.vy = Math.abs(b.vy); b.sv += 2; sfx.bounce(0.3); }
        // paddle
        if (b.vy > 0 && b.y + b.r > paddle.y - 10 && b.y < paddle.y + 14 && Math.abs(b.x - paddle.x) < pw / 2 + b.r) {
          const off = (b.x - paddle.x) / (pw / 2);
          const sp = Math.hypot(b.vx, b.vy) * 1.01;
          const ang = off * 1.05;
          b.vx = Math.sin(ang) * sp + paddle.vx * 0.15;
          b.vy = -Math.abs(Math.cos(ang) * sp);
          b.y = paddle.y - 10 - b.r;
          b.sv += 4; paddle.sv += 3;
          sfx.bounce(0.7);
        }
        // bricks
        for (const k of bricks) {
          if (k.dead) continue;
          const cx = clamp(b.x, k.x, k.x + k.w), cy = clamp(b.y, k.y, k.y + k.h);
          const dx = b.x - cx, dy = b.y - cy;
          if (dx * dx + dy * dy > b.r * b.r) continue;
          if (Math.abs(dx) > Math.abs(dy)) b.vx = dx > 0 ? Math.abs(b.vx) : -Math.abs(b.vx);
          else b.vy = dy > 0 ? Math.abs(b.vy) : -Math.abs(b.vy);
          k.hp--;
          k.sv += 5;
          b.sv += 2.5;
          if (k.hp <= 0) {
            k.dead = true;
            score += 10 * level;
            burst(k.x + k.w / 2, k.y + k.h / 2, k.c, 10);
            sfx.pop(rand(0.8, 1.3));
            if (Math.random() < 0.12) drops.push({ x: k.x + k.w / 2, y: k.y, kind: Math.random() < 0.5 ? 'multi' : 'wide' });
          } else sfx.bonk();
          api.setScore(score);
          break;
        }
      }
      balls = balls.filter((b) => b.y < st.h + 40);
      if (!balls.length) {
        lives--;
        sfx.fail();
        if (lives <= 0) {
          api.over(score);
          over.replaceChildren(h('div.go-card', h('div.go-t', '球掉光了'), h('div.go-s.num', String(score)), h('button.gummy', { onclick: () => { sfx.boing(); reset(); } }, '再玩一次')));
          over.classList.remove('hidden');
          balls = [];
          return false;
        }
        balls = [newBall()];
      }
      for (const d of drops) {
        d.y += 220 * dt;
        if (d.y > paddle.y - 10 && d.y < paddle.y + 16 && Math.abs(d.x - paddle.x) < pw / 2) {
          d.got = true;
          sfx.success();
          if (d.kind === 'wide') wide = 12;
          else {
            const src = balls.find((b) => !b.stuck) || balls[0];
            for (let i = 0; i < 2; i++) balls.push({ ...src, vx: rand(-400, 400), vy: -Math.abs(src.vy || 600), sq: 0, sv: 0, stuck: false });
          }
        }
      }
      drops = drops.filter((d) => !d.got && d.y < st.h + 20);
      for (const k of bricks) { k.sv += (-320 * k.sq - 10 * k.sv) * dt; k.sq += k.sv * dt; }
      if (bricks.every((k) => k.dead)) {
        level++;
        sfx.success();
        layoutBricks();
        balls = [newBall()];
      }
      return true;
    }

    const stop = loop((dt) => {
      if (!canvas.isConnected) { stop(); return; }
      t += dt;
      if (lives > 0) for (let i = 0; i < 3; i++) if (!step(dt / 3)) break;
      const { ctx, w, h: H } = st;
      ctx.clearRect(0, 0, w, H);
      for (const k of bricks) {
        if (k.dead) continue;
        const s = k.sq * 0.08;
        ctx.save();
        ctx.translate(k.x + k.w / 2, k.y + k.h / 2);
        ctx.scale(1 + s, 1 - s * 1.5);
        const g = ctx.createLinearGradient(0, -k.h / 2, 0, k.h / 2);
        g.addColorStop(0, mixHex(k.c, '#ffffff', 0.45));
        g.addColorStop(1, k.c);
        ctx.fillStyle = g;
        ctx.globalAlpha = k.hp > 1 ? 1 : 0.9;
        ctx.beginPath(); ctx.roundRect(-k.w / 2, -k.h / 2, k.w, k.h, 10); ctx.fill();
        ctx.fillStyle = 'rgba(255,255,255,.55)';
        ctx.beginPath(); ctx.roundRect(-k.w / 2 + 6, -k.h / 2 + 4, k.w - 12, k.h * 0.3, 6); ctx.fill();
        if (k.hp > 1) { ctx.strokeStyle = 'rgba(255,255,255,.9)'; ctx.lineWidth = 2; ctx.beginPath(); ctx.roundRect(-k.w / 2 + 2, -k.h / 2 + 2, k.w - 4, k.h - 4, 8); ctx.stroke(); }
        ctx.restore();
      }
      for (const d of drops) {
        ctx.fillStyle = d.kind === 'wide' ? '#6fd6ff' : '#ffd43b';
        ctx.beginPath(); ctx.roundRect(d.x - 22, d.y - 11, 44, 22, 11); ctx.fill();
        ctx.fillStyle = '#fff'; ctx.font = '800 13px Segoe UI'; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
        ctx.fillText(d.kind === 'wide' ? '↔' : '×3', d.x, d.y + 1);
      }
      const pw = paddle.w * (wide > 0 ? 1.5 : 1);
      ctx.save();
      ctx.translate(paddle.x, paddle.y);
      const stretch = clamp(Math.abs(paddle.vx) / 4000, 0, 0.18);
      ctx.scale(1 + stretch + paddle.sq * 0.04, 1 - stretch - paddle.sq * 0.08);
      const pg = ctx.createLinearGradient(0, -12, 0, 12);
      pg.addColorStop(0, '#ffb3cf'); pg.addColorStop(1, '#ff5c8a');
      ctx.fillStyle = pg;
      ctx.beginPath(); ctx.roundRect(-pw / 2, -12, pw, 24, 12); ctx.fill();
      ctx.fillStyle = 'rgba(255,255,255,.6)';
      ctx.beginPath(); ctx.roundRect(-pw / 2 + 12, -9, pw - 24, 7, 4); ctx.fill();
      ctx.restore();
      for (const b of balls) {
        const ang = Math.atan2(b.vy, b.vx);
        ctx.save();
        ctx.translate(b.x, b.y);
        ctx.rotate(ang);
        const sp = Math.min(0.25, Math.hypot(b.vx, b.vy) / 4000);
        ctx.scale(1 + sp - b.sq * 0.06, 1 - sp + b.sq * 0.06);
        const bg = ctx.createRadialGradient(-4, -4, 1, 0, 0, b.r);
        bg.addColorStop(0, '#fff'); bg.addColorStop(0.4, '#ffe066'); bg.addColorStop(1, '#ff9f43');
        ctx.fillStyle = bg;
        ctx.beginPath(); ctx.arc(0, 0, b.r, 0, Math.PI * 2); ctx.fill();
        ctx.restore();
      }
      for (let i = parts.length - 1; i >= 0; i--) {
        const p = parts[i];
        p.life += dt;
        if (p.life > p.max) { parts.splice(i, 1); continue; }
        p.vy += 700 * dt; p.x += p.vx * dt; p.y += p.vy * dt;
        ctx.globalAlpha = 1 - p.life / p.max;
        ctx.fillStyle = p.c;
        ctx.beginPath(); ctx.arc(p.x, p.y, p.r, 0, Math.PI * 2); ctx.fill();
        ctx.globalAlpha = 1;
      }
      ctx.fillStyle = '#ff5c8a';
      ctx.font = '700 22px Segoe UI Symbol';
      ctx.textAlign = 'left';
      ctx.fillText('♥'.repeat(Math.max(0, lives)), 30, 34);
      ctx.fillStyle = 'rgba(70,40,79,.6)';
      ctx.font = '800 16px Segoe UI';
      ctx.textAlign = 'right';
      ctx.fillText('LV ' + level, w - 30, 34);
      if (balls.some((b) => b.stuck) && lives > 0) {
        ctx.textAlign = 'center';
        ctx.globalAlpha = 0.5 + 0.5 * Math.sin(t * 4);
        ctx.fillText('點一下發球', w / 2, H * 0.62);
        ctx.globalAlpha = 1;
      }
    });
    return { destroy() { stop(); if (score) api.over(score); }, restart() { if (score) api.over(score); reset(); } };
  },
};
