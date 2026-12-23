// Time zone arithmetic on top of Intl. All instants are UTC milliseconds; a "wall" time is what a clock shows in a zone.

const fmtCache = new Map();
function partsFmt(zone) {
  let f = fmtCache.get(zone);
  if (!f) {
    f = new Intl.DateTimeFormat('en-US', {
      timeZone: zone, hourCycle: 'h23', weekday: 'short',
      year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit',
    });
    fmtCache.set(zone, f);
  }
  return f;
}
const DOW = { Sun: 0, Mon: 1, Tue: 2, Wed: 3, Thu: 4, Fri: 5, Sat: 6 };

/** What the clock shows in `zone` at instant `ms`. */
export function parts(ms, zone) {
  const o = {};
  for (const p of partsFmt(zone).formatToParts(ms)) o[p.type] = p.value;
  return { y: +o.year, m: +o.month, d: +o.day, h: +o.hour % 24, mi: +o.minute, s: +o.second, dow: DOW[o.weekday] };
}
/** Minutes the zone is ahead of UTC at that instant (New York in winter: -300). */
export function offsetMin(ms, zone) {
  const p = parts(ms, zone);
  return Math.round((Date.UTC(p.y, p.m - 1, p.d, p.h, p.mi, p.s) - Math.floor(ms / 1000) * 1000) / 60000);
}
/** The instant at which the clock in `zone` shows this wall time. Minutes may run past a day; they carry over. */
export function wallToUtc(zone, y, m, d, minutes = 0) {
  const guess = Date.UTC(y, m - 1, d, 0, minutes);
  const o1 = offsetMin(guess, zone);
  let t = guess - o1 * 60000;
  const o2 = offsetMin(t, zone);
  if (o2 !== o1) t = guess - o2 * 60000;
  return t;
}
export function validZone(zone) {
  try { new Intl.DateTimeFormat('en-US', { timeZone: zone }); return true; } catch { return false; }
}
export const deviceZone = () => { try { return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'; } catch { return 'UTC'; } };
export function allZones() {
  try { return Intl.supportedValuesOf('timeZone'); } catch { return []; }
}

// ---- calendar dates as {y, m, d} ----
export const dateAdd = (dt, days) => { const x = new Date(Date.UTC(dt.y, dt.m - 1, dt.d + days)); return { y: x.getUTCFullYear(), m: x.getUTCMonth() + 1, d: x.getUTCDate() }; };
export const dateKey = (dt) => `${dt.y}-${String(dt.m).padStart(2, '0')}-${String(dt.d).padStart(2, '0')}`;
export const keyDate = (k) => { const [y, m, d] = k.split('-').map(Number); return { y, m, d }; };
export const dateDow = (dt) => new Date(Date.UTC(dt.y, dt.m - 1, dt.d)).getUTCDay();

// ---- formatting ----
const lf = new Map();
function fmt(zone, opts) {
  const k = zone + JSON.stringify(opts);
  let f = lf.get(k);
  if (!f) { f = new Intl.DateTimeFormat('en-US', { timeZone: zone, ...opts }); lf.set(k, f); }
  return f;
}
export function fmtTime(ms, zone, h24) {
  const s = fmt(zone, h24 ? { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' } : { hour: 'numeric', minute: '2-digit', hour12: true }).format(ms);
  return h24 ? s : s.replace(':00', '').replace(' ', ' ');
}
export const fmtDay = (ms, zone) => fmt(zone, { weekday: 'short', month: 'short', day: 'numeric' }).format(ms);
export const fmtDayLong = (ms, zone) => fmt(zone, { weekday: 'long', month: 'long', day: 'numeric' }).format(ms);
export const fmtWeekday = (ms, zone) => fmt(zone, { weekday: 'long' }).format(ms);
export const fmtMonthDay = (ms, zone) => fmt(zone, { month: 'short', day: 'numeric' }).format(ms);
/** "EST", "PDT", "GMT+9": the zone's short name at that instant. */
export function zoneAbbr(ms, zone) {
  const p = fmt(zone, { timeZoneName: 'short', hour: 'numeric' }).formatToParts(ms).find((x) => x.type === 'timeZoneName');
  return p ? p.value : zone;
}
export function zoneOffsetLabel(ms, zone) {
  const o = offsetMin(ms, zone), a = Math.abs(o);
  return `UTC${o < 0 ? '−' : '+'}${Math.floor(a / 60)}${a % 60 ? ':' + String(a % 60).padStart(2, '0') : ''}`;
}
export function fmtRange(start, end, zone, h24) {
  return `${fmtTime(start, zone, h24)}–${fmtTime(end, zone, h24)}`;
}
/** "in 3 h 12 m", "in 2 days", "now", "3 h ago". */
export function fmtUntil(ms, now = Date.now()) {
  let d = ms - now;
  const past = d < 0;
  d = Math.abs(d);
  const min = Math.round(d / 60000);
  let s;
  if (min < 1) return 'now';
  if (min < 60) s = `${min} min`;
  else if (min < 48 * 60) s = `${Math.floor(min / 60)} h ${min % 60 ? (min % 60) + ' m' : ''}`.trim();
  else s = `${Math.round(min / 1440)} days`;
  return past ? `${s} ago` : `in ${s}`;
}
export function countdownParts(ms, now = Date.now()) {
  const d = Math.max(0, ms - now);
  return { d: Math.floor(d / 86400000), h: Math.floor(d / 3600000) % 24, m: Math.floor(d / 60000) % 60, s: Math.floor(d / 1000) % 60 };
}

// ---- the game's resets (fixed in UTC) ----
export function nextWeeklyReset(now = Date.now()) {            // Tuesday 08:00 UTC
  const d = new Date(now);
  let t = Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate(), 8);
  t += ((2 - d.getUTCDay() + 7) % 7) * 86400000;
  return t <= now ? t + 7 * 86400000 : t;
}
export function nextDailyReset(now = Date.now()) {             // 15:00 UTC
  const d = new Date(now);
  const t = Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate(), 15);
  return t <= now ? t + 86400000 : t;
}
