// Ideas: "I feel like running X in the next few days". Pick from a list of the usual things, say roughly when you
// could go, and see who else is in. Meant for spur-of-the-moment plans, not a standing schedule.

import { h, icon, modal, closeModal, toast, plural } from './util.js';
import { S, render, api, act, refresh, me, isAdmin, settings, memberById } from './state.js';
import { CATALOG } from './data.js';
import { weekOf, memberWeek, paintWeek, overlap, bestWindows, hasHours, weekSlots, ROWS, HALF, DAY_START } from './sched.js';
import { avatar, clock, t, abbr } from './parts.js';
import { fmtDay, dateAdd, wallToUtc } from './tz.js';
import { joinDialog } from './dialogs.js';
import { go } from './app.js';

const SIZE_LABEL = { 8: '8', 4: '4', 24: '24', 0: 'any' };
const sizeTitle = (n) => (n === 8 ? 'Full party of 8' : n === 4 ? 'Light party of 4' : n === 24 ? 'Alliance, 24 or more' : 'Any number of people');
/** The party an idea needs: its own size when it has one, else the group's. */
export const ideaSize = (w) => (w && w.size != null ? w.size : settings().size);
const wants = () => (S.g ? S.g.group.board.wants || [] : []);
const today = () => weekOf(S.now, S.tz, 7);

// ---------- step 1: what ----------
export function pitchDialog() {
  if (!me()) return joinDialog(() => pitchDialog());
  const g = S.g, mine = me();
  const picked = new Map();                                    // name -> size
  let cat = CATALOG[0].id;
  const list = h('div.idea-grid');
  const chips = h('div.idea-cats');
  const tray = h('div.idea-tray');
  const search = h('input.input', { type: 'search', placeholder: 'Search: M12S, FRU, mount farm, maps…', 'aria-label': 'Search things to run', oninput: () => draw() });
  const onBoard = (name) => wants().find((w) => w.name.toLowerCase() === name.toLowerCase());
  const toggle = (name, size) => { if (picked.has(name)) picked.delete(name); else picked.set(name, size); draw(); };

  function draw() {
    const q = search.value.trim().toLowerCase();
    chips.replaceChildren(...CATALOG.map((c) => h('button.idea-cat' + (!q && c.id === cat ? '.on' : ''), { type: 'button', onclick: () => { cat = c.id; search.value = ''; draw(); } }, c.name)));
    const rows = q ? CATALOG.flatMap((c) => c.items.filter((i) => `${i[0]} ${i[2] || ''} ${c.name}`.toLowerCase().includes(q)).map((i) => [...i.slice(0, 2), i[2], c.name]))
      : CATALOG.find((c) => c.id === cat).items.map((i) => [i[0], i[1], i[2], '']);
    const seen = new Set();
    list.replaceChildren(...rows.filter((r) => !seen.has(r[0]) && seen.add(r[0])).map(([name, size, note, from]) => {
      const have = onBoard(name), inIt = have && have.who.includes(mine.id);
      return h('button.idea-opt' + (picked.has(name) ? '.on' : '') + (inIt ? '.have' : ''), { type: 'button', onclick: () => toggle(name, size), 'aria-pressed': String(picked.has(name)), title: sizeTitle(size) },
        h('span.idea-name', name), note || from ? h('small', note || from) : null,
        h('span.idea-size', inIt ? 'you’re in' : have && have.who.length ? `${have.who.length} in` : SIZE_LABEL[size]));
    }));
    if (q && !rows.length) list.append(h('p.muted', 'Not in the list. Add it as your own below.'));
    tray.replaceChildren(picked.size ? h('span.muted', 'Picked:') : h('span.muted', 'Tap one or more. You can pick as many as you like.'),
      ...[...picked.keys()].map((name) => h('button.idea-picked', { type: 'button', title: 'Remove', onclick: () => toggle(name) }, name, icon('x'))));
    next.disabled = !picked.size;
  }
  const own = h('input.input', { placeholder: 'Something else: glam contest, map night, alt roulette…', maxlength: 60 });
  const ownSize = h('select.input.small', { 'aria-label': 'How many people' }, [[8, '8 people'], [4, '4 people'], [24, '24+'], [0, 'any number']].map(([v, l]) => h('option', { value: v, selected: v === 0 }, l)));
  const addOwn = (e) => { e.preventDefault(); const n = own.value.trim(); if (n) { picked.set(n, +ownSize.value); own.value = ''; draw(); } };

  const save = async () => {
    if (!picked.size) return;
    const cur = wants();
    const next = cur.map((w) => (picked.has(w.name) && !w.who.includes(mine.id) ? { ...w, who: [...w.who, mine.id] } : w));
    for (const [name, size] of picked) if (!cur.some((w) => w.name === name)) next.push({ name, size, who: [mine.id], at: Date.now(), by: mine.id });
    const st = await act(() => api(`/g/${g.group.id}/board`, { method: 'PATCH', body: { wants: next } }));
    if (!st) return;
    await refresh();
    const first = wants().find((w) => picked.has(w.name));
    S.want = first ? first.id : ''; S.pickDay = null; S.pickWin = 0;
    whenDialog([...picked.keys()]);
  };
  const next = h('button.btn.primary', { type: 'button', onclick: save }, 'Next: when could you go?', icon('right'));
  draw();
  modal('What do you feel like running?', h('div.pitch',
    search, chips, list,
    h('form.row', { onsubmit: addOwn }, own, ownSize, h('button.btn', { type: 'submit' }, icon('plus'), 'Add')),
    h('div.pitch-foot', tray, next)), { wide: true });
}

// ---------- step 2: when ----------
const BLOCKS = [['Morning', 4, 12], ['Afternoon', 12, 22], ['Evening', 22, 30], ['Late', 30, 38]];        // rows from 6 AM: 8-12, 12-5, 5-9, 9-1

/** Rough times for the next seven days: tap a block once for "free", twice for "if needed", again to clear. */
export function whenDialog(names) {
  if (!me()) return joinDialog(() => whenDialog(names));
  const g = S.g, mine = me(), week = today(), slots = weekSlots(week, S.tz);
  const values = memberWeek(mine, week, S.tz).slice();
  const touched = new Set();
  const stateOf = (c, b) => {
    let yes = 0, soft = 0; const [, r0, r1] = BLOCKS[b];
    for (let r = r0; r < r1; r++) { const v = values[c * ROWS + r]; if (v === 1) yes++; else if (v === 2) soft++; }
    const n = r1 - r0;
    return yes === n ? 1 : yes + soft === n ? 2 : yes + soft > 0 ? 3 : 0;      // 3 = partly
  };
  const grid = h('div.when-grid');
  function draw() {
    grid.replaceChildren(h('span'), ...BLOCKS.map(([name, r0, r1]) => h('div.when-head', h('b', name), h('small', `${clock(DAY_START + r0 * 30)}–${clock(DAY_START + r1 * 30)}`))));
    for (let c = 0; c < 7; c++) {
      const d = dateAdd(week, c), ms = wallToUtc(S.tz, d.y, d.m, d.d, 720);
      grid.append(h('div.when-day', h('b', c === 0 ? 'Today' : c === 1 ? 'Tomorrow' : fmtDay(ms, S.tz).split(',')[0]), h('small', `${d.m}/${d.d}`)));
      BLOCKS.forEach(([name, r0, r1], b) => {
        const st = stateOf(c, b), over = slots[c * ROWS + r1 - 1] + HALF < S.now;
        grid.append(h('button.when-cell.s' + st, { type: 'button', disabled: over, 'aria-label': `${name}, ${fmtDay(ms, S.tz)}`, 'aria-pressed': String(st === 1 || st === 2),
          onclick: () => { const v = st === 1 ? 2 : st === 2 ? 0 : 1; for (let r = r0; r < r1; r++) values[c * ROWS + r] = v; touched.add(c * 10 + b); draw(); } },
        st === 1 ? [icon('check'), 'Free'] : st === 2 ? 'If needed' : st === 3 ? 'Partly' : ''));
      });
    }
  }
  draw();
  const save = async () => {
    if (touched.size) {
      const patch = paintWeek(mine, week, S.tz, values);
      mine.weeks = { ...mine.weeks, ...patch };
      if (!(await act(() => api(`/g/${g.group.id}/members/${mine.id}`, { method: 'PATCH', body: { weeks: patch } })))) return;
    }
    closeModal();
    await refresh();
    if (S.route.tab !== 'together') go('together'); else render();
    toast(names && names.length ? `You’re in for ${names.length === 1 ? names[0] : names.length + ' things'}. Share the link so others can join.` : 'Times saved', 'good');
  };
  modal(names && names.length ? `When could you go?` : 'Your times', h('div.when',
    names && names.length ? h('p.lead', names.join(', ')) : null,
    h('p.field-hint', `The next seven days, in ${abbr()} time. Tap once for free, twice for "only if needed", again to clear. These are for this week only.`),
    grid,
    h('div.row.end',
      h('button.link', { type: 'button', onclick: () => { closeModal(); go('hours'); } }, 'Set exact hours instead'),
      h('span.grow'), h('button.btn', { type: 'button', onclick: () => { closeModal(); render(); } }, 'Skip'),
      h('button.btn.primary', { type: 'button', onclick: save }, 'Done'))), { wide: true });
}

// ---------- the ideas on the Together tab ----------
function bestFor(w, week) {
  const people = S.g.members.filter((m) => w.who.includes(m.id) && hasHours(m));
  if (people.length < 2) return { people, win: null };
  const ov = overlap(people, week, S.tz), st = settings();
  const win = bestWindows(people, ov, st.dur, { size: ideaSize(w), min: st.min, from: S.weekOffset === 0 ? S.now : 0, limit: 1 })[0] || null;
  return { people, win };
}

export function ideasStrip(week) {
  const g = S.g, mine = me(), list = wants().filter((w) => w.status !== 2);
  const toggle = async (w) => {
    if (!mine) return joinDialog(() => toggleIn(w));
    toggleIn(w);
  };
  const toggleIn = async (w) => {
    const meNow = me(); if (!meNow) return;
    const joining = !w.who.includes(meNow.id);
    const who = joining ? [...w.who, meNow.id] : w.who.filter((x) => x !== meNow.id);
    if (!(await act(() => api(`/g/${g.group.id}/board`, { method: 'PATCH', body: { wants: wants().map((x) => (x.id === w.id ? { ...x, who } : x)) } })))) return;
    await refresh();
    if (joining) { S.want = w.id; S.pickDay = null; S.pickWin = 0; }
    // Someone who just joined an idea and has no hours yet is asked when they could go.
    if (joining && !hasHours(me())) whenDialog([w.name]); else render();
  };
  const head = h('div.toolbar', h('h2.section-title', 'What people feel like running'), h('span.grow'),
    mine ? h('button.btn', { onclick: () => whenDialog() }, icon('clock'), 'My times') : null,
    h('button.btn.primary', { onclick: pitchDialog }, icon('plus'), 'Pitch an idea'));
  if (!list.length) {
    return h('section.ideas', head, h('div.panel.soft.idea-empty',
      h('h3', 'Got something in mind?'), h('p.muted', 'Savage, an ultimate, a mount farm, maps, an alliance raid. Pick it, say roughly when you could go, and see who else is in.'),
      h('button.btn.primary.big', { onclick: pitchDialog }, icon('spark'), 'Pitch the first idea')));
  }
  return h('section.ideas', head, h('div.idea-cards',
    h('button.idea-card.all' + (!S.want ? '.on' : ''), { onclick: () => { S.want = ''; S.pickDay = null; S.pickWin = 0; render(); } },
      h('b', 'Anything'), h('span.muted', 'everyone’s hours'), h('span.idea-count', plural(g.members.filter(hasHours).length, 'person', 'people'))),
    list.map((w) => {
      const { people, win } = bestFor(w, week), inIt = mine && w.who.includes(mine.id), size = ideaSize(w);
      const whoList = w.who.map(memberById).filter(Boolean);
      return h('article.idea-card' + (S.want === w.id ? '.on' : '') + (inIt ? '.mine' : ''), { onclick: (e) => { if (e.target.closest('button')) return; S.want = w.id; S.pickDay = null; S.pickWin = 0; render(); } },
        h('header', h('b', w.name), h('span.tag', { title: sizeTitle(size) }, SIZE_LABEL[size] === 'any' ? 'any size' : SIZE_LABEL[size])),
        h('div.idea-who', whoList.slice(0, 8).map((m) => avatar(m, 'xs')), whoList.length > 8 ? h('span.muted', `+${whoList.length - 8}`) : null,
          h('span.idea-count', whoList.length ? `${whoList.length} in` : 'nobody yet')),
        h('p.idea-best' + (win ? '.has' : ''), win ? [icon('clock'), h('b', `${fmtDay(win.t0, S.tz).split(',')[0]} ${t(win.t0)}–${t(win.t1)}`), ` ${win.n} of ${people.length}`]
          : whoList.length < 2 ? 'Needs one more person' : people.length < 2 ? 'Waiting for their times' : 'No shared time yet'),
        h('div.row', h('button.btn.small' + (inIt ? '' : '.primary'), { onclick: () => toggle(w) }, inIt ? [icon('check'), 'I’m in'] : 'Count me in'),
          inIt || isAdmin() ? h('button.icon-btn', { title: 'Take it off the list', 'aria-label': `Remove ${w.name}`, onclick: async () => {
            if (await act(() => api(`/g/${g.group.id}/board`, { method: 'PATCH', body: { wants: wants().filter((x) => x.id !== w.id) } }))) { if (S.want === w.id) S.want = ''; await refresh(); render(); }
          } }, icon('x')) : null));
    })));
}
