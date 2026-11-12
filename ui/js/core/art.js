// Album-art helpers: URL, dominant color, app icons for media sources.
import { installedApps } from './actions.js';
import { h } from './util.js';
import { icon } from './icons.js';

const cache = new Map();

export function artUrl(key) {
  return key ? `https://img.jellypanel/art?k=${encodeURIComponent(key)}` : null;
}

/** A pleasant, saturated color taken from an image. */
export function dominantColor(url) {
  if (!url) return Promise.resolve(null);
  if (cache.has(url)) return cache.get(url);
  const p = new Promise((resolve) => {
    const img = new Image();
    img.crossOrigin = 'anonymous';
    img.onload = () => {
      try {
        const c = document.createElement('canvas');
        c.width = c.height = 24;
        const ctx = c.getContext('2d', { willReadFrequently: true });
        ctx.drawImage(img, 0, 0, 24, 24);
        const d = ctx.getImageData(0, 0, 24, 24).data;
        let best = null, bestScore = -1;
        const buckets = new Map();
        for (let i = 0; i < d.length; i += 4) {
          const r = d[i], g = d[i + 1], b = d[i + 2];
          const max = Math.max(r, g, b), min = Math.min(r, g, b);
          const sat = max ? (max - min) / max : 0;
          const lum = (max + min) / 510;
          if (lum < 0.12 || lum > 0.94) continue;
          const key = (r >> 5) * 64 + (g >> 5) * 8 + (b >> 5);
          const e = buckets.get(key) || { r: 0, g: 0, b: 0, n: 0, sat: 0 };
          e.r += r; e.g += g; e.b += b; e.n++; e.sat += sat;
          buckets.set(key, e);
        }
        for (const e of buckets.values()) {
          const score = e.n * (0.35 + e.sat / e.n);
          if (score > bestScore) { bestScore = score; best = e; }
        }
        if (!best) return resolve(null);
        const hex = '#' + [best.r, best.g, best.b].map((v) => Math.round(v / best.n).toString(16).padStart(2, '0')).join('');
        resolve(hex);
      } catch { resolve(null); }
    };
    img.onerror = () => resolve(null);
    img.src = url;
  });
  cache.set(url, p);
  return p;
}

// Installed Start-menu apps, so a media source ("Spotify", "Brave") can show its real icon on any PC.
let apps = [];
installedApps().then((list) => { apps = list || []; });

/** The installed app behind a media session (matched by its Start-menu name or id), if any. */
export function appForSession(session) {
  if (!session || session.self) return null;
  const name = (session.app || '').toLowerCase();
  if (!name) return null;
  return apps.find((a) => a.id === session.id)
    || apps.find((a) => a.name.toLowerCase() === name)
    || apps.find((a) => a.name.toLowerCase().startsWith(name + ' '))
    || null;
}

/** Icon for a media source app. */
export function sourceIcon(session) {
  if (!session || session.self) return null;
  const match = appForSession(session);
  const id = match ? match.id : session.id;
  return `https://img.jellypanel/app?s=48&id=${encodeURIComponent(id)}`;
}

/** Small source badge: the app's icon, or the YouTube glyph for the panel's own YouTube. */
export function sourceBadge(session) {
  if (!session) return null;
  if (session.self) return h('i.src-yt', { html: icon('youtube') });
  return h('img', { src: sourceIcon(session), onerror: (e) => e.target.remove() });
}
