// Page registry: pages load on first visit and stay mounted to keep their state.
import { h, $ } from './util.js';
import { live } from './live.js';

const registry = {};
const pages = {};
const loading = {};
let current = null;
let token = 0;

export function register(id, loader) { registry[id] = loader; }
export function currentPage() { return current; }

export async function go(id, opts) {
  if (!registry[id]) return;
  const my = ++token;
  if (id === current) {
    pages[id]?.mod.reselect?.(opts);
    live.emit('page', id);
    return;
  }
  let p = pages[id];
  if (!p) {
    if (!loading[id]) {
      loading[id] = Promise.resolve().then(() => registry[id]()).then(({ default: mod }) => {
        const el = h('section.page', { dataset: { page: id }, inert: true });
        $('#pages').appendChild(el);
        try { mod.mount(el); }
        catch (e) { el.remove(); throw e; }
        return pages[id] = { mod, el };
      }).finally(() => { delete loading[id]; });
    }
    try { p = await loading[id]; }
    catch (error) {
      if (my === token) {
        console.error(error);
        live.emit('page', current);
        live.emit('pageerror', { id, error });
      }
      return;
    }
  }
  if (my !== token) return;
  const prev = current;
  current = id;
  live.emit('page', id);
  const pp = prev && pages[prev];
  if (pp) {
    pp.el.inert = true;
    try { pp.mod.hide?.(); } catch (e) { console.error(e); }
    const out = pp.el.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'scale(.975)' }], { duration: 160, easing: 'ease-in' });
    out.onfinish = () => { if (current !== prev) pp.el.classList.remove('on'); };
  }
  for (const a of p.el.getAnimations()) a.cancel();
  p.el.classList.add('on');
  p.el.inert = false;
  p.el.animate([
    { opacity: 0, transform: 'translateY(22px) scale(.97)' },
    { opacity: 1, transform: 'translateY(-4px) scale(1.006)', offset: 0.62 },
    { opacity: 1, transform: 'none' },
  ], { duration: 520, easing: 'cubic-bezier(.22,1,.36,1)' });
  try { p.mod.show?.(opts); } catch (e) { console.error(e); }
}

/** Lets a page find out whether it is on screen. */
export function isOn(id) { return current === id; }
