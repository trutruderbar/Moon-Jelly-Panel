const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const root = path.resolve(__dirname, '..');
const read = name => fs.readFileSync(path.join(root, name), 'utf8');
const settle = () => new Promise(resolve => setTimeout(resolve, 5));

function node(textContent = '') {
  const classes = new Set();
  return { textContent, style: {}, dataset: {}, events: {}, children: [],
    addEventListener(name, fn) { this.events[name] = fn; },
    replaceChildren(...children) { this.children = children; this.innerHTML = ''; },
    setPointerCapture() {}, matches() { return false; },
    classList: { add: c => classes.add(c), remove: c => classes.delete(c), toggle(c, on) { if (on) classes.add(c); else classes.delete(c); } },
  };
}
function timers() {
  const jobs = [];
  return { jobs, setTimeout(fn, ms) { if (ms === 80) return setTimeout(fn, 0); const j = { fn, ms, active: true }; jobs.push(j); return j; },
    clearTimeout(j) { if (j) j.active = false; }, setInterval(fn, ms) { const j = { fn, ms, active: true }; jobs.push(j); return j; },
    clearInterval(j) { if (j) j.active = false; }, fire(ms) { jobs.filter(j => j.active && j.ms === ms).forEach(j => j.fn()); },
  };
}
async function phone() {
  const requests = [], session = new Map(), elements = new Map(), clock = timers(), windowEvents = {}, documentEvents = {};
  const element = id => { if (!elements.has(id)) elements.set(id, node()); return elements.get(id); };
  const direction = node(); direction.dataset.nav = 'right';
  const lock = element('lock-dialog'); lock.showModal = () => { lock.open = true; };
  const ctx = vm.createContext({ URLSearchParams, AbortController, Date, console, ...clock,
    location: { hash: '#k=test-pairing', pathname: '/' },
    sessionStorage: { getItem: k => session.get(k), setItem: (k, v) => session.set(k, v), removeItem: k => session.delete(k) },
    history: { replaceState(...args) { ctx.historyArgs = args; } },
    document: { body: {}, hidden: false, getElementById: element, querySelectorAll: s => s === '[data-nav]' ? [direction] : [], addEventListener(n, f) { documentEvents[n] = f; } },
    window: { addEventListener(n, f) { windowEvents[n] = f; } },
    fetch: async (url, options) => { requests.push({ url, options }); return { ok: true, status: 200, json: async () => ({ ok: true, expiresAt: new Date(Date.now() + 100000).toISOString() }) }; },
  });
  vm.runInContext(read('ui/remote/remote.js'), ctx);
  await settle(); requests.length = 0;
  return { ctx, requests, session, elements, element, clock, direction, windowEvents, documentEvents };
}
test('phone commands preserve fragment credentials, authenticate POSTs and revoke expired sessions', async () => {
  const t = await phone();
  await vm.runInContext("q('nav','ok')", t.ctx);
  assert.equal(t.requests[0].url, '/api');
  assert.equal(t.requests[0].options.method, 'POST');
  assert.equal(t.requests[0].options.headers.Authorization, 'Bearer test-pairing');
  assert.equal(t.requests[0].options.body.get('cmd'), 'nav');
  assert.equal(t.requests[0].options.body.get('arg'), 'ok');
  assert.equal(t.session.get('jelly-key'), 'test-pairing');
  assert.equal(t.ctx.historyArgs[2], '/');
  t.ctx.fetch = async () => ({ ok: false, status: 403 });
  await vm.runInContext("q('status')", t.ctx);
  assert.match(t.element('message').textContent, /配對已失效/);
  assert.equal(t.element('controls').disabled, true);
  assert.equal(t.session.has('jelly-key'), false);
});
test('phone volume coalesces rapid input and never overlaps slider requests', async () => {
  const t = await phone(); let finish;
  t.ctx.fetch = async (url, options) => { t.requests.push({ url, options }); await new Promise(resolve => { finish = resolve; }); return { ok: true, json: async () => ({ ok: true }) }; };
  vm.runInContext("v('.1');v('.2');v('.3')", t.ctx);
  await settle(); assert.equal(t.requests.length, 1);
  finish(); await settle(); assert.equal(t.requests.length, 2);
  assert.equal(t.requests[1].options.body.get('arg'), '.3');
  finish(); await settle();
});
test('held direction controls stop on cancellation and do not duplicate compatibility clicks', async () => {
  const t = await phone();
  t.direction.events.pointerdown({ button: 0, pointerId: 1, isPrimary: true, preventDefault() {} });
  await settle(); assert.equal(t.requests.length, 1);
  t.direction.events.click({ detail: 1 }); await settle(); assert.equal(t.requests.length, 1);
  t.clock.fire(360); t.clock.fire(140); await settle(); assert.equal(t.requests.length, 2);
  t.direction.events.pointercancel(); t.clock.fire(140); await settle(); assert.equal(t.requests.length, 2);
  t.direction.events.click({ detail: 0 }); await settle(); assert.equal(t.requests.length, 3);
});
test('a quick OK press is preserved behind an in-flight direction without accumulating held repeats', async () => {
  const t = await phone(); let finish;
  t.ctx.fetch = async (url, options) => { t.requests.push({ url, options }); await new Promise(resolve => { finish = resolve; }); return { ok: true, json: async () => ({ ok: true }) }; };
  vm.runInContext("nav('right');nav('right',true);nav('ok')", t.ctx);
  assert.equal(t.requests.length, 1);
  finish(); await settle();
  assert.equal(t.requests.length, 2);
  assert.equal(t.requests[1].options.body.get('arg'), 'ok');
  finish(); await settle();
});
test('phone locking requires confirmation and network loss disables controls until reconnection', async () => {
  const t = await phone();
  t.element('lock').events.click(); assert.equal(t.requests.length, 0);
  t.element('lock-dialog').returnValue = 'cancel'; t.element('lock-dialog').events.close(); assert.equal(t.requests.length, 0);
  t.element('lock-dialog').returnValue = 'lock'; t.element('lock-dialog').events.close(); await settle(); assert.equal(t.requests[0].options.body.get('cmd'), 'lock');
  t.ctx.fetch = async () => { throw Object.assign(new Error('offline'), { name: 'TypeError' }); };
  await vm.runInContext("q('status')", t.ctx);
  assert.equal(t.element('controls').disabled, true);
  assert.match(t.element('connection-label').textContent, /中斷/);
});

function pairing(response) {
  const elements = [], calls = [], generated = [], clock = timers();
  const h = (selector, ...args) => {
    const el = node(); el.selector = selector;
    for (const arg of args) if (typeof arg === 'string') el.textContent += arg; else if (arg?.selector) el.children.push(arg); else if (arg && typeof arg === 'object') Object.assign(el, arg);
    elements.push(el); return el;
  };
  const ctx = vm.createContext({ h, Date, ...clock, toast() {}, qrSvg: text => { generated.push(text); return '<svg/>'; },
    toggle: options => { const el = h('button.toggle'); el.setValue = v => { el.value = v; }; el.change = options.onChange; return el; },
    bridge: { call: async (cmd, args) => { calls.push({ cmd, args }); return typeof response === 'function' ? response(cmd, args) : response; } },
  });
  vm.runInContext(read('ui/js/ui/remote.js').replace(/^import .*;\r?\n/gm, '').replace('export function', 'function'), ctx);
  const control = vm.runInContext('remoteControls()', ctx);
  return { ctx, control, elements, calls, generated, clock, find: text => elements.find(e => e.textContent === text) };
}
const paired = (key = 'first') => ({ on: true, url: 'http://192.168.1.23:8899/#k=' + key, ip: '192.168.1.23', interfaces: [], expiresAt: new Date(Date.now() + 100000).toISOString() });
test('pairing QR encodes the complete credential and updates or clears on rotation, expiry and shutdown', async () => {
  let r = paired(); const t = pairing(() => r); await settle();
  assert.deepEqual(t.generated, [r.url]);
  r = paired('rotated'); await t.find('重新配對').events.click();
  assert.equal(t.generated.at(-1), r.url);
  const qr = t.elements.find(e => e.selector === 'div.remote-pairing');
  t.clock.jobs.filter(j => j.active).at(-1).fn();
  assert.equal(qr.hidden, true); assert.equal(t.find('複製連結').disabled, true);
  r = { on: false }; await t.elements.find(e => e.selector === 'button.toggle').change(false);
  assert.equal(qr.hidden, true); assert.equal(t.find('重新配對').disabled, true);
});
test('late pairing reads cannot restore an old QR after rotation or after closing settings', async () => {
  let finish;
  const t = pairing(cmd => cmd === 'remote.get' ? new Promise(resolve => { finish = resolve; }) : paired('new'));
  await t.find('重新配對').events.click();
  finish(paired('old')); await settle();
  assert.deepEqual(t.generated, [paired('new').url]);
  t.control.dispose();
  assert.equal(t.elements.find(e => e.selector === 'div.remote-qr').innerHTML, '');
  assert.equal(t.clock.jobs.some(j => j.active), false);
});

function offlinePolicy(enabled = true, host = 'www.youtube.com') {
  const calls = [], removed = [];
  const worker = { register: async (url, options) => { calls.push({url, options}); return {}; }, getRegistrations: async () => [
    { active: {scriptURL:'https://' + host + '/sw.js'}, unregister: async () => removed.push('offline') },
    { active: {scriptURL:'https://' + host + '/other-worker.js'}, unregister: async () => removed.push('other') },
  ] };
  const ctx = vm.createContext({ URL, DOMException, navigator:{serviceWorker:worker}, location:{hostname:host,origin:'https://'+host,href:'https://'+host+'/watch?v=test'} });
  vm.runInContext(read('ui/js/browser-storage.js').replace('__JELLY_REDUCE_YOUTUBE_CACHE__',String(enabled)),ctx);
  return {calls, removed, worker};
}
test('YouTube reduced-cache policy blocks only its offline shell worker and preserves other registrations', async () => {
  const t=offlinePolicy();
  await assert.rejects(t.worker.register('/sw.js?version=1'), {name:'NotSupportedError'});
  await t.worker.register('/other-worker.js',{scope:'/other/'}); await settle();
  assert.equal(t.calls.length,1); assert.equal(t.calls[0].url,'/other-worker.js');
  assert.deepEqual(t.removed,['offline']);
});
test('ordinary sites and disabled reduced-cache mode retain their native worker APIs', async () => {
  for(const t of [offlinePolicy(false),offlinePolicy(true,'example.test'),offlinePolicy(true,'youtube.com.example.test')]) {
    await t.worker.register('/sw.js'); await settle();
    assert.equal(t.calls.length,1); assert.deepEqual(t.removed,[]);
  }
});
test('sandboxed service-worker access cannot break the document-start policy', () => {
  const navigator={}; Object.defineProperty(navigator,'serviceWorker',{get(){throw new DOMException('sandboxed','SecurityError')}});
  const ctx=vm.createContext({navigator,location:{hostname:'www.youtube.com'}});
  assert.doesNotThrow(()=>vm.runInContext(read('ui/js/browser-storage.js').replace('__JELLY_REDUCE_YOUTUBE_CACHE__','true'),ctx));
});