// Own one contact until release; let the whole row (including gaps) select a page.
export function bindDockGestures(rail, { preview, select, current }) {
  let contact = null;
  const handledClicks = new Map();
  const candidateAt = (e) => {
    const bounds = rail.getBoundingClientRect();
    if (e.clientX < bounds.left || e.clientX > bounds.right) return null;
    const rows = [...rail.querySelectorAll('.dock-item[data-page]')].map(button => ({ button, rect: button.getBoundingClientRect() }));
    if (!rows.length || e.clientY < rows[0].rect.top || e.clientY > rows[rows.length - 1].rect.bottom) return null;
    return rows.reduce((best, row) => Math.abs(e.clientY - (row.rect.top + row.rect.height / 2)) < Math.abs(e.clientY - (best.rect.top + best.rect.height / 2)) ? row : best).button.dataset.page;
  };
  const finish = (e, commit) => {
    for (const [id, time] of handledClicks) if (e.timeStamp - time > 800) handledClicks.delete(id);
    handledClicks.set(e.pointerId, e.timeStamp);
    if (!contact || e.pointerId !== contact.pointerId) return;
    const id = commit ? candidateAt(e) : null;
    contact = null;
    // Clear state before releasing capture: lostpointercapture must not cancel a completed selection.
    if (rail.hasPointerCapture(e.pointerId)) rail.releasePointerCapture(e.pointerId);
    if (id) select(id);
    else preview(current());
  };
  rail.addEventListener('pointerdown', e => {
    if (contact || e.isPrimary === false || e.button !== 0) return;
    const id = candidateAt(e);
    if (!id) return;
    contact = { pointerId: e.pointerId, id };
    try { rail.setPointerCapture(e.pointerId); } catch { contact = null; return; }
    preview(id);
  });
  rail.addEventListener('pointermove', e => {
    if (!contact || e.pointerId !== contact.pointerId) return;
    const id = candidateAt(e);
    if (id && id !== contact.id) { contact.id = id; preview(id); }
  });
  rail.addEventListener('pointerup', e => finish(e, true));
  rail.addEventListener('pointercancel', e => finish(e, false));
  rail.addEventListener('lostpointercapture', e => finish(e, false));
  rail.addEventListener('click', e => {
    // A pointer selection is followed by a compatibility click; keyboard/assistive clicks still work.
    if (e.detail !== 0 && (contact || [...handledClicks].some(([id, time]) =>
      e.timeStamp - time < 800 && (e.pointerId === undefined || e.pointerId === id)))) return;
    const button = e.target.closest('.dock-item[data-page]');
    if (button && rail.contains(button)) select(button.dataset.page);
  });
}
