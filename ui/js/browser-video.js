// Native keyboard focus is requested only by an explicit mouse click or the toolbar button.
// Touch-only panel controls keep the foreground game focused. Site handlers retain priority.
(() => {
  const post = message => { try { chrome.webview.postMessage(message); } catch {} };
  const editable = target => !!target?.closest?.('input,textarea,select,[contenteditable]:not([contenteditable="false"]),[role="textbox"],[role="slider"]');
  let preferred = null, lastPointer = '';
  document.addEventListener('pointerdown', e => {
    lastPointer = e.pointerType;
    const video = (e.composedPath?.() || [e.target]).find(el => el?.tagName === 'VIDEO');
    if (video) preferred = video;
  }, true);
  document.addEventListener('click', e => {
    if ((e.pointerType || lastPointer) === 'mouse' && e.button === 0) {
      // Native activation between mouse-down and mouse-up can cancel Chromium's click.
      // Let the completed click (including a link's default action) finish first.
      setTimeout(() => post('keyboard-focus'), 0);
    }
  });

  const visible = video => {
    const r = video.getBoundingClientRect(), style = getComputedStyle(video);
    return video.isConnected && r.width >= 80 && r.height >= 45 && r.bottom > 0 && r.right > 0 && r.top < innerHeight && r.left < innerWidth && style.display !== 'none' && style.visibility !== 'hidden' && style.opacity !== '0';
  };
  const currentVideo = () => {
    if (preferred && visible(preferred)) return preferred;
    return [...document.querySelectorAll('video')].filter(visible).sort((a, b) => {
      if (a.paused !== b.paused) return a.paused ? 1 : -1;
      const ar = a.getBoundingClientRect(), br = b.getBoundingClientRect();
      return br.width * br.height - ar.width * ar.height;
    })[0];
  };
  const seek = (video, target) => {
    const ranges = video.seekable;
    if (ranges?.length) {
      let best = null;
      for (let i = 0; i < ranges.length; i++) {
        const value = Math.max(ranges.start(i), Math.min(ranges.end(i), target));
        if (best === null || Math.abs(value - target) < Math.abs(best - target)) best = value;
      }
      video.currentTime = best;
    } else if (Number.isFinite(video.duration) && video.duration > 0) video.currentTime = Math.max(0, Math.min(video.duration, target));
    else return false;
    return true;
  };
  window.addEventListener('keydown', e => {
    const path = e.composedPath?.() || [e.target];
    if (e.defaultPrevented || e.isComposing || e.ctrlKey || e.altKey || e.metaKey || path.some(editable)) return;
    if (e.key === 'Escape' && !document.fullscreenElement) { post('keyboard-release'); return; }
    // Let YouTube implement its own complete shortcut set without double-seeking/toggling.
    if (/(^|\.)youtube\.com$/i.test(location.hostname)) return;
    if ((e.key === ' ' || e.key === 'Enter') && path.some(target => target?.closest?.('button,a[href],[role="button"]'))) return;
    const video = currentVideo();
    if (!video) return;
    let handled = true;
    const key = e.key.toLowerCase();
    if (e.repeat && [' ', 'k', 'm', 'f', 'c'].includes(key)) { e.preventDefault(); return; }
    if (key === 'arrowleft' || key === 'arrowright' || key === 'j' || key === 'l') handled = seek(video, video.currentTime + (key === 'arrowleft' ? -5 : key === 'arrowright' ? 5 : key === 'j' ? -10 : 10));
    else if (key === ' ' || key === 'k') { if (video.paused) video.play().catch(() => {}); else video.pause(); }
    else if (key === 'arrowup' || key === 'arrowdown') { video.volume = Math.max(0, Math.min(1, video.volume + (key === 'arrowup' ? .05 : -.05))); if (key === 'arrowup') video.muted = false; }
    else if (key === 'm') video.muted = !video.muted;
    else if (key === '>' || key === '<') video.playbackRate = Math.max(.25, Math.min(4, video.playbackRate + (key === '>' ? .25 : -.25)));
    else if (/^[0-9]$/.test(key) && Number.isFinite(video.duration)) handled = seek(video, video.duration * Number(key) / 10);
    else if (key === 'home') handled = seek(video, 0);
    else if (key === 'end' && Number.isFinite(video.duration)) handled = seek(video, video.duration);
    else if (key === 'f') {
      if (document.fullscreenElement) document.exitFullscreen().catch(() => {});
      else if (video.requestFullscreen) video.requestFullscreen().catch(() => {});
      else handled = false;
    } else if (key === 'c') {
      const tracks = [...video.textTracks].filter(track => track.kind === 'captions' || track.kind === 'subtitles');
      const shown = tracks.find(track => track.mode === 'showing');
      if (shown) shown.mode = 'disabled';
      else if (tracks.length) tracks[0].mode = 'showing';
      else handled = false;
    } else handled = false;
    if (handled) e.preventDefault();
  });
})();
