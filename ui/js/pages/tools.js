// 工具頁：剪貼簿歷史（點一下貼回剛剛的視窗、長按釘選）、螢幕 OCR 擷取文字、觸控計算機。
import { h, onLongPress } from '../core/util.js';
import { icon } from '../core/icons.js';
import { sfx } from '../core/sound.js';
import { popIn, squish } from '../core/spring.js';
import * as bridge from '../core/bridge.js';
import { emptyState, toast } from '../ui/components.js';

let listEl, timer = 0, calcVal = '0';

async function load() {
  let items = [];
  try { items = await bridge.call('clip.list'); } catch { items = []; }
  listEl.replaceChildren(...items.map((it) => {
    const row = it.kind === 'img'
      ? h('button.clip-row' + (it.pin ? '.pinned' : ''), h('img.clip-thumb', { src: 'data:image/jpeg;base64,' + it.thumb }), h('span.clip-meta', '圖片 · ' + it.t))
      : h('button.clip-row' + (it.pin ? '.pinned' : ''), h('span.clip-text', it.text || ''), h('span.clip-meta', (it.pin ? '📌 ' : '') + it.t));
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
    return row;
  }));
  if (!items.length) listEl.replaceChildren(emptyState('複製任何文字或圖片，這裡會留下最近 20 筆（長按可釘選）'));
}

async function ocr() {
  sfx.tap();
  toast('正在擷取螢幕文字…', 'info');
  try {
    const png = await bridge.call('screen.capture');
    const text = await bridge.call('ocr.text', { data: png });
    if (!text) { toast('沒有找到文字', 'info'); return; }
    await bridge.call('clip.add', { text });
    sfx.success();
    toast('已擷取 ' + text.length + ' 個字', 'check');
    load();
  } catch (e) { toast(e.message || '擷取失敗', 'xCircle'); }
}

const B1 = [['C', 'c'], ['(', ')'], ['%', '%'], ['÷', '/'], ['7', '7'], ['8', '8'], ['9', '9'], ['×', '*'], ['4', '4'], ['5', '5'], ['6', '6'], ['−', '-'], ['1', '1'], ['2', '2'], ['3', '3'], ['+', '+'], ['0', '0'], ['.', '.'], ['⌫', 'B'], ['=', '=']];

function buildCalc(el) {
  const disp = h('div.calc-disp.num', '0');
  const grid = h('div.calc-grid');
  const push = (s) => {
    if (s === 'C') calcVal = '0';
    else if (s === 'B') calcVal = calcVal.length > 1 ? calcVal.slice(0, -1) : '0';
    else if (s === '=') {
      try {
        if (!/^[0-9+\-*/().%\s]+$/.test(calcVal)) throw new Error();
        // % 當作除以 100
        const r = Function('"use strict";return (' + calcVal.replace(/%/g, '/100') + ')')();
        calcVal = isFinite(r) ? String(Math.round(r * 1e10) / 1e10) : '錯誤';
      } catch { calcVal = '錯誤'; }
    }
    else calcVal = calcVal === '0' || calcVal === '錯誤' ? s : calcVal + s;
    disp.textContent = calcVal;
    disp.classList.toggle('err', calcVal === '錯誤');
  };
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
  el.append(h('div.card.calc-card', h('div.card-title', h('span', { html: icon('calc') }), h('span', '計算機'), h('span.sp'), h('span.sub', '點結果複製')), disp, grid));
}

export default {
  mount(el) {
    el.classList.add('tools-page');
    const ocrBtn = h('button.gummy', h('span', { html: icon('crop') }), '擷取螢幕文字');
    ocrBtn.addEventListener('click', ocr);
    listEl = h('div.clip-list');
    el.append(
      h('div.page-head',
        h('div.ph-title', h('span', { html: icon('paste') }), h('b', '工具'), h('span.ph-count.sub', '剪貼簿 · 計算機')),
        h('span.sp'), ocrBtn),
      listEl,
      h('div.tools-fill'));
    buildCalc(el);
    popIn(el, 80);
    load();
  },
  show() {
    load();
    clearInterval(timer);
    timer = setInterval(load, 4000);
  },
  hide() { clearInterval(timer); },
};
