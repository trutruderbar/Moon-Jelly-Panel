// Drifting gummy blobs + touch ripples.
import { h, rand } from '../core/util.js';

export function initBackground() {
  const bg = document.getElementById('bg');
  const blobs = [
    { c: '--blob1', x: -8, y: -10, s: 46 },
    { c: '--blob2', x: 62, y: -14, s: 40 },
    { c: '--blob3', x: 70, y: 58, s: 48 },
    { c: '--blob4', x: 8, y: 62, s: 38 },
    { c: '--blob5', x: 36, y: 26, s: 30 },
  ];
  for (const b of blobs) {
    const el = h('div.blob');
    Object.assign(el.style, {
      left: b.x + 'vw', top: b.y + 'vh', width: b.s + 'vw', height: b.s + 'vw',
      background: `radial-gradient(circle at 40% 40%, var(${b.c}), transparent 68%)`,
    });
    el.style.setProperty('--dur', rand(24, 40).toFixed(1) + 's');
    for (const k of ['1', '2', '3']) {
      el.style.setProperty('--dx' + k, rand(-12, 12).toFixed(1) + 'vw');
      el.style.setProperty('--dy' + k, rand(-12, 12).toFixed(1) + 'vh');
    }
    el.style.animationDelay = -rand(0, 30).toFixed(1) + 's';
    bg.appendChild(el);
  }

  const layer = document.getElementById('ripples');
  let last = 0;
  document.addEventListener('pointerdown', (e) => {
    if (document.documentElement.classList.contains('calm')) return;
    const now = performance.now();
    if (now - last < 60) return;
    last = now;
    const r = h('div.ripple', { style: { left: e.clientX + 'px', top: e.clientY + 'px' } });
    layer.appendChild(r);
    r.addEventListener('animationend', () => r.remove());
    const n = 3;
    for (let i = 0; i < n; i++) {
      const s = rand(6, 14);
      const b = h('div.bubble-fx', { style: { left: e.clientX - s / 2 + 'px', top: e.clientY - s / 2 + 'px', width: s + 'px', height: s + 'px' } });
      b.style.setProperty('--x', rand(-50, 50).toFixed(0) + 'px');
      b.style.setProperty('--y', rand(-90, -30).toFixed(0) + 'px');
      b.style.setProperty('--t', rand(0.7, 1.3).toFixed(2) + 's');
      layer.appendChild(b);
      b.addEventListener('animationend', () => b.remove());
    }
  }, { passive: true });
}
