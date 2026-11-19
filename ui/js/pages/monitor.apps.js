// 監控頁「程式」分頁：行程列表、詳細資料、按欄位排序（從 monitor.js 拆出）。
import { h, fmtBytes, fmtIoRate, clamp } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live, recordSample } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { popIn } from '../core/spring.js';
import * as bridge from '../core/bridge.js';
import { segmented, sheet, holdButton, toast, emptyState } from '../ui/components.js';
import { spark } from '../ui/chart.js';

const procHist = new Map();

function statLine(label, valueEl) {
  return h('div.stat', h('span.stat-k', label), valueEl);
}

const SORTS = [
  { value: 'cpu', label: 'CPU' },
  { value: 'mem', label: '記憶體' },
  { value: 'gpu', label: 'GPU' },
  { value: 'disk', label: '磁碟讀寫' },
];

function diskTotal(p) {
  return Number.isFinite(p.diskRead) && p.diskRead >= 0 && Number.isFinite(p.diskWrite) && p.diskWrite >= 0
    ? p.diskRead + p.diskWrite : -1;
}

export function appsPane() {
  const list = h('div.app-list.scroll-y');
  const count = h('span.sub');
  const usageLine = h('div.usage-line', h('span', { html: icon('timer') }), h('span.usage-txt', ''));
  const sort = segmented({ options: SORTS, value: store.get('procs.sort'), small: true, onChange: (v) => { store.set('procs.sort', v); render(last, true); } });
  const header = h('div.app-row.app-header', h('span'), h('span', '程式'), ...SORTS.map((s) => h('span',
    { dataset: { k: s.value }, title: s.value === 'disk' ? '依磁碟讀取與寫入的合計排序' : s.label }, s.label)));
  for (const sp of header.querySelectorAll('[data-k]')) sp.addEventListener('click', () => { sort.setValue(sp.dataset.k); store.set('procs.sort', sp.dataset.k); render(last, true); });
  const el = h('div.apps-pane', usageLine, h('div.row.apps-head', h('span', { html: icon('sort') }), sort, h('span.sp'), count), header, list);
  const rows = new Map();
  let last = [];
  let lastSample = null;
  // A7 今日前景：最常用的程式與累計時間
  const loadUsage = async () => {
    try {
      const u = await bridge.call('usage.today');
      if (!u || !u.length) { usageLine.classList.add('hidden'); return; }
      usageLine.classList.remove('hidden');
      const mins = u.reduce((a, x) => a + x.mins, 0);
      usageLine.querySelector('.usage-txt').textContent =
        `今日前景 ${Math.floor(mins / 60)} 小時 ${mins % 60} 分　·　` + u.slice(0, 3).map((x) => `${x.name} ${x.mins >= 60 ? Math.floor(x.mins / 60) + 'h' : x.mins + '分'}`).join('、');
    } catch { usageLine.classList.add('hidden'); }
  };
  loadUsage();
  setInterval(() => { if (el.classList.contains('on')) loadUsage(); }, 60000);

  const rowFor = (p) => {
    let r = rows.get(p.pid);
    if (r) return r;
    const img = h('img.app-ic', { src: p.path ? `https://img.jellypanel/icon?s=64&p=${encodeURIComponent(p.path)}` : '', onerror: (e) => { e.target.style.visibility = 'hidden'; } });
    const metric = (k) => h('div.app-m', { dataset: { k } }, h('b.num'), h('div.app-mbar', h('i')));
    const disk = h('div.app-m.app-disk', { dataset: { k: 'disk' } },
      h('span.num.disk-read'), h('span.num.disk-write'), h('div.app-mbar', h('i')));
    r = h('button.app-row', img, h('div.app-name', h('b.ellipsis'), h('span.sub.ellipsis')), metric('cpu'), metric('mem'), metric('gpu'), disk);
    r.addEventListener('click', () => { sfx.tap(); openApp(r._p); });
    rows.set(p.pid, r);
    popIn(r);
    return r;
  };

  const render = (procs, force) => {
    last = procs;
    const key = store.get('procs.sort');
    const sortValue = p => key === 'disk' ? diskTotal(p) : p[key];
    const sorted = [...procs].sort((a, b) => sortValue(b) - sortValue(a) || a.name.localeCompare(b.name));
    count.textContent = `${procs.length} 個程式`;
    const first = new Map();
    for (const [pid, r] of rows) if (r.isConnected) first.set(pid, r.getBoundingClientRect().top);
    const keep = new Set(sorted.map((p) => p.pid));
    for (const [pid, r] of rows) if (!keep.has(pid)) { r.remove(); rows.delete(pid); procHist.delete(pid); }
    const now = Date.now();
    const memMax = Math.max(...procs.map((p) => p.mem), 1);
    const diskMax = Math.max(...procs.map(diskTotal), 1024 * 1024);
    sorted.forEach((p) => {
      const r = rowFor(p);
      r._p = p;
      r.querySelector('.app-name b').textContent = p.name;
      r.querySelector('.app-name span').textContent = p.title !== p.name ? p.title : (p.count > 1 ? `${p.count} 個處理程序` : p.image);
      const set = (k, text, frac) => { const m = r.querySelector(`[data-k="${k}"]`); m.firstChild.textContent = text; m.lastChild.firstChild.style.width = clamp(frac, 0, 1) * 100 + '%'; m.classList.toggle('hot', frac > 0.6); };
      set('cpu', p.cpu.toFixed(1) + '%', p.cpu / 100);
      set('mem', fmtBytes(p.mem), p.mem / memMax);
      set('gpu', p.gpu.toFixed(0) + '%', p.gpu / 100);
      const disk = r.querySelector('.app-disk');
      disk.querySelector('.disk-read').textContent = '讀 ' + fmtIoRate(p.diskRead);
      disk.querySelector('.disk-write').textContent = '寫 ' + fmtIoRate(p.diskWrite);
      const total = diskTotal(p);
      disk.lastChild.hidden = total < 0;
      disk.lastChild.firstChild.style.width = Math.max(0, total) / diskMax * 100 + '%';
      r.classList.toggle('sorted-' + key, true);
      list.appendChild(r);
      if (!force) {
        const hist = procHist.get(p.pid) || { cpu: [], gpu: [] };
        recordSample(hist, p, hist.cpu.length ? now - lastSample : 0, 2000, 60);
        procHist.set(p.pid, hist);
      }
    });
    if (!force) lastSample = now;
    for (const [pid, r] of rows) {
      const old = first.get(pid);
      if (old == null) continue;
      const dy = old - r.getBoundingClientRect().top;
      if (Math.abs(dy) > 2) r.animate([{ transform: `translateY(${dy}px)` }, { transform: 'none' }], { duration: force ? 380 : 520, easing: 'cubic-bezier(.3,1.3,.5,1)' });
    }
    if (!procs.length) list.replaceChildren(emptyState('沒有開啟中的程式'));
  };
  el.update = render;
  return el;
}

function openApp(p) {
  const canvas = h('canvas.app-chart');
  const stats = h('div.app-stats');
  const scope = h('p.sub.app-disk-source');
  const body = [
    h('div.row.app-hero', h('img.app-ic.lg', { src: p.path ? `https://img.jellypanel/icon?s=128&p=${encodeURIComponent(p.path)}` : '' }),
      h('div.grow', h('div.app-hero-t', p.name), h('div.sub.ellipsis', p.title), h('div.sub.ellipsis.mono', p.path || p.image))),
    stats, scope, canvas,
    h('div.row.app-actions',
      h('button.gummy', { onclick: () => { bridge.call('procs.focus', { hwnd: p.hwnd }); s.close(); } }, h('span', { html: icon('switchTo') }), '切換過去'),
      h('button.gummy.ghost', { onclick: () => { bridge.call('procs.close', { hwnd: p.hwnd }); toast('已要求關閉 ' + p.name, 'close'); s.close(); } }, h('span', { html: icon('close') }), '關閉視窗'),
      h('span.sp'),
      holdButton({ label: '按住強制結束', ic: 'xCircle', onConfirm: async () => { await bridge.call('procs.kill', { pid: p.pid }).catch(() => {}); toast('已結束 ' + p.name, 'xCircle'); s.close(); } })),
  ];
  const s = sheet({ title: '程式詳細資料', body, wide: false });
  s.el.style.width = 'min(820px, 94vw)';
  const ch = spark(canvas, { colors: ['--accent', '--accent-2'], max: 100, points: 60 });
  const upd = (cur) => {
    stats.replaceChildren(
      statLine('CPU', h('b.num', cur.cpu.toFixed(1) + '%')),
      statLine('記憶體', h('b.num', fmtBytes(cur.mem))),
      statLine('GPU', h('b.num', cur.gpu.toFixed(0) + '%')),
      statLine('處理程序', h('b.num', String(cur.count))),
      statLine('磁碟讀取', h('b.num', fmtIoRate(cur.diskRead))),
      statLine('磁碟寫入', h('b.num', fmtIoRate(cur.diskWrite))),
      statLine('程序總 I/O 讀取', h('b.num', fmtIoRate(cur.ioRead))),
      statLine('程序總 I/O 寫入', h('b.num', fmtIoRate(cur.ioWrite))));
    scope.textContent = (diskTotal(cur) < 0 ? '磁碟取樣尚未取得。' : '') +
      '磁碟數值是 Windows 歸給這組程序的用量。程序總 I/O 也包含網路、管線與裝置傳輸。';
    const hist = procHist.get(p.pid);
    if (hist) ch.draw([hist.cpu, hist.gpu]);
  };
  upd(p);
  const off = live.on('procs', (list) => { const cur = list.find((x) => x.pid === p.pid); if (cur) upd(cur); });
  const obs = new MutationObserver(() => { if (!s.el.isConnected) { off(); obs.disconnect(); } });
  obs.observe(document.getElementById('overlays'), { childList: true });
}
