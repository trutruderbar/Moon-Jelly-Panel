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
      selector, children: [], events: {}, textContent: '',
      classList: { add: c => classes.add(c), remove: c => classes.delete(c), toggle(c, on) { if (on) classes.add(c); else classes.delete(c); }, contains: c => classes.has(c) },
      appendChild(c) { this.children.push(c); },
      replaceChildren(...children) { this.children = children; },
      addEventListener(name, fn) { this.events[name] = fn; },
      querySelector() { return h('span'); },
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

test('all UI modules parse and their relative imports exist', () => {
  const walk = dir => fs.readdirSync(dir, { withFileTypes: true }).flatMap(e => e.isDirectory() ? walk(path.join(dir, e.name)) : e.name.endsWith('.js') ? [path.join(dir, e.name)] : []);
  for (const file of walk(path.join(root, 'ui/js'))) {
    const source = fs.readFileSync(file, 'utf8');
    const result = cp.spawnSync(process.execPath, ['--input-type=module', '--check'], { input: source, encoding: 'utf8' });
    assert.equal(result.status, 0, file + '\n' + result.stderr);
    for (const m of source.matchAll(/(?:from\s+|import\s*\()(['"])(\.[^'"]+)\1/g)) {
      assert.ok(fs.existsSync(path.resolve(path.dirname(file), m[2])), file + ' imports ' + m[2]);
    }
  }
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
  const ctx = vm.createContext({ console, Uint8Array, Uint8ClampedArray, Math, window: { devicePixelRatio: 1 }, clamp: (v, lo, hi) => Math.min(hi, Math.max(lo, v)), hexToRgb: () => [255, 255, 255] });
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
