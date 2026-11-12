// Crossfading photo slideshow with a slow Ken Burns drift.
import { h, rand } from '../core/util.js';

export function photoUrl(base, rel) {
  return base + rel.split('/').map(encodeURIComponent).join('/');
}

export function createSlideshow(container, { files, base, interval = 8, shuffle = true, fit = 'cover', kenburns = true, onChange } = {}) {
  const layer = h('div.ss');
  container.appendChild(layer);
  let order = files.map((_, i) => i);
  if (shuffle) for (let i = order.length - 1; i > 0; i--) { const j = Math.floor(Math.random() * (i + 1)); [order[i], order[j]] = [order[j], order[i]]; }
  let pos = -1, timer = 0, paused = false, current = null, dead = false, token = 0;
  let misses = 0; // a run of broken images must not spin the viewer at full speed

  const show = (p) => {
    const my = ++token;
    const f = files[order[p]];
    if (!f) return;
    const src = f.u || photoUrl(base, f.p);
    const img = new Image();
    img.decoding = 'async';
    img.className = 'ss-img ' + fit;
    img.onload = () => {
      if (dead || my !== token) return;
      misses = 0;
      const slide = h('div.ss-slide', fit === 'contain' ? h('div.ss-back', { style: { backgroundImage: `url("${src}")` } }) : null, img);
      layer.appendChild(slide);
      slide.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 1100, easing: 'ease', fill: 'forwards' });
      if (kenburns) {
        const x0 = rand(-2.5, 2.5), y0 = rand(-2.5, 2.5), x1 = rand(-2.5, 2.5), y1 = rand(-2.5, 2.5);
        const zoomIn = Math.random() < 0.6;
        img.animate([
          { transform: `scale(${zoomIn ? 1.04 : 1.16}) translate(${x0}%, ${y0}%)` },
          { transform: `scale(${zoomIn ? 1.16 : 1.04}) translate(${x1}%, ${y1}%)` },
        ], { duration: (interval + 2.5) * 1000, easing: 'linear', fill: 'forwards' });
      }
      const old = current;
      current = slide;
      if (old) {
        const a = old.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 1100, easing: 'ease', fill: 'forwards' });
        a.onfinish = () => old.remove();
      }
      if (onChange) onChange(f, order[p]);
      const nf = files[order[(p + 1) % order.length]];
      if (nf) { const pre = new Image(); pre.src = nf.u || photoUrl(base, nf.p); }
    };
    img.onerror = () => { if (!dead && my === token && ++misses < 60) setTimeout(() => step(1), 60); };
    img.src = src;
  };
  const schedule = () => {
    clearTimeout(timer);
    if (!paused && !dead) timer = setTimeout(() => step(1), interval * 1000);
  };
  const step = (d) => {
    if (!order.length) return;
    pos = (pos + d + order.length) % order.length;
    show(pos);
    schedule();
  };

  return {
    start(fileIndex) {
      // Rotate so the tapped photo plays first and the rest keeps its running order.
      // (Splicing it to the front made "next" always jump to the album's first photo.)
      if (fileIndex != null) {
        const at = order.indexOf(fileIndex);
        if (at > 0) order = order.slice(at).concat(order.slice(0, at));
      }
      pos = -1;
      step(1);
    },
    next: () => step(1),
    prev: () => step(-1),
    pause() { paused = true; clearTimeout(timer); },
    resume() { paused = false; schedule(); },
    get paused() { return paused; },
    setInterval(s) { interval = s; schedule(); },
    destroy() { dead = true; clearTimeout(timer); layer.remove(); },
  };
}
