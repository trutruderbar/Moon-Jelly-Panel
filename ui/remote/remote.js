'use strict';

let K = '', pairedUntil = 0, expiryTimer = 0;
try {
  K = new URLSearchParams(location.hash.slice(1)).get('k') || sessionStorage.getItem('jelly-key') || '';
  if (K) sessionStorage.setItem('jelly-key', K);
} catch { K = new URLSearchParams(location.hash.slice(1)).get('k') || ''; }
history.replaceState(null, '', location.pathname);
const controls = document.getElementById('controls');
const message = document.getElementById('message');
const connection = document.getElementById('connection-label');
function state(kind, text) {
  document.body.className = kind;
  connection.textContent = text;
  controls.disabled = kind !== 'connected';
  if (kind !== 'connected') { stopHold(); navQueue.length = 0; }
}
function expire() {
  clearTimeout(expiryTimer);
  K = '';
  try { sessionStorage.removeItem('jelly-key'); } catch {}
  state('expired', '需要重新配對');
  message.textContent = '配對已失效，請在電腦上重新掃描 QR Code 或開啟新的配對連結。';
}
async function q(cmd, arg) {
  if (!K) { expire(); return false; }
  const abort = new AbortController();
  const credential = K;
  const deadline = setTimeout(() => abort.abort(), 5000);
  try {
    const r = await fetch('/api', {
      method: 'POST', credentials: 'omit', referrerPolicy: 'no-referrer', signal: abort.signal,
      headers: { Authorization: 'Bearer ' + credential, 'Content-Type': 'application/x-www-form-urlencoded' },
      body: new URLSearchParams({ cmd, arg: arg == null ? '' : String(arg) }),
    });
    if (!K || K !== credential) return false;
    if (r.status === 403) { expire(); return false; }
    if (!r.ok) throw new Error(r.status === 429 ? '操作太頻繁，請稍後再試。' : '操作未送出，請重試。');
    const data = await r.json();
    state('connected', '已連線');
    if (cmd !== 'status') message.textContent = '';
    if (data.expiresAt) {
      pairedUntil = Date.parse(data.expiresAt);
      clearTimeout(expiryTimer);
      if (Number.isFinite(pairedUntil)) {
        document.getElementById('pairing-expiry').textContent = '配對有效至 ' + new Date(pairedUntil).toLocaleTimeString('zh-TW', { hour: '2-digit', minute: '2-digit', hour12: false });
        if (pairedUntil <= Date.now()) { expire(); return false; }
        expiryTimer = setTimeout(expire, Math.min(2147483647, pairedUntil - Date.now()));
      }
    }
    return true;
  } catch (error) {
    if (error.name === 'TypeError' || error.name === 'AbortError') {
      state('offline', '連線中斷');
      message.textContent = '無法連上電腦，請確認面板仍在執行，且手機與電腦在同一區網。';
    } else message.textContent = error.message || '操作未送出，請重試。';
    return false;
  } finally { clearTimeout(deadline); }
}

let held = null, holdStart = 0, holdRepeat = 0, navBusy = false;
const navQueue = [];
function stopHold() {
  clearTimeout(holdStart); clearInterval(holdRepeat);
  held?.classList.remove('held'); held = null;
}
async function nav(arg, repeat = false) {
  if (navBusy) { if (!repeat && navQueue.length < 8) navQueue.push(arg); return; }
  navQueue.push(arg);
  navBusy = true;
  try { while (navQueue.length) { if (!await q('nav', navQueue.shift())) { navQueue.length = 0; break; } } }
  finally { navBusy = false; }
}
for (const button of document.querySelectorAll('[data-nav]')) {
  button.addEventListener('pointerdown', e => {
    if (button.matches(':disabled') || e.isPrimary === false || e.button !== 0) return;
    e.preventDefault(); stopHold();
    held = button; button.classList.add('held'); button.setPointerCapture(e.pointerId);
    nav(button.dataset.nav);
    if (button.dataset.nav !== 'ok') holdStart = setTimeout(() => {
      holdRepeat = setInterval(() => { if (held === button) nav(button.dataset.nav, true); }, 140);
    }, 360);
  });
  for (const type of ['pointerup', 'pointercancel', 'lostpointercapture']) button.addEventListener(type, stopHold);
  button.addEventListener('click', e => { if (e.detail === 0 && !button.matches(':disabled')) nav(button.dataset.nav); });
}
for (const button of document.querySelectorAll('[data-cmd]')) button.addEventListener('click', async () => {
  if (button.matches(':disabled')) return;
  const { cmd, arg } = button.dataset;
  if (await q(cmd, arg)) {
    if (cmd === 'sleep') {
      document.querySelectorAll('.sleep-options button').forEach(b => b.classList.toggle('selected', arg !== '0' && b === button));
      message.textContent = arg === '0' ? '已送出取消睡眠計時。' : `已送出 ${arg} 分鐘後睡眠。`;
    }
    if (cmd === 'media' && ['volup', 'voldown', 'volmute'].includes(arg)) document.getElementById('volume-label').textContent = '拖曳設定音量';
  }
});

let volumePending = null, volumeBusy = false;
async function sendVolume() {
  volumeBusy = true;
  try {
    while (volumePending !== null) {
      const value = volumePending; volumePending = null;
      if (!await q('volume', value)) { volumePending = null; document.getElementById('volume-label').textContent = '調整未送出'; break; }
      await new Promise(resolve => setTimeout(resolve, 80));
    }
  } finally { volumeBusy = false; }
}
function v(value) {
  document.getElementById('volume-label').textContent = Math.round(Number(value) * 100) + '%';
  volumePending = value;
  if (!volumeBusy) sendVolume();
}
document.getElementById('volume').addEventListener('input', e => v(e.target.value));
const lockDialog = document.getElementById('lock-dialog');
document.getElementById('lock').addEventListener('click', () => { lockDialog.returnValue = ''; lockDialog.showModal(); });
lockDialog.addEventListener('close', () => { if (lockDialog.returnValue === 'lock') q('lock'); });
document.getElementById('reconnect').addEventListener('click', async () => {
  if (await q('status')) message.textContent = '';
});
window.addEventListener('blur', stopHold);
window.addEventListener('pagehide', () => { stopHold(); navQueue.length = 0; volumePending = null; });
document.addEventListener('visibilitychange', () => { if (document.hidden) stopHold(); else if (K) q('status'); });
if (K) q('status'); else expire();
setInterval(() => { if (K && !document.hidden) q('status'); }, 15000);
