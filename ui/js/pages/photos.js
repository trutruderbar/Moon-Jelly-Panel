import { h, onSwipe, onTap } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { popIn, squish, wobble } from '../core/spring.js';
import * as bridge from '../core/bridge.js';
import { segmented, toggle, emptyState, toast, sheet, confirmSheet } from '../ui/components.js';
import { createSlideshow } from '../fx/slideshow.js';
import { albumList, invalidateAlbum, thumbSrc, dropFiles, removePhotos, albumSources, removeSource, unhideAll } from '../fx/album.js';

let data = null, grid, head, selHead, root, shown = 0, sentinel, io;
let selecting = false;
const selected = new Set();
const BATCH = 90;

async function load(force = true) {
  grid.replaceChildren(h('div.photos-loading', h('div.yt-blob')));
  if (force) invalidateAlbum();
  data = await albumList(force);
  shown = 0;
  grid.replaceChildren();
  head.querySelector('.ph-count').textContent = data.files.length ? `${data.files.length} 張` : '';
  for (const k of [...selected]) if (!data.files.some((f) => f.k === k)) selected.delete(k);
  syncSelection();
  if (!data.files.length) {
    if (selecting) setSelecting(false);
    grid.appendChild(h('div.ph-empty', emptyState('相簿還是空的'), addButtons()));
    return;
  }
  more();
}

function more() {
  if (!data) return;
  const end = Math.min(data.files.length, shown + BATCH);
  const frag = document.createDocumentFragment();
  for (let i = shown; i < end; i++) {
    const f = data.files[i];
    const t = h('button.ph-tile' + (selected.has(f.k) ? '.sel' : ''),
      h('img', { src: thumbSrc(f.k), loading: 'lazy', decoding: 'async', onload: (e) => e.target.classList.add('in') }),
      f.kind !== 'file' ? h('span.ph-link', { html: icon('link') }) : null,
      h('span.ph-check', { html: icon('check') }));
    t.dataset.i = i;
    frag.appendChild(t);
  }
  grid.appendChild(frag);
  shown = end;
  if (sentinel) grid.appendChild(sentinel);
}

// ---------------------------------------------------------------- adding

async function addVia(cmd, arg) {
  sfx.tap();
  let n = 0;
  try { n = await bridge.call(cmd, arg ? { path: arg } : {}); } catch { n = 0; }
  if (n > 0) { toast(`已連結 ${n} 個項目到相簿`, 'link'); sfx.success(); load(true); }
}

function addButtons() {
  return h('div.ph-add-row',
    h('button.ph-add', { onclick: () => addVia('photos.addFiles') }, h('span.pa-ic', { html: icon('photo') }), h('b', '加入照片')),
    h('button.ph-add', { onclick: () => addVia('photos.addFolder') }, h('span.pa-ic', { html: icon('folder') }), h('b', '加入資料夾')),
    h('button.ph-add', { onclick: () => addVia('photos.linkPath', 'captures') }, h('span.pa-ic', { html: icon('crop') }), h('b', '遊戲擷取')),
    h('button.ph-add', { onclick: () => { sfx.tap(); bridge.send('photos.open'); } }, h('span.pa-ic', { html: icon('external') }), h('b', '開啟相簿資料夾')));
}

// ---------------------------------------------------------------- removing

function describe(keys) {
  const byKey = new Map(data.files.map((f) => [f.k, f]));
  let linked = 0, files = 0;
  for (const k of keys) {
    const f = byKey.get(k);
    if (!f) continue;
    if (f.kind === 'file') files++; else linked++;
  }
  const lines = [];
  if (linked) lines.push(`${linked} 張連結進來的照片只會從相簿移出，原本的檔案不會被刪除。`);
  if (files) lines.push(`${files} 張直接放在相簿資料夾裡的照片會移到資源回收筒。`);
  return lines.join('\n');
}

async function confirmRemove(keys) {
  if (!keys.length) return false;
  const ok = await confirmSheet({ title: keys.length > 1 ? `從相簿移除 ${keys.length} 張照片？` : '從相簿移除這張照片？', text: describe(keys), ok: '移除', danger: true });
  if (!ok) return false;
  let r = null;
  try { r = await removePhotos(keys); } catch { r = null; }
  if (!r) { toast('移除失敗', 'info'); return false; }
  const parts = [];
  if (r.unlinked + r.hidden) parts.push(`移出 ${r.unlinked + r.hidden} 張`);
  if (r.recycled) parts.push(`${r.recycled} 張移到資源回收筒`);
  if (r.failed) parts.push(`${r.failed} 張沒有成功`);
  toast(parts.join('，') || '沒有變更', 'trash');
  sfx.pop(0.8);
  return true;
}

function setSelecting(on) {
  selecting = on;
  if (!on) selected.clear();
  root.classList.toggle('selecting', on);
  head.classList.toggle('hidden', on);
  selHead.classList.toggle('hidden', !on);
  for (const t of grid.querySelectorAll('.ph-tile')) t.classList.toggle('sel', selected.has(data.files[t.dataset.i].k));
  syncSelection();
  if (on) popIn(selHead);
}

function syncSelection() {
  if (!selHead) return;
  selHead.querySelector('.sel-count').textContent = selected.size ? `已選 ${selected.size} 張` : '點選要移除的照片';
  selHead.querySelector('.sel-remove').disabled = !selected.size;
  const all = data && data.files.length && selected.size === data.files.length;
  selHead.querySelector('.sel-all span:last-child').textContent = all ? '全不選' : '全選';
}

function toggleTile(t) {
  const f = data.files[t.dataset.i];
  if (!f) return;
  if (selected.has(f.k)) selected.delete(f.k); else selected.add(f.k);
  t.classList.toggle('sel', selected.has(f.k));
  squish(t, 0.12);
  sfx.tick();
  syncSelection();
}

// ---------------------------------------------------------------- manage sheet

async function openManage() {
  const srcList = h('div.src-list', h('div.photos-loading.sm', h('div.yt-blob')));
  const hiddenRow = h('div');
  const s = sheet({
    title: '管理相簿',
    body: [
      h('div.section-title', '加入'), addButtons(),
      h('div.section-title', '已連結的資料夾'), srcList, hiddenRow,
      h('p.sub.ph-note', '移除連結不會刪除原本的資料夾或照片。'),
    ],
  });
  s.el.style.width = 'min(820px, 94vw)';
  s.body.addEventListener('click', (e) => { if (e.target.closest('.ph-add')) setTimeout(s.close, 150); });

  const render = async () => {
    let list = [];
    try { list = await albumSources(); } catch { list = []; }
    srcList.replaceChildren(...(list.length ? list.map((src) => {
      const del = h('button.jbtn.sm.src-del', { html: icon('trash'), title: '移除連結' });
      const row = h('div.src-row' + (src.broken ? '.broken' : ''),
        h('div.src-ic', { html: icon(src.broken ? 'info' : 'folder') }),
        h('div.grow', h('b.ellipsis', src.name), h('div.sub.ellipsis', src.broken ? '連結失效' : (src.target || ''))),
        h('span.badge', src.broken ? '失效' : `${src.count} 張`),
        del);
      del.addEventListener('click', async () => {
        const ok = await confirmSheet({ title: `移除「${src.name}」？`, text: '只會移除這個連結，原本的資料夾和照片都不會被刪除。', ok: '移除連結', danger: true });
        if (!ok) return;
        const done = await removeSource(src.id).catch(() => false);
        if (done) {
          sfx.pop(0.8);
          row.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'translateX(40px) scale(.9)' }], { duration: 240, easing: 'ease-in' }).onfinish = render;
          toast(`已移除「${src.name}」`, 'trash');
          load(true);
        } else toast('移除失敗', 'info');
      });
      return row;
    }) : [h('div.sub.src-empty', '還沒有連結任何資料夾')]));
    const hidden = data ? data.hidden || 0 : 0;
    hiddenRow.replaceChildren(...(hidden > 0 ? [h('div.src-row.hidden-row',
      h('div.src-ic', { html: icon('eye') }),
      h('div.grow', h('b', `已隱藏 ${hidden} 張照片`), h('div.sub', '從連結資料夾移出的照片')),
      h('button.gummy.sm.ghost', { onclick: async () => { await unhideAll().catch(() => 0); toast('隱藏的照片都回來了', 'eye'); sfx.success(); await load(true); render(); } }, '全部顯示'))] : []));
  };
  render();
}

// ---------------------------------------------------------------- viewer / slideshow

/** Full-window slideshow / viewer. */
export function openShow(startIndex, autoplay = true) {
  if (!data || !data.files.length) return;
  const host = h('div.show');
  const bar = h('div.show-bar');
  const playBtn = h('button.show-btn', { html: icon(autoplay ? 'pause' : 'play') });
  const close = h('button.show-btn', { html: icon('close') });
  const remove = h('button.show-pill', h('span', { html: icon('trash') }), '從相簿移除');
  const prev = h('button.show-btn.side.l', { html: icon('back') });
  const next = h('button.show-btn.side.r', { html: icon('forward') });
  const info = h('div.show-info');
  let current = null;
  bar.append(info, h('span.sp'), remove, playBtn, close);
  host.append(bar, prev, next);
  document.getElementById('overlays').appendChild(host);
  live.overlays = (live.overlays || 0) + 1;
  live.emit('overlay', live.overlays);
  host.animate([{ opacity: 0, transform: 'scale(1.04)' }, { opacity: 1, transform: 'none' }], { duration: 380, easing: 'ease-out' });
  const ss = createSlideshow(host, {
    files: data.files, interval: store.get('photos.interval'),
    shuffle: autoplay && store.get('photos.shuffle'), fit: 'contain', kenburns: autoplay,
    onChange: (f) => {
      current = f;
      const d = new Date(f.t);
      info.textContent = `${d.getFullYear()} / ${d.getMonth() + 1} / ${d.getDate()}`;
    },
  });
  host.insertBefore(host.lastChild, host.firstChild);
  if (!autoplay) ss.pause();
  ss.start(startIndex);
  let hideT = 0;
  const showUi = () => { host.classList.add('ui'); clearTimeout(hideT); hideT = setTimeout(() => host.classList.remove('ui'), 2800); };
  showUi();
  const done = () => {
    ss.destroy();
    clearTimeout(hideT);
    const a = host.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 220 });
    a.onfinish = () => { host.remove(); live.overlays = Math.max(0, live.overlays - 1); live.emit('overlay', live.overlays); };
  };
  playBtn.addEventListener('click', (e) => { e.stopPropagation(); if (ss.paused) { ss.resume(); ss.next(); } else ss.pause(); playBtn.innerHTML = icon(ss.paused ? 'play' : 'pause'); sfx.tap(); showUi(); });
  close.addEventListener('click', (e) => { e.stopPropagation(); sfx.soft(); done(); });
  remove.addEventListener('click', async (e) => {
    e.stopPropagation();
    if (!current) return;
    const wasPaused = ss.paused;
    ss.pause();
    if (await confirmRemove([current.k])) { done(); load(true); }
    else if (!wasPaused) ss.resume();
  });
  prev.addEventListener('click', (e) => { e.stopPropagation(); ss.prev(); showUi(); });
  next.addEventListener('click', (e) => { e.stopPropagation(); ss.next(); showUi(); });
  onSwipe(host, { left: () => { ss.next(); showUi(); }, right: () => { ss.prev(); showUi(); }, down: done });
  onTap(host, (e) => { if (e.target === host || e.target.closest('.ss')) showUi(); });
}

// ---------------------------------------------------------------- drag & drop

function initDrop() {
  const veil = h('div.ph-drop', h('div.ph-drop-card', h('div.yt-blob'), h('b', '放開就連結進相簿')));
  root.appendChild(veil);
  let depth = 0;
  const hasFiles = (e) => e.dataTransfer && [...(e.dataTransfer.types || [])].includes('Files');
  root.addEventListener('dragenter', (e) => { if (!hasFiles(e)) return; e.preventDefault(); depth++; veil.classList.add('on'); });
  root.addEventListener('dragover', (e) => { if (!hasFiles(e)) return; e.preventDefault(); e.dataTransfer.dropEffect = 'link'; });
  root.addEventListener('dragleave', () => { depth = Math.max(0, depth - 1); if (!depth) veil.classList.remove('on'); });
  root.addEventListener('drop', async (e) => {
    if (!hasFiles(e)) return;
    e.preventDefault();
    depth = 0;
    veil.classList.remove('on');
    const n = await dropFiles(e.dataTransfer.files);
    if (n > 0) { toast(`已連結 ${n} 個項目到相簿`, 'link'); sfx.success(); load(true); }
    else toast('沒有可以加入的圖片', 'info');
  });
}

// ---------------------------------------------------------------- page

export default {
  mount(el) {
    root = el;
    el.classList.add('photos-page');
    const interval = segmented({
      options: [5, 8, 15, 30, 60].map((s) => ({ value: s, label: s < 60 ? s + ' 秒' : '1 分' })),
      value: store.get('photos.interval'), small: true, onChange: (v) => store.set('photos.interval', v),
    });
    const shuffle = toggle({ value: store.get('photos.shuffle'), onChange: (v) => store.set('photos.shuffle', v) });
    const manage = h('button.gummy.ghost', h('span', { html: icon('folder') }), '管理');
    manage.addEventListener('click', () => { sfx.boing(); openManage(); });
    const select = h('button.gummy.ghost', h('span', { html: icon('check') }), '選取');
    select.addEventListener('click', () => { if (data && data.files.length) { sfx.tap(); setSelecting(true); } });
    const play = h('button.gummy', h('span', { html: icon('play') }), '投影片');
    play.addEventListener('click', () => { if (data && data.files.length) { sfx.boing(); openShow(null, true); } else openManage(); });
    head = h('div.page-head',
      h('div.ph-title', h('span', { html: icon('photo') }), h('b', '相簿'), h('span.ph-count.sub')),
      h('span.sp'), h('span', { html: icon('timer'), class: 'ph-ic' }), interval, h('span', { html: icon('shuffle'), class: 'ph-ic' }), shuffle, select, manage, play);

    const cancel = h('button.gummy.ghost', h('span', { html: icon('close') }), '取消');
    cancel.addEventListener('click', () => { sfx.soft(); setSelecting(false); });
    const all = h('button.gummy.ghost.sel-all', h('span', { html: icon('layers') }), h('span', '全選'));
    all.addEventListener('click', () => {
      const every = selected.size === data.files.length;
      selected.clear();
      if (!every) for (const f of data.files) selected.add(f.k);
      for (const t of grid.querySelectorAll('.ph-tile')) t.classList.toggle('sel', selected.has(data.files[t.dataset.i].k));
      sfx.tap();
      syncSelection();
    });
    const del = h('button.gummy.sel-remove', { style: { '--c': 'var(--bad)' } }, h('span', { html: icon('trash') }), '從相簿移除');
    del.addEventListener('click', async () => {
      if (await confirmRemove([...selected])) { setSelecting(false); load(true); }
    });
    selHead = h('div.page-head.sel-head.hidden', cancel, h('b.sel-count'), h('span.sp'), all, del);

    grid = h('div.ph-grid.scroll-y');
    sentinel = h('div.ph-sentinel');
    io = new IntersectionObserver((ents) => { if (ents[0].isIntersecting) more(); }, { root: grid, rootMargin: '600px' });
    io.observe(sentinel);

    // Tap opens the viewer (or toggles while selecting); press and hold starts selecting.
    let holdTimer = 0, held = null, sx = 0, sy = 0;
    grid.addEventListener('pointerdown', (e) => {
      const t = e.target.closest('.ph-tile');
      if (!t || selecting) return;
      sx = e.clientX; sy = e.clientY;
      holdTimer = setTimeout(() => { held = t; setSelecting(true); toggleTile(t); wobble(t, 0.15); }, 520);
    });
    grid.addEventListener('pointermove', (e) => { if (holdTimer && Math.hypot(e.clientX - sx, e.clientY - sy) > 10) { clearTimeout(holdTimer); holdTimer = 0; } });
    const clearHold = () => { clearTimeout(holdTimer); holdTimer = 0; };
    grid.addEventListener('pointerup', clearHold);
    grid.addEventListener('pointercancel', clearHold);
    grid.addEventListener('click', (e) => {
      const t = e.target.closest('.ph-tile');
      if (!t) return;
      if (held === t) { held = null; return; }
      if (selecting) { toggleTile(t); return; }
      squish(t, 0.15);
      sfx.pop(1.1);
      openShow(Number(t.dataset.i), false);
    });

    el.append(head, selHead, grid);
    initDrop();
    load(false);
  },
  show() { if (grid) popIn(grid); },
  hide() { if (selecting) setSelecting(false); },
};
