// The "My hours" tab: paint when you could raid, next to everyone's hours as a heat map.

import { h, icon, debounce, store, toast, plural } from './util.js';
import { S, render, api, act, refresh, me, settings, viewWeek } from './state.js';
import { memberWeek, memberUsual, paintUsual, paintWeek, weekIsCustom, weekKeys, weekSlots, overlap, hasHours, ROWS, COLS, N, HALF, DAY_START } from './sched.js';
import { clock, t, abbr, weekNav, weekDays, seg, empty, avatar } from './parts.js';
import { fmtDay } from './tz.js';
import { joinDialog, zoneName } from './dialogs.js';
import { weekPicture } from './view-together.js';

const rowRange = () => (S.rows === 'all' ? [0, ROWS] : [12, 42]);          // "evenings": noon to 3 AM

let pending = null;      // unsaved paint, so a quick second stroke builds on the first
const save = debounce(async () => {
  const p = pending; pending = null;
  if (!p) return;
  const ok = await act(() => api(`/g/${p.gid}/members/${p.mid}`, { method: 'PATCH', body: p.body }));
  if (pending) return;                    // another stroke is waiting; it saves next
  S.painting = false;
  if (ok) refresh(); else { await refresh(); render(); }
}, 700);

export function hoursView() {
  const g = S.g, mine = me(), week = viewWeek(), days = weekDays();
  const pic = weekPicture();
  const tools = h('div.hours-tools',
    weekNav(),
    seg([['eve', 'Noon – 3 AM'], ['all', 'All day']], S.rows, (v) => { S.rows = v; store.set('rows', v); render(); }, 'small'),
    h('span.muted', `Times in ${zoneName(S.tz)} (${abbr()})`));

  let left;
  if (!mine) {
    left = h('section.panel.grid-panel', h('h2', 'Your hours'), empty('grid', 'Join to mark your hours',
      'Drag across the times you could raid. It takes about ten seconds.', h('button.btn.primary', { onclick: joinDialog }, 'Join the group')));
  } else {
    const custom = weekIsCustom(mine, week, S.tz);
    const mode = S.paint.mode;
    const values = mode === 'usual' ? memberUsual(mine, week, S.tz) : memberWeek(mine, week, S.tz);
    const commit = (vals) => {
      S.painting = true;
      let body;
      if (mode === 'usual') { mine.avail = paintUsual(mine, week, S.tz, vals); body = { avail: mine.avail }; }
      else { const w = paintWeek(mine, week, S.tz, vals); mine.weeks = { ...mine.weeks, ...w }; body = { weeks: w }; }
      const prev = pending ? pending.body : {};
      const merged = { ...prev, ...body };
      if (prev.weeks && body.weeks) merged.weeks = { ...prev.weeks, ...body.weeks };
      pending = { gid: g.group.id, mid: mine.id, body: merged };
      save();
      render();
    };
    const resetWeek = async () => {
      const weeks = { ...mine.weeks };
      for (const k of weekKeys(week, S.tz)) delete weeks[k];
      mine.weeks = weeks;
      if (await act(() => api(`/g/${g.group.id}/members/${mine.id}`, { method: 'PATCH', body: { weeks, weeksReplace: true } }), 'Back to your usual hours')) { await refresh(); render(); }
    };
    const fill = (fn) => { const v = values.slice(); for (let c = 0; c < COLS; c++) for (let r = 0; r < ROWS; r++) v[c * ROWS + r] = fn(c, r, v[c * ROWS + r]); commit(v); };
    left = h('section.panel.grid-panel',
      h('header.grid-head',
        h('h2', 'Your hours'),
        seg([['week', 'These days only', 'Only the days shown; nothing repeats'], ['usual', 'Every week', 'Your usual hours, repeated each week']], mode, (v) => { S.paint.mode = v; render(); })),
      h('div.brushes',
        h('span.muted', 'Drag to paint:'),
        seg([[1, [h('i.sw.v1'), 'Free']], [2, [h('i.sw.v2'), 'If needed']], [0, [h('i.sw.v0'), 'Erase']]], S.paint.brush, (v) => { S.paint.brush = v; render(); }, 'small'),
        h('span.grow'),
        h('button.btn.small', { onclick: () => fill((c, r, v) => (r >= 26 && r < 34 ? 1 : v)), title: 'Marks 7 PM to 11 PM every day' }, 'Evenings 7–11'),
        h('button.btn.small', { onclick: () => fill(() => 0) }, 'Clear')),
      mode === 'week' && custom ? h('p.note', icon('calendar'), 'This week has its own hours.', h('button.link', { onclick: resetWeek }, 'Use my usual hours instead')) : null,
      mode === 'usual' && custom ? h('p.note', icon('calendar'), 'You set different hours for this particular week; the group sees those.', h('button.link', { onclick: () => { S.paint.mode = 'week'; render(); } }, 'Show them')) : null,
      weekGrid({ days, values, slots: weekSlots(week, S.tz), paint: commit }),
      h('p.field-hint', mine.data.tz !== S.tz ? `Saved against your own clock (${zoneName(mine.data.tz)}), so it stays right through daylight-time changes.` : 'Saved as you paint. A column runs 6 AM to 6 AM, so a late raid stays on its own night.'));
  }

  const info = h('div.cellinfo', h('span.muted', 'Point at a block to see who is free then.'));
  const right = h('section.panel.grid-panel',
    h('header.grid-head', h('h2', 'Everyone'), h('span.muted', plural(pic.people.length, 'person', 'people') + ' with hours')),
    h('div.heat-legend', h('span.muted', 'fewer'), h('i', { style: { '--a': 0.15 } }), h('i', { style: { '--a': 0.4 } }), h('i', { style: { '--a': 0.7 } }), h('i', { style: { '--a': 1 } }), h('span.muted', 'everyone'),
      h('span.grow'), h('i.key.sess'), h('span.muted', 'raid night')),
    weekGrid({ days, heat: pic, slots: pic.ov.slots, info }),
    info);
  return h('div.hours', tools, h('div.hours-grids', left, right));
}

/**
 * A week as a 7-column grid. With `paint` it is the editor (values 0/1/2, drag a rectangle to set them);
 * with `heat` it shades each block by how many people are free.
 */
function weekGrid({ days, values, slots, paint, heat, info }) {
  const [r0, r1] = rowRange();
  const cells = new Array(N);
  const grid = h('div.wk' + (paint ? '.edit' : '.heat'), { style: { '--rows': r1 - r0 } });
  grid.append(h('div.wk-corner'));
  days.forEach((d, c) => grid.append(h('div.wk-day' + (isToday(d) ? '.today' : ''), h('b', d.short), h('span', d.date))));
  const sessions = S.g.sessions;
  const total = heat ? heat.people.length : 0;
  for (let r = r0; r < r1; r++) {
    grid.append(h('div.wk-time' + (r % 2 === 0 ? '.hour' : ''), r % 2 === 0 ? clock(DAY_START + r * 30) : ''));
    for (let c = 0; c < COLS; c++) {
      const i = c * ROWS + r;
      const el = h('div.c' + (r % 2 === 0 ? '.hour' : ''), { data: { i } });
      if (paint) el.classList.add('v' + values[i]);
      else {
        const y = heat.ov.yes[i], mb = heat.ov.maybe[i];
        if (total && y + mb) { el.style.setProperty('--a', ((y + mb * 0.5) / total).toFixed(3)); el.classList.add('has'); if (y === total && total > 1) el.classList.add('full'); }
        if (sessions.some((s) => slots[i] >= s.start && slots[i] < s.start + s.dur * 60000)) el.classList.add('sess');
      }
      if (S.now >= slots[i] && S.now < slots[i] + HALF) el.classList.add('now');
      cells[i] = el; grid.append(el);
    }
  }
  const cellAt = (e) => { const el = document.elementFromPoint(e.clientX, e.clientY); return el && el.closest ? el.closest('.c') : null; };

  if (paint) {
    let drag = null;
    const apply = (to) => {
      const a = drag.from, c0 = Math.min(Math.floor(a / ROWS), Math.floor(to / ROWS)), c1 = Math.max(Math.floor(a / ROWS), Math.floor(to / ROWS));
      const q0 = Math.min(a % ROWS, to % ROWS), q1 = Math.max(a % ROWS, to % ROWS);
      for (let c = 0; c < COLS; c++) for (let r = r0; r < r1; r++) {
        const i = c * ROWS + r, v = c >= c0 && c <= c1 && r >= q0 && r <= q1 ? drag.v : drag.base[i];
        if (drag.cur[i] !== v) { drag.cur[i] = v; cells[i].className = cells[i].className.replace(/\bv\d/, 'v' + v); }
      }
    };
    grid.addEventListener('pointerdown', (e) => {
      const el = cellAt(e);
      if (!el || (e.pointerType === 'mouse' && e.button !== 0)) return;
      e.preventDefault();
      const i = +el.dataset.i;
      // Starting on a block that already has the brush's value erases instead, like a toggle.
      drag = { from: i, base: values.slice(), cur: values.slice(), v: values[i] === S.paint.brush ? 0 : S.paint.brush };
      grid.setPointerCapture(e.pointerId);
      grid.classList.add('dragging');
      apply(i);
    });
    grid.addEventListener('pointermove', (e) => { if (!drag) return; const el = cellAt(e); if (el && grid.contains(el)) apply(+el.dataset.i); });
    const end = () => { if (!drag) return; const cur = drag.cur; drag = null; grid.classList.remove('dragging'); paint(cur); };
    grid.addEventListener('pointerup', end);
    grid.addEventListener('pointercancel', end);
  } else if (info) {
    const show = (el) => {
      const i = +el.dataset.i;
      const free = [], soft = [], no = [];
      heat.people.forEach((m, p) => { const v = heat.ov.per[p][i]; (v === 1 ? free : v === 2 ? soft : no).push(m); });
      const names = (l) => l.map((m) => m.name).join(', ');
      info.replaceChildren(
        h('b', `${fmtDay(slots[i], S.tz)}, ${t(slots[i])}–${t(slots[i] + HALF)}`),
        h('span.tag' + (free.length + soft.length === total && total ? '.good' : ''), `${free.length + soft.length} of ${total}`),
        free.length ? h('span', h('i.key.sure'), names(free)) : null,
        soft.length ? h('span', h('i.key.soft'), 'if needed: ', names(soft)) : null,
        no.length ? h('span.muted', "can't: ", names(no)) : null);
    };
    grid.addEventListener('pointermove', (e) => { const el = cellAt(e); if (el && grid.contains(el)) show(el); });
    grid.addEventListener('click', (e) => { const el = e.target.closest('.c'); if (el) show(el); });
  }
  return grid;
}
const isToday = (d) => fmtDay(d.ms, S.tz) === fmtDay(S.now - DAY_START * 60000, S.tz);
