// The photo album lives in the project's album folder; other pictures are linked in, never copied.
import * as bridge from '../core/bridge.js';

let cache = null, at = 0;

export const photoSrc = (k) => `https://img.jellypanel/photo?k=${k}`;
export const thumbSrc = (k, s = 320) => `https://img.jellypanel/thumb?s=${s}&k=${k}`;

export async function albumList(force = false) {
  if (!force && cache && performance.now() - at < 60000) return cache;
  try {
    const r = await bridge.call('photos.list', { max: 6000 });
    r.files.sort((a, b) => b.t - a.t);
    for (const f of r.files) f.u = photoSrc(f.k);
    cache = r;
    at = performance.now();
  } catch { cache = cache || { root: '', files: [] }; }
  return cache;
}

export function invalidateAlbum() { cache = null; }

/** Links are removed / linked pictures hidden (originals untouched); pictures stored in the album folder go to the Recycle Bin. */
export const removePhotos = (keys) => bridge.call('photos.remove', { keys }).finally(invalidateAlbum);
export const albumSources = () => bridge.call('photos.sources');
export const removeSource = (id) => bridge.call('photos.removeSource', { id }).finally(invalidateAlbum);
export const unhideAll = () => bridge.call('photos.unhide').finally(invalidateAlbum);

/** Sends dropped files/folders to the host, which links them into the album. Resolves to the number linked. */
export function dropFiles(files) {
  return new Promise((resolve) => {
    const wv = window.chrome && window.chrome.webview;
    if (!wv || !wv.postMessageWithAdditionalObjects || !files || !files.length) { resolve(0); return; }
    const id = 'drop' + Date.now();
    const handler = (e) => {
      const m = e.data;
      if (m && m.id === id) { wv.removeEventListener('message', handler); resolve(m.ok ? m.result : 0); }
    };
    wv.addEventListener('message', handler);
    wv.postMessageWithAdditionalObjects({ id, cmd: 'photos.drop', args: {} }, files);
  });
}
