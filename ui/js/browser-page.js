// Runs in the embedded browser, separately from the trusted panel UI.
(() => {
  if (window.top !== window || !/^(www\.|m\.)?youtube\.com$/i.test(location.hostname)) return;
  const installStyle = () => {
    if (document.getElementById('jelly-youtube-layout')) return;
    const style = document.createElement('style');
    style.id = 'jelly-youtube-layout';
    style.textContent = `
      html { scroll-behavior: auto !important; overflow-anchor: none; overscroll-behavior-y: contain; }
      ytd-backstage-image-renderer, ytm-backstage-image-renderer,
      ytd-backstage-image-renderer #image-container, ytd-backstage-image-renderer yt-image,
      ytm-post-multi-image-renderer { max-height: min(48vh, 420px) !important; }
      ytd-backstage-image-renderer img, ytm-backstage-image-renderer img,
      ytm-post-multi-image-renderer img {
        max-height: min(48vh, 420px) !important; max-width: 100% !important; object-fit: contain !important;
      }
      #movie_player .ytp-caption-window-container { z-index: 60 !important; pointer-events: none; }
      #movie_player:has(.ytp-subtitles-button[aria-pressed="true"]) .ytp-caption-window-container {
        display: block !important; visibility: visible !important; opacity: 1 !important;
      }
      #movie_player .caption-window { max-width: calc(100% - 24px) !important; }
    `;
    document.documentElement.appendChild(style);
  };
  if (document.documentElement) installStyle();
  else document.addEventListener('DOMContentLoaded', installStyle, { once: true });

  const scrollParent = target => {
    for (let el = target; el && el !== document.documentElement; el = el.parentElement) {
      if (/^(auto|scroll|overlay)$/.test(getComputedStyle(el).overflowY) && el.scrollHeight > el.clientHeight + 1) return el;
    }
    return document.scrollingElement || document.documentElement;
  };
  let contact = null;
  document.addEventListener('touchstart', e => {
    contact = null;
    if (e.touches.length !== 1 || e.target.closest?.('input, textarea, select, [contenteditable="true"], video, [role="slider"], .html5-video-player')) return;
    const t = e.touches[0];
    contact = { id: t.identifier, x: t.clientX, y: t.clientY, lastY: t.clientY, axis: null, scroll: scrollParent(e.target) };
  }, { passive: true });
  document.addEventListener('touchmove', e => {
    if (!contact || e.touches.length !== 1 || e.touches[0].identifier !== contact.id) { contact = null; return; }
    const t = e.touches[0];
    if (!contact.axis) {
      const dx = Math.abs(t.clientX - contact.x), dy = Math.abs(t.clientY - contact.y);
      if (Math.max(dx, dy) < 6) return;
      contact.axis = dy > dx ? 'vertical' : 'horizontal';
    }
    if (contact.axis !== 'vertical') return; // Preserve carousels and player gestures.
    if (!e.cancelable) { contact = null; return; }
    e.preventDefault(); // Own the vertical gesture, so Chromium cannot add a fling afterward.
    const el = contact.scroll;
    const top = Math.max(0, Math.min(el.scrollHeight - el.clientHeight, el.scrollTop + contact.lastY - t.clientY));
    el.scrollTo({ top, left: el.scrollLeft, behavior: 'instant' });
    contact.lastY = t.clientY;
  }, { passive: false });
  for (const type of ['touchend', 'touchcancel']) document.addEventListener(type, () => { contact = null; }, { passive: true });
})();
