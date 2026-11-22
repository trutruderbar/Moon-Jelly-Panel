const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const cp = require('node:child_process');
const root = path.resolve(__dirname, '..');
const read = name => fs.readFileSync(path.join(root, name), 'utf8');
const script = name => read(name).replace(/^import .*;\r?\n/gm, '').replace(/export default /g, 'const page = ').replace(/export /g, '');
const settle = () => new Promise(resolve => setTimeout(resolve, 10));

function dom() {
  const elements = [];
  function h(selector, ...args) {
    const classes = new Set(selector.split('.').slice(1));
    const animations = [];
    const el = {
      selector, children: [], events: {}, textContent: '', style: {},
      classList: { add: c => classes.add(c), remove: c => classes.delete(c), toggle(c, on) { if (on) classes.add(c); else classes.delete(c); }, contains: c => classes.has(c) },
      appendChild(c) { this.children.push(c); },
      replaceChildren(...children) { this.children = children; },
      addEventListener(name, fn) { this.events[name] = fn; },
      querySelector() { return h('span'); },
      scrollTo() {},
      getAnimations: () => animations,
      animate() {
        const a = { cancel() { clearTimeout(a.timer); } };
        a.timer = setTimeout(() => a.onfinish?.(), 0);
        animations.push(a);
        return a;
      },
      remove() { this.removed = true; },
    };
    for (const arg of args) {
      if (typeof arg === 'string') el.textContent += arg;
      else if (arg?.selector) el.children.push(arg);
      else if (arg && typeof arg === 'object' && !Array.isArray(arg)) Object.assign(el, arg);
    }
    elements.push(el);
    return el;
  }
  return { h, elements };
}

function router() {
  const d = dom(), events = [];
  const ctx = vm.createContext({ h: d.h, $: () => ({ appendChild() {} }), live: { emit: (...a) => events.push(a) }, console: { error() {} } });
  vm.runInContext(script('ui/js/core/router.js'), ctx);
  const api = vm.runInContext('({register, go, currentPage})', ctx);
  return { ...api, ...d, events };
}
const moduleFor = counters => ({ default: { mount() { counters.mount++; }, show() { counters.show++; }, hide() { counters.hide++; } } });
const counts = () => ({ mount: 0, show: 0, hide: 0 });

function dockGesture() {
  const events = {}, previews = [], selections = [], captured = new Set();
  const buttons = ['home', 'monitor', 'draw'].map((page, i) => ({
    dataset: { page },
    getBoundingClientRect: () => ({ top: 70 + i * 60, bottom: 120 + i * 60, height: 50 }),
    closest() { return this; },
  }));
  const rail = {
    addEventListener(name, fn) { events[name] = fn; },
    getBoundingClientRect: () => ({ left: 10, right: 90 }),
    querySelectorAll: () => buttons,
    contains: b => buttons.includes(b),
    setPointerCapture: id => captured.add(id),
    hasPointerCapture: id => captured.has(id),
    releasePointerCapture(id) { captured.delete(id); events.lostpointercapture({ pointerId: id, timeStamp: time++ }); },
  };
  const ctx = vm.createContext({});
  vm.runInContext(script('ui/js/ui/dock-gesture.js'), ctx);
  vm.runInContext('bindDockGestures', ctx)(rail, {
    preview: id => previews.push(id), select: id => selections.push(id), current: () => 'monitor',
  });
  let time = 100;
  const fire = (type, props = {}) => events[type]({ pointerId: 1, isPrimary: true, button: 0, clientX: 50, clientY: 95, timeStamp: time++, ...props });
  return { fire, previews, selections, captured, buttons };
}

test('dock selects the release row once and suppresses its compatibility click', () => {
  const d = dockGesture();
  d.fire('pointerdown');
  d.fire('pointermove', { clientY: 215 });
  d.fire('pointerup', { clientY: 215 });
  d.fire('click', { detail: 1, target: d.buttons[0] });
  assert.deepEqual(d.previews, ['home', 'draw']);
  assert.deepEqual(d.selections, ['draw']);
  assert.equal(d.captured.size, 0);
});

test('dock includes horizontal padding and gaps but excludes the logo and utility rows', () => {
  const d = dockGesture();
  d.fire('pointerdown', { clientX: 12, clientY: 127 });
  d.fire('pointerup', { clientX: 12, clientY: 127 });
  assert.deepEqual(d.selections, ['monitor']);
  for (const clientY of [40, 270]) {
    d.fire('pointerdown', { clientY });
    d.fire('pointerup', { clientY });
  }
  assert.equal(d.selections.length, 1);
});

test('dock ignores a second finger and commits only the original contact', () => {
  const d = dockGesture();
  d.fire('pointerdown');
  d.fire('pointerdown', { pointerId: 2, isPrimary: false, clientY: 215 });
  d.fire('pointermove', { pointerId: 2, clientY: 215 });
  d.fire('pointerup', { pointerId: 2, clientY: 215 });
  d.fire('click', { pointerId: 2, detail: 1, target: d.buttons[2] });
  assert.equal(d.selections.length, 0);
  d.fire('pointerup');
  assert.deepEqual(d.selections, ['home']);
  d.fire('pointerup', { pointerId: 3, clientY: 215 });
  d.fire('click', { pointerId: 3, detail: 1, target: d.buttons[2] });
  assert.deepEqual(d.selections, ['home']);
});

test('cancelled and lost dock capture restore the actual page and accept the next gesture', () => {
  for (const reason of ['pointercancel', 'lostpointercapture']) {
    const d = dockGesture();
    d.fire('pointerdown');
    d.fire('pointermove', { clientY: 215 });
    d.fire(reason);
    d.fire('pointerup', { clientY: 215 });
    d.fire('click', { detail: 1, target: d.buttons[2] });
    assert.deepEqual(d.previews, ['home', 'draw', 'monitor']);
    assert.deepEqual(d.selections, []);
    d.fire('pointerdown', { pointerId: 3, clientY: 215 });
    d.fire('pointerup', { pointerId: 3, clientY: 215 });
    assert.deepEqual(d.selections, ['draw']);
  }
});

test('dock cancels release outside its bounds and ignores secondary mouse buttons', () => {
  const d = dockGesture();
  d.fire('pointerdown', { button: 2 });
  d.fire('pointerup');
  d.fire('pointerdown');
  d.fire('pointerup', { clientX: 120 });
  assert.deepEqual(d.selections, []);
  assert.deepEqual(d.previews, ['home', 'monitor']);
});

test('dock accepts keyboard and click fallback without requiring a pointer sequence', () => {
  const d = dockGesture();
  d.fire('click', { detail: 1, target: d.buttons[2] });
  d.fire('pointerdown');
  d.fire('pointerup');
  d.fire('click', { detail: 0, pointerId: -1, target: d.buttons[1] });
  assert.deepEqual(d.selections, ['draw', 'home', 'monitor']);
});

test('concurrent visits build the default deck once and preserve edits made during discovery', async () => {
  let deck, pinRequests = 0, writes = 0, releasePins;
  const pins = new Promise(resolve => { releasePins = resolve; });
  const ctx = vm.createContext({
    store: { get: () => deck, set: (key, value) => { writes++; deck = value; } },
    bridge: { call: key => {
      if (key === 'sys.pinned') { pinRequests++; return pins; }
      assert.equal(key, 'sys.apps');
      return Promise.resolve([]);
    } },
    uid: () => 'fixture', structuredClone,
  });
  vm.runInContext(script('ui/js/core/actions.js'), ctx);
  const readDeck = vm.runInContext('deckButtons', ctx);
  const home = readDeck(), shortcuts = readDeck();
  await settle();
  assert.equal(pinRequests, 1);
  deck = [{ id: 'my-shortcut' }];
  releasePins([]);
  assert.strictEqual(await home, deck);
  assert.strictEqual(await shortcuts, deck);
  assert.equal(writes, 0);
});

test('all UI modules parse and their relative imports exist', () => {
  const walk = dir => fs.readdirSync(dir, { withFileTypes: true }).flatMap(e => e.isDirectory() ? walk(path.join(dir, e.name)) : e.name.endsWith('.js') ? [path.join(dir, e.name)] : []);
  for (const file of walk(path.join(root, 'ui'))) {
    const source = fs.readFileSync(file, 'utf8');
    const result = cp.spawnSync(process.execPath, ['--input-type=module', '--check'], { input: source, encoding: 'utf8' });
    assert.equal(result.status, 0, file + '\n' + result.stderr);
    for (const m of source.matchAll(/(?:from\s+|import\s*\()(['"])(\.[^'"]+)\1/g)) {
      assert.ok(fs.existsSync(path.resolve(path.dirname(file), m[2])), file + ' imports ' + m[2]);
    }
  }
});

test('disk sorting uses attributed bytes and preserves zero, missing data and binary rate units', () => {
  const ctx = vm.createContext({});
  vm.runInContext(script('ui/js/core/util.js'), ctx);
  vm.runInContext(script('ui/js/pages/monitor.apps.js'), ctx);
  const format = vm.runInContext('fmtIoRate', ctx), total = vm.runInContext('diskTotal', ctx);
  assert.equal(format(0), '0 B/s');
  assert.equal(format(1048576), '1.0 MiB/s');
  for (const missing of [null, undefined, NaN, -1]) assert.equal(format(missing), '—');
  assert.equal(total({ diskRead: 30, diskWrite: 12, ioWrite: 8388608 }), 42);
  assert.equal(total({ diskRead: 0, diskWrite: 0, ioRead: 8388608 }), 0);
  for (const legacy of [{ disk: 8388608 }, { diskRead: 0, diskWrite: null }]) assert.equal(total(legacy), -1);
});

test('FPS shows only live PresentMon data and always keeps monitor Hz separate', () => {
  const ctx = vm.createContext({});
  vm.runInContext(script('ui/js/ui/fps.js'), ctx);
  const view = vm.runInContext('fpsView', ctx);
  const live = { source: 'PresentMon', state: 'live', name: 'game.exe', detail: 'Present timing' };
  assert.equal(view(83, live, 144).value, '83');
  assert.equal(view(83, live, 144).refresh, '螢幕 144 Hz');
  assert.equal(view(83, live, 165, '螢幕 2').refresh, '螢幕 2 · 165 Hz');
  assert.equal(view(83, live, 144).active, true);
  for (const state of ['waiting', 'sampling', 'permission', 'unsupported', 'unavailable', 'disabled']) {
    const missing = view(144, { ...live, state }, 144);
    assert.equal(missing.value, '—', state);
    assert.equal(missing.refresh, '螢幕 144 Hz');
    assert.equal(missing.active, false);
  }
  assert.match(view(-1, { state: 'permission' }, 144).label, /需要權限/);
  assert.match(view(-1, { state: 'unsupported' }, 144).label, /資料格式不支援/);
  assert.match(view(-1, { state: 'sampling' }, 144).label, /等待幀資料/);
  assert.equal(view(144, null, 144).value, '—');
  assert.equal(view(144, { ...live, source: 'capture' }, 144).value, '—');
  for (const invalid of [0, -1, NaN, Infinity, '144']) assert.equal(view(invalid, live, 144).value, '—');
});

test('system history starts with real samples and leaves measured time gaps empty', () => {
  const handlers = new Map();
  const ctx = vm.createContext({ bridge: { on: (key, cb) => handlers.set(key, cb) } });
  vm.runInContext(script('ui/js/core/live.js'), ctx);
  const history = vm.runInContext('live.hist', ctx);
  const sample = (t, value) => handlers.get('stats')({ t, cpu: { total: value }, gpu: [{ util: 0 }] });
  sample(1000, 17);
  assert.deepEqual([...history.cpu], [17]);
  assert.deepEqual([...history.gpu], [0]);
  assert.deepEqual([...history.gpuTemp], [null]);
  sample(2000, 18);
  sample(5000, 22);
  assert.deepEqual([...history.cpu], [17, 18, null, null, 22]);
  sample(605000, 11);
  assert.deepEqual([...history.cpu], [11]);
  for (let i = 1; i <= 145; i++) sample(605000 + 1000 * i, i);
  assert.equal(history.cpu.length, 120);
  assert.equal(history.cpu[0], 26);
  sample(1000, 9);
  assert.deepEqual([...history.cpu], [9]);
});

test('spark draws isolated observations and never joins a line across missing samples', () => {
  const strokes = [], dots = [];
  let segment = [];
  const pen = { clearRect() {}, beginPath() { segment = []; }, moveTo(x, y) { segment.push([x,y]); },
    bezierCurveTo(a,b,c,d,x,y) { segment.push([x,y]); }, stroke() { strokes.push([...segment]); },
    arc(x,y) { dots.push([x,y]); }, fill() {} };
  const ctx = vm.createContext({ fitCanvas: () => ({ ctx: pen, w: 160, h: 40 }), cssVar: () => '#ff88aa' });
  vm.runInContext(script('ui/js/ui/chart.js'), ctx);
  const chart = vm.runInContext('spark(null, { max: 100, fill: false, points: 6 })', ctx);
  chart.draw([[10]]);
  assert.equal(dots.length, 1);
  chart.draw([[10, 20, null, null, 40, 50]]);
  assert.deepEqual(strokes.map(s => s.length), [2, 2]);
  assert.ok(strokes[0][1][0] < strokes[1][0][0]);
});

function browserPage(hostname = 'www.youtube.com') {
  const events = {}, styles = [], moves = [];
  const root = { scrollTop: 0, scrollLeft: 0, scrollHeight: 4000, clientHeight: 500, appendChild: s => styles.push(s) };
  root.scrollTo = p => { root.scrollTop = p.top; moves.push(p); };
  const target = { parentElement: root, closest: () => null, scrollHeight: 0, clientHeight: 0 };
  const document = { documentElement: root, scrollingElement: root, getElementById: () => null, createElement: () => ({}), addEventListener(name, fn, options) { events[name] = { fn, options }; } };
  const win = {}; win.top = win;
  const ctx = vm.createContext({ window: win, location: { hostname }, document, getComputedStyle: el => ({ overflowY: el.overflowY || 'visible' }) });
  vm.runInContext(read('ui/js/browser-page.js'), ctx);
  const touch = (x, y, id = 1) => ({ clientX: x, clientY: y, identifier: id });
  const fire = (name, x, y, extra = {}) => {
    let prevented = false;
    const e = { target, touches: [touch(x, y)], cancelable: true, preventDefault() { prevented = true; }, ...extra };
    events[name].fn(e);
    return prevented;
  };
  return { events, styles, root, target, moves, touch, fire };
}

function videoKeys(hostname = 'example.com') {
  const messages = [], documentEvents = {}, windowEvents = [], videos = [], timers = [];
  const doc = { fullscreenElement: null, addEventListener(name, fn) { documentEvents[name] = fn; }, querySelectorAll: () => videos, exitFullscreen() { doc.fullscreenElement = null; return Promise.resolve(); } };
  const context = vm.createContext({ document: doc, window: { addEventListener(name, fn) { if (name === 'keydown') windowEvents.push(fn); } }, location: { hostname }, chrome: { webview: { postMessage: m => messages.push(m) } }, setTimeout: fn => timers.push(fn), innerWidth: 1200, innerHeight: 800, getComputedStyle: v => v.css || { display: 'block', visibility: 'visible', opacity: '1' } });
  vm.runInContext(read('ui/js/browser-video.js'), context);
  function video(props = {}) {
    const v = { tagName: 'VIDEO', isConnected: true, currentTime: 20, duration: 100, paused: false, muted: false, volume: .5, playbackRate: 1, textTracks: [{ kind: 'captions', mode: 'disabled' }],
      seekable: { length: 1, start: () => 0, end: () => 100 },
      getBoundingClientRect: () => ({ left: 0, top: 0, right: 640, bottom: 360, width: 640, height: 360 }),
      play() { this.paused = false; return Promise.resolve(); }, pause() { this.paused = true; },
      requestFullscreen() { doc.fullscreenElement = this; return Promise.resolve(); }, ...props };
    videos.push(v); return v;
  }
  function key(key, props = {}) {
    const e = { key, isTrusted: true, target: { closest: () => null }, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; }, ...props };
    for (const fn of windowEvents) fn(e);
    return e;
  }
  const pointer = (type, v) => documentEvents.pointerdown({ isTrusted: true, pointerType: type, button: 0, target: v, composedPath: () => [v] });
  const click = (type, props) => documentEvents.click({ isTrusted: true, detail: 1, pointerType: type, button: 0, ...props });
  return { messages, doc, video, key, pointer, click, finishClick: () => timers.splice(0).forEach(fn => fn()) };
}

test('a mouse click completes before native activation while touch preserves game focus', () => {
  const t = videoKeys(), v = t.video();
  t.pointer('touch', v);
  t.click('touch'); t.finishClick();
  assert.deepEqual(t.messages, []);
  t.pointer('mouse', v);
  assert.deepEqual(t.messages, [], 'activation during mouse-down can cancel the first click');
  t.click('mouse');
  assert.deepEqual(t.messages, [], 'a link default action must finish before changing native focus');
  t.finishClick();
  assert.deepEqual(t.messages, ['keyboard-focus']);
  t.click('mouse', { isTrusted: false });
  t.finishClick();
  assert.deepEqual(t.messages, ['keyboard-focus']);
});

test('trusted browser chrome shortcuts work in an editable page and preserve IME and fullscreen', () => {
  const t = videoKeys();
  const target = { closest: () => ({}) };
  assert.equal(t.key('l', { ctrlKey: true, target }).defaultPrevented, true);
  assert.equal(t.key('F6', { target }).defaultPrevented, true);
  t.key('F6', { isTrusted: false });
  t.key('F6', { isComposing: true });
  t.doc.fullscreenElement = t.video();
  t.key('F6');
  assert.deepEqual(t.messages, ['keyboard-address', 'keyboard-address']);
});

test('general video shortcuts seek by the expected intervals and support percentage/home/end jumps', () => {
  const t = videoKeys(), v = t.video();
  assert.equal(t.key('ArrowRight').defaultPrevented, true); assert.equal(v.currentTime, 25);
  t.key('ArrowLeft'); assert.equal(v.currentTime, 20);
  t.key('j'); assert.equal(v.currentTime, 10);
  t.key('l'); assert.equal(v.currentTime, 20);
  t.key('5'); assert.equal(v.currentTime, 50);
  t.key('Home'); assert.equal(v.currentTime, 0);
  t.key('ArrowLeft'); assert.equal(v.currentTime, 0);
  t.key('End'); assert.equal(v.currentTime, 100);
});

test('general video shortcuts control playback, volume, speed, captions and fullscreen once', () => {
  const t = videoKeys(), v = t.video();
  t.key('k'); assert.equal(v.paused, true);
  t.key('k', { repeat: true }); assert.equal(v.paused, true);
  t.key(' '); assert.equal(v.paused, false);
  t.key('m'); assert.equal(v.muted, true);
  t.key('ArrowUp'); assert.equal(v.muted, false); assert.equal(v.volume, .55);
  t.key('ArrowDown'); assert.equal(v.volume, .5);
  t.key('>', { shiftKey: true }); assert.equal(v.playbackRate, 1.25);
  t.key('<', { shiftKey: true }); assert.equal(v.playbackRate, 1);
  t.key('c'); assert.equal(v.textTracks[0].mode, 'showing');
  t.key('c'); assert.equal(v.textTracks[0].mode, 'disabled');
  t.key('f'); assert.equal(t.doc.fullscreenElement, v);
  t.key('f'); assert.equal(t.doc.fullscreenElement, null);
});

test('editing, browser modifiers, IME and site-handled shortcuts are not intercepted', () => {
  const t = videoKeys(), v = t.video();
  for (const props of [{ ctrlKey: true }, { altKey: true }, { metaKey: true }, { isComposing: true }, { defaultPrevented: true }, { target: { closest: () => ({}) } }]) t.key('ArrowRight', props);
  t.key('ArrowRight', { composedPath: () => [{ closest: () => ({}) }, { closest: () => null }] });
  assert.equal(v.currentTime, 20);
  assert.equal(v.volume, .5);
});

test('YouTube retains native hotkeys without double seeking or toggling', () => {
  const t = videoKeys('www.youtube.com'), v = t.video();
  for (const key of ['ArrowRight', 'ArrowLeft', 'j', 'l', 'k', ' ', 'm', 'f', 'c', '>']) assert.equal(t.key(key).defaultPrevented, false);
  assert.equal(v.currentTime, 20);
  assert.equal(v.paused, false);
});

test('video targeting prefers visible playing media and honors the last selected player', () => {
  const t = videoKeys();
  const paused = t.video({ paused: true }), playing = t.video();
  t.key('ArrowRight'); assert.equal(playing.currentTime, 25); assert.equal(paused.currentTime, 20);
  t.pointer('touch', paused);
  t.key('ArrowRight'); assert.equal(paused.currentTime, 25);
  paused.css = { display: 'none' };
  t.key('ArrowRight'); assert.equal(playing.currentTime, 30);
});

test('seeking respects live/discontinuous ranges and ignores unavailable media time', () => {
  const t = videoKeys(), v = t.video({ duration: Infinity, currentTime: 105, seekable: { length: 2, start: i => [100, 120][i], end: i => [110, 140][i] } });
  t.key('l'); assert.equal(v.currentTime, 110);
  t.key('Home'); assert.equal(v.currentTime, 100);
  assert.equal(t.key('5').defaultPrevented, false);
  v.seekable = { length: 0 }; v.duration = NaN;
  assert.equal(t.key('ArrowRight').defaultPrevented, false);
});

test('Escape releases temporary browser focus while fullscreen and focused buttons keep native behavior', () => {
  const t = videoKeys(), v = t.video();
  t.key('Escape'); assert.deepEqual(t.messages, ['keyboard-release']);
  t.doc.fullscreenElement = v;
  t.key('Escape'); assert.equal(t.messages.length, 1);
  const button = { closest: selector => selector.startsWith('button,') ? {} : null };
  assert.equal(t.key(' ', { target: button }).defaultPrevented, false);
  assert.equal(v.paused, false);
});

test('YouTube direct scrolling follows the finger and ends without a fling', () => {
  const b = browserPage();
  b.fire('touchstart', 100, 300);
  assert.equal(b.fire('touchmove', 100, 260), true);
  assert.equal(b.root.scrollTop, 40);
  b.fire('touchmove', 100, 220);
  assert.equal(b.root.scrollTop, 80);
  b.fire('touchend', 100, 220, { touches: [] });
  b.fire('touchmove', 100, 0);
  assert.equal(b.root.scrollTop, 80);
  assert.equal(b.events.touchmove.options.passive, false);
  assert.equal(b.moves.length, 2);
  assert.equal(b.moves[0].behavior, 'instant');
});

test('YouTube scroll uses a nested comments panel and clamps at its boundary', () => {
  const b = browserPage();
  const panel = { overflowY: 'auto', parentElement: b.root, scrollHeight: 500, clientHeight: 200, scrollTop: 250, scrollLeft: 0, scrollTo(p) { this.scrollTop = p.top; } };
  b.target.parentElement = panel;
  b.fire('touchstart', 100, 300);
  b.fire('touchmove', 100, 0);
  assert.equal(panel.scrollTop, 300);
  assert.equal(b.root.scrollTop, 0);
});

test('YouTube preserves taps, horizontal carousels, player controls and multi-touch', () => {
  const b = browserPage();
  b.fire('touchstart', 100, 100);
  assert.equal(b.fire('touchmove', 101, 102), false);
  b.fire('touchend', 101, 102, { touches: [] });
  b.fire('touchstart', 100, 100);
  assert.equal(b.fire('touchmove', 170, 90), false);
  assert.equal(b.fire('touchmove', 170, 20), false);
  b.target.closest = () => ({});
  b.fire('touchstart', 100, 100);
  assert.equal(b.fire('touchmove', 100, 20), false);
  b.target.closest = () => null;
  b.fire('touchstart', 100, 100);
  b.fire('touchmove', 100, 20, { touches: [b.touch(100, 20), b.touch(120, 20, 2)] });
  b.fire('touchmove', 100, 0);
  assert.equal(b.moves.length, 0);
});

test('cancelled or noncancelable YouTube gestures do not leave scrolling active', () => {
  for (const how of ['touchcancel', 'native']) {
    const b = browserPage();
    b.fire('touchstart', 100, 100);
    if (how === 'native') b.fire('touchmove', 100, 50, { cancelable: false });
    else b.fire('touchcancel', 100, 100, { touches: [] });
    b.fire('touchmove', 100, 0);
    assert.equal(b.moves.length, 0);
  }
});

test('browser touch and layout overrides are restricted to YouTube', () => {
  for (const host of ['example.com', 'youtube.com.evil.test', 'notyoutube.com']) {
    const b = browserPage(host);
    assert.deepEqual(Object.keys(b.events), []);
    assert.equal(b.styles.length, 0);
  }
  const b = browserPage();
  assert.equal(b.styles.length, 1);
  assert.match(b.styles[0].textContent, /ytd-backstage-image-renderer/);
});

test('a slow first visit cannot leave the previous page visible after another navigation', async () => {
  const r = router(), home = counts(), monitor = counts(), media = counts();
  let release;
  r.register('home', async () => moduleFor(home));
  r.register('monitor', () => new Promise(resolve => { release = () => resolve(moduleFor(monitor)); }));
  r.register('media', async () => moduleFor(media));
  await r.go('home');
  const pending = r.go('monitor');
  await r.go('media');
  release();
  await pending;
  await settle();
  assert.equal(r.currentPage(), 'media');
  assert.equal(home.hide, 1);
  assert.equal(monitor.show, 0);
  assert.equal(r.elements.filter(e => e.classList.contains('on')).length, 1);
});

test('returning to the current page cancels a pending visit; duplicate loads mount once', async () => {
  const r = router(), home = counts(), other = counts();
  let release, loads = 0;
  r.register('home', async () => moduleFor(home));
  r.register('other', () => { loads++; return new Promise(resolve => { release = () => resolve(moduleFor(other)); }); });
  await r.go('home');
  const a = r.go('other'), b = r.go('other');
  await r.go('home');
  release();
  await Promise.all([a, b]);
  assert.equal(r.currentPage(), 'home');
  assert.equal(other.mount, 1);
  assert.equal(other.show, 0);
  assert.equal(loads, 1);
});

test('a failed load preserves the current page and allows retry', async () => {
  const r = router(), home = counts(), retry = counts();
  r.register('home', async () => moduleFor(home));
  await r.go('home');
  r.register('other', async () => { throw new Error('unavailable'); });
  await r.go('other');
  assert.equal(r.currentPage(), 'home');
  assert.equal(home.hide, 0);
  assert.ok(r.events.some(([event]) => event === 'pageerror'));
  r.register('other', async () => moduleFor(retry));
  await r.go('other');
  assert.equal(r.currentPage(), 'other');
  assert.equal(retry.show, 1);
});

test('rapidly returning to a fading page leaves just that page visible', async () => {
  const r = router();
  r.register('home', async () => moduleFor(counts()));
  r.register('other', async () => moduleFor(counts()));
  await r.go('home');
  await r.go('other');
  await r.go('home');
  await settle();
  assert.equal(r.currentPage(), 'home');
  assert.equal(r.elements.filter(e => e.classList.contains('on')).length, 1);
});

function drawContext() {
  const ctx = vm.createContext({ console, Uint8Array, Uint8ClampedArray, Math, window: { devicePixelRatio: 1 }, registerFlush() {}, clamp: (v, lo, hi) => Math.min(hi, Math.max(lo, v)), hexToRgb: () => [255, 255, 255] });
  vm.runInContext(script('ui/js/pages/draw.js'), ctx);
  return ctx;
}

test('hidden and smaller drawing viewports preserve the bitmap and letterbox coordinates', () => {
  const ctx = drawContext();
  vm.runInContext(`
    canvas = {width:800,height:600,clientWidth:0,clientHeight:0,getBoundingClientRect:()=>({left:0,top:0,width:400,height:400})};
    bitmapReady = true;
    syncSize();
  `, ctx);
  assert.equal(vm.runInContext('canvas.width', ctx), 800);
  assert.equal(vm.runInContext('canvas.height', ctx), 600);
  vm.runInContext('canvas.clientWidth=400; canvas.clientHeight=400; syncSize();', ctx);
  assert.equal(vm.runInContext('canvas.width', ctx), 800);
  assert.equal(vm.runInContext('canvas.height', ctx), 600);
  assert.equal(vm.runInContext('pxScale', ctx), 2);
  assert.equal(vm.runInContext('point({clientX:200,clientY:200}).x', ctx), 400);
  assert.equal(vm.runInContext('point({clientX:200,clientY:200}).y', ctx), 300);
  assert.equal(vm.runInContext('point({clientX:200,clientY:10}, false)', ctx), null);
});

test('new drawings initialize once and saved drawings keep their original resolution', () => {
  const ctx = drawContext();
  vm.runInContext(`
    const context2d={fillRect(){},drawImage(){}};
    canvas={width:300,height:150,clientWidth:800,clientHeight:600,getContext:()=>context2d};
    window.devicePixelRatio=2;
    syncSize();
  `, ctx);
  assert.equal(vm.runInContext('canvas.width', ctx), 1600);
  vm.runInContext(`
    Image=class { constructor(){this.naturalWidth=1024;this.naturalHeight=768;} set src(v){this.onload();} };
    pendingImage='saved'; busy=true;
    applyPending();
    canvas.clientWidth=300; canvas.clientHeight=200; syncSize();
  `, ctx);
  assert.equal(vm.runInContext('canvas.width', ctx), 1024);
  assert.equal(vm.runInContext('canvas.height', ctx), 768);
  assert.equal(vm.runInContext('busy', ctx), false);
});

test('the first stroke initializes the bitmap before a delayed resize callback can clear it', () => {
  const ctx = drawContext();
  vm.runInContext(`
    const operations=[];
    const pen={fillRect(){operations.push('blank')},beginPath(){},arc(){},fill(){operations.push('stroke')}};
    cssVar=()=> '#ff6ea2';
    canvas={width:300,height:150,clientWidth:800,clientHeight:600,events:{},
      getContext:()=>pen,toBlob:fn=>fn(null),setPointerCapture(){},
      getBoundingClientRect:()=>({left:0,top:0,width:800,height:600}),
      addEventListener(name,fn){this.events[name]=fn}};
    busy=false;bitmapReady=false;
  `, ctx);
  const source = read('ui/js/pages/draw.js');
  const start = source.indexOf("    canvas.addEventListener('pointerdown'");
  const end = source.indexOf("    canvas.addEventListener('pointermove'", start);
  vm.runInContext(source.slice(start, end) + "\ncanvas.events.pointerdown({isPrimary:true,pointerId:1,clientX:400,clientY:300,preventDefault(){}}); syncSize();", ctx);
  assert.equal(vm.runInContext('canvas.width', ctx), 800);
  assert.deepEqual(JSON.parse(vm.runInContext('JSON.stringify(operations)', ctx)), ['blank', 'stroke']);
});

function filled(w, h, pixels, x = 0, y = 0) {
  const ctx = drawContext();
  ctx.pixels = Uint8ClampedArray.from(pixels);
  ctx.w = w; ctx.hgt = h; ctx.sx = x; ctx.sy = y;
  vm.runInContext('canvas={width:w,height:hgt}; ctx={getImageData:()=>({data:pixels}),putImageData(){}}; floodFill(sx,sy,"#ffffff");', ctx, { timeout: 1500 });
  return [...ctx.pixels];
}
const pixel = n => [n, n, n, 255];

test('fill terminates for a near-identical color and respects disconnected regions', () => {
  assert.deepEqual(filled(2, 2, Array(4).fill(pixel(250)).flat()), Array(4).fill(pixel(255)).flat());
  assert.deepEqual(filled(3, 1, [...pixel(250), ...pixel(0), ...pixel(250)]), [...pixel(255), ...pixel(0), ...pixel(250)]);
});

test('fill matches a reference connected-region traversal across varied masks', () => {
  let seed = 12345;
  for (let trial = 0; trial < 20; trial++) {
    const w = 9, h = 7;
    const shades = Array.from({ length: w * h }, () => { seed = (seed * 1664525 + 1013904223) >>> 0; return seed % 3 ? 250 : 0; });
    shades[0] = 250;
    const expected = [...shades], seen = new Set(), queue = [0];
    while (queue.length) {
      const i = queue.pop();
      if (seen.has(i) || shades[i] !== 250) continue;
      seen.add(i); expected[i] = 255;
      if (i % w) queue.push(i - 1);
      if (i % w < w - 1) queue.push(i + 1);
      if (i >= w) queue.push(i - w);
      if (i < w * (h - 1)) queue.push(i + w);
    }
    assert.deepEqual(filled(w, h, shades.flatMap(pixel)), expected.flatMap(pixel));
  }
});

function tools(clipItems = []) {
  const d = dom(), calls = [], listeners = {};
  const bridge = { call: async (cmd, args) => { calls.push({ cmd, args }); return cmd === 'clip.list' ? clipItems : true; }, on: (name, fn) => { listeners[name] = fn; }, send() {} };
  const source = read('ui/js/pages/control.js');
  const section = source.slice(source.indexOf('function toolsPane()'), source.indexOf('// ================================================================ page'));
  const noop = () => {};
  const pane = new Function('h', 'icon', 'bridge', 'sfx', 'squish', 'toast', 'onLongPress', 'emptyState', section + '; return toolsPane();')(d.h, () => '', bridge, { tick: noop, pop: noop, tap: noop, soft: noop }, noop, noop, noop, () => d.h('div'));
  const click = label => d.elements.find(e => e.selector.startsWith('button.calc-key') && e.children.some(c => c.textContent === label)).events.click();
  return { ...d, calls, listeners, click, pane, bridge };
}

test('calculator clears digits, expressions, and errors', () => {
  const t = tools();
  const display = t.elements.find(e => e.selector === 'div.calc-disp.num');
  t.click('1'); t.click('2'); t.click('C');
  assert.equal(display.textContent, '0');
  t.click('1'); t.click('÷'); t.click('0'); t.click('=');
  assert.equal(display.textContent, '錯誤');
  t.click('C'); t.click('2'); t.click('+'); t.click('3'); t.click('=');
  assert.equal(display.textContent, '5');
});

test('clipboard rows send stable IDs and subscribe to external changes', async () => {
  const t = tools([{ id: 'stable-B', kind: 'text', text: 'B', t: '12:00' }]);
  await settle();
  const row = t.elements.find(e => e.selector.startsWith('button.clip-row'));
  await row.events.click();
  const paste = t.calls.find(c => c.cmd === 'clip.paste');
  assert.deepEqual(paste.args, { id: 'stable-B' });
  assert.equal(typeof t.listeners.clip, 'function');
  const before = t.calls.filter(c => c.cmd === 'clip.list').length;
  await t.listeners.clip();
  assert.equal(t.calls.filter(c => c.cmd === 'clip.list').length, before + 1);
});

test('an older clipboard response cannot replace a newer list', async () => {
  const t = tools();
  await settle();
  const resolve = [];
  t.bridge.call = () => new Promise(done => resolve.push(done));
  const first = t.pane.refresh(), second = t.pane.refresh();
  resolve[1]([{ id: 'new', kind: 'text', text: 'new', t: '12:00' }]);
  await second;
  resolve[0]([{ id: 'old', kind: 'text', text: 'old', t: '11:00' }]);
  await first;
  const list = t.elements.find(e => e.selector === 'div.clip-list');
  assert.equal(list.children[0].children[0].textContent, 'new');
});

test('closing waits for every writer, reports failure, and can retry', async () => {
  const ctx = vm.createContext({});
  vm.runInContext(script('ui/js/core/persistence.js'), ctx);
  const api = vm.runInContext('({registerFlush,flushAll})', ctx);
  let finish, finished = false, attempts = 0;
  api.registerFlush(() => { if (++attempts === 1) throw new Error('disk unavailable'); });
  const off = api.registerFlush(() => new Promise(resolve => { finish = resolve; }));
  const pending = api.flushAll();
  assert.equal(api.flushAll(), pending);
  pending.catch(() => { finished = true; });
  await settle();
  assert.equal(finished, false, 'one failed writer must not abandon another active writer');
  finish();
  await assert.rejects(pending, /disk unavailable/);
  off();
  await api.flushAll();
  assert.equal(attempts, 2);
});

function settingsContext() {
  const calls = [], flushers = [], timers = new Map();
  const ctx = vm.createContext({
    structuredClone, registerFlush: fn => flushers.push(fn),
    setTimeout(fn) { const id = timers.size + 1; timers.set(id, fn); return id; },
    clearTimeout: id => timers.delete(id),
    send: (...args) => calls.push(args),
    call: async (...args) => { calls.push(args); return true; },
  });
  vm.runInContext(script('ui/js/core/store.js'), ctx);
  return { ctx, calls, flushers, timers, store: vm.runInContext('store', ctx) };
}

test('old monitor audio selection migrates to music without overriding a saved music mode', async () => {
  const t = settingsContext();
  t.store.init({ 'monitor.tab': 'audio', 'viz.style': 'ring' });
  assert.equal(t.store.get('monitor.tab'), 'overview');
  assert.equal(t.store.get('media.tab'), 'audio');
  assert.equal(t.store.get('viz.style'), 'ring');
  await t.store.flush();
  assert.deepEqual(t.calls.filter(c => c[0] === 'store.set').map(c => c[1].key).sort(), ['media.tab', 'monitor.tab']);
  t.store.init({ 'monitor.tab': 'audio', 'media.tab': 'player' });
  assert.equal(t.store.get('media.tab'), 'player');
  t.store.init({});
  assert.equal(t.store.get('media.tab'), 'player');
});

test('visualizer explicitly stops hidden-mode feeds and animation and releases observers on disposal', () => {
  let observer, loops = 0, feeds = 0, smooth = 0, observers = 0, canvases = 0, themes = 0;
  const ctx = vm.createContext({
    Float32Array,
    fitCanvas: () => ({ dispose() { canvases++; } }),
    loop: () => { loops++; return () => loops--; },
    holdSmooth: on => { smooth += on ? 1 : -1; },
    live: { on: () => { themes++; return () => themes--; } },
    bridge: { subscribe: topic => { assert.equal(topic, 'spectrum'); feeds++; return () => feeds--; } },
    IntersectionObserver: class {
      constructor(callback) { observer = callback; observers++; }
      observe() {}
      disconnect() { observers--; }
    },
  });
  vm.runInContext(script('ui/js/ui/visualizer.js'), ctx);
  const viz = vm.runInContext('visualizer({})', ctx);
  viz.setActive(false);
  observer([{ isIntersecting: true }]);
  assert.deepEqual([loops, feeds, smooth], [0, 0, 0]);
  viz.setActive(true); viz.setActive(true);
  assert.deepEqual([loops, feeds, smooth], [1, 1, 1]);
  viz.setActive(false);
  assert.deepEqual([loops, feeds, smooth], [0, 0, 0]);
  viz.setActive(true);
  observer([{ isIntersecting: false }]);
  assert.deepEqual([loops, feeds, smooth], [0, 0, 0]);
  viz.dispose();
  assert.deepEqual([observers, canvases, themes], [0, 1, 0]);
});

test('settings flush sends unsent edits and awaits durable storage', async () => {
  const t = settingsContext();
  t.store.init({});
  t.store.set('theme', 'dark');
  assert.equal(t.calls.length, 0);
  await t.flushers[0]();
  assert.deepEqual(JSON.parse(JSON.stringify(t.calls)), [['store.set', { key: 'theme', value: 'dark' }], ['store.flush']]);
  assert.equal(t.timers.size, 0);
});

test('failed settings writes remain dirty, and edits during a flush are not discarded', async () => {
  const t = settingsContext();
  t.store.init({});
  t.store.set('theme', 'dark');
  t.ctx.call = async () => { throw new Error('write failed'); };
  await assert.rejects(t.store.flush(), /write failed/);
  let complete;
  t.ctx.call = async (...args) => {
    t.calls.push(args);
    if (args[0] === 'store.flush') await new Promise(resolve => { complete = resolve; });
  };
  const saving = t.store.flush();
  await settle();
  t.store.set('theme', 'light');
  complete();
  await saving;
  t.ctx.call = async (...args) => { t.calls.push(args); return true; };
  await t.store.flush();
  const writes = t.calls.filter(c => c[0] === 'store.set');
  assert.equal(writes.length, 2);
  assert.equal(writes[1][1].value, 'light');
});

test('notes never save an empty loading state, and failed edits can be retried', async () => {
  const d = dom(), flushers = [], calls = [];
  let load, rejectWrite = true;
  const ctx = vm.createContext({
    h: d.h, icon: () => '', structuredClone, setTimeout, clearTimeout,
    registerFlush: fn => flushers.push(fn), window: { addEventListener() {} },
    sfx: { tick() {}, pop() {} }, toast() {},
    store: { get() { return null; }, set() {} },
    bridge: { native: true, call: async (cmd, args) => {
      calls.push({ cmd, args });
      if (cmd === 'notes.list') return new Promise(resolve => { load = resolve; });
      if (rejectWrite) throw new Error('disk full');
      return true;
    } },
  });
  vm.runInContext(script('ui/js/ui/notes.js') + '\nnotesCard();', ctx);
  await flushers[0]();
  assert.equal(calls.filter(c => c.cmd === 'notes.save').length, 0);
  const area = d.elements.find(e => e.selector === 'textarea.note-area');
  assert.equal(area.disabled, true);
  load([{ id: 'original', text: 'saved' }]);
  await settle();
  assert.equal(area.disabled, false);
  area.value = 'last edit';
  area.events.input();
  await assert.rejects(flushers[0](), /disk full/);
  rejectWrite = false;
  await flushers[0]();
  const writes = calls.filter(c => c.cmd === 'notes.save');
  assert.equal(writes.length, 2);
  assert.equal(writes[1].args.notes[0].text, 'last edit');
});

test('drawing flush waits for acknowledgement and retains failed or newer edits', async () => {
  const ctx = drawContext(), writes = [];
  ctx.setTimeout = setTimeout; ctx.clearTimeout = clearTimeout;
  let complete, fail = false;
  ctx.bridge = { call: async (cmd, args) => {
    writes.push({ cmd, args });
    if (fail) throw new Error('disk full');
    await new Promise(resolve => { complete = resolve; });
  } };
  vm.runInContext(`
    canvas = { toBlob: fn => fn({}) };
    FileReader = class { readAsDataURL(){this.result='data:image/png;base64,test';this.onload();} };
    dirty=true; revision=1;
  `, ctx);
  const saving = vm.runInContext('flushDrawing()', ctx);
  await settle();
  assert.equal(vm.runInContext('dirty', ctx), true);
  vm.runInContext('revision++;', ctx);
  complete();
  await saving;
  assert.equal(vm.runInContext('dirty', ctx), true);
  fail = true;
  await assert.rejects(vm.runInContext('flushDrawing()', ctx), /disk full/);
  assert.equal(vm.runInContext('dirty', ctx), true);
  fail = false;
  const retry = vm.runInContext('flushDrawing()', ctx);
  await settle(); complete(); await retry;
  assert.equal(vm.runInContext('dirty', ctx), false);
  assert.equal(writes.length, 3);
});

function maintenanceContext(module) {
  const d = dom(), calls = [], dialogs = [], messages = [];
  const ctx = vm.createContext({
    h: d.h, console, document: { documentElement: { inert: false } },
    flushAll: async () => {}, toast: message => messages.push(message),
    bridge: { call: async (cmd, args) => { calls.push({ cmd, args }); return null; }, send: (cmd, args) => calls.push({ cmd, args }) },
    sheet: options => {
      const dialog = { el: d.h('div.sheet'), options, close() { options.onClose?.(); } };
      dialogs.push(dialog); return dialog;
    },
  });
  vm.runInContext(script(module), ctx);
  return { ...d, ctx, calls, dialogs, messages };
}
const restorePreview = () => ({ token: 'reviewed-file', name: 'backup.json', settingsCount: 3, notesCount: 2, drawing: true, width: 4, height: 4, buttons: [{ label: 'Copy', type: 'keys' }] });

test('backup export flushes current edits before opening its native save dialog', async () => {
  const t = maintenanceContext('ui/js/ui/backup.js');
  let finish;
  t.ctx.flushAll = () => new Promise(resolve => { finish = resolve; });
  vm.runInContext('backupControls()', t.ctx);
  const button = t.elements.find(e => e.textContent === '匯出備份');
  const exporting = button.events.click();
  assert.equal(t.calls.length, 0);
  assert.equal(button.disabled, true);
  finish(); await exporting;
  assert.equal(t.calls[0].cmd, 'backup.export');
  assert.equal(button.disabled, false);
});

test('backup preview does not apply data, and only selected sections are restored', async () => {
  const t = maintenanceContext('ui/js/ui/backup.js');
  t.ctx.data = restorePreview();
  vm.runInContext('previewRestore(data)', t.ctx);
  assert.equal(t.calls.length, 0);
  const boxes = t.elements.filter(e => e.type === 'checkbox');
  boxes.forEach((b, i) => { b.checked = i === 2; b.events.change(); });
  const apply = t.elements.find(e => e.textContent === '還原並重新開啟');
  await apply.events.click();
  assert.deepEqual(JSON.parse(JSON.stringify(t.calls[0])), { cmd: 'backup.apply', args: { token: 'reviewed-file', settings: false, deck: false, notes: true, drawing: false } });
  assert.equal(t.ctx.document.documentElement.inert, true);
});

test('failed restore re-enables the preview for retry, and cancel releases the reviewed file', async () => {
  const t = maintenanceContext('ui/js/ui/backup.js');
  t.ctx.data = restorePreview();
  t.ctx.bridge.call = async () => { throw new Error('rolled back'); };
  vm.runInContext('previewRestore(data)', t.ctx);
  const apply = t.elements.find(e => e.textContent === '還原並重新開啟');
  await apply.events.click();
  assert.equal(t.ctx.document.documentElement.inert, false);
  assert.equal(apply.disabled, false);
  assert.match(t.messages[0], /rolled back/);
  t.dialogs[0].close();
  assert.equal(t.calls[0].cmd, 'backup.cancel');
  assert.equal(t.calls[0].args.token, 'reviewed-file');
});

test('diagnostic copy uses only the explicit report fields', () => {
  const t = maintenanceContext('ui/js/ui/diagnostics.js');
  t.ctx.report = { version: '1.4', windows: 'Windows', checkedAt: 'now', token: 'secret', notes: 'private note', rows: [{ status: 'warn', label: 'OCR', detail: 'no languages', fix: 'install a language' }] };
  const text = vm.runInContext('diagnosticText(report)', t.ctx);
  assert.match(text, /需留意.*OCR/);
  assert.match(text, /install a language/);
  assert.doesNotMatch(text, /secret|private note/);
});

test('a dismissed diagnostic view ignores late results', async () => {
  const t = maintenanceContext('ui/js/ui/diagnostics.js');
  let finish;
  t.ctx.bridge.call = () => new Promise(resolve => { finish = resolve; });
  vm.runInContext('openDiagnostics()', t.ctx);
  t.dialogs[0].close();
  finish({ version: '1.4', windows: 'Windows', checkedAt: new Date().toISOString(), rows: [{ status: 'ok', label: 'late', detail: 'late' }] });
  await settle();
  assert.equal(t.elements.filter(e => e.selector === 'div.diagnostic-row').length, 0);
  assert.equal(t.elements.find(e => e.textContent === '複製結果').disabled, true);
});
