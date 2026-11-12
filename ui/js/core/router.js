// Page registry: pages load on first visit and stay mounted to keep their state.
import { h, $ } from './util.js';
import { live } from './live.js';

const registry = {};
const pages = {};
let current = null;
let token = 0;

export function register(id, loader) { registry[id] = loader; }
export function currentPage() { return current; }

export async function go(id, opts) {
  if (!registry[id]) return;
  if (id === current) { pages[id]?.mod.reselect?.(opts); return; }
  const my = ++token;
  const prev = current;
  current = id;
  live.emit('page', id);
  let p = pages[id];
  if (!p) {
    const mod = (await registry[id]()).default;
    if (pages[id]) p = pages[id];
    else {
      const el = h('section.page', { dataset: { page: id } });
      $('#pages').appendChild(el);
      p = pages[id] = { mod, el };
      mod.mount(el);
    }
  }
  if (my !== token) return;
  const pp = prev && pages[prev];
  if (pp) {
    try { pp.mod.hide?.(); } catch (e) { console.error(e); }
    const out = pp.el.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'scale(.975)' }], { duration: 160, easing: 'ease-in' });
    out.onfinish = () => { if (current !== prev) pp.el.classList.remove('on'); };
  }
  p.el.classList.add('on');
  p.el.animate([
    { opacity: 0, transform: 'translateY(22px) scale(.97)' },
    { opacity: 1, transform: 'translateY(-4px) scale(1.006)', offset: 0.62 },
    { opacity: 1, transform: 'none' },
  ], { duration: 520, easing: 'cubic-bezier(.22,1,.36,1)' });
  try { p.mod.show?.(opts); } catch (e) { console.error(e); }
}

/** Lets a page find out whether it is on screen. */
export function isOn(id) { return current === id; }
