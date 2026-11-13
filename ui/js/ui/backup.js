import { h } from '../core/util.js';
import * as bridge from '../core/bridge.js';
import { flushAll } from '../core/persistence.js';
import { sheet, toast } from './components.js';

let working = false;
const ACTION_NAMES = { app: '開啟程式', url: '網址或檔案', keys: '快捷鍵', text: '輸入文字', media: '媒體控制', power: '電源動作', page: '切換分頁', winmove: '視窗搬家', http: 'Webhook', mic: '麥克風開關' };

export function previewRestore(data) {
  const choices = {};
  const summary = h('div.maintenance-summary',
    h('b', data.name || 'Jelly Panel 備份'),
    h('span.sub', `來源版本 ${data.appVersion || '未知'}${data.createdUtc ? ' · ' + new Date(data.createdUtc).toLocaleString('zh-TW') : ''}`));
  const choice = (key, title, available = true) => {
    const input = h('input', { type: 'checkbox', checked: available, disabled: !available });
    choices[key] = input;
    return h('label.restore-choice', input, h('span', title));
  };
  const buttons = Array.isArray(data.buttons) ? data.buttons : [];
  const options = h('div.restore-choices',
    choice('settings', `設定與外觀（${data.settingsCount || 0} 項）`),
    choice('deck', data.deckDefault ? '快捷鍵（恢復預設配置）' : `快捷鍵（${buttons.length} 個）`),
    choice('notes', `便條與待辦（${data.notesCount || 0} 則）`),
    choice('drawing', data.drawing ? `目前畫作（${data.width} × ${data.height}）` : '這份備份沒有畫作，會保留目前畫作', !!data.drawing));
  const details = h('details.restore-details', h('summary', '查看快捷鍵動作'),
    h('div.restore-action-list', ...buttons.map(b => h('div.restore-action', h('b', b.label || '未命名'), h('span.sub', ACTION_NAMES[b.type] || b.type), b.detail ? h('small.sub', b.detail) : null))));
  const apply = h('button.gummy', '還原並重新開啟');
  const cancel = h('button.gummy.ghost', '取消');
  const body = [summary, options, buttons.length ? details : null,
    h('p.sub', '所選項目會取代目前內容。還原前的原始檔會自動保留，可從設定的「還原前原始檔」開啟。'),
    buttons.length ? h('p.sub', '快捷鍵可能開啟程式、輸入文字或送出網路請求。請確認備份來源可信，並檢查動作內容後再使用。') : null,
    data.ignoredSettings ? h('p.sub', `已略過 ${data.ignoredSettings} 項不適用的設定。`) : null,
    data.iconsSkipped ? h('p.sub', `已略過 ${data.iconsSkipped} 個無法攜帶的圖示來源，按鈕會使用預設圖示。`) : null,
    h('div.row.maintenance-actions', cancel, apply)];
  const dialog = sheet({ title: '還原備份', body, onClose: () => bridge.send('backup.cancel', { token: data.token }) });
  dialog.el.style.width = 'min(640px, 94vw)';
  cancel.addEventListener('click', () => dialog.close());
  const sync = () => { apply.disabled = !Object.values(choices).some(input => input.checked); };
  Object.values(choices).forEach(input => input.addEventListener('change', sync));
  sync();
  apply.addEventListener('click', async () => {
    if (working) return;
    working = true;
    apply.disabled = cancel.disabled = true;
    try {
      await flushAll();
      document.documentElement.inert = true;
      const args = { token: data.token };
      for (const [key, input] of Object.entries(choices)) args[key] = input.checked && !input.disabled;
      await bridge.call('backup.apply', args);
      toast('還原完成，正在重新開啟程式', 'check');
    } catch (error) {
      document.documentElement.inert = false;
      toast(error.message || '還原失敗，請稍後再試', 'xCircle');
      cancel.disabled = false;
      sync();
    } finally { working = false; }
  });
}

export function backupControls() {
  const exportBtn = h('button.gummy.sm.ghost', '匯出備份');
  const importBtn = h('button.gummy.sm.ghost', '選擇備份');
  const historyBtn = h('button.gummy.sm.ghost', '還原前原始檔');
  const lock = on => { exportBtn.disabled = importBtn.disabled = on; };
  exportBtn.addEventListener('click', async () => {
    if (working) return;
    working = true; lock(true);
    try {
      await flushAll();
      const result = await bridge.call('backup.export');
      if (result) toast('已匯出 ' + result.name, 'check');
    } catch (error) { toast(error.message || '備份失敗', 'xCircle'); }
    finally { working = false; lock(false); }
  });
  importBtn.addEventListener('click', async () => {
    if (working) return;
    working = true; lock(true);
    try { const data = await bridge.call('backup.preview'); if (data) previewRestore(data); }
    catch (error) { toast(error.message || '無法讀取備份', 'xCircle'); }
    finally { working = false; lock(false); }
  });
  historyBtn.addEventListener('click', () => bridge.call('backup.openRecovery').catch(error => toast(error.message, 'xCircle')));
  return h('div.maintenance-controls', exportBtn, importBtn, historyBtn);
}
