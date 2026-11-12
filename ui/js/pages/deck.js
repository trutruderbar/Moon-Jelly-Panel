import { h, uid, onSwipe, clamp } from '../core/util.js';
import { icon } from '../core/icons.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import { live } from '../core/live.js';
import { popIn, wobble, squish } from '../core/spring.js';
import { segmented, sheet, toast, confirmSheet } from '../ui/components.js';
import { deckButtons, runAction, appIconUrl, buttonImage, installedApps, PRESETS, fromPreset } from '../core/actions.js';

const COLS = 6, ROWS = 3, PER = COLS * ROWS;
const COLORS = ['#ff6ea2', '#ff8f6b', '#ffb321', '#20c997', '#2fb3ff', '#5b8cff', '#9b6bff', '#46284f'];
const ICONS = ['sparkle', 'star', 'heart', 'bolt', 'rocket', 'music', 'play', 'pause', 'next', 'prev', 'volume', 'mute', 'mic', 'micOff', 'crop', 'folder', 'globe', 'link', 'text', 'command', 'keyboard', 'mouse', 'display', 'desktop', 'lock', 'moon', 'power', 'gear', 'calc', 'copy', 'paste', 'cut', 'undo', 'smile', 'gamepad', 'youtube', 'photo', 'apps', 'layers', 'pulse', 'timer', 'trophy', 'candy', 'paw', 'search', 'refresh'];
const KEYS = ['esc', 'tab', 'enter', 'space', 'backspace', 'delete', 'up', 'down', 'left', 'right', 'home', 'end', 'pageup', 'pagedown', 'printscreen',
  ...'ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789'.split(''), ...Array.from({ length: 12 }, (_, i) => 'F' + (i + 1)), 'minus', 'plus', 'comma', 'period', 'slash'];
const KEY_LABEL = { esc: 'Esc', tab: 'Tab', enter: 'Enter', space: 'Space', backspace: '⌫', delete: 'Del', up: '↑', down: '↓', left: '←', right: '→', home: 'Home', end: 'End', pageup: 'PgUp', pagedown: 'PgDn', printscreen: 'PrtSc', minus: '-', plus: '=', comma: ',', period: '.', slash: '/', ctrl: 'Ctrl', shift: 'Shift', alt: 'Alt', win: 'Win' };
const keyLabel = (k) => KEY_LABEL[k] || k;

let root, grid, dots, editBtn, addBtn, list = [], page = 0, editing = false;

function tileEl(b) {
  const t = h('button.tile.deck-tile', { style: { '--c': b.color || 'var(--accent)' } },
    buttonImage(b, 96) ? h('img', { src: buttonImage(b, 96) }) : h('span.tile-ic', { html: icon(b.icon || 'sparkle') }),
    h('span.tile-label.ellipsis', b.label || ''),
    h('span.tile-x', { html: icon('close') }));
  t._b = b;
  return t;
}

/** C4: stateful tiles (mic mute) get a live on-air dot. */
function syncStates() {
  const a = live.audio;
  const mic = a && a.capture && a.defaultCapture ? (a.capture.find((d) => d.id === a.defaultCapture) || {}).mute : null;
  [...grid.querySelectorAll('.deck-tile')].forEach((t) => {
    if (t._b && t._b.action && t._b.action.type === 'mic' && mic !== null && mic !== undefined) {
      t.classList.add('stateful');
      t.classList.toggle('state-on', !!mic);
    }
  });
}

function render() {
  const pages = Math.max(1, Math.ceil((list.length + (editing ? 1 : 0)) / PER));
  page = clamp(page, 0, pages - 1);
  const slice = list.slice(page * PER, page * PER + PER);
  grid.replaceChildren(...slice.map(tileEl));
  if (editing && slice.length < PER) {
    const add = h('button.tile.deck-add', h('span', { html: icon('plus') }), h('span.tile-label', '新增'));
    add.addEventListener('click', () => edit(null));
    grid.appendChild(add);
  }
  root.classList.toggle('editing', editing);
  dots.replaceChildren(...(pages > 1 ? Array.from({ length: pages }, (_, i) => {
    const d = h('button.dot' + (i === page ? '.on' : ''));
    d.addEventListener('click', () => { page = i; render(); });
    return d;
  }) : []));
  [...grid.children].forEach((c, i) => popIn(c, i * 18));
  syncStates();
}

function save() { store.set('deck', list); }

// ---------------------------------------------------------------- drag to reorder (edit mode)
function initDrag() {
  let drag = null;
  grid.addEventListener('pointerdown', (e) => {
    if (!editing) return;
    const t = e.target.closest('.deck-tile');
    if (!t || e.target.closest('.tile-x')) return;
    drag = { t, x: e.clientX, y: e.clientY, moving: false, id: e.pointerId };
  });
  grid.addEventListener('pointermove', (e) => {
    if (!drag || e.pointerId !== drag.id) return;
    const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
    if (!drag.moving && Math.hypot(dx, dy) > 10) {
      drag.moving = true;
      try { grid.setPointerCapture(e.pointerId); } catch { /* pointer already gone */ }
      drag.t.classList.add('dragging');
      sfx.soft();
    }
    if (!drag.moving) return;
    drag.t.style.transform = `translate(${dx}px, ${dy}px) scale(1.08) rotate(${clamp(dx * 0.03, -6, 6)}deg)`;
    const over = [...grid.children].find((c) => {
      if (c === drag.t || !c.classList.contains('deck-tile')) return false;
      const r = c.getBoundingClientRect();
      return e.clientX > r.left && e.clientX < r.right && e.clientY > r.top && e.clientY < r.bottom;
    });
    if (over) {
      const tiles = [...grid.children];
      const from = tiles.indexOf(drag.t), to = tiles.indexOf(over);
      const first = new Map(tiles.map((c) => [c, c.getBoundingClientRect()]));
      if (from < to) over.after(drag.t); else over.before(drag.t);
      const r0 = first.get(drag.t), r1 = drag.t.getBoundingClientRect();
      drag.x += r1.left - r0.left; drag.y += r1.top - r0.top;
      drag.t.style.transform = `translate(${e.clientX - drag.x}px, ${e.clientY - drag.y}px) scale(1.08)`;
      for (const c of grid.children) {
        if (c === drag.t) continue;
        const a = first.get(c), b = c.getBoundingClientRect();
        if (a && (a.left !== b.left || a.top !== b.top)) c.animate([{ transform: `translate(${a.left - b.left}px, ${a.top - b.top}px)` }, { transform: 'none' }], { duration: 320, easing: 'cubic-bezier(.3,1.4,.5,1)' });
      }
      sfx.tick();
    }
  });
  const end = (e) => {
    if (!drag || e.pointerId !== drag.id) return;
    const d = drag;
    drag = null;
    if (!d.moving) return;
    d.t.classList.remove('dragging');
    d.t.style.transform = '';
    squish(d.t, 0.15);
    const order = [...grid.children].filter((c) => c._b).map((c) => c._b);
    list.splice(page * PER, order.length, ...order);
    save();
    d.t._dragged = true;
  };
  grid.addEventListener('pointerup', end);
  grid.addEventListener('pointercancel', end);
  grid.addEventListener('click', async (e) => {
    const t = e.target.closest('.deck-tile');
    if (!t) return;
    if (t._dragged) { t._dragged = false; return; }
    if (editing) {
      if (e.target.closest('.tile-x')) {
        list = list.filter((x) => x !== t._b);
        save();
        sfx.pop(0.8);
        t.animate([{ scale: '1', opacity: 1 }, { scale: '.3', opacity: 0 }], { duration: 220, easing: 'ease-in' }).onfinish = render;
        return;
      }
      edit(t._b);
      return;
    }
    sfx.pop(1.15);
    try { await runAction(t._b.action); } catch { toast('執行失敗', 'info'); }
  });
}

// ---------------------------------------------------------------- editor
function edit(orig) {
  const b = orig ? structuredClone(orig) : { id: uid(), label: '', icon: 'sparkle', color: COLORS[0], action: { type: 'keys', keys: [] } };
  const preview = h('div.ed-preview');
  const label = h('input.field', { value: b.label || '', placeholder: '名稱', maxlength: 24 });
  const pane = h('div.ed-pane');
  const look = h('div.ed-look');
  const types = [
    { value: 'app', label: '開啟程式', icon: 'apps' }, { value: 'preset', label: '常用動作', icon: 'bolt' },
    { value: 'keys', label: '快捷鍵', icon: 'keyboard' }, { value: 'url', label: '網址', icon: 'link' }, { value: 'text', label: '輸入文字', icon: 'text' },
    { value: 'http', label: 'Webhook', icon: 'globe' },
  ];
  let type = b.action.type === 'media' || b.action.type === 'power' || b.action.type === 'page' ? 'preset' : b.action.type;
  const drawPreview = () => {
    preview.replaceChildren(tileEl({ ...b, label: label.value || b.label }));
    look.style.display = b.app || b.file ? 'none' : '';
  };
  label.addEventListener('input', () => { b.label = label.value; drawPreview(); });

  const renderLook = () => {
    look.replaceChildren(
      h('div.ed-swatches', COLORS.map((c) => {
        const s = h('button.swatch' + (b.color === c ? '.on' : ''), { style: { background: c } });
        s.addEventListener('click', () => { b.color = c; renderLook(); drawPreview(); });
        return s;
      })),
      h('div.ed-icons', ICONS.map((n) => {
        const ib = h('button.ed-icon' + (b.icon === n ? '.on' : ''), { html: icon(n) });
        ib.addEventListener('click', () => { b.icon = n; delete b.app; delete b.file; renderLook(); drawPreview(); });
        return ib;
      })));
  };

  const renderPane = () => {
    pane.replaceChildren();
    if (type === 'app') {
      const search = h('input.field', { placeholder: '搜尋程式…' });
      const res = h('div.ed-apps');
      pane.append(search, res);
      installedApps().then((apps) => {
        const draw = () => {
          const q = search.value.trim().toLowerCase();
          const shown = apps.filter((a) => !q || a.name.toLowerCase().includes(q)).slice(0, 80);
          res.replaceChildren(...shown.map((a) => {
            const r = h('button.ed-app' + (b.action.type === 'app' && b.action.id === a.id ? '.on' : ''), h('img', { src: appIconUrl(a.id, 48), loading: 'lazy' }), h('span.ellipsis', a.name));
            r.addEventListener('click', () => {
              b.action = { type: 'app', id: a.id };
              b.app = a.id;
              delete b.file;
              if (!label.value || (orig && label.value === orig.label)) { label.value = a.name; b.label = a.name; }
              sfx.tap();
              draw();
              drawPreview();
            });
            return r;
          }));
        };
        search.addEventListener('input', draw);
        draw();
      });
    } else if (type === 'preset') {
      pane.append(h('div.ed-presets', PRESETS.map((p) => {
        const on = JSON.stringify(p.action) === JSON.stringify(b.action);
        const r = h('button.ed-preset' + (on ? '.on' : ''), { style: { '--c': p.color } }, h('span.tile-ic', { html: icon(p.icon) }), h('span', p.label));
        r.addEventListener('click', () => {
          const np = fromPreset(p.key);
          b.action = np.action; b.icon = np.icon; b.color = np.color; delete b.app; delete b.file;
          label.value = np.label; b.label = np.label;
          sfx.tap();
          renderPane(); renderLook(); drawPreview();
        });
        return r;
      })));
    } else if (type === 'keys') {
      if (b.action.type !== 'keys') b.action = { type: 'keys', keys: [] };
      delete b.app; delete b.file;
      const mods = ['ctrl', 'shift', 'alt', 'win'];
      const combo = h('div.ed-combo');
      const drawCombo = () => {
        const ks = b.action.keys;
        combo.replaceChildren(...(ks.length ? ks.map((k, i) => [i ? h('span.plus', '+') : null, h('kbd', keyLabel(k))]).flat() : [h('span.sub', '選擇按鍵組合')]));
      };
      const modRow = h('div.row', mods.map((m) => {
        const c = h('button.chip' + (b.action.keys.includes(m) ? '.on' : ''), keyLabel(m));
        c.addEventListener('click', () => {
          const ks = b.action.keys;
          if (ks.includes(m)) b.action.keys = ks.filter((x) => x !== m);
          else b.action.keys = [...mods.filter((x) => x === m || ks.includes(x)), ...ks.filter((x) => !mods.includes(x))];
          c.classList.toggle('on');
          drawCombo(); drawPreview();
        });
        return c;
      }));
      const keyGrid = h('div.ed-keys', KEYS.map((k) => {
        const kb = h('button.ed-key', keyLabel(k));
        kb.addEventListener('click', () => {
          b.action.keys = [...b.action.keys.filter((x) => mods.includes(x)), k];
          sfx.tick();
          drawCombo();
        });
        return kb;
      }));
      pane.append(combo, modRow, keyGrid);
      drawCombo();
    } else if (type === 'url') {
      if (b.action.type !== 'url') b.action = { type: 'url', url: 'https://' };
      delete b.app; delete b.file;
      const inp = h('input.field', { value: b.action.url, placeholder: 'https://… 或 spotify: / ms-settings:' });
      inp.addEventListener('input', () => { b.action.url = inp.value; });
      pane.append(inp);
    } else if (type === 'http') {
      if (b.action.type !== 'http') b.action = { type: 'http', url: 'https://', body: '' };
      delete b.app; delete b.file;
      const inp = h('input.field', { value: b.action.url, placeholder: 'https://api.example.com/... （按下時打這支 API）' });
      inp.addEventListener('input', () => { b.action.url = inp.value; });
      const bodyInp = h('textarea.field.ed-text', { placeholder: 'POST 內容（JSON，留空 = GET）' });
      bodyInp.value = b.action.body || '';
      bodyInp.addEventListener('input', () => { b.action.body = bodyInp.value; });
      pane.append(inp, bodyInp);
    } else if (type === 'text') {
      if (b.action.type !== 'text') b.action = { type: 'text', text: '' };
      delete b.app; delete b.file;
      const ta = h('textarea.field.ed-text', { placeholder: '按下時自動輸入這段文字' });
      ta.value = b.action.text;
      ta.addEventListener('input', () => { b.action.text = ta.value; });
      pane.append(ta);
    }
  };

  const seg = segmented({ options: types, value: type, wide: true, onChange: (v) => { type = v; renderPane(); drawPreview(); } });
  const saveBtn = h('button.gummy', h('span', { html: icon('check') }), '儲存');
  const delBtn = orig ? h('button.gummy.ghost', h('span', { html: icon('trash') }), '刪除') : null;
  const s = sheet({
    title: orig ? '編輯按鈕' : '新增按鈕', wide: true,
    body: [h('div.ed-top', preview, h('div.grow.col', label, look)), seg, pane, h('div.row.ed-foot', delBtn, h('span.sp'), saveBtn)],
  });
  saveBtn.addEventListener('click', () => {
    b.label = label.value.trim() || b.label || '按鈕';
    if (orig) list[list.indexOf(orig)] = b; else list.push(b);
    save();
    sfx.success();
    s.close();
    render();
  });
  if (delBtn) delBtn.addEventListener('click', async () => {
    if (!(await confirmSheet({ title: '刪除這個按鈕？', ok: '刪除', danger: true }))) return;
    list = list.filter((x) => x !== orig);
    save(); s.close(); render();
  });
  renderLook();
  renderPane();
  drawPreview();
}

export default {
  async mount(el) {
    root = el;
    el.classList.add('deck-page');
    grid = h('div.deck-grid');
    dots = h('div.deck-dots');
    editBtn = h('button.gummy.ghost', h('span', { html: icon('edit') }), h('span', '編輯'));
    addBtn = h('button.gummy.sm', h('span', { html: icon('plus') }), '新增');
    editBtn.addEventListener('click', () => {
      editing = !editing;
      editBtn.className = editing ? 'gummy' : 'gummy ghost';
      editBtn.lastChild.textContent = editing ? '完成' : '編輯';
      addBtn.style.display = editing ? '' : 'none';
      sfx.boing();
      render();
    });
    addBtn.style.display = 'none';
    addBtn.addEventListener('click', () => edit(null));
    el.append(h('div.page-head', h('span.sp'), addBtn, editBtn), grid, dots);
    onSwipe(grid, {
      left: () => { if (!editing) { page++; render(); } },
      right: () => { if (!editing) { page--; render(); } },
    }, 80);
    initDrag();
    list = await deckButtons();
    render();
    live.on('audio', syncStates);
    live.refreshAudio();
    store.on('deck', (v) => { if (Array.isArray(v) && v !== list) { list = v; } });
  },
  show() { if (grid && grid.children.length) [...grid.children].forEach((c, i) => popIn(c, i * 15)); },
};
void wobble;
