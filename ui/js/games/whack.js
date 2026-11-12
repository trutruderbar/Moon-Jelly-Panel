// 戳戳果凍 — jellies pop out of holes; poke the cute ones, leave the angry red ones alone.
import { h, fitCanvas, loop, rand, mixHex, canvasPoint } from '../core/util.js';
import { sfx } from '../core/sound.js';

const CUTE = ['#ff8fb1', '#ffb36b', '#8fe388', '#6fd6ff', '#a58bff'];
const ROUND = 30;

export default {
  mount(host, api) {
    const canvas = h('canvas.game-canvas');
    const over = h('div.game-over');
    host.append(canvas, over);
    const st = fitCanvas(canvas, () => layout());
    let holes = [], parts = [], score = 0, combo = 0, time = 0, running = false, spawnIn = 0, shake = 0, t = 0;

    function layout() {
      const cols = 4, rows = 3;
      const cw = st.w / cols, ch = (st.h - 70) / rows;
      const r = Math.min(cw, ch) * 0.3;
      const old = holes;
      holes = [];
      for (let y = 0; y < rows; y++) for (let x = 0; x < cols; x++) {
        const o = old[holes.length];
        holes.push({ x: cw * (x + 0.5), y: 70 + ch * (y + 0.62), r, up: o ? o.up : 0, target: o ? o.target : 0, kind: o ? o.kind : null, color: o ? o.color : CUTE[0], stay: 0, hit: 0, sq: 0, sv: 0 });
      }
    }
    layout();

    function start() {
      score = 0; combo = 0; time = ROUND; running = true; spawnIn = 0.4;
      for (const ho of holes) { ho.target = 0; ho.up = 0; ho.kind = null; }
      api.setScore(0);
      over.classList.add('hidden');
      sfx.boing();
    }
    function finish() {
      running = false;
      api.over(score);
      sfx.success();
      over.replaceChildren(h('div.go-card', h('div.go-t', '時間到！'), h('div.go-s.num', String(score)), h('button.gummy', { onclick: start }, '再玩一次')));
      over.classList.remove('hidden');
    }
    over.replaceChildren(h('div.go-card', h('div.go-t', '戳戳果凍'), h('button.gummy', { onclick: start }, '開始')));

    canvas.addEventListener('pointerdown', (e) => {
      if (!running) return;
      const { x, y } = canvasPoint(canvas, e, st);
      for (const ho of holes) {
        if (!ho.kind || ho.up < 0.35 || ho.hit) continue;
        const cy = ho.y + ho.r * 1.1 - ho.r * 1.75 * ho.up;
        if ((x - ho.x) ** 2 + (y - cy) ** 2 < (ho.r * 1.25) ** 2) {
          ho.hit = 1; ho.sv += 8; ho.target = 0; ho.stay = 0;
          if (ho.kind === 'angry') {
            score = Math.max(0, score - 3); combo = 0; shake = 0.35; sfx.fail();
            burst(ho.x, cy, '#ff4f6d', 8, '✖');
          } else {
            combo++;
            const pts = (ho.kind === 'gold' ? 5 : 1) * Math.min(4, 1 + Math.floor(combo / 5));
            score += pts;
            sfx.bonk(); sfx.pop(ho.kind === 'gold' ? 0.6 : 1.2);
            burst(ho.x, cy, ho.kind === 'gold' ? '#ffd43b' : ho.color, 10, '★');
          }
          api.setScore(score);
          return;
        }
      }
      combo = 0;
    });

    function burst(x, y, c, n, glyph) {
      for (let i = 0; i < n; i++) {
        const a = rand(-Math.PI, 0), s = rand(120, 320);
        parts.push({ x, y, vx: Math.cos(a) * s, vy: Math.sin(a) * s, c, life: 0, max: rand(0.5, 0.8), g: i === 0 ? glyph : null, r: rand(3, 6) });
      }
    }

    const stop = loop((dt) => {
      if (!canvas.isConnected) { stop(); return; }
      t += dt;
      if (running) {
        time -= dt;
        if (time <= 0) { time = 0; finish(); }
        spawnIn -= dt;
        const pace = 1 - (time / ROUND);
        if (spawnIn <= 0) {
          const free = holes.filter((ho) => !ho.kind);
          if (free.length) {
            const ho = free[(Math.random() * free.length) | 0];
            const r = Math.random();
            ho.kind = r < 0.18 + pace * 0.12 ? 'angry' : r > 0.95 ? 'gold' : 'cute';
            ho.color = CUTE[(Math.random() * CUTE.length) | 0];
            ho.target = 1; ho.stay = rand(0.9, 1.4) - pace * 0.5; ho.hit = 0;
          }
          spawnIn = rand(0.35, 0.8) - pace * 0.25;
        }
      }
      for (const ho of holes) {
        ho.up += (ho.target - ho.up) * Math.min(1, dt * (ho.target ? 14 : 10));
        if (ho.kind && ho.target && ho.up > 0.9) { ho.stay -= dt; if (ho.stay <= 0) ho.target = 0; }
        if (ho.kind && !ho.target && ho.up < 0.02) { ho.kind = null; ho.hit = 0; }
        ho.sv += (-260 * ho.sq - 10 * ho.sv) * dt;
        ho.sq += ho.sv * dt;
      }
      shake = Math.max(0, shake - dt);
      const { ctx, w, h: H } = st;
      ctx.clearRect(0, 0, w, H);
      ctx.save();
      if (shake > 0) ctx.translate(rand(-6, 6) * shake * 3, rand(-6, 6) * shake * 3);
      // timer bar
      ctx.fillStyle = 'rgba(70,40,79,.08)';
      ctx.beginPath(); ctx.roundRect(30, 22, w - 60, 14, 7); ctx.fill();
      const tg = ctx.createLinearGradient(30, 0, w - 30, 0);
      tg.addColorStop(0, '#ff9d6c'); tg.addColorStop(1, '#ff6ea2');
      ctx.fillStyle = tg;
      ctx.beginPath(); ctx.roundRect(30, 22, (w - 60) * (time / ROUND), 14, 7); ctx.fill();
      for (const ho of holes) {
        ctx.fillStyle = 'rgba(70,40,79,.16)';
        ctx.beginPath(); ctx.ellipse(ho.x, ho.y, ho.r * 1.35, ho.r * 0.42, 0, 0, Math.PI * 2); ctx.fill();
        if (ho.kind && ho.up > 0.01) {
          ctx.save();
          ctx.beginPath();
          ctx.rect(ho.x - ho.r * 2, 0, ho.r * 4, ho.y);
          ctx.ellipse(ho.x, ho.y, ho.r * 1.35, ho.r * 0.42, 0, 0, Math.PI);
          ctx.clip();
          const cy = ho.y + ho.r * 1.1 - ho.r * 1.75 * ho.up;
          const c = ho.kind === 'angry' ? '#ff4f6d' : ho.kind === 'gold' ? '#ffd43b' : ho.color;
          const sq = ho.sq * 0.06;
          ctx.translate(ho.x, cy);
          ctx.scale(1 + sq, 1 - sq * 1.4);
          const g = ctx.createRadialGradient(-ho.r * 0.35, -ho.r * 0.45, ho.r * 0.1, 0, 0, ho.r * 1.1);
          g.addColorStop(0, mixHex(c, '#ffffff', 0.6)); g.addColorStop(0.5, c); g.addColorStop(1, mixHex(c, '#000000', 0.12));
          ctx.fillStyle = g;
          ctx.beginPath(); ctx.ellipse(0, 0, ho.r, ho.r * 1.08, 0, 0, Math.PI * 2); ctx.fill();
          ctx.fillStyle = 'rgba(255,255,255,.65)';
          ctx.beginPath(); ctx.ellipse(-ho.r * 0.35, -ho.r * 0.5, ho.r * 0.26, ho.r * 0.14, -0.5, 0, Math.PI * 2); ctx.fill();
          const ink = '#4a2840', es = ho.r * 0.1;
          ctx.strokeStyle = ink; ctx.fillStyle = ink; ctx.lineWidth = Math.max(2, ho.r * 0.07); ctx.lineCap = 'round';
          for (const s of [-1, 1]) {
            ctx.beginPath();
            if (ho.hit) { ctx.moveTo(s * ho.r * 0.32 - es, -es); ctx.lineTo(s * ho.r * 0.32 + es, es); ctx.moveTo(s * ho.r * 0.32 + es, -es); ctx.lineTo(s * ho.r * 0.32 - es, es); ctx.stroke(); }
            else if (ho.kind === 'angry') { ctx.moveTo(s * ho.r * 0.5, -ho.r * 0.28); ctx.lineTo(s * ho.r * 0.18, -ho.r * 0.12); ctx.stroke(); ctx.beginPath(); ctx.arc(s * ho.r * 0.3, 0, es, 0, Math.PI * 2); ctx.fill(); }
            else { ctx.arc(s * ho.r * 0.3, 0, es, 0, Math.PI * 2); ctx.fill(); }
          }
          ctx.beginPath();
          if (ho.kind === 'angry') ctx.arc(0, ho.r * 0.38, ho.r * 0.16, 1.15 * Math.PI, 1.85 * Math.PI);
          else ctx.arc(0, ho.r * 0.16, ho.r * 0.16, 0.15 * Math.PI, 0.85 * Math.PI);
          ctx.stroke();
          ctx.restore();
        }
      }
      for (let i = parts.length - 1; i >= 0; i--) {
        const p = parts[i];
        p.life += dt;
        if (p.life > p.max) { parts.splice(i, 1); continue; }
        p.vy += 800 * dt; p.x += p.vx * dt; p.y += p.vy * dt;
        ctx.globalAlpha = 1 - p.life / p.max;
        ctx.fillStyle = p.c;
        if (p.g) { ctx.font = '800 26px Segoe UI Symbol'; ctx.textAlign = 'center'; ctx.fillText(p.g, p.x, p.y); }
        else { ctx.beginPath(); ctx.arc(p.x, p.y, p.r, 0, Math.PI * 2); ctx.fill(); }
        ctx.globalAlpha = 1;
      }
      if (running && combo >= 5) {
        ctx.fillStyle = '#ff6ea2';
        ctx.font = '800 22px Segoe UI';
        ctx.textAlign = 'right';
        ctx.fillText(`連擊 ×${Math.min(4, 1 + Math.floor(combo / 5))}`, w - 30, 64);
      }
      ctx.restore();
    });
    return { destroy() { stop(); }, restart() { start(); } };
  },
};
