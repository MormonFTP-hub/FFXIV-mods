// Small pieces of interface used by several views.

import { h, icon, initials } from './util.js';
import { S, render, viewWeek, settings } from './state.js';
import { JOBS, jobRole, PARTY, DAY_SHORT } from './data.js';
import { fmtTime, fmtDay, fmtMonthDay, zoneAbbr, wallToUtc, dateAdd, dateDow, fmtWeekday } from './tz.js';
import { fitParty, missingText } from './sched.js';

export function avatar(m, cls = '') {
  const img = m.data && m.data.char && m.data.char.avatar;
  return h('span.av' + (cls ? '.' + cls : ''), { style: { '--h': (m.data && m.data.hue) ?? 210 }, title: m.name },
    img ? h('img', { src: img, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' }) : initials(m.name));
}
export const jobBadge = (code, main) =>
  h('span.job.r-' + (jobRole(code) || 'dps') + (main ? '.main' : ''), { title: JOBS[code] ? JOBS[code][0] + (main ? ' (main)' : '') : code }, code);
export const roleMark = (role) => h('span.role.r-' + role, { title: role }, icon(role));
export function memberRoles(m) { return [...new Set((m.data.jobs || []).map(jobRole).filter(Boolean))]; }

export function chip(m, opts = {}) {
  return h('span.chip' + (opts.cls ? '.' + opts.cls : ''), { title: opts.title || m.name },
    avatar(m, 'xs'), h('span.chip-name', m.name), opts.role ? roleMark(opts.role) : null, opts.tail || null);
}

/** "8 PM" / "20:00" for minutes after midnight. */
export function clock(mins) {
  mins = ((mins % 1440) + 1440) % 1440;
  const hh = Math.floor(mins / 60), mm = mins % 60;
  if (S.h24) return `${String(hh).padStart(2, '0')}:${String(mm).padStart(2, '0')}`;
  return `${hh % 12 || 12}${mm ? ':' + String(mm).padStart(2, '0') : ''} ${hh < 12 ? 'AM' : 'PM'}`;
}
export const t = (ms) => fmtTime(ms, S.tz, S.h24);
export const abbr = (ms = S.now) => zoneAbbr(ms, S.tz);
/** "Thu, Dec 3 · 8–11 PM EST" */
export const when = (start, end) => `${fmtDay(start, S.tz)} · ${t(start)}–${t(end)} ${abbr(start)}`;
export const whenLong = (start, end) => ({ day: fmtWeekday(start, S.tz), date: fmtMonthDay(start, S.tz), time: `${t(start)} – ${t(end)}`, zone: abbr(start) });

export function weekNav() {
  const w = viewWeek();
  const a = wallToUtc(S.tz, w.y, w.m, w.d, 720), b = wallToUtc(S.tz, w.y, w.m, w.d + 6, 720);
  const rolling = settings().weekStart > 6;
  const label = S.weekOffset === 0 ? (rolling ? 'Next 7 days' : 'This week') : S.weekOffset === 1 ? (rolling ? 'The week after' : 'Next week') : S.weekOffset === -1 ? (rolling ? 'Last 7 days' : 'Last week') : null;
  return h('div.weeknav',
    h('button.icon-btn', { onclick: () => { S.weekOffset--; S.pickDay = null; S.pickWin = 0; render(); }, disabled: S.weekOffset <= -1, title: 'Earlier week', 'aria-label': 'Earlier week' }, icon('left')),
    h('button.week-label', { onclick: () => { S.weekOffset = 0; S.pickDay = null; S.pickWin = 0; render(); }, title: 'Back to now' },
      label ? h('b', label) : null, h('span', `${fmtMonthDay(a, S.tz)} – ${fmtMonthDay(b, S.tz)}`)),
    h('button.icon-btn', { onclick: () => { S.weekOffset++; S.pickDay = null; S.pickWin = 0; render(); }, disabled: S.weekOffset >= 8, title: 'Later week', 'aria-label': 'Later week' }, icon('right')));
}
/** Column headings of the viewed week: [{ short, date, ms }]. */
export function weekDays() {
  const w = viewWeek();
  return Array.from({ length: 7 }, (_, c) => {
    const d = dateAdd(w, c), ms = wallToUtc(S.tz, d.y, d.m, d.d, 720);
    return { short: DAY_SHORT[dateDow(d)], date: `${d.m}/${d.d}`, ms, d };
  });
}

/** One line on whether these people make a party: { ok, text }. */
export function partyLine(people, size = settings().size) {
  const st = settings();
  if (!size || size > 8) {
    const need = size || st.min || 4;
    return people.length >= need ? { ok: true, text: `${people.length} people, enough to go` } : { ok: false, text: `${need - people.length} more needed` };
  }
  const fit = fitParty(people, size);
  if (fit.ok) return { ok: true, text: `${PARTY[size].name.split(' (')[0]} fits`, fit };
  return { ok: false, text: `Missing ${missingText(fit.missing)}`, fit };
}

export const empty = (ico, title, text, action) => h('div.empty', icon(ico, 'big'), h('h3', title), text ? h('p', text) : null, action || null);

export function field(label, control, hint) {
  return h('label.field', h('span.field-label', label), control, hint ? h('span.field-hint', hint) : null);
}
export function seg(options, value, onpick, cls = '') {
  return h('div.seg' + (cls ? '.' + cls : ''), { role: 'group' }, options.map(([v, label, title]) =>
    h('button' + (v === value ? '.on' : ''), { type: 'button', onclick: () => onpick(v), title: title || null, 'aria-pressed': String(v === value) }, label)));
}
