/** Drag tabs by their body with a mouse or by their grip on a touch screen. */
export function bindTabDrag(strip, move) {
  let drag = null;
  let scrollFrame = 0;
  let blockClickUntil = 0;

  function updateTarget() {
    const bounds = strip.getBoundingClientRect();
    const end = strip.querySelector('.br-new');
    const right = Math.min(bounds.right, end.getBoundingClientRect().left);
    const x = Math.max(bounds.left, Math.min(right, drag.x));
    const tabs = [...strip.querySelectorAll('.br-tab')].filter(tab => tab !== drag.tab);
    const before = tabs.find(tab => {
      const r = tab.getBoundingClientRect();
      return r.left + r.width / 2 > x;
    }) || end;
    if (before !== drag.before) {
      drag.before?.classList.remove('tab-drop-before');
      before.classList.add('tab-drop-before');
      drag.before = before;
    }
    return x <= bounds.left + 32 ? -1 : x >= right - 32 ? 1 : 0;
  }

  function scroll() {
    if (!drag?.started) return;
    strip.scrollLeft += updateTarget() * 10;
    scrollFrame = requestAnimationFrame(scroll);
  }

  function finish(commit, time) {
    if (!drag) return;
    const { tab, before, id, started } = drag;
    drag = null;
    cancelAnimationFrame(scrollFrame);
    tab.classList.remove('tab-dragging');
    before?.classList.remove('tab-drop-before');
    if (strip.hasPointerCapture(id)) strip.releasePointerCapture(id);
    if (!started) return;
    blockClickUntil = time + 500;
    if (commit && before?.isConnected && tab.isConnected) move(Number(tab.dataset.tab), Number(before.dataset.tab || 0));
  }

  strip.addEventListener('pointerdown', e => {
    const tab = e.target.closest('.br-tab');
    if (!tab || !e.isPrimary || e.button !== 0 || e.target.closest('button')) return;
    if (e.pointerType !== 'mouse' && !e.target.closest('.tab-grip')) return;
    if (strip.querySelectorAll('.br-tab').length < 2) return;
    blockClickUntil = 0;
    drag = { tab, id: e.pointerId, start: e.clientX, x: e.clientX };
  });
  window.addEventListener('pointermove', e => {
    if (drag?.id !== e.pointerId) return;
    if (!drag.started) {
      if (Math.abs(e.clientX - drag.start) < 11) return;
      drag.started = true;
      strip.setPointerCapture(e.pointerId);
      drag.tab.classList.add('tab-dragging');
      scrollFrame = requestAnimationFrame(scroll);
    }
    drag.x = e.clientX;
    updateTarget();
  });
  window.addEventListener('pointerup', e => {
    if (drag?.id !== e.pointerId) return;
    if (drag.started) { drag.x = e.clientX; updateTarget(); }
    finish(true, e.timeStamp);
  });
  window.addEventListener('pointercancel', e => { if (drag?.id === e.pointerId) finish(false, e.timeStamp); });
  strip.addEventListener('lostpointercapture', e => {
    if (e.target === strip && drag?.id === e.pointerId) finish(false, e.timeStamp);
  });
  window.addEventListener('blur', e => finish(false, e.timeStamp));
  strip.addEventListener('dragstart', e => { if (e.target.closest('.br-tab')) e.preventDefault(); });
  strip.addEventListener('click', e => {
    if (e.detail && blockClickUntil && e.timeStamp <= blockClickUntil) {
      blockClickUntil = 0;
      e.stopImmediatePropagation();
      e.preventDefault();
    }
  }, true);
}
