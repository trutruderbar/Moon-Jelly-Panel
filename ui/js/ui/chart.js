// Smooth area sparklines.
import { fitCanvas, cssVar, rgba } from '../core/util.js';

export function spark(canvas, { colors = ['--accent'], max = null, minMax = 1, fill = true, width = 2.5, points = 60 } = {}) {
  let last = [], lastMax = null, st = null;
  st = fitCanvas(canvas, () => { if (st) draw(last, lastMax); });

  function curve(ctx, pts) {
    ctx.moveTo(pts[0][0], pts[0][1]);
    for (let i = 0; i < pts.length - 1; i++) {
      const p0 = pts[i - 1] || pts[i], p1 = pts[i], p2 = pts[i + 1], p3 = pts[i + 2] || p2;
      const c1x = p1[0] + (p2[0] - p0[0]) / 6, c1y = p1[1] + (p2[1] - p0[1]) / 6;
      const c2x = p2[0] - (p3[0] - p1[0]) / 6, c2y = p2[1] - (p3[1] - p1[1]) / 6;
      ctx.bezierCurveTo(c1x, c1y, c2x, Math.max(0, c2y), p2[0], p2[1]);
    }
  }

  function draw(series, forcedMax) {
    last = series;
    lastMax = forcedMax;
    const { ctx, w, h } = st;
    ctx.clearRect(0, 0, w, h);
    if (!series || !series.length) return;
    let m = forcedMax ?? max;
    if (m == null) {
      m = minMax;
      for (const s of series) for (const v of s.slice(-points)) if (v > m) m = v;
      m *= 1.15;
    }
    series.forEach((data, si) => {
      const d = data.slice(-points);
      if (d.length < 2) return;
      const col = cssVar(colors[si] || colors[0]) || '#ff6ea2';
      const pts = d.map((v, i) => [((i + (points - d.length)) / (points - 1)) * w, h - 3 - (Math.min(v, m) / m) * (h - 8)]);
      if (fill) {
        ctx.beginPath();
        curve(ctx, pts);
        ctx.lineTo(pts[pts.length - 1][0], h);
        ctx.lineTo(pts[0][0], h);
        ctx.closePath();
        const g = ctx.createLinearGradient(0, 0, 0, h);
        g.addColorStop(0, rgba(col, 0.32));
        g.addColorStop(1, rgba(col, 0));
        ctx.fillStyle = g;
        ctx.fill();
      }
      ctx.beginPath();
      curve(ctx, pts);
      ctx.strokeStyle = col;
      ctx.lineWidth = width;
      ctx.lineCap = 'round';
      ctx.lineJoin = 'round';
      ctx.stroke();
      const lp = pts[pts.length - 1];
      ctx.beginPath();
      ctx.arc(lp[0] - 3, lp[1], 3.5, 0, Math.PI * 2);
      ctx.fillStyle = col;
      ctx.fill();
    });
  }

  return { draw, resize: st.resize };
}

/** Ring gauge drawn with SVG (crisp, cheap). */
export function ringSvg(size = 120, stroke = 14) {
  const r = (size - stroke) / 2;
  return `<svg viewBox="0 0 ${size} ${size}" class="ring">
    <circle cx="${size / 2}" cy="${size / 2}" r="${r}" fill="none" stroke="var(--track-2)" stroke-width="${stroke}"/>
    <circle class="ring-fill" cx="${size / 2}" cy="${size / 2}" r="${r}" fill="none" stroke="url(#knobGrad)" stroke-width="${stroke}" stroke-linecap="round" pathLength="100" stroke-dasharray="0 100" transform="rotate(-90 ${size / 2} ${size / 2})"/>
  </svg>`;
}
export function setRing(el, pct) {
  const f = el.querySelector('.ring-fill');
  if (f) f.setAttribute('stroke-dasharray', `${Math.max(0.01, Math.min(100, pct)).toFixed(2)} 100`);
}
