import { h } from '../core/util.js';
import * as bridge from '../core/bridge.js';
import { toggle, toast } from './components.js';
import { qrSvg } from '../core/qr.js';

export function remoteControls() {
  const url = h('span.sub.ellipsis.remote-url');
  const iface = h('select.field', { 'aria-label': '手機遙控的區域網路介面' });
  const copy = h('button.gummy.sm.ghost', '複製連結');
  const rotate = h('button.gummy.sm.ghost', '重新配對');
  const image = h('div.remote-qr');
  const note = h('span.sub', { role: 'status' });
  const pairing = h('div.remote-pairing', { hidden: true }, image, h('span', '用手機相機掃描連線'), h('small.sub', '手機與電腦需在同一區網'));
  let on = false, disposed = false, revision = 0, expiryTimer = 0, renderedUrl = '';
  const tgl = toggle({ value: false, onChange: value => change(value) });
  const el = h('div.col-setting.remote-controls', iface, h('div.row', tgl, copy, rotate), pairing, note, url);
  function sync(r) {
    if (disposed) return;
    clearTimeout(expiryTimer);
    on = !!r.on;
    tgl.setValue(on);
    iface.replaceChildren(...(r.interfaces || []).map(i => h('option', { value: i.ip }, i.label)));
    iface.value = r.ip || '';
    const until = Date.parse(r.expiresAt), expired = !!r.expired || (Number.isFinite(until) && until <= Date.now());
    const link = on && !expired ? r.url || '' : '';
    copy.disabled = !link;
    rotate.disabled = !on;
    url.textContent = link;
    url.hidden = !link;
    pairing.hidden = !link;
    note.textContent = on && expired ? '配對已到期，請重新配對' : link && Number.isFinite(until) ? `配對有效至 ${new Date(until).toLocaleTimeString('zh-TW', { hour: '2-digit', minute: '2-digit', hour12: false })}` : '';
    if (link !== renderedUrl) {
      image.replaceChildren();
      renderedUrl = link;
      if (link) {
        try { image.innerHTML = qrSvg(link); }
        catch { pairing.hidden = true; note.textContent = '無法產生 QR Code，請使用複製連結'; }
      }
    }
    if (link && Number.isFinite(until)) expiryTimer = setTimeout(() => sync({ ...r, expired: true }), Math.min(2147483647, until - Date.now()));
  }
  async function change(value, rotateKey = false) {
    const ticket = ++revision;
    try {
      const r = await bridge.call('remote.set', { on: value, ip: iface.value, rotate: rotateKey });
      if (disposed || ticket !== revision) return;
      sync(r);
      toast(value ? (rotateKey ? '已重新配對，舊連結已失效' : '手機遙控已開啟') : '手機遙控已關閉', 'switchTo');
    } catch (error) {
      if (disposed || ticket !== revision) return;
      tgl.setValue(on);
      toast(error.message || '無法啟動手機遙控', 'xCircle');
      try { const r = await bridge.call('remote.get'); if (ticket === revision) sync(r); } catch {}
    }
  }
  iface.addEventListener('change', () => { if (on) change(true, true); });
  rotate.addEventListener('click', () => change(true, true));
  copy.addEventListener('click', async () => {
    if (copy.disabled || disposed) return;
    try { await bridge.call('clip.add', { text: url.textContent }); if (!disposed) toast('配對連結已複製', 'check'); }
    catch { if (!disposed) toast('無法複製連結', 'xCircle'); }
  });
  copy.disabled = rotate.disabled = true;
  const ticket = ++revision;
  bridge.call('remote.get').then(r => { if (ticket === revision) sync(r); }).catch(() => {});
  el.dispose = () => { disposed = true; ++revision; clearTimeout(expiryTimer); image.replaceChildren(); url.textContent = ''; };
  return el;
}
