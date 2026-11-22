import * as bridge from './core/bridge.js';
import { store } from './core/store.js';
import { live, initLive } from './core/live.js';
import { initJelly, setIntensity } from './core/spring.js';
import { configureSound, sfx } from './core/sound.js';
import { register, go } from './core/router.js';
import { icon } from './core/icons.js';
import { h, cssVar, setFpsCap } from './core/util.js';
import { focusDock, initDock } from './ui/dock.js';
import { initBackground } from './ui/background.js';
import { initStandby } from './fx/standby.js';
import { appForSession } from './core/art.js';
import { rememberMediaApp } from './core/actions.js';
import { toast } from './ui/components.js';
import { flushAll } from './core/persistence.js';

bridge.on('app.flush', async ({ id }) => {
  document.documentElement.inert = true;
  try { await flushAll(); bridge.send('app.flushDone', { id, ok: true }); }
  catch (error) {
    document.documentElement.inert = false;
    bridge.send('app.flushDone', { id, ok: false, error: error.message || String(error) });
  }
});
bridge.on('app.flushCanceled', () => { document.documentElement.inert = false; });

register('home', () => import('./pages/home.js'));
register('monitor', () => import('./pages/monitor.js'));
register('media', () => import('./pages/media.js'));
register('youtube', () => import('./pages/youtube.js'));
register('photos', () => import('./pages/photos.js'));
register('draw', () => import('./pages/draw.js'));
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
  initDock({ onSettings: () => import('./pages/settings.js').then((m) => m.openSettings()) });
  bridge.on('win.keyboard', target => {
    live.emit('activity');
    if (live.overlays) {
      const overlay = document.querySelector('#overlays > :last-child');
      (overlay?.querySelector('[role="dialog"] button') || overlay)?.focus();
    } else if (target === 'dock') focusDock();
    else live.emit('browserFocus', target);
  });
  await initLive(init);
  live.on('pageerror', () => toast('頁面載入失敗，請再試一次', 'xCircle'));
  initStandby();
  initIdleGovernor();
  go('home');

  for (const k of ['theme', 'accent', 'motion', 'calm', 'sound', 'soundVol']) store.on(k, applyTheme);
  bridge.on('ocr', (d) => {
    if (!d) return;
    if (d.ok) { sfx.success(); toast('已擷取 ' + (d.n || 0) + ' 個字到剪貼簿', 'check'); }
    else if (d.msg) toast(d.msg, 'xCircle');
  });
  bridge.send('game.auto', { on: store.get('game.auto') ?? true }); // F1 自動遊戲模式開關（預設開）
  // C2/F8 系統警報：GPU 溫度、記憶體、系統碟空間超過門檻就提醒（10 分鐘冷卻，store 可調，0 = 關）。
  const alertAt = {};
  const alerted = (key, ms) => {
    const now = Date.now();
    if (now - (alertAt[key] || 0) < ms) return false;
    alertAt[key] = now;
    return true;
  };
  live.on('stats', (s) => {
    if (!s) return;
    const g = s.gpu && s.gpu[0];
    const gpuTh = Number(store.get('alert.gpuTemp') ?? 85);
    if (gpuTh > 0 && g && g.temp >= gpuTh && alerted('gpu', 600000)) toast(`GPU 溫度 ${g.temp}°C 偏高（門檻 ${gpuTh}°C）`, 'thermo');
    const memTh = Number(store.get('alert.mem') ?? 90);
    if (memTh > 0 && s.mem && s.mem.pct >= memTh && alerted('mem', 600000)) toast(`記憶體使用 ${Math.round(s.mem.pct)}% 偏高`, 'memory');
    const diskTh = Number(store.get('alert.diskGB') ?? 10);
    if (diskTh > 0 && s.disks) {
      for (const d of s.disks) {
        for (const v of (d.volumes || [])) {
          const freeGB = (v.free || 0) / 1073741824;
          if (freeGB < diskTh && alerted('disk' + v.letter, 600000)) toast(`磁碟 ${v.letter} 只剩 ${freeGB.toFixed(1)} GB`, 'disk');
        }
      }
    }
  });
  // Learn which apps this PC plays media with, so the music launchers follow real use instead of a fixed list.
  live.on('media', (m) => {
    for (const s of m.sessions || []) if (s.status === 'playing') { const a = appForSession(s); if (a) rememberMediaApp(a.id); }
  });
  document.addEventListener('visibilitychange', () => bridge.pauseFeeds(document.hidden));
  document.addEventListener('contextmenu', (e) => e.preventDefault());
  document.addEventListener('keydown', (e) => {
    if (e.defaultPrevented || e.isComposing || e.keyCode === 229) return;
    if (e.key === 'F11') { e.preventDefault(); setMode(live.win && live.win.mode === 'window' ? 'fullscreen' : 'window'); }
    if (e.key === 'Escape' && !live.overlays && !e.ctrlKey && !e.altKey && !e.metaKey &&
        !e.target.closest('input, textarea, select, [contenteditable], .game-stage')) {
      e.preventDefault();
      if (e.target.closest('#dock')) bridge.send('win.keyboardRelease');
      else focusDock();
    }
  });
  window.addEventListener('error', (e) => bridge.send('app.log', { msg: `${e.message} @ ${e.filename}:${e.lineno}` }));
  window.addEventListener('unhandledrejection', (e) => bridge.send('app.log', { msg: 'rejection: ' + ((e.reason && e.reason.stack) || e.reason) }));
  void sfx;
}

boot();
