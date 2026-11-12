// The doodle board: draw with a finger or stylus, with the basics of 小畫家 — pen, eraser,
// paint-bucket fill, colors, sizes, undo/redo, clear, and saving pictures to Pictures.
import { h, clamp, cssVar, hexToRgb } from '../core/util.js';
import { icon } from '../core/icons.js';
import { sfx } from '../core/sound.js';
import { popIn, wobble } from '../core/spring.js';
import { slider, toast, confirmSheet } from '../ui/components.js';
import * as bridge from '../core/bridge.js';

const PALETTE = ['#1c1c1e', '#ffffff', '#8e8e93', '#e5484d', '#f76b15', '#ffc53d', '#46a758', '#12a594', '#0090ff', '#6e56cf', '#e93d82', '#ad7f58'];
const MAX_UNDO = 12;

let canvas, ctx, card, hint, saveBtn, undoBtn, redoBtn;
let color = '#1c1c1e', themeColor = true, size = 8, tool = 'pen';
let drawing = false, last = null, pxScale = 1;
let undoStack = [], redoStack = [], busy = false;
let saveTimer = 0, pendingImage = null;
let swatchEls = [];

const brushColor = () => (themeColor ? (cssVar('--accent') || '#ff6ea2') : color);

// ---------------------------------------------------------------- canvas plumbing

function blank() {
  ctx.fillStyle = '#ffffff';
  ctx.fillRect(0, 0, canvas.width, canvas.height);
}

/** Resize the bitmap to the card's device pixels, keeping whatever is drawn (anchored top-left). */
function syncSize() {
  const cw = Math.round(clamp(canvas.clientWidth, 1, 2048) * Math.min(2, window.devicePixelRatio || 1));
  const ch = Math.round(clamp(canvas.clientHeight, 1, 2048) * Math.min(2, window.devicePixelRatio || 1));
  if (cw === canvas.width && ch === canvas.height) return;
  let tmp = null;
  if (canvas.width > 0 && canvas.height > 0) {
    tmp = document.createElement('canvas');
    tmp.width = canvas.width; tmp.height = canvas.height;
    tmp.getContext('2d').drawImage(canvas, 0, 0);
  }
  canvas.width = cw; canvas.height = ch;
  ctx = canvas.getContext('2d', { willReadFrequently: true });
  blank();
  if (tmp) ctx.drawImage(tmp, 0, 0);
  pxScale = canvas.width / Math.max(1, canvas.clientWidth);
  applyPending();
}

/** A picture that arrived from the host before the canvas had its real size. */
function applyPending() {
  if (!pendingImage || canvas.clientWidth < 10) return;
  const src = pendingImage;
  pendingImage = null;
  const img = new Image();
  img.onload = () => { ctx.drawImage(img, 0, 0); };
  img.src = src;
}

function snapshot(cb) {
  if (canvas.toBlob) canvas.toBlob((b) => cb(b || null), 'image/png');
  else cb(null);
}

function restore(blob, done) {
  if (!blob) { done(); return; }
  const put = (bmp) => {
    ctx.save();
    ctx.beginPath();
    ctx.rect(0, 0, canvas.width, canvas.height);
    ctx.clip();
    ctx.drawImage(bmp, 0, 0);
    ctx.restore();
    if (bmp.close) bmp.close();
    done();
  };
  if (window.createImageBitmap) createImageBitmap(blob).then(put).catch(() => done());
  else {
    const img = new Image();
    img.onload = () => put(img);
    img.onerror = () => done();
    img.src = URL.createObjectURL(blob);
  }
}

function markDirty() {
  if (hint) { hint.remove(); hint = null; }
  scheduleAutosave(1200);
  syncBtns();
}

/** The drawing is sent to the host as a PNG so it survives a restart. */
function scheduleAutosave(ms) {
  clearTimeout(saveTimer);
  saveTimer = setTimeout(() => {
    snapshot((b) => {
      if (!b) return;
      try {
        const r = new FileReader();
        r.onload = () => bridge.send('draw.autosave', { data: r.result });
        r.readAsDataURL(b);
      } catch { /* ignore */ }
    });
  }, ms);
}

function syncBtns() {
  for (const [el, ok] of [[undoBtn, undoStack.length], [redoBtn, redoStack.length]]) {
    if (el) el.disabled = busy || !ok;
  }
}

function pushUndo() {
  snapshot((b) => {
    if (!b) return;
    undoStack.push(b);
    if (undoStack.length > MAX_UNDO) undoStack.shift();
    redoStack.length = 0;
    syncBtns();
  });
}

function undo() {
  if (busy || !undoStack.length) return;
  busy = true; sfx.soft();
  snapshot((cur) => {
    const prev = undoStack.pop();
    if (cur) redoStack.push(cur);
    restore(prev, () => { busy = false; markDirty(); });
  });
}

function redo() {
  if (busy || !redoStack.length) return;
  busy = true; sfx.soft();
  snapshot((cur) => {
    const next = redoStack.pop();
    if (cur) undoStack.push(cur);
    restore(next, () => { busy = false; markDirty(); });
  });
}

// ---------------------------------------------------------------- painting

function point(e) {
  const r = canvas.getBoundingClientRect();
  // Clamped to the last pixel: an index of width/height would read past the bitmap in floodFill.
  return {
    x: Math.round(Math.min(canvas.width - 1, Math.max(0, (e.clientX - r.left) * canvas.width / Math.max(1, r.width)))),
    y: Math.round(Math.min(canvas.height - 1, Math.max(0, (e.clientY - r.top) * canvas.height / Math.max(1, r.height)))),
  };
}

function widthFor(e) {
  let w = size;
  if (e.pointerType === 'pen' && e.pressure > 0) w = size * (0.35 + 0.65 * e.pressure);
  return Math.max(1.2, w * pxScale);
}

function strokeTo(p, w) {
  ctx.strokeStyle = tool === 'eraser' ? '#ffffff' : brushColor();
  ctx.lineWidth = w;
  ctx.lineCap = 'round';
  ctx.lineJoin = 'round';
  ctx.beginPath();
  ctx.moveTo(last.x, last.y);
  ctx.lineTo(p.x, p.y);
  ctx.stroke();
  last = p;
}

function dot(p, w) {
  ctx.fillStyle = tool === 'eraser' ? '#ffffff' : brushColor();
  ctx.beginPath();
  ctx.arc(p.x, p.y, w / 2, 0, Math.PI * 2);
  ctx.fill();
}

/** Scanline flood fill with a little tolerance, so anti-aliased edges are covered too. */
function floodFill(sx, sy, hex) {
  const w = canvas.width, hgt = canvas.height;
  const img = ctx.getImageData(0, 0, w, hgt);
  const d = img.data;
  const start = (sy * w + sx) * 4;
  const sr = d[start], sg = d[start + 1], sb = d[start + 2];
  const [fr, fg, fb] = hexToRgb(hex);
  if (Math.abs(sr - fr) < 2 && Math.abs(sg - fg) < 2 && Math.abs(sb - fb) < 2) return;
  const tol = 48 * 48;
  const match = (i) => {
    const dr = d[i] - sr, dg = d[i + 1] - sg, db = d[i + 2] - sb;
    return dr * dr + dg * dg + db * db <= tol;
  };
  const paint = (i) => { d[i] = fr; d[i + 1] = fg; d[i + 2] = fb; d[i + 3] = 255; };
  const stack = [[sx, sy]];
  while (stack.length) {
    const [x0, y] = stack.pop();
    let x = x0;
    while (x >= 0 && match((y * w + x) * 4)) x--;
    x++;
    let spanUp = false, spanDown = false;
    while (x < w && match((y * w + x) * 4)) {
      paint((y * w + x) * 4);
      if (y > 0) {
        const up = match(((y - 1) * w + x) * 4);
        if (up && !spanUp) { stack.push([x, y - 1]); spanUp = true; }
        else if (!up) spanUp = false;
      }
      if (y < hgt - 1) {
        const dn = match(((y + 1) * w + x) * 4);
        if (dn && !spanDown) { stack.push([x, y + 1]); spanDown = true; }
        else if (!dn) spanDown = false;
      }
      x++;
    }
  }
  ctx.putImageData(img, 0, 0);
}

// ---------------------------------------------------------------- toolbar

function toolBtn(name, ic, title, fn) {
  const b = h('button.jbtn.dtool', { title, html: icon(ic) });
  b.addEventListener('click', () => { sfx.soft(); fn(); });
  return b;
}

function selectSwatch(el) {
  for (const s of swatchEls) s.classList.toggle('on', s === el);
}

function buildToolbar(el) {
  const tools = h('div.dtools');
  const pen = toolBtn('pen', 'brush', '筆刷', () => { tool = 'pen'; syncTools(pen); });
  const eraser = toolBtn('eraser', 'eraser', '橡皮擦', () => { tool = 'eraser'; syncTools(eraser); });
  const fill = toolBtn('fill', 'fill', '填色', () => { tool = 'fill'; syncTools(fill); });
  const syncTools = (on) => { for (const b of [pen, eraser, fill]) b.classList.toggle('on', b === on); };
  syncTools(pen);
  tools.append(pen, eraser, fill);

  const swatches = h('div.dswatches');
  swatchEls = [];
  for (const c of PALETTE) {
    const s = h('button.dsw', { style: { background: c }, title: c });
    s.addEventListener('click', () => {
      sfx.tick();
      themeColor = false;
      color = c;
      selectSwatch(s);
    });
    swatches.appendChild(s);
    swatchEls.push(s);
  }
  const theme = h('button.dsw.dsw-theme', { title: '主題色' });
  theme.addEventListener('click', () => {
    sfx.tick();
    themeColor = true;
    selectSwatch(theme);
  });
  const custom = h('button.dsw.dsw-custom', { title: '自訂顏色', html: icon('plus') });
  const picker = h('input', { type: 'color', value: '#1c1c1e', style: { position: 'absolute', width: '1px', height: '1px', opacity: '0', border: '0', padding: '0' } });
  custom.appendChild(picker);
  custom.addEventListener('click', (e) => { e.stopPropagation(); picker.click(); });
  picker.addEventListener('input', () => {
    themeColor = false;
    color = picker.value;
    custom.style.background = picker.value;
    custom.classList.add('picked');
    selectSwatch(custom);
  });
  swatches.prepend(theme);
  swatches.appendChild(custom);
  swatchEls.unshift(theme);
  swatchEls.push(custom);
  selectSwatch(swatchEls[0]);

  const sizeSlider = slider({
    value: size, min: 2, max: 40, step: 1, ticks: 12,
    format: (v) => Math.round(v) + ' px',
    onInput: (v) => { size = v; },
  });
  sizeSlider.classList.add('dsize');

  undoBtn = toolBtn('undo', 'undo', '復原', undo);
  redoBtn = toolBtn('redo', 'redo', '重做', redo);
  const capBtn = toolBtn('cap', 'crop', '匯入螢幕截圖', async () => {
    sfx.tap();
    toast('正在擷取畫面…', 'info');
    try {
      const png = await bridge.call('screen.capture');
      const img = new Image();
      img.onload = () => {
        pushUndo();
        blank();
        // 等比縮放到畫布內並置中
        const k = Math.min(canvas.width / img.width, canvas.height / img.height, 1);
        const w = img.width * k, hh = img.height * k;
        ctx.drawImage(img, (canvas.width - w) / 2, (canvas.height - hh) / 2, w, hh);
        markDirty();
        sfx.success();
        toast('截圖已匯入，可以開始畫了', 'check');
      };
      img.onerror = () => toast('截圖匯入失敗', 'xCircle');
      img.src = 'data:image/png;base64,' + png;
    } catch { toast('截圖失敗', 'xCircle'); }
  });
  const clearBtn = toolBtn('clear', 'trash', '清除畫布', async () => {
    const ok = await confirmSheet({ title: '清除畫布？', text: '目前的畫作會被清掉。想保留的話，先按「存檔」。', ok: '清除', danger: true });
    if (!ok) return;
    pushUndo();
    blank();
    markDirty();
    sfx.pop(1.2);
  });
  saveBtn = toolBtn('save', 'save', '存到 圖片\\Jelly Panel 塗鴉', () => {
    sfx.boing();
    wobble(saveBtn, 0.18);
    snapshot((b) => {
      if (!b) { toast('沒有東西可以存', 'info'); return; }
      const r = new FileReader();
      r.onload = () => {
        bridge.call('draw.save', { data: r.result })
          .then(() => { sfx.success(); toast('已存到「圖片\\Jelly Panel 塗鴉」', 'check'); })
          .catch(() => toast('存檔失敗', 'xCircle'));
      };
      r.readAsDataURL(b);
    });
  });

  el.append(tools, swatches, sizeSlider, h('span.sp'), undoBtn, redoBtn, capBtn, clearBtn, saveBtn);
  syncBtns();
  popIn(el, 60);
}

// ---------------------------------------------------------------- page

export default {
  mount(el) {
    el.classList.add('draw-page');
    const head = h('div.page-head.draw-bar');
    buildToolbar(head);

    card = h('div.card.draw-card');
    canvas = h('canvas.draw-canvas');
    hint = h('div.draw-hint', '用手指或觸控筆在這裡畫畫');
    card.append(canvas, hint);
    el.append(head, card);

    ctx = canvas.getContext('2d', { willReadFrequently: true });
    blank();

    new ResizeObserver(() => syncSize()).observe(canvas);

    canvas.addEventListener('pointerdown', (e) => {
      if (!e.isPrimary || busy) return;
      try { canvas.setPointerCapture(e.pointerId); } catch { /* pointer already gone */ }
      const p = point(e);
      pushUndo();
      if (tool === 'fill') {
        floodFill(p.x, p.y, brushColor());
        sfx.pop(1.3);
        markDirty();
        return;
      }
      drawing = true;
      last = p;
      dot(p, widthFor(e));
      e.preventDefault();
    });
    canvas.addEventListener('pointermove', (e) => {
      if (!drawing || !e.isPrimary) return;
      const evs = e.getCoalescedEvents ? e.getCoalescedEvents() : [e];
      for (const ev of evs) strokeTo(point(ev), widthFor(ev));
      e.preventDefault();
    });
    const up = () => {
      if (!drawing) return;
      drawing = false;
      markDirty();
    };
    canvas.addEventListener('pointerup', up);
    canvas.addEventListener('pointercancel', up);

    bridge.call('draw.load').then((data) => {
      if (!data) return;
      if (hint) { hint.remove(); hint = null; }
      pendingImage = 'data:image/png;base64,' + data;
      applyPending();
    }).catch(() => { /* running outside the host */ });
  },
  show() {
    requestAnimationFrame(() => syncSize());
  },
  hide() {
    scheduleAutosave(150);
  },
};
