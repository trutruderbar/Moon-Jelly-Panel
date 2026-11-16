// Real-time audio visualizer (bars / wave / ring / blob) fed by the host's loopback spectrum.
import { fitCanvas, loop, cssVar, rgba, mixHex, holdSmooth } from '../core/util.js';
import { live } from '../core/live.js';
import * as bridge from '../core/bridge.js';

const N = 64;

export function visualizer(canvas, { style = 'bars', mirror = false, ringInset = 0, innerRadius = null } = {}) {
  const st = fitCanvas(canvas);
  const sm = new Float32Array(N), peak = new Float32Array(N), pv = new Float32Array(N);
  const wave = new Float32Array(128);
  let bass = 0, rms = 0, rot = 0, stop = null, unsub = null, colors = null, visible = false, enabled = true;

  const readColors = () => { colors = { a: cssVar('--accent'), b: cssVar('--accent-2'), ink: cssVar('--ink-3') }; };
  const offTheme = live.on('theme', () => { colors = null; });

  const frame = (dt) => {
    if (document.hidden) return;
    if (!colors) readColors();
    const d = live.spectrum;
    if (d) {
      for (let i = 0; i < N; i++) {
        const v = d.b[i] || 0;
        sm[i] = v > sm[i] ? sm[i] + (v - sm[i]) * Math.min(1, dt * 28) : Math.max(v, sm[i] - dt * 1.4);
        if (sm[i] > peak[i]) { peak[i] = sm[i]; pv[i] = 0; }
        else { pv[i] += dt * 1.6; peak[i] = Math.max(0, peak[i] - pv[i] * dt); }
      }
      for (let i = 0; i < 128; i++) wave[i] += ((d.w[i] || 0) - wave[i]) * Math.min(1, dt * 30);
      bass += ((d.bass || 0) - bass) * Math.min(1, dt * 12);
      rms += ((d.rms || 0) - rms) * Math.min(1, dt * 10);
    }
    rot += dt * (0.15 + bass * 0.6);
    const { ctx, w, h } = st;
    ctx.clearRect(0, 0, w, h);
    if (style === 'wave') drawWave(ctx, w, h);
    else if (style === 'ring') drawRing(ctx, w, h);
    else if (style === 'blob') drawBlob(ctx, w, h);
    else drawBars(ctx, w, h);
  };

  function grad(ctx, x0, y0, x1, y1) {
    const g = ctx.createLinearGradient(x0, y0, x1, y1);
    g.addColorStop(0, colors.b);
    g.addColorStop(1, colors.a);
    return g;
  }

  function drawBars(ctx, w, h) {
    const gap = Math.max(2, w / N * 0.28);
    const bw = (w - gap * (N - 1)) / N;
    const base = mirror ? h / 2 : h - 4;
    const maxH = mirror ? h / 2 - 6 : h - 14;
    ctx.fillStyle = grad(ctx, 0, base, 0, base - maxH);
    for (let i = 0; i < N; i++) {
      const x = i * (bw + gap);
      const bh = Math.max(bw * 0.6, sm[i] * maxH);
      const r = Math.min(bw / 2, 8);
      ctx.beginPath();
      if (mirror) ctx.roundRect(x, base - bh, bw, bh * 2, r);
      else ctx.roundRect(x, base - bh, bw, bh, [r, r, r * 0.5, r * 0.5]);
      ctx.fill();
    }
    ctx.fillStyle = 'rgba(255,255,255,.45)';
    for (let i = 0; i < N; i++) {
      const x = i * (bw + gap);
      const bh = Math.max(bw * 0.6, sm[i] * maxH);
      if (bh > bw * 1.2) { ctx.beginPath(); ctx.roundRect(x + bw * 0.22, base - bh + 3, bw * 0.22, Math.min(bh * 0.4, 30), 3); ctx.fill(); }
    }
    ctx.fillStyle = colors.a;
    for (let i = 0; i < N; i++) {
      if (peak[i] < 0.03) continue;
      const x = i * (bw + gap) + bw / 2;
      const y = base - Math.max(bw * 0.6, peak[i] * maxH) - 7;
      ctx.beginPath();
      ctx.ellipse(x, y, bw * 0.42, Math.max(2, bw * 0.3), 0, 0, Math.PI * 2);
      ctx.fill();
    }
  }

  function drawWave(ctx, w, h) {
    const mid = h / 2;
    const amp = h * 0.42;
    const pts = [];
    for (let i = 0; i < 128; i++) pts.push([(i / 127) * w, mid + wave[i] * amp * 1.6]);
    ctx.save();
    ctx.shadowColor = colors.a;
    ctx.shadowBlur = 18;
    for (const [lw, col, off] of [[10, rgba(colors.b, 0.25), 0], [4, colors.a, 0]]) {
      ctx.beginPath();
      ctx.moveTo(pts[0][0], pts[0][1] + off);
      for (let i = 1; i < pts.length - 1; i++) {
        const xc = (pts[i][0] + pts[i + 1][0]) / 2, yc = (pts[i][1] + pts[i + 1][1]) / 2;
        ctx.quadraticCurveTo(pts[i][0], pts[i][1], xc, yc);
      }
      ctx.strokeStyle = col;
      ctx.lineWidth = lw;
      ctx.lineCap = 'round';
      ctx.stroke();
    }
    ctx.restore();
    // low-band glow pillars under the wave
    const g = ctx.createLinearGradient(0, mid - amp, 0, mid + amp);
    g.addColorStop(0, rgba(colors.a, 0));
    g.addColorStop(0.5, rgba(colors.a, 0.12 + bass * 0.2));
    g.addColorStop(1, rgba(colors.a, 0));
    ctx.fillStyle = g;
    ctx.fillRect(0, mid - amp, w, amp * 2);
  }

  function drawRing(ctx, w, h) {
    const cx = w / 2, cy = h / 2;
    const inner = innerRadius ? innerRadius() : 0;
    const R = inner ? inner * (1 + bass * 0.05) : Math.min(w, h) * 0.22 * (1 + bass * 0.12) + ringInset;
    const L = inner ? Math.max(30, Math.min(w, h) / 2 - inner - 6) : Math.min(w, h) * 0.26;
    const total = N * 2;
    ctx.save();
    ctx.translate(cx, cy);
    ctx.rotate(rot);
    ctx.lineCap = 'round';
    for (let i = 0; i < total; i++) {
      const bi = i < N ? i : total - 1 - i;
      const v = sm[bi];
      const a = (i / total) * Math.PI * 2;
      const len = 4 + v * L;
      ctx.strokeStyle = mixHex(colors.b, colors.a, bi / N);
      ctx.lineWidth = Math.max(2.5, (Math.PI * 2 * R) / total * 0.55);
      ctx.beginPath();
      ctx.moveTo(Math.cos(a) * R, Math.sin(a) * R);
      ctx.lineTo(Math.cos(a) * (R + len), Math.sin(a) * (R + len));
      ctx.stroke();
    }
    ctx.restore();
    if (!ringInset) {
      const g = ctx.createRadialGradient(cx - R * 0.3, cy - R * 0.3, R * 0.1, cx, cy, R * 0.92);
      g.addColorStop(0, '#fff');
      g.addColorStop(0.35, mixHex(colors.a, '#ffffff', 0.4));
      g.addColorStop(1, colors.b);
      ctx.fillStyle = g;
      ctx.beginPath();
      ctx.arc(cx, cy, R * 0.86, 0, Math.PI * 2);
      ctx.fill();
    }
  }

  function drawBlob(ctx, w, h) {
    const cx = w / 2, cy = h / 2;
    const R = Math.min(w, h) * 0.26 * (1 + bass * 0.15);
    const A = Math.min(w, h) * 0.18;
    const K = 96, pts = [];
    for (let i = 0; i < K; i++) {
      const a = (i / K) * Math.PI * 2 + rot;
      const t = i / K;
      const bi = Math.floor((t < 0.5 ? t * 2 : (1 - t) * 2) * (N - 1));
      const v = (sm[bi] + sm[Math.min(N - 1, bi + 1)]) / 2;
      const r = R + v * A + Math.sin(a * 3 + rot * 4) * 4;
      pts.push([cx + Math.cos(a) * r, cy + Math.sin(a) * r]);
    }
    for (const [scale, alpha] of [[1.18, 0.18], [1, 1]]) {
      ctx.beginPath();
      for (let i = 0; i < K; i++) {
        const p = pts[i], q = pts[(i + 1) % K];
        const px = cx + (p[0] - cx) * scale, py = cy + (p[1] - cy) * scale;
        const qx = cx + (q[0] - cx) * scale, qy = cy + (q[1] - cy) * scale;
        if (i === 0) ctx.moveTo((px + qx) / 2, (py + qy) / 2);
        else ctx.quadraticCurveTo(px, py, (px + qx) / 2, (py + qy) / 2);
      }
      ctx.closePath();
      const g = ctx.createLinearGradient(cx - R, cy - R, cx + R, cy + R);
      g.addColorStop(0, rgba(colors.a, alpha));
      g.addColorStop(1, rgba(colors.b, alpha));
      ctx.fillStyle = g;
      ctx.fill();
    }
    ctx.fillStyle = 'rgba(255,255,255,.55)';
    ctx.beginPath();
    ctx.ellipse(cx - R * 0.35, cy - R * 0.4, R * 0.28, R * 0.14, -0.5, 0, Math.PI * 2);
    ctx.fill();
  }

  const sync = () => {
    if (visible && enabled) {
      if (!stop) { stop = loop(frame); holdSmooth(true); }
      if (!unsub) unsub = bridge.subscribe('spectrum');
    } else {
      if (stop) { stop(); stop = null; holdSmooth(false); }
      if (unsub) { unsub(); unsub = null; }
    }
  };
  const io = new IntersectionObserver((ents) => { visible = ents[0].isIntersecting; sync(); });
  io.observe(canvas);

  return {
    setStyle(s) { style = s; },
    setActive(on) { enabled = !!on; sync(); },
    dispose() { enabled = false; sync(); io.disconnect(); st.dispose(); offTheme(); },
    get bass() { return bass; },
    get rms() { return rms; },
  };
}
