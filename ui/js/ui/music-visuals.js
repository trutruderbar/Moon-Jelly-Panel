import { h, clamp } from '../core/util.js';
import { icon } from '../core/icons.js';
import { live } from '../core/live.js';
import { store } from '../core/store.js';
import * as bridge from '../core/bridge.js';
import { segmented } from './components.js';
import { visualizer } from './visualizer.js';

export function musicVisuals(refreshSessions) {
  const canvas = h('canvas.music-viz', { role: 'img', 'aria-label': '系統輸出音訊視覺化' });
  const initial = ['bars', 'wave', 'ring', 'blob'].includes(store.get('viz.style')) ? store.get('viz.style') : 'bars';
  const viz = visualizer(canvas, { style: initial });
  viz.setActive(false);
  const styles = segmented({
    options: [
      { value: 'bars', icon: 'bars', label: '柱狀' }, { value: 'wave', icon: 'wave', label: '波形' },
      { value: 'ring', icon: 'ring', label: '環形' }, { value: 'blob', icon: 'blob', label: '果凍' },
    ], value: initial, small: true,
    onChange: value => { store.set('viz.style', value); viz.setStyle(value); },
  });
  const signal = h('span.music-signal', h('i'), h('span', '等待聲音'));
  const left = channel('L', '左聲道'), right = channel('R', '右聲道');
  const apps = h('div.music-levels.scroll-y');
  const count = h('span.music-card-count', '0');
  const rows = new Map();
  const el = h('div.music-audio-grid',
    h('section.card.music-viz-card',
      h('div.music-section-heading', h('div', h('h2', '系統音浪'), h('p', '跟隨電腦目前的輸出聲音')), signal),
      h('div.music-viz-tools', styles),
      h('div.music-viz-stage', canvas),
      h('div.music-viz-scale', h('span', '低頻'), h('span', '中頻'), h('span', '高頻'))),
    h('aside.music-audio-side',
      h('section.card.music-channel-card',
        h('div.music-section-heading', h('div', h('h2', '左右聲道'), h('p', '即時輸出訊號強度')), h('span.music-heading-icon', { html: icon('headphones') })),
        left.el, right.el),
      h('section.card.music-level-card',
        h('div.music-section-heading', h('div', h('h2', '程式音訊'), h('p', '各程式目前的發聲強度')), count), apps)));
  let active = false, unsubscribe = null, sessionVersion = null;

  function channel(letter, name) {
    const fill = h('i'), peak = h('b'), value = h('span.num', '0%');
    return { fill, peak, value, held: 0, current: 0, el: h('div.music-channel',
      h('div.music-channel-label', h('span', h('b', letter), name), value), h('div.music-channel-track', fill, peak)) };
  }
  function updateChannel(target, value) {
    const level = clamp(Number(value) || 0, 0, 1);
    target.current = Math.max(level, target.current * .82);
    target.held = Math.max(level, target.held - .018);
    target.fill.style.width = target.current * 100 + '%';
    target.peak.style.left = clamp(target.held * 100, 0, 99) + '%';
    target.value.textContent = Math.round(level * 100) + '%';
  }
  function setSessions(sessions) {
    const keep = new Set();
    for (const s of sessions) {
      keep.add(s.key);
      let row = rows.get(s.key);
      if (!row) {
        const fill = h('i'), name = h('span.ellipsis'), value = h('span.num', '0%');
        const image = s.path ? h('img', { src: `https://img.jellypanel/icon?s=48&p=${encodeURIComponent(s.path)}`, alt: '' }) : h('span.music-app-icon', { html: icon('volume') });
        const node = h('div.music-level-row', image, h('div.music-level-info', h('div.music-level-name', name, value), h('div.music-level-track', fill)));
        row = { node, name, value, fill }; rows.set(s.key, row);
      }
      row.name.textContent = s.name || '音訊來源';
      row.name.title = s.name || '音訊來源';
    }
    for (const [key] of rows) if (!keep.has(key)) rows.delete(key);
    const ordered = sessions.map(s => rows.get(s.key).node);
    count.textContent = String(sessions.length);
    if (ordered.length) apps.replaceChildren(...ordered);
    else apps.replaceChildren(h('div.music-level-empty', h('span', { html: icon('volume') }), h('b', '等待音訊來源'), h('p', '在任意 App 播放聲音，訊號就會出現在這裡')));
    if (active && live.meters) onMeters(live.meters);
  }
  function onMeters(m) {
    if (!active || !m) return;
    updateChannel(left, m.l); updateChannel(right, m.r);
    const receiving = Math.max(Number(m.l) || 0, Number(m.r) || 0) > .001;
    signal.classList.toggle('receiving', receiving);
    signal.lastChild.textContent = receiving ? '正在接收' : '等待聲音';
    if (m.sv !== sessionVersion) { sessionVersion = m.sv; refreshSessions(); }
    for (const [key, row] of rows) {
      const level = clamp(Number(m.s?.[key]) || 0, 0, 1);
      row.fill.style.width = level * 100 + '%';
      row.value.textContent = Math.round(level * 100) + '%';
    }
  }
  live.on('meters', onMeters);
  setSessions([]);
  return {
    el, setSessions,
    setActive(on) {
      active = !!on; viz.setActive(active);
      if (active && !unsubscribe) unsubscribe = bridge.subscribe('meters');
      if (!active && unsubscribe) { unsubscribe(); unsubscribe = null; }
      if (active) onMeters(live.meters);
    },
  };
}
