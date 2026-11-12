// 音效板：Music\Jelly Panel 音效 裡的音效檔，點一下就播（A3）。
import { h } from '../core/util.js';
import { icon } from '../core/icons.js';
import { sfx } from '../core/sound.js';
import { popIn, wobble } from '../core/spring.js';
import * as bridge from '../core/bridge.js';
import { emptyState } from '../ui/components.js';

let grid;

async function load() {
  let list = [];
  try { list = await bridge.call('sounds.list'); } catch { list = []; }
  grid.replaceChildren(...list.map((s) => {
    const t = h('button.tile.sound-tile', { style: { '--c': 'var(--accent)' } },
      h('span.tile-ic', { html: icon('wave') }),
      h('span.tile-label.ellipsis', s.name));
    t.addEventListener('click', () => {
      sfx.pop(1.1);
      wobble(t, 0.18);
      bridge.call('sounds.play', { file: s.file }).catch(() => {});
    });
    return t;
  }));
  if (!list.length) grid.appendChild(emptyState('把 mp3 / wav 丟進「音樂\\Jelly Panel 音效」資料夾，這裡就會出現按鈕'));
  [...grid.children].forEach((c, i) => popIn(c, i * 25));
}

export default {
  mount(el) {
    el.classList.add('sound-page');
    const openBtn = h('button.gummy.ghost', h('span', { html: icon('folder') }), '開啟資料夾');
    openBtn.addEventListener('click', () => { sfx.tap(); bridge.send('sounds.open'); });
    grid = h('div.sound-grid');
    el.append(
      h('div.page-head',
        h('div.ph-title', h('span', { html: icon('wave') }), h('b', '音效板'), h('span.ph-count.sub', '點按鈕播放給電腦')),
        h('span.sp'), openBtn),
      grid);
    load();
  },
  show() { if (grid) load(); },
};
