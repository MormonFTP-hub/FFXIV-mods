// The "Together" tab: where everyone's hours line up this week, and what is already planned.

import { h, icon, copyText, plural, toast } from './util.js';
import { S, render, api, act, refresh, me, isAdmin, settings, viewWeek, pool, memberById } from './state.js';
import { overlap, bestWindows, hasHours, ROWS, HALF, DAY_START } from './sched.js';
import { avatar, chip, clock, t, abbr, when, whenLong, weekNav, weekDays, partyLine, empty, seg } from './parts.js';
import { fmtUntil, nextWeeklyReset, nextDailyReset, fmtDay, countdownParts } from './tz.js';
import { joinDialog, sessionDialog } from './dialogs.js';
import { go } from './app.js';
import { nightCard, upcoming } from './view-nights.js';
import { ideasStrip, ideaSize, whenDialog } from './ideas.js';

/** Work out the week's overlap once per render; other views reuse it. */
export function weekPicture() {
  const st = settings(), week = viewWeek(), people = pool();
  const want = (S.g.group.board.wants || []).find((w) => w.id === S.want) || null, size = ideaSize(want);
  const ov = overlap(people, week, S.tz);
  const wins = people.length >= 2 ? bestWindows(people, ov, st.dur, { size, min: st.min, from: S.weekOffset === 0 ? S.now : 0, limit: 6 }) : [];
  return { st, week, people, ov, wins, want, size };
}

export function togetherView() {
  const g = S.g, pic = weekPicture();
  const next = upcoming()[0];
  return h('div.together',
    ideasStrip(pic.week),
    convergence(pic),
    h('div.cols',
      h('div.col', next ? [h('h2.section-title', 'Next raid night'), nightCard(next, { hero: true })] : nextEmpty()),
      h('div.col', noteCard(), waitingCard(), resetsCard())));
}

// ---------- the centrepiece ----------
function convergence(pic) {
  const g = S.g, { st, people, ov, wins } = pic;
  const wants = g.group.board.wants || [];
  const subs = g.members.some((m) => m.data.sub);
  const head = h('header.conv-head',
    h('div', h('span.eyebrow', pic.want ? `Coming together for ${pic.want.name}` : 'Coming together'), h('h2', headline(pic))),
    h('div.conv-tools',
      wants.length ? h('select.input.small', { 'aria-label': 'What for', onchange: (e) => { S.want = e.target.value; S.pickWin = 0; S.pickDay = null; render(); } },
        h('option', { value: '' }, 'For anything'), wants.map((w) => h('option', { value: w.id, selected: S.want === w.id }, `For ${w.name}${w.who.length ? ` (${w.who.length})` : ''}`))) : null,
      subs ? h('label.switch', h('input', { type: 'checkbox', checked: S.coreOnly, onchange: (e) => { S.coreOnly = e.target.checked; S.pickWin = 0; render(); } }), h('span', 'Core only')) : null,
      weekNav()));

  if (!g.members.some(hasHours)) {
    return h('section.panel.conv', head, empty('spark', 'Nobody has marked their hours yet',
      'As soon as two people say when they could go, this shows the time they are converging on.',
      h('button.btn.primary', { onclick: () => (me() ? whenDialog() : joinDialog()) }, me() ? 'Say when I could go' : 'Join and say when')));
  }

  const win = wins[Math.min(S.pickWin, wins.length - 1)] || null;
  const days = weekDays();
  const col = S.pickDay != null ? S.pickDay : win ? Math.floor(win.start / ROWS) : busiestDay(ov, people);
  const shown = win && Math.floor(win.start / ROWS) === col ? win : null;

  return h('section.panel.conv', head,
    h('div.conv-body',
      win ? pickCard(win, pic) : h('div.pick.none', h('p.lead', people.length < 2 ? 'One person so far. It takes two to overlap.' : `No ${st.dur / 60}-hour stretch this week where two people overlap yet.`),
        h('p.muted', 'Try another week, or ask people to add a few more hours.')),
      h('div.conv-main',
        h('div.daystrip', days.map((d, c) => dayButton(d, c, ov, people, col, wins))),
        lanes(col, days[col], ov, people, shown),
        wins.length > 1 ? h('div.runners', h('span.muted', 'Other good times'), wins.map((w, i) => i === Math.min(S.pickWin, wins.length - 1) ? null :
          h('button.runner', { onclick: () => { S.pickWin = i; S.pickDay = null; render(); } },
            h('b', `${fmtDay(w.t0, S.tz).split(',')[0]} ${t(w.t0)}–${t(w.t1)}`), h('span', `${w.n} of ${people.length}`), w.enough ? icon('check') : null))) : null)));
}
function headline({ wins, people }) {
  const w = wins[Math.min(S.pickWin, wins.length - 1)];
  if (!w) return 'Waiting for hours to overlap';
  if (w.n === people.length && people.length > 1) return 'Everyone can make this one';
  return S.pickWin === 0 ? 'Most people line up here' : 'Another time that works';
}
function busiestDay(ov, people) {
  let best = 0, bestN = -1;
  for (let c = 0; c < 7; c++) { let n = 0; for (let r = 0; r < ROWS; r++) n += ov.yes[c * ROWS + r] + ov.maybe[c * ROWS + r] * 0.5; if (n > bestN) { bestN = n; best = c; } }
  return best;
}

function pickCard(w, { people, st, size }) {
  const g = S.g, L = whenLong(w.t0, w.t1);
  const inSet = new Set([...w.sure, ...w.soft].map((m) => m.id));
  const out = people.filter((m) => !inSet.has(m.id));
  const line = partyLine([...w.sure, ...w.soft], size);
  const planned = g.sessions.find((s) => Math.abs(s.start - w.t0) < 45 * 60000);
  const wantName = S.want ? ((g.group.board.wants || []).find((x) => x.id === S.want) || {}).name : '';
  const cd = countdownParts(w.t0, S.now);
  return h('div.pick',
    h('div.pick-when', h('span.pick-day', L.day), h('span.pick-date', L.date)),
    h('div.pick-time', L.time, h('small', L.zone)),
    h('div.pick-count', h('b', w.n), h('span', `of ${people.length} can make it`), w.t0 > S.now ? h('small', `starts ${fmtUntil(w.t0, S.now)}`) : null),
    h('div.gather', [...w.sure.map((m, i) => h('span.gather-one', { style: { '--i': i } }, avatar(m, 'md'))),
      ...w.soft.map((m, i) => h('span.gather-one.soft', { style: { '--i': w.sure.length + i }, title: `${m.name} (if needed)` }, avatar(m, 'md')))]),
    h('p.pick-line' + (line.ok ? '.ok' : '.warn'), icon(line.ok ? 'check' : 'users'), line.text,
      w.soft.length ? h('span.muted', ` · ${plural(w.soft.length, 'person')} only if needed`) : null),
    out.length ? h('p.pick-out', h('span.muted', "Can't: "), out.map((m) => m.name).join(', ')) : null,
    h('div.row.wrap',
      planned ? h('span.tag.good', icon('check'), 'Scheduled') :
        h('button.btn.primary', { onclick: () => (me() || isAdmin() ? sessionDialog(null, { start: w.t0, dur: st.dur, want: wantName }) : joinDialog()) }, icon('calendar'), 'Lock it in'),
      h('button.btn', { title: 'A message with a time stamp Discord shows in each reader’s own zone',
        onclick: () => copyText(`**${g.group.name}**${wantName ? ` · ${wantName}` : ''}: best time is <t:${Math.floor(w.t0 / 1000)}:F> (<t:${Math.floor(w.t0 / 1000)}:R>), ${w.n} of ${people.length} can make it. ${location.origin}/g/${g.group.id}`, 'Copied. Paste it in Discord.') },
      icon('copy'), 'Copy for Discord')));
}

function dayButton(d, c, ov, people, sel, wins) {
  const pts = [];
  let peak = 0;
  for (let r = 0; r < ROWS; r++) {
    const n = ov.yes[c * ROWS + r] + ov.maybe[c * ROWS + r] * 0.5;
    peak = Math.max(peak, ov.yes[c * ROWS + r] + ov.maybe[c * ROWS + r]);
    pts.push(`${(r / (ROWS - 1)) * 100},${24 - (people.length ? n / people.length : 0) * 22}`);
  }
  const isBest = wins[0] && Math.floor(wins[0].start / ROWS) === c;
  const today = S.weekOffset === 0 && fmtDay(d.ms, S.tz) === fmtDay(S.now - DAY_START * 60000, S.tz);
  return h('button.day' + (c === sel ? '.on' : '') + (isBest ? '.best' : '') + (today ? '.today' : ''), { onclick: () => { S.pickDay = c; render(); }, 'aria-pressed': String(c === sel) },
    h('span.day-name', d.short), h('span.day-date', d.date),
    h('span.day-spark', { svg: `<svg viewBox="0 0 100 24" preserveAspectRatio="none" aria-hidden="true"><polygon points="0,24 ${pts.join(' ')} 100,24"/></svg>` }),
    h('span.day-peak', peak ? `${peak}/${people.length}` : '–'));
}

/** One day as lanes: a bar per person for the hours they are free, the head count above, the chosen window as a band. */
function lanes(col, day, ov, people, win) {
  // Show the part of the day anyone is free in, with a little air around it.
  let lo = ROWS, hi = -1;
  for (let r = 0; r < ROWS; r++) if (ov.yes[col * ROWS + r] + ov.maybe[col * ROWS + r] > 0) { lo = Math.min(lo, r); hi = Math.max(hi, r); }
  if (hi < 0) { lo = 22; hi = 37; }
  if (win) { lo = Math.min(lo, win.start - col * ROWS); hi = Math.max(hi, win.start - col * ROWS + win.len - 1); }
  lo = Math.max(0, lo - 2); hi = Math.min(ROWS - 1, hi + 2);
  while (hi - lo < 13) { if (lo > 0) lo--; if (hi < ROWS - 1 && hi - lo < 13) hi++; if (lo === 0 && hi === ROWS - 1) break; }
  lo -= lo % 2; if (hi % 2 === 0) hi = Math.min(ROWS - 1, hi + 1);
  const span = hi - lo + 1, pct = (r) => ((r - lo) / span) * 100;

  const ticks = [];
  const step = span > 20 ? 4 : 2;
  for (let r = lo; r <= hi + 1; r += step) ticks.push(h('span.tick', { style: { left: pct(r) + '%' } }, clock(DAY_START + r * 30)));

  // Head count ridge.
  const P = [];
  for (let r = lo; r <= hi; r++) {
    const n = people.length ? (ov.yes[col * ROWS + r] + ov.maybe[col * ROWS + r] * 0.5) / people.length : 0;
    P.push(`${pct(r)},${40 - n * 36} ${pct(r + 1)},${40 - n * 36}`);
  }
  const ridge = h('div.ridge', { svg: `<svg viewBox="0 0 100 40" preserveAspectRatio="none" aria-hidden="true"><polygon points="0,40 ${P.join(' ')} 100,40"/></svg>` });

  const inWin = (m) => win && (win.sure.includes(m) || win.soft.includes(m));
  const order = [...people].sort((a, b) => (inWin(b) ? 1 : 0) - (inWin(a) ? 1 : 0));
  const rows = order.map((m, li) => {
    const w = ov.per[people.indexOf(m)], bars = [];
    let r = lo;
    while (r <= hi) {
      const v = w[col * ROWS + r];
      if (!v) { r++; continue; }
      let e = r; while (e + 1 <= hi && w[col * ROWS + e + 1] === v) e++;
      bars.push(h('span.bar' + (v === 2 ? '.soft' : ''), { style: { left: pct(r) + '%', width: ((e - r + 1) / span) * 100 + '%', '--d': li * 40 + 'ms' },
        title: `${m.name}: ${clock(DAY_START + r * 30)}–${clock(DAY_START + (e + 1) * 30)}${v === 2 ? ' (if needed)' : ''}` }));
      r = e + 1;
    }
    return h('div.lane' + (inWin(m) ? '.in' : win ? '.outside' : ''), { style: { '--h': m.data.hue ?? 210 } },
      h('span.lane-who', avatar(m, 'xs'), h('span', m.name)), h('span.lane-track', bars));
  });

  const band = win ? h('div.band', { style: { left: pct(win.start - col * ROWS) + '%', width: (win.len / span) * 100 + '%' } }, h('span.band-label', `${t(win.t0)}–${t(win.t1)}`)) : null;
  const nowRow = (S.now - ov.slots[col * ROWS + lo]) / HALF;
  const nowLine = nowRow > 0 && nowRow < span ? h('div.nowline', { style: { left: (nowRow / span) * 100 + '%' }, title: 'Now' }) : null;

  return h('div.lanes', { 'aria-label': `Who is free on ${day.short}` },
    h('div.lanes-title', h('b', fmtDay(day.ms, S.tz)), h('span.muted', `times in ${abbr(day.ms)}`),
      h('span.legend', h('i.key.sure'), 'free', h('i.key.soft'), 'if needed')),
    h('div.lanes-grid',
      h('div.lane.head', h('span.lane-who', h('span.muted', plural(people.length, 'person', 'people'))), h('span.lane-track', ridge)),
      rows,
      h('div.lane.axis', h('span.lane-who'), h('span.lane-track', ticks)),
      h('div.overlay', h('span.lane-who'), h('span.lane-track', band, nowLine))));
}

// ---------- side cards ----------
function nextEmpty() {
  return [h('h2.section-title', 'Next raid night'), h('div.panel.soft', empty('calendar', 'Nothing scheduled',
    'Lock in a time from the suggestion above, or schedule one yourself.',
    h('button.btn', { onclick: () => (me() || isAdmin() ? sessionDialog() : joinDialog()) }, icon('plus'), 'Schedule a raid night')))];
}

function wantsCard() {
  const g = S.g, wants = g.group.board.wants || [], mine = me();
  const toggle = async (w) => {
    if (!mine) return joinDialog();
    const who = w.who.includes(mine.id) ? w.who.filter((x) => x !== mine.id) : [...w.who, mine.id];
    const next = wants.map((x) => (x.id === w.id ? { ...x, who } : x));
    if (await act(() => api(`/g/${g.group.id}/board`, { method: 'PATCH', body: { wants: next } }))) { await refresh(); render(); }
  };
  const input = h('input.input', { placeholder: 'Add something to run: M9S reclear, mount farm…', maxlength: 60 });
  const add = async (e) => {
    e.preventDefault();
    const name = input.value.trim();
    if (!name) return;
    if (!mine && !isAdmin()) return joinDialog();
    if (await act(() => api(`/g/${g.group.id}/board`, { method: 'PATCH', body: { wants: [...wants, { name, who: mine ? [mine.id] : [] }] } }))) { await refresh(); render(); }
  };
  return [h('h2.section-title', 'Who wants to run what'),
    h('div.panel',
      wants.length ? h('div.wants', wants.map((w) => {
        const on = mine && w.who.includes(mine.id);
        return h('div.want' + (w.status === 2 ? '.cleared' : ''),
          h('button.want-toggle' + (on ? '.on' : ''), { onclick: () => toggle(w), 'aria-pressed': String(!!on), title: on ? 'Count me out' : 'Count me in' }, icon(on ? 'check' : 'plus')),
          h('div.want-main', h('b', w.name), w.status === 2 ? h('span.tag.good', 'Cleared') : w.status === 1 ? h('span.tag', w.prog || 'Progging') : null),
          h('div.want-who', w.who.map(memberById).filter(Boolean).map((m) => avatar(m, 'xs')), w.who.length ? null : h('span.muted', 'nobody yet')));
      })) : h('p.muted', 'Nothing listed yet. Add what you feel like running and see who is up for it.'),
      h('form.row', { onsubmit: add }, input, h('button.btn', { type: 'submit' }, 'Add')))];
}

function noteCard() {
  const g = S.g, canEdit = me() || isAdmin();
  const motd = g.group.board.motd || '';
  if (!motd && !canEdit) return null;
  const ta = h('textarea.input.note', { rows: 3, maxlength: 600, placeholder: 'Pin a note for the group: strat, loot rules, who brings food…', readonly: !canEdit,
    onchange: async () => { if (await act(() => api(`/g/${g.group.id}/board`, { method: 'PATCH', body: { motd: ta.value } }), 'Note saved')) refresh(); } }, motd);
  return [h('h2.section-title', 'Pinned note'), h('div.panel', ta)];
}

function waitingCard() {
  const g = S.g, none = g.members.filter((m) => !hasHours(m));
  const link = `${location.origin}/g/${g.group.id}`;
  return [h('h2.section-title', 'Bring people in'),
    h('div.panel',
      h('p', 'Anyone with the link can add themselves and mark their hours. No sign-up.'),
      h('div.row', h('input.input.mono', { value: link, readonly: true, onfocus: (e) => e.target.select(), 'aria-label': 'Invite link' }),
        h('button.btn.primary', { onclick: () => copyText(link, 'Invite link copied') }, icon('link'), 'Copy')),
      none.length ? h('p.waiting', h('span.muted', 'No hours yet: '), none.map((m) => chip(m))) : null)];
}

function resetsCard() {
  const wk = nextWeeklyReset(S.now), dy = nextDailyReset(S.now);
  return [h('h2.section-title', 'Resets'),
    h('div.panel.resets',
      h('div', h('span.muted', 'Weekly reset'), h('b', `${fmtDay(wk, S.tz)}, ${t(wk)} ${abbr(wk)}`), h('small', fmtUntil(wk, S.now))),
      h('div', h('span.muted', 'Daily reset'), h('b', `${t(dy)} ${abbr(dy)}`), h('small', fmtUntil(dy, S.now))))];
}
