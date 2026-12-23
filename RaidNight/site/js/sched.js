// The scheduling maths: the week grid, whose hours apply when, where people overlap, and whether a party fits.
//
// The grid a person looks at has 7 day columns x 48 half-hour rows. A column is a "raid day": it runs from 6 AM to
// 6 AM, so a Tuesday raid that ends at 1 AM stays in Tuesday's column. Display slot = column * 48 + row.
//
// A member stores two things:
//   avail  their usual week, 336 characters ('0' no, '1' yes, '2' if needed), indexed weekday * 48 + half-hour of
//          the clock in THEIR OWN time zone, so it follows them through daylight-time changes;
//   weeks  hours painted for one particular week only: { <UTC week number>: 336 characters in UTC half-hours }.
// For any instant, a particular week's entry wins over the usual week.

import { parts, wallToUtc, dateAdd, dateKey, dateDow } from './tz.js';
import { PARTY, jobRole } from './data.js';

export const ROWS = 48, COLS = 7, N = ROWS * COLS, HALF = 30 * 60000, DAY_START = 360;
const WEEK = 7 * 86400000, EPOCH = 4 * 86400000;        // 1970-01-05, a Monday

export const utcWeek = (t) => Math.floor((t - EPOCH) / WEEK);
export const utcWeekStart = (k) => k * WEEK + EPOCH;
const utcSlot = (t) => Math.floor((t - utcWeekStart(utcWeek(t))) / HALF);

/** The date the viewed week starts on: the latest `weekStart` weekday that is not after today's raid day (7 = today itself). */
export function weekOf(ms, zone, weekStart) {
  const p = parts(ms - DAY_START * 60000, zone);
  const today = { y: p.y, m: p.m, d: p.d };
  if (weekStart > 6) return today;                       // rolling: the next 7 days
  return dateAdd(today, -((dateDow(today) - weekStart + 7) % 7));
}
const slotCache = new Map();
/** The UTC instant each of the 336 display slots starts at, for the week beginning on `week` in `zone`. */
export function weekSlots(week, zone) {
  const key = dateKey(week) + zone;
  let a = slotCache.get(key);
  if (!a) {
    a = new Float64Array(N);
    for (let c = 0; c < COLS; c++) for (let r = 0; r < ROWS; r++) a[c * ROWS + r] = wallToUtc(zone, week.y, week.m, week.d + c, DAY_START + r * 30);
    if (slotCache.size > 40) slotCache.clear();
    slotCache.set(key, a);
  }
  return a;
}
const mapCache = new Map();
/** For each instant: where it falls in a zone's usual week, and the calendar date there. */
function zoneMap(zone, slots, key) {
  const k = key + '>' + zone;
  let m = mapCache.get(k);
  if (!m) {
    m = { idx: new Int16Array(slots.length), date: new Array(slots.length) };
    for (let i = 0; i < slots.length; i++) {
      const p = parts(slots[i], zone);
      m.idx[i] = p.dow * 48 + p.h * 2 + (p.mi >= 30 ? 1 : 0);
      m.date[i] = dateKey(p);
    }
    if (mapCache.size > 200) mapCache.clear();
    mapCache.set(k, m);
  }
  return m;
}
const isAway = (member, date) => (member.data.away || []).some((a) => a.from <= date && date <= a.to);

/** One member's answer for each display slot of the viewed week: 0 no, 1 yes, 2 if needed. */
export function memberWeek(member, week, zone) {
  const slots = weekSlots(week, zone);
  const map = zoneMap(member.data.tz || 'America/New_York', slots, dateKey(week) + zone);
  const out = new Uint8Array(N);
  const usual = member.avail && member.avail.length === N ? member.avail : null;
  for (let i = 0; i < N; i++) {
    if (isAway(member, map.date[i])) continue;
    const one = member.weeks && member.weeks[utcWeek(slots[i])];
    const ch = one ? one.charCodeAt(utcSlot(slots[i])) : usual ? usual.charCodeAt(map.idx[i]) : 48;
    out[i] = ch - 48;
  }
  return out;
}
/** The usual week only, shown on the viewed week's grid (for the "every week" editor). */
export function memberUsual(member, week, zone) {
  const slots = weekSlots(week, zone);
  const map = zoneMap(member.data.tz || 'America/New_York', slots, dateKey(week) + zone);
  const out = new Uint8Array(N);
  if (member.avail && member.avail.length === N) for (let i = 0; i < N; i++) out[i] = member.avail.charCodeAt(map.idx[i]) - 48;
  return out;
}
export const hasHours = (m) => (m.avail && /[12]/.test(m.avail)) || Object.values(m.weeks || {}).some((w) => /[12]/.test(w));
export const weekIsCustom = (member, week, zone) => {
  const s = weekSlots(week, zone);
  return !!(member.weeks && (member.weeks[utcWeek(s[0])] || member.weeks[utcWeek(s[N - 1])]));
};

/** Write display-slot values into the usual week. Returns the new `avail` string. */
export function paintUsual(member, week, zone, values) {
  const slots = weekSlots(week, zone);
  const map = zoneMap(member.data.tz || 'America/New_York', slots, dateKey(week) + zone);
  const a = (member.avail && member.avail.length === N ? member.avail : '0'.repeat(N)).split('');
  for (let i = 0; i < N; i++) a[map.idx[i]] = String(values[i]);
  return a.join('');
}
/** Write display-slot values for this week only. Returns the changed `weeks` entries. */
export function paintWeek(member, week, zone, values) {
  const slots = weekSlots(week, zone);
  const tz = member.data.tz || 'America/New_York';
  const out = {};
  for (let i = 0; i < N; i++) {
    const k = utcWeek(slots[i]);
    if (!out[k]) {
      // Start from what already applies in that UTC week: its own entry, or the usual week laid onto it.
      const have = member.weeks && member.weeks[k];
      if (have) out[k] = have.split('');
      else {
        const usual = member.avail && member.avail.length === N ? member.avail : null;
        out[k] = new Array(N);
        const base = utcWeekStart(k);
        for (let s = 0; s < N; s++) {
          if (!usual) { out[k][s] = '0'; continue; }
          const p = parts(base + s * HALF, tz);
          out[k][s] = usual[p.dow * 48 + p.h * 2 + (p.mi >= 30 ? 1 : 0)];
        }
      }
    }
    out[k][utcSlot(slots[i])] = String(values[i]);
  }
  for (const k of Object.keys(out)) out[k] = out[k].join('');
  return out;
}
/** The UTC weeks a display week touches (to clear "this week only" hours). */
export const weekKeys = (week, zone) => { const s = weekSlots(week, zone); return [...new Set([utcWeek(s[0]), utcWeek(s[N - 1])])]; };

// ---------- overlap ----------
/** rows[i] = each member's value in slot i; yes[i], maybe[i] = head counts. */
export function overlap(members, week, zone) {
  const per = members.map((m) => memberWeek(m, week, zone));
  const yes = new Uint8Array(N), maybe = new Uint8Array(N);
  for (const w of per) for (let i = 0; i < N; i++) { if (w[i] === 1) yes[i]++; else if (w[i] === 2) maybe[i]++; }
  return { per, yes, maybe, slots: weekSlots(week, zone) };
}

const roleSet = (m) => new Set((m.data.jobs || []).map(jobRole).filter(Boolean));
/**
 * Can these people fill the party? Each role seat goes to someone who plays that role (anyone with no jobs listed
 * can fill any seat). Returns how many seats were filled and what is still missing.
 */
export function fitParty(people, size) {
  const need = (PARTY[size] || PARTY[8]).need;
  const seats = [];
  for (const [role, n] of Object.entries(need)) for (let i = 0; i < n; i++) seats.push(role);
  const roles = people.map(roleSet);
  const owner = new Array(people.length).fill(-1);
  const tryy = (s, seen) => {
    for (let p = 0; p < people.length; p++) {
      if (seen[p] || !(roles[p].size === 0 || roles[p].has(seats[s]))) continue;
      seen[p] = true;
      if (owner[p] < 0 || tryy(owner[p], seen)) { owner[p] = s; return true; }
    }
    return false;
  };
  let filled = 0;
  const missing = { tank: 0, healer: 0, dps: 0 };
  for (let s = 0; s < seats.length; s++) { if (tryy(s, new Array(people.length).fill(false))) filled++; else missing[seats[s]]++; }
  const seatOf = {};
  owner.forEach((s, p) => { if (s >= 0) seatOf[people[p].id] = seats[s]; });
  return { filled, total: seats.length, ok: filled === seats.length, missing, seatOf };
}
export function missingText(missing) {
  const bits = [];
  if (missing.tank) bits.push(`${missing.tank} tank${missing.tank > 1 ? 's' : ''}`);
  if (missing.healer) bits.push(`${missing.healer} healer${missing.healer > 1 ? 's' : ''}`);
  if (missing.dps) bits.push(`${missing.dps} DPS`);
  return bits.join(', ');
}

/**
 * The windows of `dur` minutes this week where the most people overlap, best first.
 * opts: { size, min, from (do not suggest before this instant), limit }
 */
export function bestWindows(members, ov, dur, opts = {}) {
  const L = Math.max(1, Math.round(dur / 30));
  const size = opts.size || 0, want = size || opts.min || 4;
  const all = [];
  for (let s = 0; s + L <= N; s++) {
    if (opts.from && ov.slots[s] < opts.from) continue;
    // The run must be continuous on the clock (a daylight-time change can leave a gap).
    if (Math.abs(ov.slots[s + L - 1] - ov.slots[s] - (L - 1) * HALF) > HALF) continue;
    const sure = [], soft = [];
    for (let p = 0; p < members.length; p++) {
      let any2 = false, ok = true;
      const w = ov.per[p];
      for (let i = s; i < s + L; i++) { if (w[i] === 0) { ok = false; break; } if (w[i] === 2) any2 = true; }
      if (ok) (any2 ? soft : sure).push(members[p]);
    }
    const n = sure.length + soft.length;
    if (n < 2) continue;
    const fit = size && size <= 8 ? fitParty([...sure, ...soft], size) : null;
    // Score: sure answers count fully, "if needed" a little less; a party that fits its roles beats one that does not.
    let score = sure.length + soft.length * 0.6;
    if (fit) score += fit.filled * 0.5 + (fit.ok ? 3 : 0);
    if (n >= want) score += 2;
    all.push({ start: s, len: L, t0: ov.slots[s], t1: ov.slots[s] + L * HALF, sure, soft, n, fit, score, enough: n >= want && (!fit || fit.ok) });
  }
  all.sort((a, b) => b.score - a.score || a.t0 - b.t0);
  // Keep the best of each cluster: skip a window that mostly overlaps one already chosen.
  const out = [];
  for (const w of all) {
    if (out.some((o) => Math.min(o.start + o.len, w.start + w.len) - Math.max(o.start, w.start) > L / 3)) continue;
    out.push(w);
    if (out.length >= (opts.limit || 6)) break;
  }
  return out;
}

// ---------- calendar hand-offs ----------
const icsEsc = (s) => String(s || '').replace(/\\/g, '\\\\').replace(/\n/g, '\\n').replace(/([,;])/g, '\\$1');
const stamp = (ms) => new Date(ms).toISOString().replace(/[-:]/g, '').replace(/\.\d{3}/, '');
export function icsFor(group, sessions) {
  const lines = ['BEGIN:VCALENDAR', 'VERSION:2.0', 'PRODID:-//Raid Night//EN', 'CALSCALE:GREGORIAN'];
  for (const s of sessions) {
    lines.push('BEGIN:VEVENT', `UID:${s.id}@raid-night`, `DTSTAMP:${stamp(Date.now())}`, `DTSTART:${stamp(s.start)}`, `DTEND:${stamp(s.start + s.dur * 60000)}`,
      `SUMMARY:${icsEsc(`${group.name}: ${s.data.title}${s.data.want ? ' (' + s.data.want + ')' : ''}`)}`, `DESCRIPTION:${icsEsc(s.data.notes)}`,
      'BEGIN:VALARM', 'ACTION:DISPLAY', 'DESCRIPTION:Raid in 30 minutes', 'TRIGGER:-PT30M', 'END:VALARM', 'END:VEVENT');
  }
  lines.push('END:VCALENDAR');
  return lines.join('\r\n');
}
export function googleCalUrl(group, s) {
  const q = new URLSearchParams({
    action: 'TEMPLATE', text: `${group.name}: ${s.data.title}`,
    dates: `${stamp(s.start)}/${stamp(s.start + s.dur * 60000)}`, details: s.data.notes || '',
  });
  return 'https://calendar.google.com/calendar/render?' + q;
}
