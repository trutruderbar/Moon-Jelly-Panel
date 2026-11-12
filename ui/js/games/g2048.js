// 2048 with jelly tiles. Swipe on the board (or use arrow keys).
import { h, onSwipe } from '../core/util.js';
import { sfx } from '../core/sound.js';
import { wobble } from '../core/spring.js';

const COLORS = { 2: '#ffd6e5', 4: '#ffc2d6', 8: '#ffb36b', 16: '#ff9f43', 32: '#ff7a6b', 64: '#ff5c8a', 128: '#ffe066', 256: '#8fe388', 512: '#4dd4ac', 1024: '#6fd6ff', 2048: '#a58bff', 4096: '#c06bff' };

export default {
  mount(host, api) {
    const board = h('div.b2048');
    const wrap = h('div.b2048-wrap', board);
    const over = h('div.game-over.hidden');
    host.append(wrap, over);
    for (let i = 0; i < 16; i++) board.appendChild(h('div.cell2048'));
    let grid, score, tiles, idc = 0, busy = false, won = false;

    const place = (t) => {
      t.el.style.setProperty('--x', t.c);
      t.el.style.setProperty('--y', t.r);
    };
    const mk = (r, c, v) => {
      const el = h('div.t2048', { style: { '--bg': COLORS[v] || '#46284f' } }, h('span', String(v)));
      const t = { id: ++idc, r, c, v, el };
      el.classList.toggle('big', v >= 1024);
      el.classList.toggle('light', v <= 4);
      place(t);
      board.appendChild(el);
      el.animate([{ scale: '0' }, { scale: '1.18 .86' }, { scale: '.94 1.06' }, { scale: '1' }], { duration: 380, easing: 'ease-out' });
      return t;
    };
    const spawn = () => {
      const empty = [];
      for (let r = 0; r < 4; r++) for (let c = 0; c < 4; c++) if (!grid[r][c]) empty.push([r, c]);
      if (!empty.length) return;
      const [r, c] = empty[(Math.random() * empty.length) | 0];
      grid[r][c] = mk(r, c, Math.random() < 0.9 ? 2 : 4);
    };
    const reset = () => {
      for (const el of board.querySelectorAll('.t2048')) el.remove();
      grid = Array.from({ length: 4 }, () => [null, null, null, null]);
      score = 0; won = false;
      api.setScore(0);
      over.classList.add('hidden');
      spawn(); spawn();
    };

    const canMove = () => {
      for (let r = 0; r < 4; r++) for (let c = 0; c < 4; c++) {
        const t = grid[r][c];
        if (!t) return true;
        if (c < 3 && grid[r][c + 1] && grid[r][c + 1].v === t.v) return true;
        if (r < 3 && grid[r + 1][c] && grid[r + 1][c].v === t.v) return true;
      }
      return false;
    };

    const move = (dir) => {
      if (busy) return;
      const vec = { left: [0, -1], right: [0, 1], up: [-1, 0], down: [1, 0] }[dir];
      let moved = false, gained = 0;
      const merged = [];
      const order = [0, 1, 2, 3];
      const rows = vec[0] === 1 ? [...order].reverse() : order;
      const cols = vec[1] === 1 ? [...order].reverse() : order;
      const removed = [];
      for (const r of rows) for (const c of cols) {
        const t = grid[r][c];
        if (!t) continue;
        let nr = r, nc = c;
        while (true) {
          const tr = nr + vec[0], tc = nc + vec[1];
          if (tr < 0 || tr > 3 || tc < 0 || tc > 3) break;
          const o = grid[tr][tc];
          if (!o) { nr = tr; nc = tc; continue; }
          if (o.v === t.v && !o.merged) {
            grid[r][c] = null;
            o.v *= 2; o.merged = true;
            t.r = tr; t.c = tc; place(t);
            removed.push(t);
            merged.push(o);
            gained += o.v;
            moved = true;
            nr = -1;
          }
          break;
        }
        if (nr === -1) continue;
        if (nr !== r || nc !== c) {
          grid[r][c] = null;
          grid[nr][nc] = t;
          t.r = nr; t.c = nc; place(t);
          moved = true;
        }
      }
      if (!moved) { wobble(board, 0.04); return; }
      busy = true;
      sfx.soft();
      setTimeout(() => {
        removed.forEach((t) => t.el.remove());
        merged.forEach((o) => {
          o.merged = false;
          o.el.firstChild.textContent = o.v;
          o.el.style.setProperty('--bg', COLORS[o.v] || '#46284f');
          o.el.classList.toggle('big', o.v >= 1024);
          o.el.classList.toggle('light', o.v <= 4);
          o.el.animate([{ scale: '1' }, { scale: '1.25 .8' }, { scale: '.9 1.12' }, { scale: '1.04 .97' }, { scale: '1' }], { duration: 420, easing: 'ease-out' });
          sfx.chime(Math.log2(o.v) - 1);
          if (o.v === 2048 && !won) { won = true; sfx.success(); }
        });
        score += gained;
        api.setScore(score);
        spawn();
        busy = false;
        if (!canMove()) {
          api.over(score);
          sfx.fail();
          over.replaceChildren(h('div.go-card', h('div.go-t', '沒有步了'), h('div.go-s.num', String(score)), h('button.gummy', { onclick: () => { sfx.boing(); reset(); } }, '再玩一次')));
          over.classList.remove('hidden');
        }
      }, 130);
    };

    onSwipe(wrap, { left: () => move('left'), right: () => move('right'), up: () => move('up'), down: () => move('down') }, 30);
    const onKey = (e) => {
      const m = { ArrowLeft: 'left', ArrowRight: 'right', ArrowUp: 'up', ArrowDown: 'down' }[e.key];
      // Only while the board is actually on screen: the game stays in the DOM when another page is open.
      if (m && wrap.offsetParent) { e.preventDefault(); move(m); }
    };
    document.addEventListener('keydown', onKey);
    reset();
    return {
      destroy() { document.removeEventListener('keydown', onKey); if (score) api.over(score); },
      restart() { if (score) api.over(score); reset(); },
    };
  },
};
