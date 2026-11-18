// Own one contact until release; let the whole row (including gaps) select a page.
export function bindDockGestures(rail, { preview, select, current, horizontal = () => false }) {
  let contact = null;
  const handledClicks = new Map();
  const candidateAt = (e) => {
    const bounds = rail.getBoundingClientRect();
    const across = horizontal();
    if (across ? e.clientY < bounds.top || e.clientY > bounds.bottom : e.clientX < bounds.left || e.clientX > bounds.right) return null;
    const start = across ? 'left' : 'top', end = across ? 'right' : 'bottom';
    const position = across ? e.clientX : e.clientY;
    const rows = [...rail.querySelectorAll('.dock-item[data-page]')].map(button => ({ button, rect: button.getBoundingClientRect() }))
      .filter(row => row.rect.height > 0).sort((a, b) => a.rect[start] - b.rect[start]);
    if (!rows.length || position < rows[0].rect[start] || position > rows[rows.length - 1].rect[end]) return null;
    const distance = row => Math.abs(position - (row.rect[start] + row.rect[end]) / 2);
    return rows.reduce((best, row) => distance(row) < distance(best) ? row : best).button.dataset.page;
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
