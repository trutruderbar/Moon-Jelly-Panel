import { h, fmtBytes, fmtRateParts, fmtUptime, clamp, throttle } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { popIn, wobble } from '../core/spring.js';
import * as bridge from '../core/bridge.js';
import { segmented, sheet, holdButton, toast, emptyState, bar } from '../ui/components.js';
import { spark, ringSvg, setRing } from '../ui/chart.js';
import { visualizer } from '../ui/visualizer.js';
import { appsPane } from './monitor.apps.js';
import { fpsView } from '../ui/fps.js';

let root, panes = {}, tab, subs = { procs: null, ping: null, meters: null };

// ================================================================ overview

function statLine(label, valueEl) {
  return h('div.stat', h('span.stat-k', label), valueEl);
}

function cpuCard() {
  const ring = h('div.ring-box', { html: ringSvg(160, 16) }, h('div.ring-center', h('div.ring-val.big-num'), h('div.ring-sub')));
  const cores = h('div.core-grid');
  const freq = h('b.num'), temp = h('b.num'), threads = h('b.num');
  const canvas = h('canvas.mon-chart');
  const name = h('span.mon-name.ellipsis');
  const el = h('div.card.mon-card', { style: { gridArea: 'cpu' } },
    h('div.card-title', h('span', { html: icon('cpu') }), name),
    h('div.mon-top', ring, h('div.mon-side', cores, h('div.stats3', statLine('時脈', freq), statLine('溫度', temp), statLine('核心 / 執行緒', threads)))),
    canvas);
  const ch = spark(canvas, { colors: ['--accent'], max: 100, points: 90 });
  let cells = [];
  // classes: per logical CPU, 1 = performance core, 0 = efficiency core, null = not a hybrid CPU (no labels).
  const build = (n, classes) => {
    cores.replaceChildren();
    cells = [];
    for (let i = 0; i < n; i++) {
      const kind = classes ? (classes[i] > 0 ? 'p' : 'e') : 'p';
      const c = h('div.core.' + kind, h('i'), classes ? h('span', kind.toUpperCase()) : null);
      cores.appendChild(c);
      cells.push(c);
    }
    cores.style.gridTemplateColumns = `repeat(${Math.ceil(n / 4)}, 1fr)`;
  };
  el.setStatic = (s) => {
    name.textContent = s.cpuName || 'CPU';
    threads.textContent = `${s.cores} / ${s.threads}`;
    const classes = s.coreClass || [];
    const hybrid = new Set(classes).size > 1;
    const max = Math.max(0, ...classes);
    build(s.threads || 8, hybrid ? classes.map((c) => (c === max ? 1 : 0)) : null);
  };
  el.update = (s) => {
    if (!s.cpu) return;
    el.querySelector('.ring-val').innerHTML = `${Math.round(s.cpu.total)}<span class="unit">%</span>`;
    el.querySelector('.ring-sub').textContent = '使用率';
    setRing(ring, s.cpu.total);
    // Values a PC can't provide (clock speed, temperature without a sensor tool) are left out, not shown as "–".
    freq.textContent = s.cpu.mhz ? (s.cpu.mhz / 1000).toFixed(2) + ' GHz' : '';
    freq.parentElement.style.display = s.cpu.mhz ? '' : 'none';
    const t = s.hw && s.hw.cpuTemp;
    temp.textContent = t ? Math.round(t) + '°C' : '';
    temp.parentElement.style.display = t ? '' : 'none';
    cores.style.display = s.cpu.cores.length ? '' : 'none';
    if (!cells.length && s.cpu.cores.length) build(s.cpu.cores.length);
    s.cpu.cores.forEach((v, i) => { if (cells[i]) cells[i].firstChild.style.height = clamp(v, 0, 100) + '%'; });
    ch.draw([live.hist.cpu]);
  };
  return el;
}

function gpuCard() {
  const ring = h('div.ring-box', { html: ringSvg(160, 16) }, h('div.ring-center', h('div.ring-val.big-num'), h('div.ring-sub', '使用率')));
  const name = h('span.mon-name.ellipsis');
  const temp = h('div.big-num.gpu-temp');
  const vram = bar(), power = bar('warn');
  const vramT = h('span.num'), powerT = h('span.num');
  const clk = h('b.num'), mclk = h('b.num'), fan = h('b.num'), enc = h('b.num');
  const canvas = h('canvas.mon-chart');
  const tempRow = h('div.row', h('span', { html: icon('thermo') }), temp);
  const vramRow = h('div.meter-row', h('div.row.sp', h('span.stat-k', '顯示記憶體'), vramT), vram);
  const powerRow = h('div.meter-row', h('div.row.sp', h('span.stat-k', '功耗'), powerT), power);
  const clkS = statLine('核心', clk), mclkS = statLine('記憶體', mclk), fanS = statLine('風扇', fan), encS = statLine('編碼 / 解碼', enc);
  const frameValue = h('b.num'), frameRow = statLine('程式 FPS', frameValue);
  const el = h('div.card.mon-card', { style: { gridArea: 'gpu' } },
    h('div.card-title', h('span', { html: icon('gpu') }), name),
    h('div.mon-top', ring, h('div.mon-side', tempRow, vramRow, powerRow, h('div.stats4', clkS, mclkS, fanS, encS), frameRow)),
    canvas);
  const ch = spark(canvas, { colors: ['--accent', '--warn'], max: 100, points: 90 });
  const show = (node, on) => { node.style.display = on ? '' : 'none'; };
  el.setStatic = (s) => { const g = s.gpus && s.gpus[0]; name.textContent = g ? g.name : 'GPU'; };
  el.update = (s) => {
    const frame = fpsView(live.fps, live.fpsInfo, s.hz);
    frameValue.textContent = frame.active ? frame.value : frame.label;
    frameRow.title = frame.title;
    const g = s.gpu && s.gpu[0];
    if (!g) return;
    el.querySelector('.ring-val').innerHTML = `${g.util ?? 0}<span class="unit">%</span>`;
    setRing(ring, g.util || 0);
    // Only NVIDIA cards report temperature, power and clocks; other GPUs show what they have.
    show(tempRow, g.temp != null);
    if (g.temp != null) {
      temp.innerHTML = `${g.temp}<span class="unit">°C</span>`;
      temp.style.color = g.temp >= 80 ? 'var(--bad)' : g.temp >= 70 ? 'var(--warn)' : '';
    }
    show(vramRow, !!g.memTotal);
    if (g.memTotal) { vram.set(g.memUsed / g.memTotal); vramT.textContent = `${fmtBytes(g.memUsed)} / ${fmtBytes(g.memTotal, 0)}`; }
    show(powerRow, g.power != null && !!g.powerLimit);
    if (g.power != null && g.powerLimit) { power.set(g.power / g.powerLimit); powerT.textContent = `${Math.round(g.power)} / ${g.powerLimit} W`; }
    show(clkS, g.clock != null); clk.textContent = g.clock + ' MHz';
    show(mclkS, g.memClock != null); mclk.textContent = g.memClock + ' MHz';
    show(fanS, g.fan != null); fan.textContent = g.fan + '%';
    const hasEnc = g.enc != null;
    show(encS, hasEnc);
    enc.textContent = hasEnc ? `${g.enc}% / ${g.dec ?? 0}%` : '';
    ch.draw(g.temp != null ? [live.hist.gpu, live.hist.gpuTemp] : [live.hist.gpu]);
  };
  return el;
}

function memCard() {
  const ring = h('div.ring-box', { html: ringSvg(160, 16) }, h('div.ring-center', h('div.ring-val.big-num'), h('div.ring-sub', '已使用')));
  const used = h('b.num'), avail = h('b.num'), kind = h('b.num');
  const commit = bar(), commitT = h('span.num');
  const canvas = h('canvas.mon-chart');
  const el = h('div.card.mon-card', { style: { gridArea: 'mem' } },
    h('div.card-title', h('span', { html: icon('memory') }), h('span', '記憶體')),
    h('div.mon-top.col1', ring, h('div.mon-side',
      h('div.stats2', statLine('已使用', used), statLine('可用', avail)),
      statLine('規格', kind),
      h('div.meter-row', h('div.row.sp', h('span.stat-k', '認可'), commitT), commit))),
    canvas);
  const ch = spark(canvas, { colors: ['--accent-2'], max: 100, points: 90 });
  el.setStatic = (s) => { kind.textContent = s.memType ? `${s.memType}-${s.memSpeed} ×${s.memSticks}` : fmtBytes(s.memTotal, 0); };
  el.update = (s) => {
    if (!s.mem) return;
    el.querySelector('.ring-val').innerHTML = `${s.mem.pct}<span class="unit">%</span>`;
    setRing(ring, s.mem.pct);
    used.textContent = fmtBytes(s.mem.used);
    avail.textContent = fmtBytes(s.mem.total - s.mem.used);
    commit.set(s.mem.commitUsed / s.mem.commitTotal);
    commitT.textContent = `${fmtBytes(s.mem.commitUsed)} / ${fmtBytes(s.mem.commitTotal, 0)}`;
    ch.draw([live.hist.mem]);
  };
  return el;
}

function diskCard() {
  const list = h('div.disk-list.scroll-y');
  const el = h('div.card.mon-card', { style: { gridArea: 'disk' } }, h('div.card-title', h('span', { html: icon('disk') }), h('span', '磁碟')), list);
  const rows = new Map();
  let models = {};
  el.setStatic = (s) => { models = {}; for (const d of s.disks || []) models[d.index] = d; };
  el.update = (s) => {
    if (!s.disks) return;
    const disks = [...s.disks].sort((a, b) => {
      const la = a.volumes[0] ? a.volumes[0].letter : 'Z~', lb = b.volumes[0] ? b.volumes[0].letter : 'Z~';
      return la.localeCompare(lb);
    });
    disks.forEach((d) => {
      let r = rows.get(d.index);
      const m = models[d.index] || {};
      if (!r) {
        r = h('div.disk', h('div.disk-head', h('span.badge.disk-kind'), h('span.disk-model.ellipsis'), h('span.sp'), h('span.disk-rw.num')), h('div.disk-vols'), h('div.disk-act', h('i')));
        rows.set(d.index, r);
      }
      list.appendChild(r);
      r.querySelector('.disk-kind').textContent = m.kind || 'DISK';
      r.querySelector('.disk-model').textContent = m.model || ('Disk ' + d.index);
      const [rv, ru] = fmtRateParts(d.read), [wv, wu] = fmtRateParts(d.write);
      r.querySelector('.disk-rw').innerHTML = `<span class="r">↓ ${rv} ${ru}</span><span class="w">↑ ${wv} ${wu}</span>`;
      r.querySelector('.disk-act i').style.width = d.active + '%';
      const vols = r.querySelector('.disk-vols');
      vols.replaceChildren(...d.volumes.map((v) => {
        const pct = 1 - v.free / v.total;
        const b = bar(pct > 0.9 ? 'bad' : pct > 0.75 ? 'warn' : '');
        b.set(pct);
        return h('div.vol-row', h('b', v.letter), h('div.grow', b), h('span.num.sub', `${fmtBytes(v.total - v.free, 0)} / ${fmtBytes(v.total, 0)}`), v.label ? h('span.sub.vol-label.ellipsis', v.label) : null);
      }));
      r.classList.toggle('novol', !d.volumes.length);
    });
  };
  return el;
}

function netCard() {
  const down = h('div.big-num.net-v'), up = h('div.big-num.net-v');
  const ping = h('b.num'), ip = h('b.num'), link = h('b.num'), adapter = h('span.sub.ellipsis');
  const canvas = h('canvas.mon-chart.tall');
  const el = h('div.card.mon-card', { style: { gridArea: 'net' } },
    h('div.card-title', h('span', { html: icon('globe') }), h('span', '網路'), h('span.sp'), adapter),
    h('div.net-row', h('div.net-col', h('span.net-k.down', '↓ 下載'), down), h('div.net-col', h('span.net-k.up', '↑ 上傳'), up)),
    canvas,
    h('div.stats3', statLine('延遲', ping), statLine('IP', ip), statLine('連線速度', link)));
  const ch = spark(canvas, { colors: ['--accent', '--accent-2'], minMax: 128 * 1024, points: 90 });
  el.update = (s) => {
    if (!s.net) return;
    const [dv, du] = fmtRateParts(s.net.down), [uv, uu] = fmtRateParts(s.net.up);
    down.innerHTML = `${dv}<span class="unit">${du}</span>`;
    up.innerHTML = `${uv}<span class="unit">${uu}</span>`;
    ping.textContent = s.net.ping >= 0 ? s.net.ping + ' ms' : '–';
    ping.style.color = s.net.ping > 80 ? 'var(--bad)' : s.net.ping > 40 ? 'var(--warn)' : s.net.ping >= 0 ? 'var(--good)' : '';
    ip.textContent = s.net.ip || '–';
    link.textContent = s.net.speed ? (s.net.speed >= 1e9 ? s.net.speed / 1e9 + ' Gbps' : s.net.speed / 1e6 + ' Mbps') : '–';
    adapter.textContent = s.net.desc || '';
    ch.draw([live.hist.down, live.hist.up]);
  };
  return el;
}

function sysCard() {
  const os = h('div.sys-os'), host = h('div.sub');
  const up = h('b.num'), procs = h('b.num'), threads = h('b.num'), handles = h('b.num'), board = h('b.ellipsis'), batt = h('b.num');
  const fans = h('div.fans');
  const boardLine = statLine('主機板', board), battLine = statLine('電池', batt);
  battLine.style.display = 'none';
  const el = h('div.card.mon-card', { style: { gridArea: 'sys' } },
    h('div.card-title', h('span', { html: icon('window') }), h('span', '系統')),
    os, host,
    h('div.stats2', statLine('開機時間', up), statLine('處理程序', procs), statLine('執行緒', threads), statLine('控制代碼', handles)),
    battLine, boardLine, fans);
  el.setStatic = (s) => {
    os.innerHTML = `${s.os || 'Windows'} <span class="badge">${s.osVersion || ''}</span>`;
    host.textContent = `${s.host || ''} · 組建 ${s.osBuild || ''}`;
    board.textContent = s.board || '';
    boardLine.style.display = s.board ? '' : 'none';
  };
  el.update = (s) => {
    if (s.sys) {
      up.textContent = fmtUptime(s.sys.uptime);
      procs.textContent = s.sys.procs;
      threads.textContent = s.sys.threads.toLocaleString();
      handles.textContent = s.sys.handles.toLocaleString();
    }
    battLine.style.display = s.battery ? '' : 'none';
    if (s.battery) {
      const b = s.battery;
      batt.textContent = `${b.pct}%` + (b.charging ? '・充電中' : b.plugged ? '・已接電源' : b.mins > 0 ? `・剩 ${Math.floor(b.mins / 60)} 小時 ${b.mins % 60} 分` : '');
    }
    if (s.hw && s.hw.fans && s.hw.fans.length) {
      fans.replaceChildren(...s.hw.fans.slice(0, 6).map((f) => h('span.chip', h('span', { html: icon('fan') }), `${f.rpm} rpm`)));
    }
  };
  return el;
}

function overview() {
  const cards = [cpuCard(), gpuCard(), memCard(), diskCard(), netCard(), sysCard()];
  const el = h('div.mon-grid', cards);
  const applyStatic = (s) => {
    if (!s) return;
    cards.forEach((c) => c.setStatic && c.setStatic(s));
    // No live GPU numbers on this PC: drop the GPU card and let CPU take the space.
    cards[1].style.display = s.gpuLive === false ? 'none' : '';
    el.classList.toggle('no-gpu', s.gpuLive === false);
  };
  applyStatic(live.static);
  live.on('static', applyStatic);
  el.update = (s) => cards.forEach((c) => c.update && c.update(s));
  el.cards = cards;
  return el;
}

// ================================================================ audio

function audioPane() {
  const canvas = h('canvas.viz-canvas');
  const viz = visualizer(canvas, { style: store.get('viz.style') });
  const styles = segmented({
    options: [{ value: 'bars', icon: 'bars', title: '柱狀' }, { value: 'wave', icon: 'wave', title: '波形' }, { value: 'ring', icon: 'ring', title: '環形' }, { value: 'blob', icon: 'blob', title: '果凍' }],
    value: store.get('viz.style'), small: true,
    onChange: (v) => { store.set('viz.style', v); viz.setStyle(v); },
  });
  const vuL = h('div.vu', h('i'), h('b'));
  const vuR = h('div.vu', h('i'), h('b'));
  const apps = h('div.lvl-list.scroll-y');
  const el = h('div.audio-pane',
    h('div.card.viz-card', h('div.card-title', h('span', { html: icon('wave') }), h('span', '系統音浪'), h('span.sp'), styles), canvas),
    h('div.card.vu-card', h('div.card-title', h('span', { html: icon('volume') }), h('span', '左 / 右聲道')), h('div.vu-pair', vuL, vuR), h('div.vu-lab', h('span', 'L'), h('span', 'R'))),
    h('div.card.lvl-card', h('div.card-title', h('span', { html: icon('apps') }), h('span', '各程式音量')), apps));
  const peaks = { l: 0, r: 0, lv: 0, rv: 0 };
  let sessions = [], sv = -1;
  const loadSessions = async () => {
    try { sessions = await bridge.call('audio.sessions'); } catch { sessions = []; }
    apps.replaceChildren(...sessions.map((s) => h('div.lvl-row', { dataset: { key: s.key } },
      s.path ? h('img.app-ic.sm', { src: `https://img.jellypanel/icon?s=48&p=${encodeURIComponent(s.path)}` }) : h('span.app-ic.sm.sysic', { html: icon('volume') }),
      h('span.ellipsis.lvl-name', s.name), h('div.lvl-bar', h('i')))));
    if (!sessions.length) apps.replaceChildren(emptyState('目前沒有程式在發出聲音'));
  };
  el.onMeters = (m) => {
    for (const side of ['l', 'r']) {
      const v = m[side];
      peaks[side + 'v'] = v > peaks[side + 'v'] ? v : peaks[side + 'v'] * 0.86;
      if (v >= peaks[side]) peaks[side] = v; else peaks[side] = Math.max(0, peaks[side] - 0.012);
    }
    vuL.firstChild.style.height = peaks.lv * 100 + '%';
    vuR.firstChild.style.height = peaks.rv * 100 + '%';
    vuL.lastChild.style.bottom = peaks.l * 100 + '%';
    vuR.lastChild.style.bottom = peaks.r * 100 + '%';
    if (m.sv !== sv) { sv = m.sv; loadSessions(); }
    for (const row of apps.children) {
      const k = row.dataset.key;
      if (k && m.s[k] !== undefined) row.querySelector('.lvl-bar i').style.width = Math.min(100, m.s[k] * 110) + '%';
    }
  };
  el.refresh = loadSessions;
  void viz;
  return el;
}

// ================================================================ page

function setTab(t) {
  tab = t;
  store.set('monitor.tab', t);
  for (const k in panes) panes[k].classList.toggle('hidden', k !== t);
  popIn(panes[t]);
  syncSubs();
  if (t === 'audio') panes.audio.refresh();
}

function syncSubs() {
  const want = { procs: tab === 'apps', ping: tab === 'overview', meters: tab === 'audio' };
  for (const k in want) {
    if (want[k] && !subs[k] && root.classList.contains('on')) subs[k] = bridge.subscribe(k);
    if ((!want[k] || !root.classList.contains('on')) && subs[k]) { subs[k](); subs[k] = null; }
  }
}

export default {
  mount(el) {
    root = el;
    el.classList.add('monitor-page');
    tab = store.get('monitor.tab');
    const seg = segmented({
      options: [{ value: 'overview', label: '總覽', icon: 'pulse' }, { value: 'apps', label: '程式', icon: 'apps' }, { value: 'audio', label: '音浪', icon: 'wave' }],
      value: tab, onChange: setTab,
    });
    panes = { overview: overview(), apps: appsPane(), audio: audioPane() };
    el.append(h('div.page-head', seg), h('div.mon-body', panes.overview, panes.apps, panes.audio));
    for (const k in panes) panes[k].classList.toggle('hidden', k !== tab);
    const onStats = throttle((s) => { if (tab === 'overview' && root.classList.contains('on')) panes.overview.update(s); }, 300);
    live.on('stats', onStats);
    if (live.stats) panes.overview.update(live.stats);
    live.on('procs', (p) => { if (tab === 'apps') panes.apps.update(p); });
    live.on('meters', (m) => { if (tab === 'audio') panes.audio.onMeters(m); });
  },
  show() {
    setTimeout(syncSubs, 0);
    if (live.stats) panes.overview.update(live.stats);
    if (tab === 'audio') panes.audio.refresh();
  },
  hide() {
    for (const k in subs) if (subs[k]) { subs[k](); subs[k] = null; }
  },
};
void wobble;
