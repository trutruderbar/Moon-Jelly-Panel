// The browser page: YouTube, Google search and any website live in a second native WebView
// placed exactly over the frame card.
import { h, onLongPress } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { sheet, toast, confirmSheet } from '../ui/components.js';
import * as bridge from '../core/bridge.js';

let frame, btns = {}, active = false, timer = 0, loading, urlInput, quick;
let keyboardMode = false;
const BM_DEFAULT = [
  { n: 'Google', u: 'https://www.google.com/' },
  { n: 'YouTube', u: 'https://www.youtube.com/' },
  { n: '訂閱內容', u: 'https://www.youtube.com/feed/subscriptions' },
  { n: '媒體庫', u: 'https://www.youtube.com/feed/library' },
];
const bookmarks = () => {
  let b = store.get('browser.bookmarks');
  if (!Array.isArray(b)) { b = BM_DEFAULT; store.set('browser.bookmarks', b); }
  // 舊版預設沒有 YouTube 捷徑：補一個在 Google 後面
  if (!b.some((x) => /youtube\.com\/?($|\?)/i.test(x.u || ''))) { b.splice(1, 0, { n: 'YouTube', u: 'https://www.youtube.com/' }); store.set('browser.bookmarks', b); }
  return b;
};

function rectOf(el) {
  let x = 0, y = 0, e = el;
  while (e && e !== document.body) { x += e.offsetLeft; y += e.offsetTop; e = e.offsetParent; }
  return { x, y, w: el.offsetWidth, h: el.offsetHeight };
}

function place() {
  if (!active || (live.overlays || 0) > 0 || document.hidden) { bridge.send('yt.hide'); return; }
  const r = rectOf(frame);
  bridge.call('yt.show', { x: r.x + 3, y: r.y + 3, w: r.w - 6, h: r.h - 6, dpr: window.devicePixelRatio || 1, radius: 24 }).catch(() => {});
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

function navigate(url) {
  if (!url) return;
  sfx.pop(1.1);
  bridge.call('yt.nav', { action: 'url', url }).catch(() => {});
}

function go() {
  const url = toUrl(urlInput.value);
  if (url) {
    navigate(url);
    urlInput.blur();
  }
}

export default {
  mount(el) {
    el.classList.add('youtube-page');
    const mk = (name, ic, title, fn) => {
      const b = h('button.jbtn', { html: icon(ic), title });
      b.addEventListener('click', () => { sfx.tap(); fn(); });
      btns[name] = b;
      return b;
    };
    const nav = (action, url) => bridge.call('yt.nav', { action, url }).catch(() => {});

    urlInput = h('input.yt-url', {
      type: 'text', placeholder: '搜尋 Google 或輸入網址',
      autocomplete: 'off', autocapitalize: 'off', spellcheck: 'false', enterkeyhint: 'go',
    });
    urlInput.addEventListener('keydown', (e) => {
      if (e.key !== 'Enter') return;
      e.preventDefault();
      go();
    });
    urlInput.addEventListener('focus', () => urlInput.select());

    loading = h('div.yt-loading', h('div.yt-blob'), h('span', '瀏覽器'));
    frame = h('div.card.yt-frame', loading);
    quick = h('div.yt-quick');
    renderBookmarks();
    el.append(
      h('div.page-head.yt-bar',
        mk('back', 'back', '上一頁', () => nav('back')),
        mk('forward', 'forward', '下一頁', () => nav('forward')),
        mk('reload', 'refresh', '重新整理', () => nav('reload')),
        mk('home', 'home', 'YouTube 首頁', () => nav('home')),
        urlInput,
        mk('go', 'search', '前往', go),
        quick,
        h('span.sp'),
        h('div.yt-title.ellipsis'),
        mk('keys', 'command', '啟用影片快捷鍵（Esc 離開）', () => bridge.call('yt.keyboard', { on: !keyboardMode }).catch(() => {})),
        mk('ambient', 'sparkle', '環境光設定', () => nav('ambient')),
        mk('kb', 'keyboard', '觸控鍵盤', () => bridge.send('sys.touchkb'))),
      frame);
    btns.ambient.disabled = true;

    function renderBookmarks() {
      const bms = bookmarks();
      quick.replaceChildren(
        ...bms.map((b, i) => {
          const c = h('button.chip', h('span', { html: icon(b.u.includes('youtube') ? 'youtube' : 'globe') }), b.n);
          c.addEventListener('click', () => { urlInput.value = ''; nav('url', b.u); });
          onLongPress(c, () => editBookmark(i));
          return c;
        }),
        h('button.chip.bm-add', { title: '新增書籤', html: icon('plus') }));
      const add = quick.querySelector('.bm-add');
      add.addEventListener('click', () => editBookmark(-1));
    }

    /** 長按書籤編輯/刪除；按「新增」則 i = -1。 */
    function editBookmark(i) {
      sfx.soft();
      const bms = bookmarks();
      const cur = i >= 0 ? bms[i] : { n: '', u: 'https://' };
      const name = h('input.field', { value: cur.n, maxlength: 16, placeholder: '名稱' });
      const url = h('input.field', { value: cur.u, placeholder: 'https://…' });
      const del = i >= 0 ? h('button.gummy.ghost', h('span', { html: icon('trash') }), '刪除') : null;
      const save = h('button.gummy', h('span', { html: icon('check') }), '儲存');
      const s = sheet({
        title: i >= 0 ? '編輯書籤' : '新增書籤',
        body: [name, url, h('div.row', { style: { justifyContent: 'flex-end' } }, del, save)],
      });
      s.el.style.width = 'min(480px, 92vw)';
      if (del) del.addEventListener('click', async () => {
        if (!(await confirmSheet({ title: `刪除「${cur.n}」？`, ok: '刪除', danger: true }))) return;
        bms.splice(i, 1);
        store.set('browser.bookmarks', bms);
        s.close();
        renderBookmarks();
      });
      save.addEventListener('click', () => {
        const n = name.value.trim(), u = url.value.trim();
        if (!n || !/^https?:\/\//i.test(u)) { toast('名稱和網址要填好（網址要 http 開頭）', 'info'); return; }
        if (i >= 0) bms[i] = { n, u };
        else bms.push({ n, u });
        store.set('browser.bookmarks', bms);
        s.close();
        renderBookmarks();
        sfx.success();
      });
    }
    new ResizeObserver(() => { if (active) place(); }).observe(frame);
    live.on('overlay', () => { if (active) place(); });
    live.on('win', () => { if (active) setTimeout(place, 80); });
    live.on('yt', (s) => {
      btns.back.disabled = !s.canBack;
      btns.forward.disabled = !s.canForward;
      if (document.activeElement !== urlInput && s.url && !s.url.startsWith('data:')) urlInput.value = s.url;
      el.querySelector('.yt-title').textContent = (s.title || '').replace(/ - YouTube$/, '');
      frame.classList.toggle('loaded', true);
      btns.reload.classList.toggle('spinning', !!s.loading);
      keyboardMode = !!s.keyboard;
      btns.keys.setAttribute('aria-pressed', String(keyboardMode));
      btns.keys.classList.toggle('on', keyboardMode);
      btns.keys.title = keyboardMode ? '影片快捷鍵已啟用（Esc 離開）' : '啟用影片快捷鍵（Esc 離開）';
      btns.ambient.disabled = s.ambient?.state !== 'ready';
      btns.ambient.title = s.ambient?.state === 'ready' ? `環境光設定 · ${s.ambient.version} · 已套用 ${s.ambient.settings} 項設定` : s.ambient?.error || '尚未安裝 Ambient light';
    });
  },
  show() {
    active = true;
    clearTimeout(timer);
    timer = setTimeout(place, 480);
  },
  hide() {
    active = false;
    clearTimeout(timer);
    bridge.send('yt.hide');
  },
};
