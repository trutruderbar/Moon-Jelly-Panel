// Pressure-based soft body ("jelly") on a verlet point ring.

export class SoftBody {
  constructor({ x, y, r, n = 24, stiffness = 0.9, pressure = 1, shape = 0.02, damping = 0.985, gravity = 0, friction = 0.4, bounce = 0.35 }) {
    this.n = n;
    this.r = r;
    this.stiffness = stiffness;
    this.pressure = pressure;
    this.shape = shape;
    this.damping = damping;
    this.gravity = gravity;
    this.friction = friction;
    this.bounce = bounce;
    this.inflate = 1;
    this.pts = [];
    for (let i = 0; i < n; i++) {
      const a = (i / n) * Math.PI * 2;
      const px = x + Math.cos(a) * r, py = y + Math.sin(a) * r;
      this.pts.push({ x: px, y: py, px, py });
    }
    this.rest = 2 * r * Math.sin(Math.PI / n);
    this.area0 = this.area();
    this.grabbed = null;
    this.bounds = null;
    this.onImpact = null;
  }

  area() {
    let a = 0;
    const p = this.pts, n = this.n;
    for (let i = 0; i < n; i++) {
      const q = p[i], s = p[(i + 1) % n];
      a += q.x * s.y - s.x * q.y;
    }
    return a / 2;
  }

  center() {
    let x = 0, y = 0;
    for (const p of this.pts) { x += p.x; y += p.y; }
    return { x: x / this.n, y: y / this.n };
  }

  velocity() {
    let vx = 0, vy = 0;
    for (const p of this.pts) { vx += p.x - p.px; vy += p.y - p.py; }
    return { x: vx / this.n, y: vy / this.n };
  }

  bbox() {
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (const p of this.pts) {
      if (p.x < x0) x0 = p.x; if (p.x > x1) x1 = p.x;
      if (p.y < y0) y0 = p.y; if (p.y > y1) y1 = p.y;
    }
    return { x0, y0, x1, y1, w: x1 - x0, h: y1 - y0 };
  }

  contains(x, y) {
    let inside = false;
    const p = this.pts, n = this.n;
    for (let i = 0, j = n - 1; i < n; j = i++) {
      if ((p[i].y > y) !== (p[j].y > y) && x < ((p[j].x - p[i].x) * (y - p[i].y)) / (p[j].y - p[i].y) + p[i].x) inside = !inside;
    }
    return inside;
  }

  /** Grab the body at (x, y); returns a handle for drag(). */
  grab(x, y, id = 0) {
    const c = this.center();
    const reach = this.r * 1.1;
    const pts = [];
    for (const p of this.pts) {
      const d = Math.hypot(p.x - x, p.y - y);
      const w = Math.max(0, 1 - d / reach);
      pts.push({ p, w: w * w, ox: p.x - x, oy: p.y - y });
    }
    const g = { id, x, y, pts, cx: c.x - x, cy: c.y - y };
    if (!this.grabs) this.grabs = [];
    this.grabs.push(g);
    return g;
  }

  drag(g, x, y) { g.x = x; g.y = y; }

  release(g) {
    if (!this.grabs) return;
    this.grabs = this.grabs.filter((q) => q !== g);
  }

  poke(x, y, force = 6, radius) {
    const rad = radius || this.r * 0.9;
    for (const p of this.pts) {
      const dx = p.x - x, dy = p.y - y;
      const d = Math.hypot(dx, dy) || 1;
      if (d > rad) continue;
      const k = (1 - d / rad) * force;
      p.px -= (dx / d) * k;
      p.py -= (dy / d) * k;
    }
  }

  impulse(vx, vy) {
    for (const p of this.pts) { p.px -= vx; p.py -= vy; }
  }

  moveTo(x, y) {
    const c = this.center();
    for (const p of this.pts) { p.x += x - c.x; p.y += y - c.y; p.px += x - c.x; p.py += y - c.y; }
  }

  step(dt) {
    const p = this.pts, n = this.n;
    const g = this.gravity * dt * dt * 3600;
    for (const q of p) {
      const vx = (q.x - q.px) * this.damping, vy = (q.y - q.py) * this.damping;
      q.px = q.x; q.py = q.y;
      q.x += vx;
      q.y += vy + g;
    }
    if (this.grabs) {
      for (const gr of this.grabs) {
        for (const e of gr.pts) {
          if (e.w <= 0) continue;
          const tx = gr.x + e.ox, ty = gr.y + e.oy;
          e.p.x += (tx - e.p.x) * e.w * 0.35;
          e.p.y += (ty - e.p.y) * e.w * 0.35;
        }
      }
    }
    const target = this.area0 * this.inflate;
    for (let it = 0; it < 5; it++) {
      for (let i = 0; i < n; i++) {
        const a = p[i], b = p[(i + 1) % n];
        const dx = b.x - a.x, dy = b.y - a.y;
        const d = Math.hypot(dx, dy) || 0.0001;
        const diff = ((d - this.rest) / d) * 0.5 * this.stiffness;
        a.x += dx * diff; a.y += dy * diff;
        b.x -= dx * diff; b.y -= dy * diff;
      }
      const A = this.area();
      const per = this.rest * n;
      const push = ((target - A) / per) * this.pressure * 0.5;
      for (let i = 0; i < n; i++) {
        const a = p[i], b = p[(i + 1) % n];
        const dx = b.x - a.x, dy = b.y - a.y;
        const d = Math.hypot(dx, dy) || 0.0001;
        const nx = dy / d, ny = -dx / d;
        a.x += nx * push; a.y += ny * push;
        b.x += nx * push; b.y += ny * push;
      }
      if (this.shape > 0) {
        const c = this.center();
        for (const q of p) {
          const dx = q.x - c.x, dy = q.y - c.y;
          const d = Math.hypot(dx, dy) || 0.0001;
          const k = ((this.r * Math.sqrt(this.inflate) - d) / d) * this.shape;
          q.x += dx * k; q.y += dy * k;
        }
      }
      if (this.bounds) this.collide();
    }
  }

  collide() {
    const b = this.bounds;
    let hit = 0;
    for (const q of this.pts) {
      if (q.y > b.y1) {
        const vy = q.y - q.py;
        q.y = b.y1;
        q.py = q.y + vy * this.bounce;
        q.px = q.x - (q.x - q.px) * (1 - this.friction);
        hit = Math.max(hit, vy);
      } else if (q.y < b.y0) {
        const vy = q.y - q.py;
        q.y = b.y0; q.py = q.y + vy * this.bounce;
        hit = Math.max(hit, -vy);
      }
      if (q.x < b.x0) {
        const vx = q.x - q.px;
        q.x = b.x0; q.px = q.x + vx * this.bounce;
        hit = Math.max(hit, -vx);
      } else if (q.x > b.x1) {
        const vx = q.x - q.px;
        q.x = b.x1; q.px = q.x + vx * this.bounce;
        hit = Math.max(hit, vx);
      }
    }
    if (hit > 3 && this.onImpact) this.onImpact(hit);
  }

  path(ctx) {
    const p = this.pts, n = this.n;
    ctx.beginPath();
    const a0 = p[n - 1], b0 = p[0];
    ctx.moveTo((a0.x + b0.x) / 2, (a0.y + b0.y) / 2);
    for (let i = 0; i < n; i++) {
      const a = p[i], b = p[(i + 1) % n];
      ctx.quadraticCurveTo(a.x, a.y, (a.x + b.x) / 2, (a.y + b.y) / 2);
    }
    ctx.closePath();
  }
}

/** Glossy jelly fill for a soft body path. */
export function paintJelly(ctx, body, c1, c2, { gloss = 0.85, shadow = true, glow = null } = {}) {
  const bb = body.bbox();
  const c = body.center();
  if (shadow) {
    ctx.save();
    ctx.globalAlpha = 0.18;
    ctx.fillStyle = '#000';
    ctx.beginPath();
    const floorY = body.bounds ? body.bounds.y1 + 4 : bb.y1 + 6;
    const near = Math.max(0, 1 - (floorY - bb.y1) / 140);
    ctx.ellipse(c.x, floorY, (bb.w / 2) * (0.5 + 0.5 * near), 6 + 4 * near, 0, 0, Math.PI * 2);
    ctx.filter = 'blur(4px)';
    ctx.fill();
    ctx.restore();
  }
  ctx.save();
  if (glow) { ctx.shadowColor = glow; ctx.shadowBlur = 24; }
  const grad = ctx.createLinearGradient(0, bb.y0, 0, bb.y1);
  grad.addColorStop(0, c1);
  grad.addColorStop(1, c2);
  body.path(ctx);
  ctx.fillStyle = grad;
  ctx.fill();
  ctx.restore();
  ctx.save();
  body.path(ctx);
  ctx.clip();
  const inner = ctx.createRadialGradient(c.x, bb.y1, 0, c.x, bb.y1, bb.h);
  inner.addColorStop(0, 'rgba(255,240,200,.35)');
  inner.addColorStop(1, 'rgba(255,255,255,0)');
  ctx.fillStyle = inner;
  ctx.fillRect(bb.x0, bb.y0, bb.w, bb.h);
  ctx.globalAlpha = gloss;
  const hl = ctx.createRadialGradient(bb.x0 + bb.w * 0.32, bb.y0 + bb.h * 0.22, 0, bb.x0 + bb.w * 0.32, bb.y0 + bb.h * 0.22, bb.w * 0.32);
  hl.addColorStop(0, 'rgba(255,255,255,.95)');
  hl.addColorStop(1, 'rgba(255,255,255,0)');
  ctx.fillStyle = hl;
  ctx.beginPath();
  ctx.ellipse(bb.x0 + bb.w * 0.33, bb.y0 + bb.h * 0.24, bb.w * 0.24, bb.h * 0.13, -0.35, 0, Math.PI * 2);
  ctx.fill();
  ctx.globalAlpha = gloss * 0.9;
  ctx.fillStyle = '#fff';
  ctx.beginPath();
  ctx.arc(bb.x0 + bb.w * 0.74, bb.y0 + bb.h * 0.3, Math.max(2, bb.w * 0.035), 0, Math.PI * 2);
  ctx.fill();
  ctx.restore();
}
