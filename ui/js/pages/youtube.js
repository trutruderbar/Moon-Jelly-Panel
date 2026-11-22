// The browser page: tabs of websites (YouTube, Google search, anything). Each loaded tab is a native
// WebView placed exactly over the frame card; a new tab shows the panel's own start page instead.
import { h, onLongPress } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { sheet, toast, confirmSheet } from '../ui/components.js';
import { bindTabDrag } from '../ui/tab-drag.js';
import * as bridge from '../core/bridge.js';

let frame, active = false, state = null, shownTab = 0, focusNext = false;
const ui = {};
const tabEls = new Map();

const BM_DEFAULT = [
  { n: 'Google', u: 'https://www.google.com/' },
  { n: 'YouTube', u: 'https://www.youtube.com/' },
  { n: '訂閱內容', u: 'https://www.youtube.com/feed/subscriptions' },
  { n: '媒體庫', u: 'https://www.youtube.com/feed/library' },
];
const TILE_COLORS = ['#ff6ea2', '#ff8f6b', '#ffb321', '#20c997', '#2fb3ff', '#5b8cff', '#9b6bff'];

const bookmarks = () => {
  let b = store.get('browser.bookmarks');
  if (!Array.isArray(b)) { b = BM_DEFAULT; store.set('browser.bookmarks', b); }
  // 舊版預設沒有 YouTube 捷徑：補一個在 Google 後面
  if (!b.some((x) => /youtube\.com\/?($|\?)/i.test(x.u || ''))) { b.splice(1, 0, { n: 'YouTube', u: 'https://www.youtube.com/' }); store.set('browser.bookmarks', b); }
  return b;
};
const sameUrl = (a, b) => !!a && !!b && a.replace(/\/$/, '') === b.replace(/\/$/, '');
const bookmarkIndex = (url) => bookmarks().findIndex((b) => sameUrl(b.u, url));
const isYouTube = (url) => /^https?:\/\/([a-z0-9-]+\.)*(youtube\.com|youtu\.be)(\/|$)/i.test(url || '');

function parse(url) {
  try { return url ? new URL(url) : null; } catch { return null; }
}
function hostOf(url) {
  const u = parse(url);
  return u && /^https?:$/.test(u.protocol) ? u.hostname.replace(/^www\./, '') : '';
}
function tabTitle(t) {
  if (!t) return '';
  if (t.blank) return '新分頁';
  return (t.title || '').replace(/ - YouTube$/, '').trim() || hostOf(t.url) || '載入中…';
}
const tabById = (id) => state?.tabs?.find((t) => t.id === id);

function rectOf(el) {
  let x = 0, y = 0, e = el;
  while (e && e !== document.body) { x += e.offsetLeft; y += e.offsetTop; e = e.offsetParent; }
  return { x, y, w: el.offsetWidth, h: el.offsetHeight };
}

function place() {
  if (!active || (live.overlays || 0) > 0 || document.hidden) { bridge.send('yt.hide'); return; }
  const r = rectOf(frame);
  if (r.w <= 14 || r.h <= 14) return;
  const focus = focusNext;
  focusNext = false;
  bridge.call('yt.show', { x: r.x + 3, y: r.y + 3, w: r.w - 6, h: r.h - 6, dpr: window.devicePixelRatio || 1, radius: 24, focus })
    .then(() => { if (focus) focusBlankStart(state?.tab); }).catch(() => {});
}

function focusBlankStart(id) {
  if (active && !live.overlays && !document.hidden && state?.tab === id && state?.blank) ui.startInput.focus();
}

/** "bbc.com" becomes a URL; anything else becomes a Google search. */
function toUrl(text) {
  const t = text.trim();
  if (!t) return null;
  if (/^https?:\/\//i.test(t)) return t;
  if (/\s/.test(t)) return 'https://www.google.com/search?q=' + encodeURIComponent(t);
  if (/^[a-z0-9-]+(\.[a-z0-9-]+)+(:\d+)?(\/.*)?$/i.test(t)) return 'https://' + t;
  return 'https://www.google.com/search?q=' + encodeURIComponent(t);
}

function run(cmd, args) {
  return bridge.call(cmd, args).catch((e) => { toast(e?.message || '沒有完成', 'info'); throw e; });
}
const quiet = (p) => p.catch(() => {});

function navigate(url) {
  if (!url) return;
  sfx.pop(1.1);
  quiet(run('yt.nav', { action: 'url', url, focus: true }));
}

function newTab(url) {
  if (state && state.tabs.length >= state.maxTabs) { toast(`最多 ${state.maxTabs} 個分頁，先關掉一些吧`, 'info'); return; }
  sfx.pop(1.15);
  quiet(run('yt.tabNew', url ? { url, next: true } : {}).then(() => { if (!url) focusBlankStart(state?.tab); }));
}

function closeTab(id) {
  const t = tabById(id);
  sfx.soft();
  quiet(run('yt.tabClose', { id }).then(() => {
    if (!t || !t.url) return;
    toast(`已關閉「${tabTitle(t).slice(0, 18)}」`, 'close', 3600, {
      label: '復原',
      run: () => {
        const index = (state?.closed || []).findIndex((c) => c.u === t.url);
        sfx.pop(1.1);
        quiet(run('yt.tabReopen', { index: Math.max(0, index) }));
      },
    });
  }));
}

// ---------------------------------------------------------------- tab strip

function tabIcon(t) {
  if (t.loading) return { key: 'spin', html: '<i class="tab-spin"></i>' };
  if (t.icon) return { key: `img${t.id}.${t.icon}`, html: `<img src="https://img.jellypanel/favicon?t=${t.id}&v=${t.icon}" alt="">` };
  if (t.blank) return { key: 'blank', html: icon('sparkle') };
  if (isYouTube(t.url)) return { key: 'yt', html: `<i class="yt-glyph">${icon('youtube')}</i>` };
  return { key: 'globe', html: icon('globe') };
}

function makeTab(id) {
  const grip = h('span.tab-grip', { title: '左右拖曳重新排列', 'aria-hidden': 'true' });
  const ic = h('span.tab-ic');
  const title = h('span.tab-title.ellipsis');
  const sound = h('button.tab-sound', { title: '靜音／取消靜音' });
  const close = h('button.tab-x', { html: icon('close'), title: '關閉分頁' });
  const el = h('div.br-tab', { role: 'tab', tabindex: '0', dataset: { tab: id } }, grip, ic, title, sound, close);
  const select = () => {
    sfx.tap();
    quiet(run('yt.tabSelect', { id, focus: true }).then(() => focusBlankStart(id)));
  };
  el.addEventListener('click', (e) => {
    if (e.target.closest('.tab-x, .tab-sound')) return;
    select();
  });
  el.addEventListener('keydown', e => {
    if (e.target !== el || e.altKey || e.metaKey) return;
    if (e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10')) {
      e.preventDefault();
      if (!e.repeat) tabMenu(id);
      return;
    }
    if (!e.ctrlKey && (e.key === 'Enter' || e.key === ' ')) {
      e.preventDefault();
      if (!e.repeat) select();
      return;
    }
    if (!['ArrowLeft', 'ArrowRight'].includes(e.key)) return;
    const step = e.key === 'ArrowLeft' ? -1 : 1;
    const index = state.tabs.findIndex(tab => tab.id === id);
    const neighbor = state.tabs[index + step];
    e.preventDefault();
    if (!neighbor) return;
    if (e.ctrlKey && e.shiftKey) moveTab(id, step < 0 ? neighbor.id : state.tabs[index + 2]?.id || 0);
    else if (!e.ctrlKey) tabEls.get(neighbor.id)?.focus();
  });
  close.addEventListener('click', () => closeTab(id));
  sound.addEventListener('click', () => {
    const t = tabById(id);
    if (!t) return;
    sfx.soft();
    quiet(run('yt.tabMute', { id, on: !t.muted }));
  });
  el.addEventListener('contextmenu', e => { if (!e.target.closest('button')) tabMenu(id); });
  onLongPress(el, e => { if (e.pointerType !== 'mouse' && !e.target.closest('.tab-grip, button')) tabMenu(id); });
  el._parts = { ic, title, sound, iconKey: '', soundKey: '' };
  return el;
}

function updateTab(el, t, on) {
  const p = el._parts;
  el.classList.toggle('on', on);
  el.classList.toggle('asleep', !!t.asleep);
  el.classList.toggle('audible', !!t.audible && !t.muted);
  el.classList.toggle('muted', !!t.muted);
  el.setAttribute('aria-selected', String(on));
  const ic = tabIcon(t);
  if (ic.key !== p.iconKey) {
    p.iconKey = ic.key;
    p.ic.innerHTML = ic.html;
    const img = p.ic.querySelector('img');
    if (img) img.onerror = () => { p.iconKey = ''; p.ic.innerHTML = icon('globe'); };
  }
  const title = tabTitle(t);
  if (p.title.textContent !== title) p.title.textContent = title;
  el.title = title;
  const soundKey = t.muted ? 'mute' : 'volume';
  if (soundKey !== p.soundKey) { p.soundKey = soundKey; p.sound.innerHTML = icon(soundKey); }
}

function renderTabs(s) {
  const focused = document.activeElement;
  const restoreFocus = ui.strip.contains(focused);
  const ids = new Set(s.tabs.map((t) => t.id));
  for (const [id, el] of tabEls) if (!ids.has(id)) { el.remove(); tabEls.delete(id); }
  s.tabs.forEach((t, i) => {
    let el = tabEls.get(t.id);
    if (!el) { el = makeTab(t.id); tabEls.set(t.id, el); }
    updateTab(el, t, t.id === s.tab);
    if (ui.strip.children[i] !== el) ui.strip.insertBefore(el, ui.strip.children[i] || null);
  });
  if (restoreFocus && focused.isConnected && focused !== document.activeElement) focused.focus({ preventScroll: true });
  ui.newTab.classList.toggle('full', s.tabs.length >= s.maxTabs);
  if (s.tab !== shownTab) {
    shownTab = s.tab;
    requestAnimationFrame(() => tabEls.get(s.tab)?.scrollIntoView({ inline: 'nearest', block: 'nearest', behavior: 'smooth' }));
  }
}

function moveTab(id, before) {
  const index = state?.tabs.findIndex(tab => tab.id === id) ?? -1;
  if (index < 0 || before === (state.tabs[index + 1]?.id || 0)) return;
  quiet(run('yt.tabMove', { id, before }));
}

function tabMenu(id) {
  const t = tabById(id);
  if (!t) return;
  sfx.soft();
  const many = state.tabs.length > 1;
  const items = [
    t.url ? ['copy', '複製分頁', () => quiet(run('yt.tabDuplicate', { id }))] : null,
    t.blank ? null : [t.muted ? 'volume' : 'mute', t.muted ? '取消靜音' : '靜音分頁', () => quiet(run('yt.tabMute', { id, on: !t.muted }))],
    many ? ['layers', '關閉其他分頁', () => quiet(run('yt.tabCloseOthers', { id }))] : null,
    ['close', '關閉分頁', () => closeTab(id)],
  ].filter(Boolean);
  const s = sheet({ title: tabTitle(t), body: menuGrid(items, () => s.close()) });
  s.el.style.width = 'min(560px, 92vw)';
}

// ---------------------------------------------------------------- toolbar & menu

function menuGrid(items, close) {
  return h('div.br-menu', items.map(([ic, label, fn, disabled]) => {
    const b = h('button.br-menu-item', { disabled: !!disabled }, h('span.mi-ic', { html: icon(ic) }), h('span', label));
    b.addEventListener('click', () => { close(); fn(); });
    return b;
  }));
}

function openMenu() {
  if (!state) return;
  sfx.soft();
  const t = tabById(state.tab);
  const ambient = state.ambient?.state === 'ready';
  const closed = state.closed || [];
  const items = [
    ['plus', '新分頁', () => newTab()],
    ['undo', '重新開啟分頁', () => quiet(run('yt.tabReopen', { index: 0 })), !closed.length],
    ['copy', '複製這個分頁', () => quiet(run('yt.tabDuplicate', { id: state.tab })), !t?.url],
    ['star', '書籤', () => editBookmark(bookmarkIndex(t?.url) >= 0 ? bookmarkIndex(t.url) : -1, t?.url ? { n: tabTitle(t).slice(0, 16), u: t.url } : null)],
    ambient ? ['sparkle', '環境光設定', () => quiet(run('yt.nav', { action: 'ambient' }))] : null,
    ['layers', '關閉其他分頁', () => quiet(run('yt.tabCloseOthers', { id: state.tab })), state.tabs.length < 2],
  ].filter(Boolean);
  const body = [menuGrid(items, () => s.close())];
  if (closed.length) {
    body.push(h('div.section-title', '最近關閉'));
    body.push(h('div.br-recent-list', closed.slice(0, 6).map((c, i) => {
      const row = h('button.br-recent-row', h('span.mi-ic', { html: icon(isYouTube(c.u) ? 'youtube' : 'globe') }),
        h('span.ellipsis', (c.t || '').replace(/ - YouTube$/, '') || hostOf(c.u)), h('small.ellipsis', hostOf(c.u)));
      row.addEventListener('click', () => { s.close(); sfx.pop(1.1); quiet(run('yt.tabReopen', { index: i })); });
      return row;
    })));
  }
  const s = sheet({ title: '瀏覽器', body });
  s.el.style.width = 'min(640px, 92vw)';
}

function renderOmni(s) {
  const url = s.blank ? '' : (s.url || '');
  const u = parse(url);
  const web = !!u && /^https?:$/.test(u.protocol);
  let host = '搜尋或輸入網址', rest = '';
  if (web) {
    host = u.hostname.replace(/^www\./, '');
    rest = u.pathname === '/' && !u.search ? '' : u.pathname + u.search;
    const q = /(^|\.)google\.[a-z.]+$/.test(u.hostname) && u.pathname === '/search' ? u.searchParams.get('q') : null;
    if (q) { host = 'Google'; rest = ' · ' + q; }
    else try { rest = decodeURI(rest); } catch { /* keep encoded */ }
  } else if (u) host = s.title || '設定頁';
  ui.omni.classList.toggle('no-url', !u);
  ui.omni.classList.toggle('loading', !!s.loading);
  const ic = !u ? 'search' : u.protocol === 'https:' ? 'lock' : web ? 'info' : 'sparkle';
  if (ui.omniIc.dataset.ic !== ic) { ui.omniIc.dataset.ic = ic; ui.omniIc.innerHTML = icon(ic); }
  ui.host.textContent = host;
  ui.path.textContent = rest;
  if (document.activeElement !== ui.input) ui.input.value = url;
  const mark = web ? bookmarkIndex(url) : -1;
  ui.star.disabled = !web;
  ui.star.classList.toggle('on', mark >= 0);
  ui.star.title = mark >= 0 ? '編輯書籤' : '加入書籤';
}

function startEditing() {
  ui.omni.classList.add('editing');
  if (document.activeElement !== ui.input) ui.input.value = state?.blank ? '' : (state?.url || '');
  ui.input.focus();
  ui.input.select();
}

function toggleStar() {
  const t = tabById(state?.tab);
  if (!t?.url) return;
  const i = bookmarkIndex(t.url);
  if (i >= 0) { editBookmark(i); return; }
  const bms = bookmarks();
  bms.push({ n: tabTitle(t).slice(0, 16) || hostOf(t.url), u: t.url });
  store.set('browser.bookmarks', bms);
  sfx.success();
  renderOmni(state);
  renderStart();
  toast('已加入書籤', 'star', 2600, { label: '編輯', run: () => editBookmark(bookmarks().length - 1) });
}

/** 編輯/刪除書籤；i = -1 新增（preset 預先填好名稱與網址）。 */
function editBookmark(i, preset) {
  sfx.soft();
  const bms = bookmarks();
  const cur = i >= 0 ? bms[i] : (preset || { n: '', u: 'https://' });
  const name = h('input.field', { value: cur.n, maxlength: 16, placeholder: '名稱' });
  const url = h('input.field', { value: cur.u, placeholder: 'https://…' });
  const del = i >= 0 ? h('button.gummy.ghost', h('span', { html: icon('trash') }), '刪除') : null;
  const save = h('button.gummy', h('span', { html: icon('check') }), '儲存');
  const s = sheet({
    title: i >= 0 ? '編輯書籤' : '新增書籤',
    body: [h('div.bm-form', name, url), h('div.row', { style: { justifyContent: 'flex-end' } }, del, save)],
  });
  s.el.style.width = 'min(520px, 92vw)';
  const changed = () => { if (state) renderOmni(state); renderStart(); };
  if (del) del.addEventListener('click', async () => {
    if (!(await confirmSheet({ title: `刪除「${cur.n}」？`, ok: '刪除', danger: true }))) return;
    bms.splice(i, 1);
    store.set('browser.bookmarks', bms);
    s.close();
    changed();
  });
  save.addEventListener('click', () => {
    const n = name.value.trim(), u = toUrl(url.value) || '';
    if (!n || !/^https?:\/\//i.test(u)) { toast('名稱和網址都要填', 'info'); return; }
    if (i >= 0) bms[i] = { n, u };
    else bms.push({ n, u });
    store.set('browser.bookmarks', bms);
    s.close();
    changed();
    sfx.success();
  });
}

// ---------------------------------------------------------------- start page (new tab)

function tileIcon(b) {
  if (isYouTube(b.u)) return h('span.tile-ic', { style: { '--c': '#ff4e45' }, html: icon('youtube') });
  const host = hostOf(b.u);
  let hash = 0;
  for (const ch of host) hash = (hash * 31 + ch.charCodeAt(0)) >>> 0;
  const letter = [...(b.n || host || '?').trim()][0] || '?';
  return h('span.tile-ic', { style: { '--c': TILE_COLORS[hash % TILE_COLORS.length] } }, letter.toUpperCase());
}

function renderStart() {
  if (!ui.tiles) return;
  ui.tiles.replaceChildren(
    ...bookmarks().map((b, i) => {
      const tile = h('button.start-tile', { title: b.u }, tileIcon(b), h('span.tile-name.ellipsis', b.n));
      tile.addEventListener('click', () => navigate(b.u));
      onLongPress(tile, () => editBookmark(i));
      return tile;
    }),
    (() => {
      const add = h('button.start-tile.add', h('span.tile-ic', { html: icon('plus') }), h('span.tile-name', '新增'));
      add.addEventListener('click', () => editBookmark(-1));
      return add;
    })());
  const closed = (state?.closed || []).slice(0, 5);
  ui.recent.replaceChildren(...(closed.length ? [h('span.label', '最近關閉')] : []), ...closed.map((c, i) => {
    const chip = h('button.chip', h('span', { html: icon(isYouTube(c.u) ? 'youtube' : 'undo') }),
      h('span.ellipsis', { style: { maxWidth: '220px' } }, (c.t || '').replace(/ - YouTube$/, '') || hostOf(c.u)));
    chip.addEventListener('click', () => { sfx.pop(1.1); quiet(run('yt.tabReopen', { index: i })); });
    return chip;
  }));
}

function buildStart() {
  ui.startInput = h('input.start-input', {
    type: 'text', placeholder: '搜尋 Google 或輸入網址',
    autocomplete: 'off', autocapitalize: 'off', spellcheck: 'false', enterkeyhint: 'go',
  });
  const go = h('button.start-go', { html: icon('forward'), title: '前往' });
  const submit = () => { const url = toUrl(ui.startInput.value); if (url) { ui.startInput.value = ''; ui.startInput.blur(); navigate(url); } };
  ui.startInput.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && !e.isComposing && e.keyCode !== 229) { e.preventDefault(); submit(); }
  });
  go.addEventListener('click', submit);
  ui.tiles = h('div.start-tiles');
  ui.recent = h('div.start-recent');
  return h('div.br-start',
    h('div.start-blob', { html: icon('globe') }),
    h('label.start-search', h('span.start-ic', { html: icon('search') }), ui.startInput, go),
    ui.tiles, ui.recent);
}

// ---------------------------------------------------------------- render

let startKey = '';
function render(s) {
  if (!s || !Array.isArray(s.tabs)) return;
  state = s;
  renderTabs(s);
  ui.back.disabled = !s.canBack;
  ui.fwd.disabled = !s.canForward;
  ui.reload.disabled = !!s.blank;
  const reloadIc = s.loading ? 'close' : 'refresh';
  if (ui.reload.dataset.ic !== reloadIc) { ui.reload.dataset.ic = reloadIc; ui.reload.innerHTML = icon(reloadIc); ui.reload.title = s.loading ? '停止載入' : '重新整理'; }
  renderOmni(s);
  ui.keys.disabled = !!s.blank;
  ui.keys.classList.toggle('on', !!s.keyboard);
  ui.keys.setAttribute('aria-pressed', String(!!s.keyboard));
  ui.keys.title = s.keyboard ? '網頁鍵盤已啟用（Esc 回工具列）' : '鍵盤焦點移到網頁（F6）';
  frame.classList.toggle('blank', !!s.blank);
  frame.classList.toggle('loaded', !s.loading);
  const key = s.blank ? s.tab + '|' + (s.closed || []).map((c) => c.u).join(' ') : '';
  if (key && key !== startKey) renderStart();
  startKey = key;
}

export default {
  mount(el) {
    el.classList.add('youtube-page');
    const mk = (name, ic, title, fn) => {
      const b = h('button.jbtn', { html: icon(ic), title });
      b.addEventListener('click', () => { sfx.tap(); fn(); });
      ui[name] = b;
      return b;
    };
    const nav = (action) => quiet(run('yt.nav', { action }));

    ui.newTab = h('button.br-new', { html: icon('plus'), title: '新分頁' });
    ui.strip = h('div.br-strip', { role: 'tablist' }, ui.newTab); // + follows the last tab and sticks to the edge when tabs overflow
    bindTabDrag(ui.strip, moveTab);
    ui.newTab.addEventListener('click', () => newTab());

    mk('back', 'back', '上一頁', () => nav('back'));
    mk('fwd', 'forward', '下一頁', () => nav('forward'));
    mk('reload', 'refresh', '重新整理', () => nav(state?.loading ? 'stop' : 'reload'));
    mk('kb', 'keyboard', '觸控鍵盤', () => bridge.send('sys.touchkb'));
    mk('keys', 'command', '鍵盤焦點移到網頁', () => quiet(run('yt.keyboard', { on: !state?.keyboard })));
    mk('menu', 'more', '更多', openMenu);

    ui.omniIc = h('span.omni-ic');
    ui.host = h('b.omni-host');
    ui.path = h('span.omni-path');
    const view = h('button.omni-view', ui.omniIc, h('span.omni-text', ui.host, ui.path));
    view.addEventListener('click', startEditing);
    ui.input = h('input.omni-input', {
      type: 'text', placeholder: '搜尋 Google 或輸入網址',
      autocomplete: 'off', autocapitalize: 'off', spellcheck: 'false', enterkeyhint: 'go',
    });
    ui.input.addEventListener('keydown', (e) => {
      if (e.isComposing || e.keyCode === 229) return;
      if (e.key === 'Enter') { e.preventDefault(); const url = toUrl(ui.input.value); if (url) { ui.input.blur(); navigate(url); } }
      else if (e.key === 'Escape') { e.preventDefault(); ui.input.blur(); view.focus(); }
    });
    ui.input.addEventListener('blur', () => { ui.omni.classList.remove('editing'); if (state) renderOmni(state); });
    const clear = h('button.omni-clear', { html: icon('close'), title: '清除' });
    clear.addEventListener('pointerdown', (e) => e.preventDefault()); // keep the field focused
    clear.addEventListener('click', () => { ui.input.value = ''; ui.input.focus(); });
    ui.star = h('button.omni-star', { html: icon('star'), title: '加入書籤' });
    ui.star.addEventListener('click', toggleStar);
    ui.omni = h('div.br-omni', view, ui.input, clear, ui.star);

    frame = h('div.card.yt-frame', h('div.yt-loading', h('div.yt-blob')), buildStart());
    el.append(
      h('div.br-tabs', ui.strip),
      h('div.br-bar', h('div.br-group', ui.back, ui.fwd, ui.reload), ui.omni, h('div.br-group', ui.kb, ui.keys, ui.menu)),
      frame);
    renderStart();

    new ResizeObserver(() => { if (active) place(); }).observe(frame);
    live.on('overlay', () => { if (active) place(); });
    live.on('win', () => { if (active) setTimeout(place, 80); });
    live.on('yt', render);
    live.on('browserFocus', target => {
      if (!active) return;
      if (target === 'address') startEditing();
      else ui.keys.focus({ preventScroll: true });
    });
    document.addEventListener('keydown', e => {
      if (!active || live.overlays || e.defaultPrevented || e.isComposing || e.keyCode === 229 || e.altKey || e.metaKey || e.shiftKey) return;
      if (e.ctrlKey && e.key.toLowerCase() === 'l') { e.preventDefault(); startEditing(); }
      else if (!e.ctrlKey && e.key === 'F6') {
        e.preventDefault();
        if (state?.blank) ui.startInput.focus();
        else quiet(run('yt.keyboard', { on: true }));
      }
    });
    store.on('browser.bookmarks', () => { if (state) renderOmni(state); renderStart(); });
  },
  show(options) {
    active = true;
    focusNext = !!options?.focus;
    place();
  },
  reselect(options) {
    focusNext = !!options?.focus;
    place();
  },
  hide() {
    active = false;
    focusNext = false;
    bridge.send('yt.hide');
  },
};
