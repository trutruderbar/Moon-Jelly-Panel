import { h } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { popIn, squish } from '../core/spring.js';
import * as bridge from '../core/bridge.js';
import { sheet, segmented, toggle, slider, toast } from '../ui/components.js';
import { ACCENTS } from '../main.js';
import { backupControls } from '../ui/backup.js';
import { openDiagnostics } from '../ui/diagnostics.js';

const THEMES = [
  { id: 'jelly', name: '果凍', bg: ['#fff4f8', '#ffe6ef'], dots: ['#ff6ea2', '#ff9d6c', '#cdb8ff'] },
  { id: 'soda', name: '汽水', bg: ['#f2fbff', '#e3f6ff'], dots: ['#33b6ff', '#3ddbb4', '#fff0a8'] },
  { id: 'milk', name: '奶茶', bg: ['#fbf7f1', '#f5efe6'], dots: ['#e08a5e', '#d9a441', '#e8d7e8'] },
  { id: 'night', name: '夜光', bg: ['#191334', '#1d1440'], dots: ['#ff5fa8', '#8f6bff', '#20c8ff'] },
  { id: 'glass', name: '霧面玻璃', bg: ['#10141c', '#141a24'], dots: ['#5b8cff', '#2dd4bf', '#8b5cf6'] },
  { id: 'neon', name: '霓虹', bg: ['#07060d', '#0b0716'], dots: ['#ff2bd6', '#00e5ff', '#00ff9c'] },
];

function row(ic, title, ctl, sub) {
  return h('div.setting', h('div.s-ic', { html: icon(ic) }), h('div.s-t', title, sub ? h('small', sub) : null), ctl);
}

function themeCards() {
  const wrap = h('div.theme-grid');
  const draw = () => {
    wrap.replaceChildren(...THEMES.map((t) => {
      const c = h('button.theme-card' + (store.get('theme') === t.id ? '.on' : ''), { style: { background: `linear-gradient(150deg, ${t.bg[0]}, ${t.bg[1]})` } },
        h('div.tc-dots', t.dots.map((d) => h('i', { style: { background: d } }))),
        h('span.tc-name', { style: { color: ['night', 'glass', 'neon'].includes(t.id) ? '#fff' : '#46284f' } }, t.name));
      c.addEventListener('click', () => {
        store.set('theme', t.id);
        sfx.boing();
        draw();
        squish(wrap.children[THEMES.indexOf(t)], 0.2);
      });
      return c;
    }));
  };
  draw();
  return wrap;
}

function accentRow() {
  const wrap = h('div.row.accent-row');
  const draw = () => {
    const cur = store.get('accent');
    const auto = h('button.swatch.auto' + (!cur ? '.on' : ''), { title: '跟隨主題', html: icon('sparkle') });
    auto.addEventListener('click', () => { store.set('accent', null); draw(); sfx.tap(); });
    wrap.replaceChildren(auto, ...ACCENTS.map((a) => {
      const s = h('button.swatch' + (cur === a.id ? '.on' : ''), { style: { background: `linear-gradient(150deg, ${a.a}, ${a.b})` } });
      s.addEventListener('click', () => { store.set('accent', a.id); draw(); sfx.tap(); });
      return s;
    }));
  };
  draw();
  return wrap;
}

export async function openSettings() {
  const win = live.win || {};
  const body = h('div.settings');
  const s = sheet({ title: '設定', body, wide: true });
  s.el.classList.add('settings-sheet');

  // ---- appearance
  const motion = segmented({
    options: [{ value: 0.45, label: '柔和' }, { value: 1, label: '標準' }, { value: 1.7, label: 'Q 彈' }],
    value: store.get('motion'), small: true, onChange: (v) => store.set('motion', v),
  });
  const calm = toggle({ value: store.get('calm'), onChange: (v) => store.set('calm', v) });
  const sound = toggle({ value: store.get('sound'), onChange: (v) => { store.set('sound', v); if (v) sfx.boing(); } });
  const vol = slider({ value: store.get('soundVol'), onChange: (v) => { store.set('soundVol', v); sfx.pop(); } });
  vol.style.width = '220px';

  // ---- window
  const mode = segmented({
    options: [{ value: 'fullscreen', label: '全螢幕', icon: 'expand' }, { value: 'window', label: '視窗', icon: 'window' }],
    value: win.mode || 'fullscreen', small: true,
    onChange: async (v) => { try { live.win = await bridge.call('win.mode', { mode: v }); live.emit('win', live.win); } catch { /* ignore */ } },
  });
  const screens = h('div.screen-row');
  const drawScreens = () => {
    const w = live.win || {};
    screens.replaceChildren(...(w.screens || []).map((sc) => {
      const ratio = sc.w / sc.h;
      const b = h('button.screen-card' + (w.screen === sc.name ? '.on' : ''),
        h('div.sc-shape', { style: { aspectRatio: ratio, width: ratio >= 1 ? '86px' : '44px' } }, sc.touch ? h('span', { html: icon('hand') }) : null),
        h('b.ellipsis', sc.label), h('span.sub', `${sc.w}×${sc.h}${sc.primary ? '　主螢幕' : ''}`));
      b.addEventListener('click', async () => {
        sfx.pop();
        try { live.win = await bridge.call('win.screen', { name: sc.name }); live.emit('win', live.win); drawScreens(); } catch { /* ignore */ }
      });
      return b;
    }));
  };
  drawScreens();
  const offWin = live.on('win', (w) => { drawScreens(); mode.setValue(w.mode); });
  const top = toggle({ value: win.topmost, onChange: (v) => bridge.call('win.topmost', { on: v }).then((w) => { live.win = w; }) });
  const noact = toggle({ value: win.noactivate !== false, onChange: (v) => bridge.call('win.noactivate', { on: v }).then((w) => { live.win = w; }) });
  const auto = toggle({ value: win.autostart, onChange: (v) => bridge.call('win.autostart', { on: v }).then((w) => { live.win = w; toast(v ? '開機時會自動開啟' : '已取消開機啟動', 'rocket'); }) });

  // ---- standby
  const idle = segmented({
    options: [{ value: 0, label: '關閉' }, { value: 1, label: '1 分' }, { value: 3, label: '3 分' }, { value: 5, label: '5 分' }, { value: 10, label: '10 分' }, { value: 30, label: '30 分' }],
    value: store.get('standby.min'), small: true, onChange: (v) => store.set('standby.min', v),
  });
  const style = segmented({
    options: [{ value: 'photos', label: '相簿', icon: 'photo' }, { value: 'clock', label: '時鐘', icon: 'clock' }],
    value: store.get('standby.style'), small: true, onChange: (v) => store.set('standby.style', v),
  });
  const dim = toggle({ value: store.get('standby.dim'), onChange: (v) => store.set('standby.dim', v) });
  const preview = h('button.gummy.sm.ghost', h('span', { html: icon('moon') }), '現在待機');
  preview.addEventListener('click', () => { s.close(); import('../fx/standby.js').then((m) => setTimeout(m.showStandby, 250)); });

  // ---- network latency target (any host or IP)
  const pingHost = h('input.field', { value: store.get('net.pingHost'), maxlength: 64, spellcheck: 'false', style: { width: '220px' } });
  pingHost.addEventListener('change', () => {
    const v = pingHost.value.trim() || '1.1.1.1';
    pingHost.value = v;
    store.set('net.pingHost', v);
    toast('延遲改測 ' + v, 'globe');
  });

  // ---- pet
  const petName = h('input.field', { value: store.get('pet.name'), maxlength: 12, style: { width: '220px' } });
  petName.addEventListener('change', () => { const v = petName.value.trim(); if (v) { store.set('pet.name', v); toast(`你好，${v}！`, 'paw'); } });

  // ---- album folder (next to the app)
  const folderBtn = h('button.chip', h('span', { html: icon('folder') }), h('span.ellipsis', { style: { maxWidth: '320px' } }, '…'));
  const version = h('span.sub', '');
  bridge.call('app.init').then((i) => {
    folderBtn.lastChild.textContent = i.albumRoot || '';
    version.textContent = i.version ? 'v' + i.version : '';
  }).catch(() => {});
  folderBtn.addEventListener('click', () => { sfx.tap(); bridge.send('photos.open'); });

  const shortcut = h('button.gummy.sm.ghost', h('span', { html: icon('plus') }), '建立');
  shortcut.addEventListener('click', async () => {
    try { await bridge.call('sys.shortcut'); toast('已在桌面建立 Jelly Panel 捷徑', 'sparkle'); sfx.success(); }
    catch { toast('建立捷徑失敗', 'info'); }
  });

  // ---- 手機遙控：綁定指定區網介面，連結只在配對後有效。
  const remoteUrl = h('span.sub.ellipsis', { style: { maxWidth: '100%', display: 'none' } }, '');
  const remoteIface = h('select.field');
  const copyRemote = h('button.gummy.sm.ghost', '複製連結');
  const rotateRemote = h('button.gummy.sm.ghost', '重新配對');
  let remoteOn = false;
  const syncRemote = (r) => {
    remoteOn = !!r.on;
    remoteTgl.setValue(remoteOn);
    remoteIface.replaceChildren(...(r.interfaces || []).map(i => h('option', { value: i.ip }, i.label)));
    remoteIface.value = r.ip || '';
    remoteUrl.textContent = r.url || '';
    remoteUrl.style.display = r.url ? '' : 'none';
    copyRemote.disabled = !r.url;
    rotateRemote.disabled = !r.on;
  };
  const changeRemote = async (on, rotate = false) => {
    try {
      syncRemote(await bridge.call('remote.set', { on, ip: remoteIface.value, rotate }));
      toast(on ? (rotate ? '已重新配對，舊連結已失效' : '手機遙控已開啟') : '手機遙控已關閉', 'switchTo');
    } catch (error) {
      remoteTgl.setValue(remoteOn);
      toast(error.message || '無法啟動手機遙控', 'xCircle');
      bridge.call('remote.get').then(syncRemote).catch(() => {});
    }
  };
  const remoteTgl = toggle({ value: false, onChange: v => changeRemote(v) });
  remoteIface.addEventListener('change', () => { if (remoteOn) changeRemote(true, true); });
  copyRemote.addEventListener('click', async () => {
    try { await bridge.call('clip.add', { text: remoteUrl.textContent }); toast('配對連結已複製，請只分享給自己的裝置', 'check'); }
    catch { toast('無法複製連結', 'xCircle'); }
  });
  rotateRemote.addEventListener('click', () => changeRemote(true, true));
  copyRemote.disabled = rotateRemote.disabled = true;
  bridge.call('remote.get').then(syncRemote).catch(() => {});
  const remoteCtl = h('div.col-setting', remoteIface, h('div.row', remoteTgl, copyRemote, rotateRemote), remoteUrl);
  const fpsTgl = toggle({ value: store.get('monitor.fps'), onChange: v => store.set('monitor.fps', v) });
  const keepBrowser = toggle({ value: store.get('browser.keepAlive'), onChange: v => store.set('browser.keepAlive', v) });
  // ---- C2 警報門檻
  const tempSeg = segmented({
    options: [{ value: 0, label: '關' }, { value: 80, label: '80°' }, { value: 85, label: '85°' }, { value: 90, label: '90°' }],
    value: Number(store.get('alert.gpuTemp') ?? 85), small: true,
    onChange: (v) => store.set('alert.gpuTemp', v),
  });
  const memSeg = segmented({
    options: [{ value: 0, label: '關' }, { value: 80, label: '80%' }, { value: 90, label: '90%' }],
    value: Number(store.get('alert.mem') ?? 90), small: true,
    onChange: (v) => store.set('alert.mem', v),
  });
  const diskSeg = segmented({
    options: [{ value: 0, label: '關' }, { value: 20, label: '20 GB' }, { value: 10, label: '10 GB' }, { value: 5, label: '5 GB' }],
    value: Number(store.get('alert.diskGB') ?? 10), small: true,
    onChange: (v) => store.set('alert.diskGB', v),
  });

  body.append(
    h('div.section-title', '外觀風格'), themeCards(),
    row('brush', '主色', accentRow()),
    row('sparkle', '果凍彈性', motion),
    row('eye', '減少動態', calm),
    row('volume', '介面音效', h('div.row', vol, sound)),
    h('div.section-title', '視窗'),
    row('window', '顯示方式', mode, 'F11 也可以切換'),
    (win.screens || []).length > 1 ? h('div.setting.col-setting', h('div.row', h('div.s-ic', { html: icon('display') }), h('div.s-t', '顯示在哪個螢幕')), screens) : null,
    row('pin', '永遠在最上層', top),
    row('focus', '觸控時不搶走焦點', noact, '玩遊戲時點面板不會切出遊戲'),
    row('rocket', '開機自動啟動', auto),
    row('desktop', '桌面捷徑', shortcut),
    h('div.section-title', '待機畫面'),
    row('timer', '閒置多久後待機', idle),
    row('photo', '待機樣式', style),
    row('moon', '夜間調暗', dim),
    row('folder', '相簿資料夾', folderBtn),
    h('div.row', { style: { justifyContent: 'flex-end', marginTop: '6px' } }, preview),
    h('div.section-title', '網路'),
    row('globe', '延遲測試位址', pingHost),
    h('div.section-title', '警報'),
    row('thermo', 'GPU 溫度警報', tempSeg, '超過門檻時面板會提醒（需要有 GPU 溫度來源）'),
    row('memory', '記憶體警報', memSeg),
    row('disk', '磁碟空間警報', diskSeg, '系統碟低於門檻時提醒'),
    h('div.section-title', '監測與瀏覽器'),
    row('gamepad', '遊戲 / 前景程式 FPS', fpsTgl, 'PresentMon 呈現幀率，支援視窗遊戲；需要系統管理員或效能記錄權限，與螢幕 Hz 分開顯示'),
    row('globe', '保留瀏覽器分頁', keepBrowser, '離開分頁時保留網頁與未送出內容；關閉此選項後，閒置一分鐘會釋放分頁並記住網址'),
    h('div.section-title', '手機遙控'),
    row('switchTo', '遙控開關', remoteCtl, '選擇電腦的區網介面，複製連結到自己的手機；配對 12 小時後到期，重新配對可立即撤銷舊連結'),
    h('div.section-title', '資料與維護'),
    row('save', '備份與還原', backupControls(), '包含設定、快捷鍵、便條及畫作；備份可能含個人文字或 Webhook 資料，請妥善保存。還原成功後會重新開啟程式。'),
    row('pulse', '系統診斷', h('button.gummy.sm.ghost', { onclick: openDiagnostics }, '檢查功能與裝置'), '查看 OCR 語言、音訊、亮度、感測器與服務狀態，並複製結果。'),
    h('div.section-title', '寵物'),
    row('paw', '名字', petName),
    h('div.about', h('span', 'Jelly Panel'), version),
  );
  [...body.children].forEach((c, i) => popIn(c, Math.min(i, 12) * 25));
  const mo = new MutationObserver(() => { if (!s.el.isConnected) { offWin(); mo.disconnect(); } });
  mo.observe(document.getElementById('overlays'), { childList: true, subtree: false });
}
