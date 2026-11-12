// YouTube lives in a second native WebView placed exactly over the frame card.
import { h } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { sfx } from '../core/sound.js';
import * as bridge from '../core/bridge.js';

let frame, btns = {}, active = false, timer = 0, loading;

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
    loading = h('div.yt-loading', h('div.yt-blob'), h('span', 'YouTube'));
    frame = h('div.card.yt-frame', loading);
    el.append(
      h('div.page-head.yt-bar',
        mk('back', 'back', '上一頁', () => nav('back')),
        mk('forward', 'forward', '下一頁', () => nav('forward')),
        mk('reload', 'refresh', '重新整理', () => nav('reload')),
        mk('home', 'home', 'YouTube 首頁', () => nav('home')),
        h('div.yt-quick',
          h('button.chip', { onclick: () => nav('url', 'https://m.youtube.com/feed/subscriptions') }, h('span', { html: icon('star') }), '訂閱內容'),
          h('button.chip', { onclick: () => nav('url', 'https://m.youtube.com/feed/library') }, h('span', { html: icon('list') }), '媒體庫')),
        h('span.sp'),
        h('div.yt-title.ellipsis'),
        mk('kb', 'keyboard', '觸控鍵盤', () => bridge.send('sys.touchkb'))),
      frame);
    new ResizeObserver(() => { if (active) place(); }).observe(frame);
    live.on('overlay', () => { if (active) place(); });
    live.on('win', () => { if (active) setTimeout(place, 80); });
    live.on('yt', (s) => {
      btns.back.disabled = !s.canBack;
      btns.forward.disabled = !s.canForward;
      el.querySelector('.yt-title').textContent = (s.title || '').replace(/ - YouTube$/, '');
      frame.classList.toggle('loaded', true);
      btns.reload.classList.toggle('spinning', !!s.loading);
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
