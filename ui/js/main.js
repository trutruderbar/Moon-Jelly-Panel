import * as bridge from './core/bridge.js';
import { store } from './core/store.js';
import { live, initLive } from './core/live.js';
import { initJelly, setIntensity } from './core/spring.js';
import { configureSound, sfx } from './core/sound.js';
import { register, go } from './core/router.js';
import { icon } from './core/icons.js';
import { h, cssVar, setFpsCap } from './core/util.js';
import { initDock } from './ui/dock.js';
import { initBackground } from './ui/background.js';
import { initStandby } from './fx/standby.js';
import { appForSession } from './core/art.js';
import { rememberMediaApp } from './core/actions.js';
import { toast } from './ui/components.js';

register('home', () => import('./pages/home.js'));
register('monitor', () => import('./pages/monitor.js'));
register('media', () => import('./pages/media.js'));
register('youtube', () => import('./pages/youtube.js'));
register('photos', () => import('./pages/photos.js'));
register('draw', () => import('./pages/draw.js'));
register('sound', () => import('./pages/sound.js'));
register('tools', () => import('./pages/tools.js'));
register('control', () => import('./pages/control.js'));
register('deck', () => import('./pages/deck.js'));
register('play', () => import('./pages/play.js'));

export const ACCENTS = [
  { id: 'strawberry', a: '#ff6ea2', b: '#ff9d6c' },
  { id: 'grape', a: '#9b6bff', b: '#ff7bd5' },
  { id: 'soda', a: '#2fb3ff', b: '#3ddbb4' },
  { id: 'lemon', a: '#ffb321', b: '#ff7a59' },
  { id: 'mint', a: '#20c997', b: '#7bd88f' },
  { id: 'berry', a: '#ff4f6d', b: '#b06bff' },
];

export function applyTheme() {
  const root = document.documentElement;
  root.dataset.theme = store.get('theme');
  const acc = ACCENTS.find((a) => a.id === store.get('accent'));
  if (acc) { root.style.setProperty('--accent', acc.a); root.style.setProperty('--accent-2', acc.b); }
  else { root.style.removeProperty('--accent'); root.style.removeProperty('--accent-2'); }
  root.classList.toggle('calm', !!store.get('calm'));
  setIntensity(store.get('calm') ? 0.35 : store.get('motion'));
  configureSound(store.get('sound'), store.get('soundVol'));
  bridge.send('win.bg', { color: cssVar('--win-bg') });
  live.emit('theme');
}

function initChrome() {
  const tb = document.getElementById('titlebar');
  const maxBtn = h('button.wbtn', { title: '最大化', html: icon('maximize') });
  tb.append(
    h('div.drag', { html: '<svg width="18" height="18" viewBox="0 0 24 24"><path d="M3 18C2.5 9 7 4 12 4s9.5 5 9 14c0 2-4 3-9 3s-9-1-9-3z" fill="var(--accent)"/><circle cx="9" cy="13" r="1.4" fill="#4a2840"/><circle cx="15" cy="13" r="1.4" fill="#4a2840"/></svg><span>Jelly Panel</span>' }),
    h('button.wbtn', { title: '最小化', html: icon('minimize'), onclick: () => bridge.send('win.min') }),
    maxBtn,
    h('button.wbtn', { title: '全螢幕', html: icon('expand'), onclick: () => setMode('fullscreen') }),
    h('button.wbtn.close', { title: '關閉', html: icon('close'), onclick: () => bridge.send('app.quit') }),
  );
  maxBtn.addEventListener('click', async () => {
    try { live.win = await bridge.call('win.max'); live.emit('win', live.win); } catch { /* ignore */ }
  });
  for (const e of document.querySelectorAll('#edges [data-e]')) {
    e.addEventListener('pointerdown', (ev) => { ev.preventDefault(); bridge.send('win.resize', { edge: e.dataset.e }); });
  }
  const sync = (w) => {
    if (!w) return;
    document.documentElement.classList.toggle('windowed', w.mode === 'window');
    maxBtn.innerHTML = icon(w.max ? 'restore' : 'maximize');
    document.getElementById('edges').style.display = w.mode === 'window' && !w.max ? '' : 'none';
  };
  sync(live.win);
  live.on('win', sync);
}

export async function setMode(mode) {
  try { live.win = await bridge.call('win.mode', { mode }); live.emit('win', live.win); } catch { /* ignore */ }
}

/** A focused text field needs keyboard focus even though the panel normally never takes it. */
function initFocusBridge() {
  const isText = (el) => el && ((el.tagName === 'INPUT' && !['range', 'checkbox', 'button', 'color'].includes(el.type)) || el.tagName === 'TEXTAREA' || el.isContentEditable);
  let on = false, t = 0;
  document.addEventListener('focusin', (e) => {
    if (!isText(e.target)) return;
    clearTimeout(t);
    if (!on) { on = true; bridge.send('win.input', { on: true }); }
  });
  document.addEventListener('focusout', (e) => {
    if (!isText(e.target)) return;
    t = setTimeout(() => {
      if (on && !isText(document.activeElement)) { on = false; bridge.send('win.input', { on: false }); }
    }, 200);
  });
}

/** When nobody touches the panel for a while, ambient motion slows down so it stays light while you game. */
function initIdleGovernor() {
  const root = document.documentElement;
  let timer = 0;
  const wake = () => {
    if (root.classList.contains('idle')) { root.classList.remove('idle'); setFpsCap(60); }
    clearTimeout(timer);
    timer = setTimeout(() => { root.classList.add('idle'); setFpsCap(30); }, 20000);
  };
  for (const ev of ['pointerdown', 'pointermove', 'wheel', 'keydown']) document.addEventListener(ev, wake, { passive: true, capture: true });
  live.on('activity', wake);
  wake();
}

async function boot() {
  let init = { settings: {}, win: null };
  try { init = await bridge.call('app.init'); } catch { /* running outside the host */ }
  store.init(init.settings);
  live.win = init.win;
  applyTheme();
  initBackground();
  initJelly();
  initChrome();
  initFocusBridge();
  await initLive(init);
  initDock({ onSettings: () => import('./pages/settings.js').then((m) => m.openSettings()) });
  initStandby();
  initIdleGovernor();
  go('home');

  for (const k of ['theme', 'accent', 'motion', 'calm', 'sound', 'soundVol']) store.on(k, applyTheme);
  // C2 系統警報：GPU 溫度超過門檻（alert.gpuTemp，0 = 關）就提醒一次，10 分鐘內不重複。
  let alertAt = 0;
  live.on('stats', (s) => {
    const th = Number(store.get('alert.gpuTemp') ?? 85);
    const g = s && s.gpu && s.gpu[0];
    if (th > 0 && g && g.temp >= th && Date.now() - alertAt > 600000) {
      alertAt = Date.now();
      sfx.fail();
      toast(`GPU 溫度 ${g.temp}°C 偏高（門檻 ${th}°C）`, 'thermo');
    }
  });
  // Learn which apps this PC plays media with, so the music launchers follow real use instead of a fixed list.
  live.on('media', (m) => {
    for (const s of m.sessions || []) if (s.status === 'playing') { const a = appForSession(s); if (a) rememberMediaApp(a.id); }
  });
  document.addEventListener('visibilitychange', () => bridge.pauseFeeds(document.hidden));
  document.addEventListener('contextmenu', (e) => e.preventDefault());
  document.addEventListener('keydown', (e) => {
    if (e.key === 'F11') { e.preventDefault(); setMode(live.win && live.win.mode === 'window' ? 'fullscreen' : 'window'); }
  });
  window.addEventListener('error', (e) => bridge.send('app.log', { msg: `${e.message} @ ${e.filename}:${e.lineno}` }));
  window.addEventListener('unhandledrejection', (e) => bridge.send('app.log', { msg: 'rejection: ' + ((e.reason && e.reason.stack) || e.reason) }));
  void sfx;
}

boot();
