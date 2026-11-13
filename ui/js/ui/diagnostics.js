import { h } from '../core/util.js';
import * as bridge from '../core/bridge.js';
import { sheet, toast } from './components.js';

const LABELS = { ok: '正常', warn: '需留意', error: '無法使用', info: '狀態' };

export function diagnosticText(report) {
  return [`Jelly Panel ${report.version || ''}`, report.windows || '', '檢查時間：' + (report.checkedAt || ''), '',
    ...(report.rows || []).map(row => `[${LABELS[row.status] || '狀態'}] ${row.label}：${row.detail}${row.fix ? '\n建議：' + row.fix : ''}`)].join('\n');
}

export function openDiagnostics() {
  let report = null, loading = false, closed = false;
  const list = h('div.diagnostic-list');
  const summary = h('div.sub');
  const refresh = h('button.gummy.sm.ghost', '重新檢查');
  const copy = h('button.gummy.sm.ghost', '複製結果');
  const logs = h('button.gummy.sm.ghost', '開啟紀錄資料夾');
  copy.disabled = true;
  const dialog = sheet({ title: '系統診斷', head: h('div.row', copy, refresh), body: [summary, list,
    h('p.sub', '檢查不會擷取螢幕、調整亮度或變更音量。複製結果不包含便條、快捷鍵內容或配對權杖。'),
    h('div.row.maintenance-actions', logs)], onClose: () => { closed = true; } });
  dialog.el.style.width = 'min(760px, 94vw)';
  const load = async () => {
    if (loading) return;
    loading = true; refresh.disabled = true;
    report = null; copy.disabled = true;
    list.replaceChildren(h('p.sub', '正在檢查服務與裝置…'));
    try {
      const result = await bridge.call('diag.state');
      if (closed) return;
      report = result;
      summary.textContent = `v${result.version} · ${result.windows} · ${new Date(result.checkedAt).toLocaleString('zh-TW')}`;
      list.replaceChildren(...(result.rows || []).map(row => h('div.diagnostic-row', { dataset: { status: row.status } },
        h('div.diagnostic-heading', h('b', row.label), h('span', LABELS[row.status] || '狀態')),
        h('div', row.detail || ''), row.fix ? h('small.sub', row.fix) : null)));
      copy.disabled = false;
    } catch (error) {
      if (!closed) list.replaceChildren(h('p.sub', error.message || '診斷失敗，請稍後重新整理'));
    } finally { loading = false; refresh.disabled = false; }
  };
  refresh.addEventListener('click', load);
  copy.addEventListener('click', async () => {
    if (!report) return;
    try { await bridge.call('clip.add', { text: diagnosticText(report) }); toast('診斷結果已複製', 'check'); }
    catch { toast('無法複製診斷結果', 'xCircle'); }
  });
  logs.addEventListener('click', () => bridge.call('diag.openLogs').catch(error => toast(error.message, 'xCircle')));
  load();
  return dialog;
}
