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
      const col = cssVar(colors[si] || colors[0]) || '#ff6ea2';
      ctx.strokeStyle = col;
      ctx.lineWidth = width;
      ctx.lineCap = 'round';
      ctx.lineJoin = 'round';
      let area;
      if (fill) {
        area = ctx.createLinearGradient(0, 0, 0, h);
        area.addColorStop(0, rgba(col, 0.32));
        area.addColorStop(1, rgba(col, 0));
      }
      let segment = [];
      for (let i = 0; i < d.length; i++) {
        if (!Number.isFinite(d[i])) continue;
        const x = 3.5 + (i + points - d.length) / (points - 1) * Math.max(0, w - 7);
        const y = h - 4 - Math.min(d[i], m) / m * (h - 8);
        segment.push([x, y]);
        if (Number.isFinite(d[i + 1])) continue;
        if (segment.length > 1) {
          ctx.beginPath();
          curve(ctx, segment);
          ctx.stroke();
          if (area) {
            ctx.lineTo(x, h);
            ctx.lineTo(segment[0][0], h);
            ctx.closePath();
            ctx.fillStyle = area;
            ctx.fill();
          }
        }
        if (segment.length === 1 || i === d.length - 1) {
          ctx.beginPath();
          ctx.arc(x, y, 3.5, 0, Math.PI * 2);
          ctx.fillStyle = col;
          ctx.fill();
        }
        segment = [];
      }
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
