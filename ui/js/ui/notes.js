// 首頁的便條卡：多頁筆記 + 待辦清單（B5），內容自動儲存到 %APPDATA%\JellyPanel\notes.json。
import { h } from '../core/util.js';
import { icon } from '../core/icons.js';
import { store } from '../core/store.js';
import { sfx } from '../core/sound.js';
import * as bridge from '../core/bridge.js';
import { registerFlush } from '../core/persistence.js';
import { confirmSheet, toast } from './components.js';

export function notesCard() {
  const tabs = h('div.note-tabs');
  const area = h('textarea.note-area', { placeholder: '想到什麼就寫下來…' });
  const todoList = h('div.todo-list');
  const todoInput = h('input.todo-input', { placeholder: '加一個待辦，按 Enter…' });
  const todoBox = h('div.todo-box.hidden', todoList, todoInput);
  const addBtn = h('button.jbtn.sm', { title: '新增便條', html: icon('plus') });
  const addTodoBtn = h('button.jbtn.sm', { title: '新增待辦清單', html: icon('check') });
  const delBtn = h('button.jbtn.sm', { title: '刪除這則便條', html: icon('trash') });
  const el = h('div.card.note', { style: { gridArea: 'note' } },
    h('div.card-title', h('span', { html: icon('note') }), h('span', '便條'), h('span.sp'), addBtn, addTodoBtn, delBtn), tabs, area, todoBox);

  let notes = [], sel = 0, saveTimer = 0;
  let loaded = false, dirty = false, revision = 0, pendingSave = Promise.resolve();
  const controls = [area, todoInput, addBtn, addTodoBtn, delBtn];
  controls.forEach(c => { c.disabled = true; });
  const isTodo = (n) => n && n.type === 'todo';

  const titleOf = (n) => {
    if (isTodo(n)) {
      const first = (n.items || []).find((x) => x.x && x.x.trim());
      return first ? '✓ ' + (first.x.length > 10 ? first.x.slice(0, 10) + '…' : first.x) : '新待辦';
    }
    const line = (n.text || '').split('\n').map((s) => s.trim()).find(Boolean);
    return line ? (line.length > 12 ? line.slice(0, 12) + '…' : line) : '新便條';
  };

  const renderTabs = () => {
    tabs.replaceChildren(...notes.map((n, i) => {
      const t = h('button.note-tab' + (i === sel ? '.on' : ''), titleOf(n));
      t.addEventListener('click', () => { if (i !== sel) { sfx.tick(); select(i); } });
      return t;
    }));
    const active = tabs.children[sel];
    if (active) tabs.scrollTo({ left: Math.max(0, active.offsetLeft - 8), behavior: 'smooth' });
  };

  /** Notes are saved as a whole; typing debounces, and switching, deleting, blurring or closing flush right away. */
  const saveNow = () => {
    clearTimeout(saveTimer);
    pendingSave = pendingSave.catch(() => {}).then(async () => {
      if (!loaded || !dirty) return;
      const saving = revision;
      await bridge.call('notes.save', { notes: structuredClone(notes) });
      if (saving === revision) dirty = false;
    });
    return pendingSave;
  };
  const saveQuietly = () => saveNow().catch(() => toast('便條儲存失敗，內容仍保留在畫面，請稍後再試', 'xCircle'));
  const save = (soon) => { dirty = true; revision++; clearTimeout(saveTimer); saveTimer = setTimeout(saveQuietly, soon ? 500 : 0); };
  registerFlush(saveNow);

  const select = (i) => {
    sel = Math.max(0, Math.min(i, notes.length - 1));
    const n = notes[sel];
    const todo = isTodo(n);
    area.classList.toggle('hidden', todo);
    todoBox.classList.toggle('hidden', !todo);
    if (todo) renderTodo(n);
    else area.value = n ? n.text || '' : '';
    renderTabs();
    store.set('note.last', n && n.id);
  };

  const addNote = (kind) => {
    const n = kind === 'todo'
      ? { id: Math.random().toString(36).slice(2, 10), type: 'todo', items: [], t: Date.now() }
      : { id: Math.random().toString(36).slice(2, 10), text: '', t: Date.now() };
    notes.unshift(n);
    select(0);
    save(true);
    sfx.pop(1.2);
    if (kind !== 'todo') try { area.focus(); } catch { /* not focusable right now */ }
    else try { todoInput.focus(); } catch { }
  };

  addBtn.addEventListener('click', () => addNote('note'));
  addTodoBtn.addEventListener('click', () => addNote('todo'));
  delBtn.addEventListener('click', async () => {
    if (!notes.length) return;
    const n = notes[sel];
    if (notes.length === 1) {
      if (isTodo(n) ? !(n.items || []).length : !n.text) return;
      const ok = await confirmSheet({ title: '清空這則便條？', ok: '清空', danger: true });
      if (!ok) return;
      if (isTodo(n)) n.items = []; else n.text = '';
      select(sel);
      save(true);
      return;
    }
    const ok = await confirmSheet({ title: `刪除「${titleOf(n)}」？`, text: '這則便條會被刪掉，救不回來。', ok: '刪除', danger: true });
    if (!ok) return;
    notes.splice(sel, 1);
    select(Math.max(0, sel - 1));
    save(true);
    toast('便條已刪除', 'trash');
  });

  area.addEventListener('input', () => {
    const n = notes[sel];
    if (!n) return;
    n.text = area.value;
    n.t = Date.now();
    const active = tabs.children[sel];
    if (active) active.textContent = titleOf(n);
    save(true);
  });
  area.addEventListener('blur', saveQuietly);
  window.addEventListener('beforeunload', saveQuietly);
  el.flushNotes = saveQuietly;

  // ---- 待辦清單 (B5)：打勾、劃掉、完成的沉底
  const renderTodo = (n) => {
    const items = n.items || [];
    const sorted = items.map((x, i) => ({ x, i })).sort((a, b) => (a.x.d ? 1 : 0) - (b.x.d ? 1 : 0));
    todoList.replaceChildren(...sorted.map(({ x, i }) => {
      const row = h('div.todo-row' + (x.d ? '.done' : ''), h('i.tcheck', { html: icon('check') }), h('span.ellipsis', x.x), h('button.tdel', { html: icon('close') }));
      row.addEventListener('click', (e) => {
        if (e.target.closest('.tdel')) {
          items.splice(i, 1);
          sfx.soft();
        } else {
          x.d = !x.d;
          sfx.tick();
        }
        n.t = Date.now();
        renderTodo(n);
        renderTabs();
        save(true);
      });
      return row;
    }));
    if (!items.length) todoList.appendChild(h('div.todo-empty', '還沒有待辦，下面加一個'));
  };
  todoInput.addEventListener('keydown', (e) => {
    if (e.key !== 'Enter') return;
    const v = todoInput.value.trim();
    if (!v) return;
    const n = notes[sel];
    if (!isTodo(n)) return;
    (n.items = n.items || []).push({ x: v, d: false });
    todoInput.value = '';
    n.t = Date.now();
    renderTodo(n);
    renderTabs();
    save(true);
    sfx.tick();
  });

  bridge.call('notes.list').then((list) => {
    notes = (list || []).map((n) => ({
      id: n.id || Math.random().toString(36).slice(2, 10),
      type: n.type, text: n.text || '', items: Array.isArray(n.items) ? n.items : [], t: n.t || 0,
    }));
    if (!notes.length) notes = [{ id: 'a' + Date.now().toString(36), text: '', t: Date.now() }];
    const lastId = store.get('note.last');
    const idx = notes.findIndex((n) => n.id === lastId);
    sel = idx >= 0 ? idx : 0;
    select(sel);
    loaded = true;
    controls.forEach(c => { c.disabled = false; });
  }).catch(() => {
    if (bridge.native) { toast('便條讀取失敗，已保留原檔；請重新開啟程式再試', 'xCircle'); return; }
    // Running outside the host: keep a local note so typing still works.
    notes = notes.length ? notes : [{ id: 'a' + Date.now().toString(36), text: '', t: Date.now() }];
    sel = 0;
    select(0);
    loaded = true;
    controls.forEach(c => { c.disabled = false; });
  });

  return el;
}
