// Idle standby screen: big clock over the photo library (or drifting jelly light).
import { h, pad2, WEEK, fmtTime } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import * as bridge from '../core/bridge.js';
import { currentPage } from '../core/router.js';
import { createSlideshow } from './slideshow.js';
import { albumList } from './album.js';
import { artUrl } from '../core/art.js';
import { WMO } from '../ui/weather.js';

let lastActivity = performance.now();
let overlay = null;

export function initStandby() {
  const bump = () => { lastActivity = performance.now(); };
  for (const ev of ['pointerdown', 'pointermove', 'wheel', 'keydown']) document.addEventListener(ev, bump, { passive: true, capture: true });
  live.on('activity', bump);
  setInterval(() => {
    const min = store.get('standby.min');
    if (!min || overlay || document.hidden) return;
    if (live.gameOn) return; // 遊戲模式時不休眠待機
    if (performance.now() - lastActivity < min * 60000) return;
    const s = live.session();
    if (currentPage() === 'youtube' && s && s.status === 'playing' && s.app === 'YouTube') return;
    if (currentPage() === 'play' && live.gameActive) return;
    showStandby();
  }, 10000);
}

export async function showStandby() {
  if (overlay) return;
  const bg = h('div.sb-bg');
  const time = h('div.sb-time.num');
  const date = h('div.sb-date');
  const np = h('div.sb-np');
  const stats = h('div.sb-stats');
  const fc = h('div.sb-fc');
  const el = h('div.standby', bg, h('div.sb-shade'), h('div.sb-main', time, date, fc), h('div.sb-foot', np, stats));
  overlay = el;
  live.overlays = (live.overlays || 0) + 1;
  live.emit('overlay', live.overlays);
  document.getElementById('overlays').appendChild(el);
  el.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 900, easing: 'ease' });
  bridge.pauseFeeds(false);

  const night = () => { const hr = new Date().getHours(); return hr >= 22 || hr < 6; };
  const tick = () => {
    const d = new Date();
    time.innerHTML = `${pad2(d.getHours())}<span class="colon">:</span>${pad2(d.getMinutes())}`;
    date.textContent = `${d.getMonth() + 1} 月 ${d.getDate()} 日　星期${WEEK[d.getDay()]}`;
    el.classList.toggle('dim', store.get('standby.dim') && night());
    // F4：未來 3 天預報
    const wx = store.get('weather.cache');
    if (wx && wx.days && wx.days.length) {
      fc.replaceChildren(...wx.days.map((d, i) => {
        const dt = new Date(Date.now() + (i + 1) * 86400000);
        return h('div.sb-fc-day', h('span', `${WEEK[dt.getDay()]}`), h('span', WMO(d.c)), h('span.num', `${d.hi}°/${d.lo}°`));
      }));
      fc.style.display = '';
    } else fc.style.display = 'none';
    const s = live.session();
    if (s && (s.status === 'playing' || s.status === 'paused')) {
      const url = artUrl(s.art);
      np.innerHTML = '';
      np.append(
        url ? h('div.sb-art', { style: { backgroundImage: `url("${url}")` } }) : h('div.sb-art.noart', { html: icon('music') }),
        h('div.grow', h('div.sb-np-t.ellipsis', s.title || ''), h('div.sb-np-a.ellipsis', `${s.artist || ''}${s.dur ? '　' + fmtTime(live.position(s)) + ' / ' + fmtTime(s.dur) : ''}`)),
      );
      const btn = h('button.sb-btn', { html: icon(s.status === 'playing' ? 'pause' : 'play') });
      btn.addEventListener('click', (e) => { e.stopPropagation(); bridge.call('media.cmd', { action: 'toggle', id: s.id }).catch(() => {}); sfx.tap(); });
      np.append(btn);
      np.style.display = '';
    } else np.style.display = 'none';
    const st = live.stats;
    if (st) {
      const g = st.gpu && st.gpu[0];
      stats.innerHTML = `<span>${icon('cpu')}${Math.round(st.cpu ? st.cpu.total : 0)}%</span>` + (g ? `<span>${icon('gpu')}${g.util || 0}%　${g.temp ?? '–'}°C</span>` : '');
    }
  };
  tick();
  const timer = setInterval(tick, 1000);

  let show = null;
  if (store.get('standby.style') === 'photos') {
    const ph = await albumList();
    if (overlay === el && ph && ph.files && ph.files.length) {
      show = createSlideshow(bg, { files: ph.files, interval: store.get('photos.interval'), shuffle: true, fit: 'cover' });
      show.start();
    }
  }
  if (!show) bg.classList.add('sb-jelly');

  const close = () => {
    if (overlay !== el) return;
    overlay = null;
    clearInterval(timer);
    lastActivity = performance.now();
    sfx.soft();
    const a = el.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'scale(1.04)' }], { duration: 380, easing: 'ease-in' });
    a.onfinish = () => {
      if (show) show.destroy();
      el.remove();
      live.overlays = Math.max(0, (live.overlays || 1) - 1);
      live.emit('overlay', live.overlays);
    };
  };
  el.addEventListener('click', close);
}
