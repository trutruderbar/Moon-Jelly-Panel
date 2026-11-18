// Shortcut actions shared by the deck page and the home quick row.
import * as bridge from './bridge.js';
import { go } from './router.js';
import { store } from './store.js';
import { uid } from './util.js';

export const PRESETS = [
  { key: 'playpause', label: '播放/暫停', icon: 'play', color: '#ff6ea2', action: { type: 'media', key: 'playpause' } },
  { key: 'prev', label: '上一首', icon: 'prev', color: '#ff8f6b', action: { type: 'media', key: 'prev' } },
  { key: 'next', label: '下一首', icon: 'next', color: '#ff8f6b', action: { type: 'media', key: 'next' } },
  { key: 'volmute', label: '靜音', icon: 'mute', color: '#9b6bff', action: { type: 'media', key: 'volmute' } },
  { key: 'volup', label: '音量 +', icon: 'volume', color: '#9b6bff', action: { type: 'media', key: 'volup' } },
  { key: 'voldown', label: '音量 −', icon: 'volLow', color: '#9b6bff', action: { type: 'media', key: 'voldown' } },
  { key: 'shot', label: '截圖', icon: 'crop', color: '#2fb3ff', action: { type: 'keys', keys: ['win', 'shift', 'S'] } },
  { key: 'taskmgr', label: '工作管理員', icon: 'pulse', color: '#20c997', action: { type: 'keys', keys: ['ctrl', 'shift', 'esc'] } },
  { key: 'explorer', label: '檔案總管', icon: 'folder', color: '#ffb321', action: { type: 'keys', keys: ['win', 'E'] } },
  { key: 'desktop', label: '顯示桌面', icon: 'desktop', color: '#5b8cff', action: { type: 'keys', keys: ['win', 'D'] } },
  { key: 'taskview', label: '工作檢視', icon: 'layers', color: '#5b8cff', action: { type: 'keys', keys: ['win', 'tab'] } },
  { key: 'emoji', label: '表情符號', icon: 'smile', color: '#ffb321', action: { type: 'keys', keys: ['win', 'period'] } },
  { key: 'copy', label: '複製', icon: 'copy', color: '#8a93a8', action: { type: 'keys', keys: ['ctrl', 'C'] } },
  { key: 'paste', label: '貼上', icon: 'paste', color: '#8a93a8', action: { type: 'keys', keys: ['ctrl', 'V'] } },
  { key: 'cut', label: '剪下', icon: 'cut', color: '#8a93a8', action: { type: 'keys', keys: ['ctrl', 'X'] } },
  { key: 'undo', label: '復原', icon: 'undo', color: '#8a93a8', action: { type: 'keys', keys: ['ctrl', 'Z'] } },
  { key:'lock', label: '鎖定', icon: 'lock', color: '#ff5872', action: { type: 'power', what: 'lock' } },
  { key: 'displayoff', label: '關閉螢幕', icon: 'displayOff', color: '#46284f', action: { type: 'power', what: 'displayoff' } },
  { key: 'settings', label: 'Windows 設定', icon: 'gear', color: '#5b8cff', action: { type: 'url', url: 'ms-settings:' } },
  { key: 'calc', label: '小算盤', icon: 'calc', color: '#20c997', action: { type: 'app', id: 'Microsoft.WindowsCalculator_8wekyb3d8bbwe!App' } },
  { key: 'youtube', label: 'YouTube', icon: 'youtube', color: '#ff4e45', action: { type: 'page', page: 'youtube' } },
  { key: 'photos', label: '相簿', icon: 'photo', color: '#ff9d6c', action: { type: 'page', page: 'photos' } },
  { key: 'gameshot', label: '遊戲截圖', icon: 'crop', color: '#2fb3ff', action: { type: 'keys', keys: ['win', 'alt', 'printscreen'] } },
  { key: 'gamerec', label: '遊戲錄影', icon: 'pulse', color: '#2fb3ff', action: { type: 'keys', keys: ['win', 'alt', 'R'] } },
  { key: 'micmute', label: '麥克風開關', icon: 'micOff', color: '#ff5872', action: { type: 'mic' } },
  { key: 'winmove', label: '視窗搬家', icon: 'switchTo', color: '#5b8cff', action: { type: 'winmove' } },
  { key: 'deskl', label: '虛擬桌面 ←', icon: 'layers', color: '#5b8cff', action: { type: 'keys', keys: ['win', 'ctrl', 'left'] } },
  { key: 'deskr', label: '虛擬桌面 →', icon: 'layers', color: '#5b8cff', action: { type: 'keys', keys: ['win', 'ctrl', 'right'] } },
];

export function fromPreset(key) {
  const p = PRESETS.find((x) => x.key === key);
  return p ? { id: uid(), label: p.label, icon: p.icon, color: p.color, action: structuredClone(p.action) } : null;
}

export async function runAction(a) {
  if (!a) return;
  switch (a.type) {
    case 'app': return bridge.call('sys.launch', { target: 'app:' + a.id });
    case 'url': return bridge.call('sys.launch', { target: a.url });
    case 'keys': return bridge.call('sys.keys', { keys: a.keys });
    case 'text': return bridge.call('sys.text', { text: a.text });
    case 'media': return bridge.call('media.key', { key: a.key });
    case 'power': return bridge.call('sys.power', { action: a.what });
    case 'page': return go(a.page);
    case 'winmove': return bridge.call('win.move', { to: a.to || 'primary' });
    case 'http': return bridge.call('http.send', { url: a.url, method: a.body ? 'POST' : 'GET', body: a.body || '' });
    case 'mic': {
      const { live } = await import('./live.js');
      if (!live.audio) await live.refreshAudio();
      const a2 = live.audio;
      const dev = a2 && a2.capture && a2.defaultCapture ? a2.capture.find((d) => d.id === a2.defaultCapture) : null;
      if (!dev) return null;
      return bridge.call('audio.mute', { id: dev.id, capture: true, mute: !dev.mute }).then(() => live.refreshAudio());
    }
    default: return null;
  }
}

let appsPromise = null;
export function installedApps() {
  if (!appsPromise) appsPromise = bridge.call('sys.apps').catch(() => { appsPromise = null; return []; });
  return appsPromise;
}

export function appIconUrl(id, size = 96) {
  return `https://img.jellypanel/app?s=${size}&id=${encodeURIComponent(id)}`;
}

/** Icon for a deck button: a Start-menu app, a shortcut/file, or one of the built-in icons. */
export function buttonImage(b, size = 96) {
  if (b.app) return appIconUrl(b.app, size);
  if (b.file) return `https://img.jellypanel/icon?s=${size}&p=${encodeURIComponent(b.file)}`;
  return null;
}

// Media players worth offering as one-tap launchers: first whatever this PC has actually played media with,
// then installed apps that look like music players (only as suggestions until something has been played).
const PLAYER_HINT = /spotify|apple music|itunes|youtube music|kkbox|deezer|tidal|amazon music|musicbee|foobar|aimp|winamp|vlc|媒體播放器|media player/i;

export async function mediaApps(max = 4) {
  const apps = await installedApps();
  const learned = (store.get('media.apps') || []).map((id) => apps.find((a) => a.id === id)).filter(Boolean);
  // Skip helper shortcuts that ship next to players ("... - reset preferences", uninstallers, manuals).
  let hinted = apps.filter((a) => PLAYER_HINT.test(a.name) && !/ - |reset|uninstall|解除安裝|help|說明|readme|manual|手冊/i.test(a.name));
  // Alternate launchers of a player ("VLC media player skinned") would only repeat the main one.
  const lower = (a) => a.name.toLowerCase();
  hinted = hinted.filter((a) => !hinted.some((b) => b !== a && lower(a).startsWith(lower(b) + ' ')));
  const out = [];
  for (const a of [...learned, ...hinted]) {
    if (!out.some((x) => x.id === a.id || lower(x) === lower(a))) out.push(a);
    if (out.length >= max) break;
  }
  return out;
}

export function rememberMediaApp(appId) {
  if (!appId) return;
  const list = store.get('media.apps') || [];
  if (list[0] === appId) return;
  store.set('media.apps', [appId, ...list.filter((id) => id !== appId)].slice(0, 8));
}

const PIN_COLORS = ['#5b8cff', '#20c997', '#ff8f6b', '#9b6bff', '#ffb321', '#ff6ea2'];

/** First-run deck: the programs this PC has pinned to its taskbar, then common Windows actions. */
async function buildDefault() {
  const apps = await installedApps();
  let pins = [];
  try { pins = await bridge.call('sys.pinned'); } catch { pins = []; }
  const list = [fromPreset('youtube')];
  for (const p of pins) {
    // File Explorer already has its own button below (its pin points at a shell location, not an .exe).
    if (/\\explorer\.exe$/i.test(p.target || '') || (!p.target && /explorer|檔案總管/i.test(p.name))) continue;
    list.push({ id: uid(), label: p.name, file: p.path, color: PIN_COLORS[list.length % PIN_COLORS.length], action: { type: 'url', url: p.path } });
    if (list.length >= 7) break;
  }
  for (const k of ['playpause', 'prev', 'next', 'volmute', 'shot', 'taskmgr', 'explorer', 'desktop', 'emoji', 'calc', 'settings', 'lock']) {
    if (list.length >= 18) break;
    const p = fromPreset(k);
    // Presets that open a Store app (Calculator) are only added when that app is actually installed.
    if (p.action.type === 'app' && !apps.some((a) => a.id === p.action.id)) continue;
    list.push(p);
  }
  return list;
}

let defaultDeckRequest = null;
export async function deckButtons() {
  const saved = store.get('deck');
  if (Array.isArray(saved)) return saved;
  if (!defaultDeckRequest) {
    defaultDeckRequest = buildDefault().then(buttons => {
      const current = store.get('deck');
      if (Array.isArray(current)) return current;
      store.set('deck', buttons);
      return buttons;
    }).finally(() => { defaultDeckRequest = null; });
  }
  return defaultDeckRequest;
}
