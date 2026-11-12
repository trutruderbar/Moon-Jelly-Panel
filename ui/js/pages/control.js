import { h, throttle, clamp, onLongPress } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { popIn, wobble, squish } from '../core/spring.js';
import * as bridge from '../core/bridge.js';
import { segmented, slider, toggle, knob, emptyState, holdButton, toast, confirmSheet } from '../ui/components.js';
import { formIcon } from './home.js';

let panes = {}, tab, subs = { meters: null, mic: null }, root;

// ================================================================ audio

function deviceCards(kind) {
  const wrap = h('div.devs');
  const render = () => {
    const a = live.audio;
    if (!a) return;
    const list = kind === 'capture' ? a.capture : a.render;
    const def = kind === 'capture' ? a.defaultCapture : a.defaultRender;
    wrap.replaceChildren(...(list || []).map((d) => {
      const c = h('button.dev-card' + (d.id === def ? '.on' : ''),
        h('div.dev-ic', { html: icon(kind === 'capture' ? 'mic' : formIcon(d.form)) }),
        h('div.grow', h('div.dev-name.ellipsis', d.iface || d.name), h('div.sub.ellipsis', d.desc || ''),
          h('div.bar', h('i', { style: { width: Math.round((d.volume || 0) * 100) + '%' } }))));
      c.addEventListener('click', async () => {
        if (d.id === def) { wobble(c, 0.1); return; }
        sfx.pop();
        squish(c, 0.12);
        try { live.audio = await bridge.call('audio.default', { id: d.id }); live.emit('audio', live.audio); toast('已切換到 ' + (d.iface || d.name), kind === 'capture' ? 'mic' : formIcon(d.form)); } catch { /* ignore */ }
      });
      return c;
    }));
  };
  live.on('audio', render);
  render();
  return wrap;
}

function audioPane() {
  const send = throttle((v) => bridge.call('audio.volume', { value: v }).catch(() => {}), 50);
  const kb = knob({ label: '主音量', onInput: (v) => { if (live.audio) live.audio.volume = v; send(v); } });
  const mute = h('button.gummy.ghost', h('span', { html: icon('volume') }), h('span', '靜音'));
  const mixer = h('div.mixer');
  const el = h('div.ctl-audio',
    h('div.card.ctl-devs', h('div.card-title', h('span', { html: icon('speaker') }), h('span', '喇叭外放選擇')), deviceCards('render')),
    h('div.card.ctl-master', h('div.card-title', h('span', { html: icon('volume') }), h('span', '音量轉輪')), h('div.master-knob', kb), mute),
    h('div.card.ctl-mixer', h('div.card-title', h('span', { html: icon('sliders') }), h('span', '音量混音器')), mixer));
  mute.addEventListener('click', () => {
    const a = live.audio;
    if (!a) return;
    a.mute = !a.mute;
    bridge.call('audio.mute', { mute: a.mute }).catch(() => {});
    renderMaster();
  });
  const renderMaster = () => {
    const a = live.audio;
    if (!a) return;
    kb.setValue(Math.max(0, a.volume));
    mute.classList.toggle('on', !!a.mute);
    mute.style.setProperty('--c', a.mute ? 'var(--bad)' : '');
    mute.className = a.mute ? 'gummy' : 'gummy ghost';
    mute.querySelector('span').innerHTML = icon(a.mute ? 'mute' : 'volume');
    mute.lastChild.textContent = a.mute ? '已靜音' : '靜音';
  };
  live.on('audio', renderMaster);
  renderMaster();

  let sv = -1;
  const sendSess = throttle((key, v) => bridge.call('audio.session', { key, volume: v }).catch(() => {}), 60);
  const loadMixer = async () => {
    let list = [];
    try { list = await bridge.call('audio.sessions'); } catch { /* ignore */ }
    mixer.replaceChildren(...list.map((s) => {
      const sl = slider({ value: s.volume, vertical: true, onInput: (v) => sendSess(s.key, v) });
      const ic = s.path ? h('img', { src: `https://img.jellypanel/icon?s=64&p=${encodeURIComponent(s.path)}` }) : h('span.sysic', { html: icon('volume') });
      const btn = h('button.mix-ic' + (s.mute ? '.muted' : ''), ic);
      btn.addEventListener('click', () => {
        s.mute = !s.mute;
        btn.classList.toggle('muted', s.mute);
        bridge.call('audio.session', { key: s.key, mute: s.mute }).catch(() => {});
        sfx.tap();
      });
      const col = h('div.mix-col', { dataset: { key: s.key } }, h('div.mix-slider', sl), btn, h('div.mix-name.ellipsis', s.name));
      col._sl = sl;
      return col;
    }));
    if (!list.length) mixer.replaceChildren(emptyState('沒有程式在播放聲音'));
  };
  el.onMeters = (m) => {
    if (m.sv !== sv) { sv = m.sv; loadMixer(); }
    kb.setLevel(Math.max(m.l, m.r));
    for (const col of mixer.children) {
      if (col._sl && m.s[col.dataset.key] !== undefined) col._sl.setMeter(m.s[col.dataset.key] * 1.1);
    }
  };
  el.refresh = loadMixer;
  return el;
}

// ================================================================ mic

function micPane() {
  const body = h('div.ctl-mic');
  let level = null;
  const render = () => {
    const a = live.audio;
    if (!a) return;
    if (!a.capture || !a.capture.length) {
      body.replaceChildren(h('div.card.mic-empty', emptyState('沒有偵測到麥克風，接上之後這裡就會出現', 'sad')));
      return;
    }
    if (body.querySelector('.mic-big')) { sync(); return; }
    const big = h('button.mic-big', h('span', { html: icon('mic') }), h('b'));
    big.addEventListener('click', () => {
      const a2 = live.audio;
      a2.micMute = !a2.micMute;
      bridge.call('audio.mute', { capture: true, mute: a2.micMute }).catch(() => {});
      sfx.boing();
      squish(big, 0.2);
      sync();
    });
    const sendVol = throttle((v) => bridge.call('audio.volume', { capture: true, value: v }).catch(() => {}), 60);
    const vol = slider({ value: Math.max(0, a.micVolume), onInput: (v) => { live.audio.micVolume = v; sendVol(v); } });
    const test = toggle({ value: false, onChange: (v) => setTest(v) });
    level = h('div.mic-level', h('i'));
    body.replaceChildren(
      h('div.card.mic-main', big, h('div.mic-side',
        h('div.card-title', h('span', { html: icon('mic') }), h('span', '麥克風音量')), vol,
        h('div.row', h('span.grow.label', '試音'), test), level)),
      h('div.card.ctl-devs', h('div.card-title', h('span', { html: icon('mic') }), h('span', '輸入裝置')), deviceCards('capture')));
    body._vol = vol;
    body._big = big;
    sync();
  };
  const sync = () => {
    const a = live.audio;
    if (!body._big || !a) return;
    body._big.classList.toggle('muted', !!a.micMute);
    body._big.querySelector('span').innerHTML = icon(a.micMute ? 'micOff' : 'mic');
    body._big.querySelector('b').textContent = a.micMute ? '已靜音' : '收音中';
    body._vol.setValue(Math.max(0, a.micVolume));
  };
  const setTest = (on) => {
    if (on && !subs.mic) subs.mic = bridge.subscribe('mic');
    if (!on && subs.mic) { subs.mic(); subs.mic = null; }
  };
  live.on('audio', render);
  render();
  body.onMeters = (m) => { if (level) level.firstChild.style.width = clamp(m.mic * 140, 0, 100) + '%'; };
  body.stopTest = () => setTest(false);
  return body;
}

// ================================================================ mouse

function mousePane() {
  const el = h('div.ctl-mouse');
  const speedVal = h('b.big-num');
  const speed = slider({ min: 1, max: 20, step: 1, value: 10, format: (v) => String(v), onInput: (v) => { speedVal.textContent = v; }, onChange: (v) => apply({ speed: v }) });
  const accel = toggle({ onChange: (v) => apply({ accel: v }) });
  const scrollVal = h('b.big-num');
  const scroll = slider({ min: 1, max: 20, step: 1, value: 3, format: (v) => v + ' 行', onInput: (v) => { scrollVal.textContent = v; }, onChange: (v) => apply({ scroll: v }) });
  const dblVal = h('b.big-num');
  const dbl = slider({ min: 200, max: 900, step: 10, value: 500, format: (v) => v + ' ms', onInput: (v) => { dblVal.textContent = v; }, onChange: (v) => apply({ dblclick: v }) });
  const tester = h('button.dbl-test', { html: '<svg viewBox="0 0 100 86"><path d="M8 72C5 40 22 10 50 10s45 30 42 62c-1 9-18 11-42 11S9 81 8 72z" fill="url(#emg2)"/><defs><linearGradient id="emg2" x1="0" y1="0" x2="0" y2="1"><stop offset="0" style="stop-color:var(--accent)"/><stop offset="1" style="stop-color:var(--accent-2)"/></linearGradient></defs><ellipse cx="34" cy="26" rx="12" ry="7" fill="#fff" opacity=".55"/><circle cx="36" cy="46" r="5" fill="#4a2840"/><circle cx="64" cy="46" r="5" fill="#4a2840"/><path d="M44 58q6 5 12 0" stroke="#4a2840" stroke-width="4" fill="none" stroke-linecap="round"/></svg>' });
  tester.addEventListener('dblclick', () => {
    sfx.boing();
    tester.animate([{ transform: 'translateY(0) scale(1)' }, { transform: 'translateY(-60px) scale(.9,1.1) rotate(-8deg)' }, { transform: 'translateY(0) scale(1.15,.85)' }, { transform: 'translateY(-12px) scale(.97,1.03)' }, { transform: 'none' }], { duration: 700, easing: 'ease-out' });
  });
  tester.addEventListener('click', () => squish(tester, 0.1));
  const row = (ic, title, ctl, val) => h('div.card.mouse-row', h('div.s-ic', { html: icon(ic) }), h('div.mouse-t', h('b', title), val || null), h('div.grow', ctl));
  el.append(
    row('mouse', '指標速度', speed, speedVal),
    h('div.card.mouse-row', h('div.s-ic', { html: icon('focus') }), h('div.mouse-t.grow', h('b', '提高指標精確度')), accel),
    row('list', '滾輪一次捲動', scroll, scrollVal),
    h('div.card.mouse-row.dbl', h('div.s-ic', { html: icon('hand') }), h('div.mouse-t', h('b', '連按兩下速度'), dblVal), h('div.grow', dbl), tester),
  );
  const apply = async (patch) => {
    try { const m = await bridge.call('sys.mouseSet', patch); sync(m); sfx.soft(); } catch { /* ignore */ }
  };
  const sync = (m) => {
    speed.setValue(m.speed); speedVal.textContent = m.speed;
    accel.setValue(m.accel);
    scroll.setValue(m.scroll > 0 ? m.scroll : 20); scrollVal.textContent = m.scroll > 0 ? m.scroll : '整頁';
    dbl.setValue(m.dblclick); dblVal.textContent = m.dblclick;
  };
  el.refresh = async () => { try { sync(await bridge.call('sys.mouse')); } catch { /* ignore */ } };
  return el;
}

// ================================================================ display & power

function powerPane() {
  const el = h('div.ctl-power');
  const bright = h('div.bright-list');
  const plans = h('div');
  const modes = h('div');
  const actions = h('div.power-grid');
  const tile = (ic, label, fn, c) => {
    const b = h('button.power-tile', { style: { '--c': c } }, h('span.pt-ic', { html: icon(ic) }), h('span', label));
    b.addEventListener('click', () => { sfx.tap(); fn(); });
    return b;
  };
  actions.append(
    tile('lock', '鎖定', () => bridge.call('sys.power', { action: 'lock' }), '#5b8cff'),
    tile('moon', '睡眠', () => bridge.call('sys.power', { action: 'sleep' }), '#9b6bff'),
    tile('displayOff', '關閉螢幕', () => bridge.call('sys.power', { action: 'displayoff' }), '#46284f'),
    holdButton({ label: '登出', ic: 'logout', color: '#ffae3d', onConfirm: () => bridge.call('sys.power', { action: 'signout' }), cls: 'power-hold' }),
    holdButton({ label: '重新啟動', ic: 'restart', color: '#ff8f3d', onConfirm: () => bridge.call('sys.power', { action: 'restart' }), cls: 'power-hold' }),
    holdButton({ label: '關機', ic: 'power', color: '#ff5872', onConfirm: () => bridge.call('sys.power', { action: 'shutdown' }), cls: 'power-hold' }),
  );
  const brightCard = h('div.card.ctl-bright', h('div.card-title', h('span', { html: icon('sun') }), h('span', '螢幕亮度')), bright);

  // ---- 遊戲模式 (A1)：關通知 + 效能全開，離開自動還原
  const gameTgl = toggle({
    value: live.gameOn,
    onChange: async (v) => {
      try {
        const info = await bridge.call('game.set', { on: v });
        live.gameOn = !!info.on;
        document.documentElement.classList.toggle('gaming', !!info.on);
        sfx.success();
        toast(info.on ? '遊戲模式：通知已關、電源全開' : '已離開遊戲模式，設定還原', v ? 'gamepad' : 'moon');
      } catch { toast('切換失敗', 'xCircle'); }
    },
  });
  const autoTgl = toggle({
    value: store.get('game.auto') ?? true,
    onChange: (v) => { store.set('game.auto', v); bridge.send('game.auto', { on: v }); sfx.tap(); },
  });
  const gameCard = h('div.card.ctl-game',
    h('div.card-title', h('span', { html: icon('gamepad') }), h('span', '遊戲模式'), h('span.sp'), gameTgl),
    h('div.sub', '關閉 Windows 通知、電源切高效能、待機暫停；離開時自動還原'),
    h('div.row.auto-row', h('span', '全螢幕遊戲自動開啟'), h('span.sp'), autoTgl));

  // ---- 睡眠計時器 (A6)
  const sleepInfo = h('span.sub');
  const sleepSeg = segmented({
    options: [{ value: 0, label: '關' }, { value: 15, label: '15 分' }, { value: 30, label: '30 分' }, { value: 60, label: '1 小時' }, { value: 120, label: '2 小時' }],
    value: 0, small: true,
    onChange: async (v) => {
      try {
        const info = await bridge.call('sleep.set', { min: v });
        live.sleepAt = info.sleepAt ? new Date(info.sleepAt) : null;
        sfx.tick();
        toast(v ? `電腦將在 ${v} 分鐘後睡眠` : '已取消睡眠計時', 'moon');
        tickSleep();
      } catch { /* ignore */ }
    },
  });
  const tickSleep = () => {
    if (!live.sleepAt) { sleepInfo.textContent = ''; return; }
    const r = Math.max(0, Math.ceil((live.sleepAt - Date.now()) / 60000));
    sleepInfo.textContent = r ? `約 ${Math.floor(r / 60)} 小時 ${r % 60} 分後睡眠` : '正在睡眠…';
  };
  const sleepCard = h('div.card.ctl-sleep',
    h('div.card-title', h('span', { html: icon('moon') }), h('span', '睡眠計時器'), h('span.sp'), sleepInfo),
    sleepSeg);
  setInterval(tickSleep, 30000);
  bridge.call('game.get').then((info) => {
    live.gameOn = !!info.on;
    document.documentElement.classList.toggle('gaming', !!info.on);
    gameTgl.setValue(info.on);
    if (info.sleepAt) { live.sleepAt = new Date(info.sleepAt); tickSleep(); }
  }).catch(() => {});

  el.append(
    gameCard,
    sleepCard,
    brightCard,
    h('div.card.ctl-plan', h('div.card-title', h('span', { html: icon('bolt') }), h('span', '電源計畫')), plans, modes),
    h('div.card.ctl-actions', h('div.card-title', h('span', { html: icon('power') }), h('span', '電源'), h('span.sp'), h('span.sub', '重要動作請按住')), actions));

  const loadBright = async () => {
    let list = [];
    try { list = await bridge.call('sys.monitors'); } catch { /* ignore */ }
    // Screens whose brightness can't be controlled are simply not listed; no controllable screen, no card.
    list = list.filter((m) => m.supported);
    brightCard.style.display = list.length ? '' : 'none';
    el.classList.toggle('no-bright', !list.length);
    const touch = live.win && live.win.screens ? (live.win.screens.find((s) => s.touch) || {}).name : null;
    bright.replaceChildren(...list.map((m) => {
      const sl = slider({ value: m.value / 100, onInput: throttle((v) => bridge.send('sys.brightness', { id: m.id, value: Math.round(v * 100) }), 120) });
      return h('div.bright-row', h('div.s-ic', { html: icon('display') }),
        h('div.bright-name', h('b.ellipsis', m.name), m.device === touch ? h('span.badge', '觸控螢幕') : null),
        h('div.grow', sl));
    }));
  };
  const loadPower = async () => {
    let p = null;
    try { p = await bridge.call('sys.powerState'); } catch { return; }
    plans.replaceChildren(segmented({
      options: p.plans.map((x) => ({ value: x.id, label: x.name })), value: p.active, wide: true,
      onChange: async (v) => { await bridge.call('sys.plan', { id: v }).catch(() => {}); loadPower(); },
    }));
    const balanced = p.active === '381b4222-f694-41f0-9685-ff5bb260df2e';
    modes.replaceChildren(...(p.overlay && balanced ? [h('div.label', { style: { margin: '14px 0 8px' } }, '電源模式'), segmented({
      options: [{ value: 'efficiency', label: '最佳能源效率', icon: 'moon' }, { value: 'balanced', label: '平衡', icon: 'sliders' }, { value: 'performance', label: '最佳效能', icon: 'rocket' }],
      value: p.overlay, wide: true,
      onChange: (v) => bridge.call('sys.overlay', { mode: v }).catch(() => {}),
    })] : []));
  };
  el.refresh = () => { loadBright(); loadPower(); };
  return el;
}

// ================================================================ 工具（剪貼簿 / OCR / 計算機）

function toolsPane() {
  let listEl, calcVal = '0', mem = 0, lastExpr = '';

  // ---- 剪貼簿歷史：點=貼回、長按=釘選、×=刪除
  const load = async () => {
    let items = [];
    try { items = await bridge.call('clip.list'); } catch { items = []; }
    listEl.replaceChildren(...items.map((it) => {
      const row = it.kind === 'img'
        ? h('button.clip-row' + (it.pin ? '.pinned' : ''), h('img.clip-thumb', { src: 'data:image/jpeg;base64,' + it.thumb }), h('span.clip-meta', '圖片 · ' + it.t), h('span.clip-x', { html: icon('close') }))
        : h('button.clip-row' + (it.pin ? '.pinned' : ''), h('span.clip-text', it.text || ''), h('span.clip-meta', (it.pin ? '📌 ' : '') + it.t), h('span.clip-x', { html: icon('close') }));
      row.addEventListener('click', async () => {
        sfx.pop(1.2);
        squish(row, 0.1);
        try {
          const ok = await bridge.call('clip.paste', { i: it.i });
          if (ok) toast('已貼回剛剛的視窗', 'paste');
        } catch { toast('貼上失敗', 'xCircle'); }
      });
      onLongPress(row, async () => {
        sfx.tick();
        await bridge.call('clip.pin', { i: it.i }).catch(() => {});
        load();
      });
      row.querySelector('.clip-x').addEventListener('click', async (e) => {
        e.stopPropagation();
        sfx.soft();
        await bridge.call('clip.delete', { i: it.i }).catch(() => {});
        load();
      });
      return row;
    }));
    if (!items.length) listEl.replaceChildren(emptyState('複製任何文字或圖片，這裡會留下最近 20 筆'));
  };

  // ---- 框選擷取：全螢幕遮罩上拖拉範圍，放開後才真正截圖（看得到選了哪裡）
  const pickRegion = () => new Promise((resolve) => {
    const ov = h('div.pick-overlay');
    const box = h('div.pick-rect.hidden');
    const hint = h('div.pick-hint', '拖曳選取要辨識的範圍，放開後擷取');
    const cancel = h('button.pick-cancel', '取消');
    ov.append(hint, box, cancel);
    let sx = 0, sy = 0, drag = false;
    const move = (e) => {
      box.style.left = Math.min(sx, e.clientX) + 'px';
      box.style.top = Math.min(sy, e.clientY) + 'px';
      box.style.width = Math.abs(e.clientX - sx) + 'px';
      box.style.height = Math.abs(e.clientY - sy) + 'px';
      box.classList.remove('hidden');
    };
    ov.addEventListener('pointerdown', (e) => {
      if (e.target === cancel) return;
      try { ov.setPointerCapture(e.pointerId); } catch { /* pointer already gone */ }
      drag = true; sx = e.clientX; sy = e.clientY;
      hint.style.display = 'none';
      move(e);
    });
    ov.addEventListener('pointermove', (e) => { if (drag) move(e); });
    const done = (e) => {
      if (!drag) return;
      drag = false;
      const r = { x: Math.min(sx, e.clientX), y: Math.min(sy, e.clientY), w: Math.abs(e.clientX - sx), h: Math.abs(e.clientY - sy) };
      ov.remove();
      resolve(r.w > 12 && r.h > 12 ? r : null);
    };
    ov.addEventListener('pointerup', done);
    ov.addEventListener('pointercancel', () => { ov.remove(); resolve(null); });
    cancel.addEventListener('click', () => { ov.remove(); resolve(null); });
    document.body.appendChild(ov);
  });

  const ocr = async () => {
    sfx.tap();
    const r = await pickRegion();
    if (!r) return;
    await new Promise((res) => setTimeout(res, 400)); // 等遮罩完全消失才截圖
    toast('正在辨識文字…', 'info');
    try {
      const png = await bridge.call('screen.capture', { x: r.x, y: r.y, w: r.w, h: r.h });
      const text = await bridge.call('ocr.text', { data: png });
      if (!text) { toast('框選的範圍裡沒有找到文字', 'info'); return; }
      await bridge.call('clip.add', { text });
      sfx.success();
      toast('已擷取 ' + text.length + ' 個字', 'check');
      load();
    } catch (e) { toast(e.message || '擷取失敗', 'xCircle'); }
  };

  const clearBtn = h('button.chip', h('span', { html: icon('trash') }), '清空');
  clearBtn.addEventListener('click', async () => {
    sfx.tap();
    const ok = await confirmSheet({ title: '清空剪貼簿？', text: '釘選的項目會保留。', ok: '清空', danger: true });
    if (!ok) return;
    try { const n = await bridge.call('clip.clear'); toast(n ? '已清空 ' + n + ' 筆' : '沒有東西可清', 'trash'); } catch { }
    load();
  });
  const ocrBtn = h('button.gummy', h('span', { html: icon('crop') }), '框選擷取文字');
  ocrBtn.addEventListener('click', ocr);
  listEl = h('div.clip-list');

  // ---- 計算機：算式記錄 + √ / x² / 1/x / ± / 記憶體（M+ / MR）
  const hist = h('div.calc-hist');
  const disp = h('div.calc-disp.num', '0');
  const grid = h('div.calc-grid');
  const plain = () => (/^-?[0-9]+$|^-?[0-9]+\.[0-9]+$/.test(calcVal) ? Number(calcVal) : null);
  const round = (v) => (isFinite(v) ? String(Math.round(v * 1e10) / 1e10) : '錯誤');
  const update = () => {
    disp.textContent = calcVal;
    disp.classList.toggle('err', calcVal === '錯誤');
    hist.textContent = lastExpr;
  };
  const fn = (k) => {
    if (k === 'm+') {
      const v = plain();
      if (v != null) { mem += v; toast('記憶體 ' + mem, 'calc'); }
      return;
    }
    if (k === 'mr') { calcVal = String(mem); update(); return; }
    const v = plain();
    if (v == null) { calcVal = '錯誤'; update(); return; }
    if (k === 'sqrt') calcVal = v < 0 ? '錯誤' : round(Math.sqrt(v));
    else if (k === 'sqr') calcVal = round(v * v);
    else if (k === 'inv') calcVal = v === 0 ? '錯誤' : round(1 / v);
    else if (k === 'neg') calcVal = String(-v);
    update();
  };
  const push = (s) => {
    if (s === 'C') { calcVal = '0'; lastExpr = ''; }
    else if (s === 'B') calcVal = calcVal.length > 1 ? calcVal.slice(0, -1) : '0';
    else if (s === '=') {
      try {
        if (!/^[0-9+\-*/().%\s]+$/.test(calcVal)) throw new Error();
        const r = Function('"use strict";return (' + calcVal.replace(/%/g, '/100') + ')')();
        if (!isFinite(r)) throw new Error();
        lastExpr = calcVal + ' =';
        calcVal = String(Math.round(r * 1e10) / 1e10);
      } catch { lastExpr = calcVal + ' ='; calcVal = '錯誤'; }
    }
    else calcVal = calcVal === '0' || calcVal === '錯誤' ? s : calcVal + s;
    update();
  };
  const FUNC = [['√', 'sqrt'], ['x²', 'sqr'], ['1/x', 'inv'], ['±', 'neg'], ['M+', 'm+'], ['MR', 'mr']];
  const funcRow = h('div.calc-func');
  for (const [label, k] of FUNC) {
    const b = h('button.calc-key.fn', label);
    b.addEventListener('click', () => { sfx.tick(); fn(k); });
    funcRow.appendChild(b);
  }
  const B1 = [['C', 'c'], ['(', '('], [')', ')'], ['÷', '/'], ['7', '7'], ['8', '8'], ['9', '9'], ['×', '*'], ['4', '4'], ['5', '5'], ['6', '6'], ['−', '-'], ['1', '1'], ['2', '2'], ['3', '3'], ['+', '+'], ['0', '0'], ['.', '.'], ['⌫', 'B'], ['=', '=']];
  for (const [label, val] of B1) {
    const b = h('button.calc-key' + (label === '=' ? '.eq' : ''), label);
    b.addEventListener('click', () => { sfx.tick(); push(val); });
    grid.appendChild(b);
  }
  disp.addEventListener('click', async () => {
    if (calcVal === '0' || calcVal === '錯誤') return;
    sfx.pop(1.2);
    await bridge.call('clip.add', { text: calcVal }).catch(() => {});
    toast('已複製 ' + calcVal, 'check');
  });

  // ---- 版面：左剪貼簿（直向長列表）、右計算機
  const el = h('div.ctl-tools',
    h('div.card.ctl-clip',
      h('div.card-title', h('span', { html: icon('paste') }), h('span', '剪貼簿'), h('span.sp'), clearBtn, ocrBtn),
      listEl),
    h('div.tools-right',
      h('div.card.calc-card', h('div.card-title', h('span', { html: icon('calc') }), h('span', '計算機'), h('span.sp'), h('span.sub', '點結果複製')), hist, disp, funcRow, grid)));
  load();
  el.refresh = load;
  return el;
}

// ================================================================ page

function setTab(t) {
  tab = t;
  store.set('control.tab', t);
  for (const k in panes) panes[k].classList.toggle('hidden', k !== t);
  popIn(panes[t]);
  panes[t].refresh && panes[t].refresh();
  sync();
}

function sync() {
  const on = root.classList.contains('on');
  const want = on && (tab === 'audio' || tab === 'mic');
  if (want && !subs.meters) subs.meters = bridge.subscribe('meters');
  if (!want && subs.meters) { subs.meters(); subs.meters = null; }
  if ((!on || tab !== 'mic') && panes.mic) panes.mic.stopTest();
}

const TABS = [
  { value: 'audio', label: '音訊', icon: 'volume' },
  { value: 'mic', label: '麥克風', icon: 'mic' },
  { value: 'mouse', label: '滑鼠', icon: 'mouse' },
  { value: 'power', label: '螢幕與電源', icon: 'sun' },
  { value: 'tools', label: '工具', icon: 'paste' },
];

export default {
  mount(el) {
    root = el;
    el.classList.add('control-page');
    tab = store.get('control.tab');
    panes = { audio: audioPane(), mic: micPane(), mouse: mousePane(), power: powerPane(), tools: toolsPane() };
    const head = h('div.page-head');
    el.append(head, h('div.ctl-body', panes.audio, panes.mic, panes.mouse, panes.power, panes.tools));
    // The microphone tab only exists while a microphone is plugged in.
    let hasMic = null;
    const buildTabs = () => {
      const a = live.audio;
      const mic = !!(a && a.capture && a.capture.length);
      if (mic === hasMic) return;
      hasMic = mic;
      if (!mic && tab === 'mic') tab = 'audio';
      head.replaceChildren(segmented({ options: TABS.filter((t) => mic || t.value !== 'mic'), value: tab, onChange: setTab }));
      for (const k in panes) panes[k].classList.toggle('hidden', k !== tab);
    };
    buildTabs();
    live.on('audio', buildTabs);
    live.on('meters', (m) => { if (tab === 'audio') panes.audio.onMeters(m); if (tab === 'mic') panes.mic.onMeters(m); });
  },
  show() {
    setTimeout(() => { sync(); panes[tab].refresh && panes[tab].refresh(); }, 0);
    live.refreshAudio();
  },
  hide() { sync(); },
};
