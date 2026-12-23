// What the page knows right now, and how it talks to the server.

import { store, toast } from './util.js';
import { validZone, deviceZone } from './tz.js';
import { themeById, FLAGS } from './data.js';
import { weekOf, hasHours } from './sched.js';
import { dateAdd } from './tz.js';

export const TABS = [
  ['together', 'Together', 'spark'],
  ['hours', 'My hours', 'grid'],
  ['nights', 'Raid nights', 'calendar'],
  ['roster', 'Roster', 'users'],
  ['board', 'Board', 'flag'],
  ['settings', 'Settings', 'cog'],
];

const savedTz = store.get('tz', null);
export const S = {
  route: { page: 'home', id: null, tab: 'together' },
  tz: savedTz && validZone(savedTz) ? savedTz : 'America/New_York',   // times are shown in Eastern until someone picks
  tzChosen: !!savedTz,
  h24: store.get('h24', false),
  theme: store.get('theme', null),       // the visitor's own pick; null = use the group's theme
  flag: store.get('flag', null),
  fx: store.get('fx', true),
  stageMine: store.get('stageMine', true),   // with a linked character: show it on the stage instead of the theme's figure
  ids: store.get('ids', {}),             // group id -> { member, token, admin, name }
  g: null,                               // the open group, as the server last sent it
  loading: false, error: null,
  weekOffset: 0,
  paint: { mode: 'week', brush: 1 },       // short-term by default: hours for the days shown, not a standing schedule
  rows: store.get('rows', 'eve'),
  want: '', coreOnly: false,
  pickDay: null, pickWin: 0,
  now: Date.now(),
};

let renderFn = () => {}, softFn = () => {};
export const setRender = (fn, soft) => { renderFn = fn; softFn = soft || fn; };
export const render = () => renderFn();
/** Redraw after a background update; waits if the visitor is typing or painting. */
export const renderSoft = () => softFn();

// ---- who am I in this group ----
export const ident = (gid = S.route.id) => S.ids[gid] || {};
export function saveIdent(gid, patch) {
  S.ids[gid] = { ...S.ids[gid], ...patch };
  store.set('ids', S.ids);
}
export function forgetGroup(gid) { delete S.ids[gid]; store.set('ids', S.ids); }
export const me = () => (S.g && S.g.you.member ? S.g.members.find((m) => m.id === S.g.you.member) : null) || null;
export const isAdmin = () => !!(S.g && S.g.you.admin);
export const memberById = (id) => (S.g ? S.g.members.find((m) => m.id === id) : null);

// ---- server ----
export async function api(path, opts = {}) {
  const id = ident(opts.gid);
  const headers = { ...(opts.body ? { 'content-type': 'application/json' } : {}) };
  if (id.admin) headers['x-admin-key'] = id.admin;
  if (id.token) headers['x-member-token'] = id.token;
  let r;
  try {
    r = await fetch('/api' + path, { method: opts.method || (opts.body ? 'POST' : 'GET'), headers, body: opts.body ? JSON.stringify(opts.body) : undefined });
  } catch {
    throw new Error('Could not reach the server. Check your connection.');
  }
  const data = await r.json().catch(() => ({}));
  if (!r.ok) { const e = new Error(data.error || `The server said no (${r.status}).`); e.status = r.status; throw e; }
  return data;
}
/** Run a change, show a message if it fails, and return whether it worked. */
export async function act(fn, okMsg) {
  try { const v = await fn(); if (okMsg) toast(okMsg, 'good'); return v === undefined ? true : v; }
  catch (e) { toast(e.message, 'bad'); return false; }
}

export function takeState(st) {
  if (st.unchanged) { if (S.g) S.g.now = st.now; return false; }
  S.g = st;
  S.skew = st.now - Date.now();
  const id = ident(st.group.id);
  // The server no longer knows this member (removed by the admin): forget the stale token.
  if (id.token && !st.you.member) saveIdent(st.group.id, { token: null, member: null });
  saveIdent(st.group.id, { name: st.group.name, seen: Date.now() });
  return true;
}
export async function loadGroup(gid, quiet) {
  if (!quiet) { S.loading = true; S.error = null; render(); }
  try {
    // Ask "anything new since rev N?" only while we are the same person as last time; a new key needs the full answer.
    const same = quiet && S.g && S.g.group.id === gid && S.sig === sig(gid);
    const st = await api(`/g/${gid}${same ? `?rev=${S.g.group.rev}` : ''}`, { gid });
    if (S.route.id !== gid) return;
    const changed = takeState(st);
    S.sig = sig(gid);
    S.loading = false;
    if (!quiet) render(); else if (changed) renderSoft();
  } catch (e) {
    if (S.route.id !== gid) return;
    S.loading = false;
    if (!quiet) { S.error = e.message; S.g = null; if (e.status === 404) forgetGroup(gid); render(); }
  }
}
export const refresh = () => loadGroup(S.route.id, true);
const sig = (gid) => { const i = ident(gid); return `${i.token || ''}|${i.admin || ''}`; };

// ---- look and time ----
export const themeId = () => S.theme || (S.g && S.route.page === 'group' ? S.g.group.data.theme : null) || 'ff14';
export const theme = () => themeById(themeId());
export const flagId = () => { const f = S.flag || (S.g && S.route.page === 'group' ? S.g.group.data.flag : null) || 'rainbow'; return FLAGS[f] ? f : 'rainbow'; };
export function setTz(tz) { S.tz = tz; S.tzChosen = true; store.set('tz', tz); render(); }
export const deviceDiffers = () => { const d = deviceZone(); return validZone(d) && d !== S.tz ? d : null; };

// ---- the week being looked at ----
export const settings = () => (S.g ? S.g.group.data : { weekStart: 7, size: 8, dur: 180, min: 4 });
export function viewWeek() {
  return dateAdd(weekOf(S.now, S.tz, settings().weekStart), S.weekOffset * 7);
}
/** The people the overlap is worked out for: optional filters on "core only" and on who wants a given thing. */
export function pool() {
  if (!S.g) return [];
  let list = S.g.members.filter(hasHours);
  if (S.coreOnly) list = list.filter((m) => !m.data.sub);
  const want = S.want && (S.g.group.board.wants || []).find((w) => w.id === S.want);
  if (want && want.who.length) list = list.filter((m) => want.who.includes(m.id));
  return list;
}
