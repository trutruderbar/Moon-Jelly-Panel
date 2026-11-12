// Jelly squash & stretch. Uses the individual `scale` property so layout transforms stay intact.

let intensity = 1;
export function setIntensity(v) { intensity = v; }
export function getIntensity() { return intensity; }

/** Damped oscillation around 1 starting from (sx0, sy0). */
function settleFrames(sx0, sy0, freq = 2.6, damp = 5.2, steps = 28) {
  const frames = [];
  for (let i = 0; i <= steps; i++) {
    const t = i / steps;
    const k = Math.exp(-damp * t) * Math.cos(freq * 2 * Math.PI * t);
    frames.push({ scale: `${(1 + (sx0 - 1) * k).toFixed(4)} ${(1 + (sy0 - 1) * k).toFixed(4)}`, offset: t });
  }
  return frames;
}

/** Programmatic wobble: positive amp stretches tall first. */
export function wobble(el, amp = 0.12, dur = 700) {
  if (!el || !el.animate) return;
  const a = amp * intensity;
  if (a < 0.002) return;
  el.animate(settleFrames(1 - a * 0.7, 1 + a), { duration: dur, easing: 'linear' });
}

export function squish(el, amp = 0.14, dur = 650) {
  if (!el || !el.animate) return;
  const a = amp * intensity;
  if (a < 0.002) return;
  el.animate(settleFrames(1 + a, 1 - a * 0.8), { duration: dur, easing: 'linear' });
}

/** Pop-in for newly shown elements. */
export function popIn(el, delay = 0) {
  if (!el || !el.animate) return;
  const a = 0.18 * intensity;
  el.animate([
    { scale: '.6 .6', opacity: 0 },
    { scale: `${1 + a * 0.5} ${1 - a * 0.3}`, opacity: 1, offset: 0.45 },
    { scale: `${1 - a * 0.25} ${1 + a * 0.2}`, offset: 0.7 },
    { scale: '1 1', opacity: 1 },
  ], { duration: 560, delay, easing: 'ease-out', fill: 'backwards' });
}

const SELECTOR = '[data-jelly], .gummy, .jbtn, .chip, .dock-item, .seg button, .swatch, .tile';

export function initJelly() {
  document.addEventListener('pointerdown', (e) => {
    const el = e.target.closest(SELECTOR);
    if (!el || el.hasAttribute('disabled') || el.dataset.jelly === 'off') return;
    press(el);
    const up = () => {
      window.removeEventListener('pointerup', up, true);
      window.removeEventListener('pointercancel', up, true);
      release(el);
    };
    window.addEventListener('pointerup', up, true);
    window.addEventListener('pointercancel', up, true);
  }, true);
}

function press(el) {
  if (el._jp) el._jp.cancel();
  const k = intensity;
  el._jx = 1 - 0.06 * k;
  el._jy = 1 - 0.12 * k;
  el._jp = el.animate([{ scale: '1 1' }, { scale: `${el._jx} ${el._jy}` }], { duration: 120, easing: 'cubic-bezier(.3,.8,.4,1)', fill: 'forwards' });
}

function release(el) {
  const p = el._jp;
  el._jp = null;
  if (!p) return;
  const sx = el._jx, sy = el._jy;
  p.cancel();
  if (intensity < 0.05) return;
  el.animate(settleFrames(sx, sy, 2.4, 5), { duration: 620, easing: 'linear' });
}
