// Raid Night: the API behind the site (Cloudflare Worker + D1). Static files come from ./site.
//
// A "group" is a link friends share. Anyone with the link can add themselves, paint the hours they want to raid
// and RSVP. The person who made the group holds an admin key; each member holds a token for their own entry.
// Nothing here is an account system: it is meant for groups of friends.

const THEMES = ['ff14', 'limbus', 'ff7', 'sailor', 'stardew', 'smt', 'otgw', 'girly', 'death', 'pride'];
const JOBS = ['PLD', 'WAR', 'DRK', 'GNB', 'WHM', 'AST', 'SCH', 'SGE', 'MNK', 'DRG', 'NIN', 'SAM', 'RPR', 'VPR', 'BRD', 'MCH', 'DNC', 'BLM', 'SMN', 'RDM', 'PCT'];
const JOB_NAMES = {
  paladin: 'PLD', gladiator: 'PLD', warrior: 'WAR', marauder: 'WAR', 'dark knight': 'DRK', gunbreaker: 'GNB',
  'white mage': 'WHM', conjurer: 'WHM', astrologian: 'AST', scholar: 'SCH', sage: 'SGE',
  monk: 'MNK', pugilist: 'MNK', dragoon: 'DRG', lancer: 'DRG', ninja: 'NIN', rogue: 'NIN', samurai: 'SAM', reaper: 'RPR', viper: 'VPR',
  bard: 'BRD', archer: 'BRD', machinist: 'MCH', dancer: 'DNC',
  'black mage': 'BLM', thaumaturge: 'BLM', summoner: 'SMN', arcanist: 'SMN', 'red mage': 'RDM', pictomancer: 'PCT',
};
const REGION_BY_DC = {
  Aether: 'NA', Crystal: 'NA', Dynamis: 'NA', Primal: 'NA', Chaos: 'EU', Light: 'EU', Materia: 'OC',
  Elemental: 'JP', Gaia: 'JP', Mana: 'JP', Meteor: 'JP',
};
const RSVP = ['in', 'late', 'maybe', 'out'];
const MAX_MEMBERS = 40, MAX_SESSIONS = 300, MAX_BODY = 64 * 1024;
const DAY = 86400000;

class HttpError extends Error {
  constructor(status, message) { super(message); this.status = status; }
}
const bad = (msg, status = 400) => { throw new HttpError(status, msg); };
const json = (data, status = 200, extra) =>
  new Response(JSON.stringify(data), { status, headers: { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store', ...extra } });

// ---------- small helpers ----------
const ALPHA = 'abcdefghjkmnpqrstuvwxyz23456789';
function rid(n) {
  const b = crypto.getRandomValues(new Uint8Array(n));
  let s = '';
  for (let i = 0; i < n; i++) s += ALPHA[b[i] % ALPHA.length];
  return s;
}
async function sha(text) {
  const d = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text));
  return [...new Uint8Array(d)].map((x) => x.toString(16).padStart(2, '0')).join('');
}
const str = (v, max) => (typeof v === 'string' ? v.replace(/[\u0000-\u001f\u007f]/g, ' ').trim().slice(0, max) : '');
const text = (v, max) => (typeof v === 'string' ? v.replace(/[\u0000-\u0008\u000b-\u001f\u007f]/g, '').trim().slice(0, max) : '');
const int = (v, lo, hi, d) => { const n = Math.round(Number(v)); return Number.isFinite(n) ? Math.min(hi, Math.max(lo, n)) : d; };
const isDate = (s) => typeof s === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(s);
const isSlots = (s) => typeof s === 'string' && /^[012]{336}$/.test(s);
function tzOk(tz) {
  if (typeof tz !== 'string' || tz.length > 64) return false;
  try { new Intl.DateTimeFormat('en-US', { timeZone: tz }); return true; } catch { return false; }
}
const httpUrl = (u) => { try { const x = new URL(u); return x.protocol === 'https:' || x.protocol === 'http:' ? x.href.slice(0, 400) : ''; } catch { return ''; } };
const lodestoneImg = (u) => (typeof u === 'string' && /^https:\/\/img2?\.finalfantasyxiv\.com\/[\w\-./?=&%]+$/.test(u) ? u.slice(0, 300) : '');
const parse = (s, d) => { try { return JSON.parse(s); } catch { return d; } };

async function body(req) {
  const raw = await req.text();
  if (raw.length > MAX_BODY) bad('That is too much data for one request.', 413);
  const v = parse(raw, null);
  if (!v || typeof v !== 'object') bad('The request was not understood.');
  return v;
}

// ---------- what a group, member and session may hold ----------
function cleanSettings(d = {}, prev = {}) {
  const p = { ...prev, ...d };
  return {
    tz: tzOk(p.tz) ? p.tz : 'America/New_York',
    size: [0, 4, 8, 24].includes(Number(p.size)) ? Number(p.size) : 8,   // 0 = any number, no roles needed
    min: int(p.min, 2, 24, 4),                                             // people needed when size is 0
    dur: int(p.dur, 30, 480, 180),
    weekStart: int(p.weekStart, 0, 7, 7),          // 0-6 = a weekday, 7 = always start at today
    theme: THEMES.includes(p.theme) ? p.theme : 'ff14',
    fig: /^[a-z0-9-]{1,40}$/.test(p.fig || '') ? p.fig : '',
    flag: /^[a-z]{1,16}$/.test(p.flag || '') ? p.flag : 'rainbow',
    tier: str(p.tier, 60),
    openSched: p.openSched !== false,
    locked: !!p.locked,
  };
}
const isId = (v, lo, hi) => typeof v === 'string' && v.length >= lo && v.length <= hi && /^[a-z0-9]+$/.test(v);
/** A short id made from a name: the same name always gives the same id. */
function nameId(name) {
  let hsh = 2166136261;
  for (const ch of String(name).toLowerCase()) hsh = Math.imul(hsh ^ ch.codePointAt(0), 16777619) >>> 0;
  return 'i' + hsh.toString(36).padStart(7, '0');
}
/** Give every idea an id (ideas saved before 2026-11-29 had none) and make sure no two share one. */
function withIds(wants) {
  const seen = new Set();
  return wants.map((w) => {
    let id = isId(w.id, 4, 12) ? w.id : nameId(w.name);
    for (let n = 2; seen.has(id); n++) id = nameId(w.name + '#' + n);
    seen.add(id);
    return { ...w, id };
  });
}
function cleanBoard(d = {}, prev = {}) {
  const p = { ...prev, ...d };
  const wants = withIds((Array.isArray(p.wants) ? p.wants : []).slice(0, 30).map((w) => ({
    id: w && w.id,
    name: str(w && w.name, 60),
    status: int(w && w.status, 0, 2, 0),            // 0 not started, 1 progging, 2 cleared
    prog: str(w && w.prog, 80),
    pulls: int(w && w.pulls, 0, 99999, 0),
    best: int(w && w.best, 0, 100, 100),            // lowest boss HP % seen
    size: w && [0, 4, 8, 24].includes(Number(w.size)) && w.size !== null && w.size !== '' ? Number(w.size) : null,   // null = the group's party size
    at: int(w && w.at, 0, 4102444800000, 0), by: isId(w && w.by, 6, 16) ? w.by : '',
    who: [...new Set((Array.isArray(w && w.who) ? w.who : []).filter((x) => isId(x, 6, 16)))].slice(0, MAX_MEMBERS),
  })).filter((w) => w.name));
  const links = (Array.isArray(p.links) ? p.links : []).slice(0, 20)
    .map((l) => ({ label: str(l && l.label, 40), url: httpUrl(l && l.url) })).filter((l) => l.url);
  return { motd: text(p.motd, 600), goals: text(p.goals, 600), wants, links };
}
function cleanMember(d = {}, prev = {}) {
  const p = { ...prev, ...d };
  const c = p.char && typeof p.char === 'object' ? p.char : null;
  const char = c && str(c.name, 40) ? {
    name: str(c.name, 40), world: str(c.world, 20).replace(/[^A-Za-z]/g, ''), dc: str(c.dc, 20).replace(/[^A-Za-z]/g, ''),
    id: /^\d{1,12}$/.test(String(c.id || '')) ? String(c.id) : '',
    avatar: lodestoneImg(c.avatar), portrait: lodestoneImg(c.portrait),
  } : null;
  return {
    tz: tzOk(p.tz) ? p.tz : 'America/New_York',
    jobs: [...new Set((Array.isArray(p.jobs) ? p.jobs : []).filter((j) => JOBS.includes(j)))].slice(0, 12),
    sub: !!p.sub,
    char,
    fig: /^[a-z0-9-]{1,40}$/.test(p.fig || '') ? p.fig : '',
    hue: int(p.hue, 0, 359, 210),
    away: (Array.isArray(p.away) ? p.away : []).slice(0, 12)
      .filter((a) => a && isDate(a.from) && isDate(a.to) && a.from <= a.to)
      .map((a) => ({ from: a.from, to: a.to, note: str(a.note, 60) })),
    note: str(p.note, 140),
    logs: !!p.logs, tome: !!p.tome,
    // A Glamourer design as copied from the plugin (base64). tools/characters.py reads it to build the 3D character.
    design: typeof p.design === 'string' && /^[A-Za-z0-9+/=_-]{40,16000}$/.test(p.design.trim()) ? p.design.trim() : '',
    stats: prev.stats || null,      // only the server writes this (see refreshStats)
  };
}
function cleanWeeks(w, prev = {}) {
  // Hours painted for one particular week: { "<UTC week number>": "<336 slots>" }. Old weeks are dropped.
  const now = Math.floor((Date.now() - 4 * DAY) / (7 * DAY));
  const out = {};
  for (const [k, v] of Object.entries({ ...prev, ...(w && typeof w === 'object' ? w : {}) })) {
    const n = Number(k);
    if (Number.isInteger(n) && n >= now - 1 && n <= now + 12 && isSlots(v)) out[n] = v;
  }
  return out;
}
const cleanSession = (d = {}, prev = {}) => {
  const p = { ...prev, ...d };
  return { title: str(p.title, 80) || 'Raid night', want: str(p.want, 60), notes: text(p.notes, 400), by: str(p.by, 16) };
};

// ---------- database ----------
const SCHEMA = [
  `CREATE TABLE IF NOT EXISTS groups (id TEXT PRIMARY KEY, admin_hash TEXT NOT NULL, name TEXT NOT NULL, data TEXT NOT NULL,
     board TEXT NOT NULL, private TEXT NOT NULL DEFAULT '{}', rev INTEGER NOT NULL DEFAULT 1, created INTEGER NOT NULL, updated INTEGER NOT NULL)`,
  `CREATE TABLE IF NOT EXISTS members (id TEXT PRIMARY KEY, group_id TEXT NOT NULL, token TEXT NOT NULL, pin_hash TEXT NOT NULL DEFAULT '',
     name TEXT NOT NULL, data TEXT NOT NULL, avail TEXT NOT NULL DEFAULT '', weeks TEXT NOT NULL DEFAULT '{}', created INTEGER NOT NULL, updated INTEGER NOT NULL)`,
  `CREATE INDEX IF NOT EXISTS members_group ON members(group_id)`,
  `CREATE TABLE IF NOT EXISTS sessions (id TEXT PRIMARY KEY, group_id TEXT NOT NULL, start INTEGER NOT NULL, dur INTEGER NOT NULL,
     data TEXT NOT NULL, created INTEGER NOT NULL)`,
  `CREATE INDEX IF NOT EXISTS sessions_group ON sessions(group_id, start)`,
  `CREATE TABLE IF NOT EXISTS rsvps (session_id TEXT NOT NULL, member_id TEXT NOT NULL, group_id TEXT NOT NULL, status TEXT NOT NULL,
     note TEXT NOT NULL DEFAULT '', updated INTEGER NOT NULL, PRIMARY KEY (session_id, member_id))`,
  `CREATE INDEX IF NOT EXISTS rsvps_group ON rsvps(group_id)`,
  `CREATE TABLE IF NOT EXISTS lookups (key TEXT PRIMARY KEY, data TEXT NOT NULL, fetched INTEGER NOT NULL)`,
  `CREATE TABLE IF NOT EXISTS limits (key TEXT PRIMARY KEY, n INTEGER NOT NULL)`,
];
let schemaReady = null;
function ready(env) {
  if (!schemaReady) schemaReady = env.DB.batch(SCHEMA.map((s) => env.DB.prepare(s))).catch((e) => { schemaReady = null; throw e; });
  return schemaReady;
}
const bump = (env, gid) => env.DB.prepare('UPDATE groups SET rev = rev + 1, updated = ? WHERE id = ?').bind(Date.now(), gid);

async function limit(env, req, what, max) {
  const ip = req.headers.get('cf-connecting-ip') || 'local';
  const key = `${what}:${(await sha(ip)).slice(0, 16)}:${new Date().toISOString().slice(0, 10)}`;
  const r = await env.DB.prepare('INSERT INTO limits (key, n) VALUES (?, 1) ON CONFLICT(key) DO UPDATE SET n = n + 1 RETURNING n').bind(key).first();
  if (r && r.n > max) bad('Too many requests from this connection today. Try again tomorrow.', 429);
}

async function loadGroup(env, gid) {
  if (!/^[a-z0-9]{6,16}$/.test(gid)) bad('That group was not found.', 404);
  const g = await env.DB.prepare('SELECT * FROM groups WHERE id = ?').bind(gid).first();
  if (!g) bad('That group was not found. The link may be mistyped, or the group was deleted.', 404);
  return g;
}
async function who(env, req, g) {
  const key = req.headers.get('x-admin-key') || '';
  const token = req.headers.get('x-member-token') || '';
  const admin = !!key && (await sha(key)) === g.admin_hash;
  const member = token ? await env.DB.prepare('SELECT * FROM members WHERE group_id = ? AND token = ?').bind(g.id, token).first() : null;
  return { admin, member };
}
const pubMember = (m) => ({
  id: m.id, name: m.name, data: parse(m.data, {}), avail: m.avail, weeks: parse(m.weeks, {}), hasPin: !!m.pin_hash, created: m.created,
});
const readBoard = (text) => { const b = parse(text, {}); b.wants = withIds(Array.isArray(b.wants) ? b.wants : []); return b; };
const pubSession = (s) => ({ id: s.id, start: s.start, dur: s.dur, data: parse(s.data, {}) });

async function groupState(env, g, me) {
  const [ms, ss, rs] = await env.DB.batch([
    env.DB.prepare('SELECT * FROM members WHERE group_id = ? ORDER BY created').bind(g.id),
    env.DB.prepare('SELECT * FROM sessions WHERE group_id = ? AND start > ? ORDER BY start').bind(g.id, Date.now() - 120 * DAY),
    env.DB.prepare('SELECT session_id, member_id, status, note FROM rsvps WHERE group_id = ?').bind(g.id),
  ]);
  const priv = parse(g.private, {});
  return {
    group: { id: g.id, name: g.name, data: parse(g.data, {}), board: readBoard(g.board), rev: g.rev, created: g.created, hasWebhook: !!priv.webhook },
    members: ms.results.map(pubMember),
    sessions: ss.results.map(pubSession),
    rsvps: rs.results.map((r) => ({ s: r.session_id, m: r.member_id, status: r.status, note: r.note })),
    you: { admin: me.admin, member: me.member ? me.member.id : null },
    integrations: integrations(env),
    now: Date.now(),
  };
}
const integrations = (env) => ({ fflogs: !!(env.FFLOGS_CLIENT_ID && env.FFLOGS_CLIENT_SECRET), tomestone: !!env.TOMESTONE_TOKEN });

// ---------- routes ----------
async function api(req, env, ctx, url) {
  await ready(env);
  const seg = url.pathname.split('/').filter(Boolean).slice(1);       // after /api
  const m = req.method;

  if (seg[0] === 'config' && m === 'GET') return json({ integrations: integrations(env) });

  if (seg[0] === 'groups' && seg.length === 1 && m === 'POST') {
    await limit(env, req, 'create', 20);
    const b = await body(req);
    const name = str(b.name, 60) || bad('Give the group a name.');
    const id = rid(8), adminKey = rid(24), now = Date.now();
    const data = cleanSettings(b.data);
    const board = cleanBoard({ wants: (Array.isArray(b.wants) ? b.wants : []).map((n) => ({ name: n })) });
    const stmts = [env.DB.prepare('INSERT INTO groups (id, admin_hash, name, data, board, created, updated) VALUES (?,?,?,?,?,?,?)')
      .bind(id, await sha(adminKey), name, JSON.stringify(data), JSON.stringify(board), now, now)];
    let member = null;
    if (str(b.you, 40)) {
      member = { id: rid(10), token: rid(24) };
      stmts.push(env.DB.prepare('INSERT INTO members (id, group_id, token, name, data, avail, created, updated) VALUES (?,?,?,?,?,?,?,?)')
        .bind(member.id, id, member.token, str(b.you, 40), JSON.stringify(cleanMember({ tz: b.tz || data.tz, hue: b.hue })), '', now, now));
    }
    await env.DB.batch(stmts);
    return json({ id, adminKey, member }, 201);
  }

  if (seg[0] === 'portrait' && m === 'GET') return portrait(env, ctx, url);
  if (seg[0] === 'lookup') return lookup(req, env, url, seg);

  if (seg[0] !== 'g' || !seg[1]) bad('Not found.', 404);
  const g = await loadGroup(env, seg[1]);
  const me = await who(env, req, g);
  const rest = seg.slice(2);

  // --- the group itself ---
  if (rest.length === 0) {
    if (m === 'GET') {
      if (url.searchParams.get('rev') === String(g.rev)) return json({ unchanged: true, rev: g.rev, now: Date.now() });
      return json(await groupState(env, g, me));
    }
    if (m === 'PATCH') {
      if (!me.admin) bad('Only the group admin can change these settings.', 403);
      const b = await body(req);
      const name = b.name !== undefined ? (str(b.name, 60) || g.name) : g.name;
      const data = cleanSettings(b.data, parse(g.data, {}));
      const priv = parse(g.private, {});
      if (b.webhook !== undefined) {
        const w = str(b.webhook, 300);
        if (w && !/^https:\/\/(?:canary\.|ptb\.)?discord(?:app)?\.com\/api\/webhooks\/\d+\/[\w-]+$/.test(w)) bad('That does not look like a Discord webhook address.');
        priv.webhook = w;
      }
      await env.DB.prepare('UPDATE groups SET name = ?, data = ?, private = ?, rev = rev + 1, updated = ? WHERE id = ?')
        .bind(name, JSON.stringify(data), JSON.stringify(priv), Date.now(), g.id).run();
      return json(await groupState(env, await loadGroup(env, g.id), me));
    }
    if (m === 'DELETE') {
      if (!me.admin) bad('Only the group admin can delete the group.', 403);
      await env.DB.batch(['rsvps', 'sessions', 'members'].map((t) => env.DB.prepare(`DELETE FROM ${t} WHERE group_id = ?`).bind(g.id))
        .concat(env.DB.prepare('DELETE FROM groups WHERE id = ?').bind(g.id)));
      return json({ ok: true });
    }
  }

  // --- the shared board: what people want to run, progress, links, the note of the day ---
  if (rest[0] === 'board' && m === 'PATCH') {
    if (!me.admin && !me.member) bad('Join the group to edit this.', 403);
    const b = await body(req);
    const board = cleanBoard(b, parse(g.board, {}));
    await env.DB.prepare('UPDATE groups SET board = ?, rev = rev + 1, updated = ? WHERE id = ?').bind(JSON.stringify(board), Date.now(), g.id).run();
    return json(await groupState(env, await loadGroup(env, g.id), me));
  }

  // --- members ---
  if (rest[0] === 'members') {
    const settings = parse(g.data, {});
    if (rest.length === 1 && m === 'POST') {
      if (settings.locked && !me.admin) bad('This group is closed to new people. Ask its admin to add you.', 403);
      await limit(env, req, 'join', 60);
      const b = await body(req);
      const name = str(b.name, 40) || bad('What should people call you?');
      const n = await env.DB.prepare('SELECT COUNT(*) AS n FROM members WHERE group_id = ?').bind(g.id).first();
      if (n.n >= MAX_MEMBERS) bad(`A group holds at most ${MAX_MEMBERS} people.`);
      const id = rid(10), token = rid(24), now = Date.now();
      await env.DB.batch([
        env.DB.prepare('INSERT INTO members (id, group_id, token, pin_hash, name, data, avail, weeks, created, updated) VALUES (?,?,?,?,?,?,?,?,?,?)')
          .bind(id, g.id, token, b.pin ? await sha(id + ':' + str(b.pin, 32)) : '', name, JSON.stringify(cleanMember(b.data)),
            isSlots(b.avail) ? b.avail : '', JSON.stringify(cleanWeeks(b.weeks)), now, now),
        bump(env, g.id),
      ]);
      return json({ id, token }, 201);
    }
    const row = rest[1] ? await env.DB.prepare('SELECT * FROM members WHERE id = ? AND group_id = ?').bind(rest[1], g.id).first() : null;
    if (!row) bad('That person is not in this group any more.', 404);
    const mine = me.admin || (me.member && me.member.id === row.id);

    if (rest[2] === 'claim' && m === 'POST') {
      // "That's me" from another phone or browser. A PIN, when one was set, keeps friends from picking the wrong name.
      await limit(env, req, 'claim', 60);
      const b = await body(req);
      if (row.pin_hash && !me.admin && (await sha(row.id + ':' + str(b.pin, 32))) !== row.pin_hash) bad('That PIN does not match.', 403);
      return json({ id: row.id, token: row.token });
    }
    if (rest[2] === 'refresh' && m === 'POST') {
      if (!mine) bad('Only this person or the admin can refresh their character.', 403);
      await limit(env, req, 'lookup', 300);
      const data = parse(row.data, {});
      data.stats = await refreshStats(env, data);
      await env.DB.batch([env.DB.prepare('UPDATE members SET data = ?, updated = ? WHERE id = ?').bind(JSON.stringify(data), Date.now(), row.id), bump(env, g.id)]);
      return json({ stats: data.stats });
    }
    if (rest.length === 2 && m === 'PATCH') {
      if (!mine) bad('You can only edit your own entry.', 403);
      const b = await body(req);
      const prev = parse(row.data, {});
      const data = b.data ? cleanMember(b.data, prev) : prev;
      if (b.data && JSON.stringify(data.char) !== JSON.stringify(prev.char)) data.stats = null;
      const name = b.name !== undefined ? (str(b.name, 40) || row.name) : row.name;
      const avail = b.avail !== undefined ? (isSlots(b.avail) ? b.avail : '') : row.avail;
      const weeks = b.weeks !== undefined ? cleanWeeks(b.weeks, b.weeksReplace ? {} : parse(row.weeks, {})) : parse(row.weeks, {});
      let pin = row.pin_hash;
      if (b.pin !== undefined) pin = b.pin ? await sha(row.id + ':' + str(b.pin, 32)) : '';
      await env.DB.batch([
        env.DB.prepare('UPDATE members SET name = ?, data = ?, avail = ?, weeks = ?, pin_hash = ?, updated = ? WHERE id = ?')
          .bind(name, JSON.stringify(data), avail, JSON.stringify(weeks), pin, Date.now(), row.id),
        bump(env, g.id),
      ]);
      return json({ ok: true });
    }
    if (rest.length === 2 && m === 'DELETE') {
      if (!mine) bad('Only this person or the admin can remove them.', 403);
      await env.DB.batch([
        env.DB.prepare('DELETE FROM rsvps WHERE member_id = ?').bind(row.id),
        env.DB.prepare('DELETE FROM members WHERE id = ?').bind(row.id),
        bump(env, g.id),
      ]);
      return json({ ok: true });
    }
  }

  // --- raid nights ---
  if (rest[0] === 'sessions') {
    const settings = parse(g.data, {});
    const maySchedule = me.admin || (me.member && settings.openSched !== false);
    if (rest.length === 1 && m === 'POST') {
      if (!maySchedule) bad(me.member ? 'Only the admin schedules raid nights in this group.' : 'Join the group to schedule a raid night.', 403);
      const b = await body(req);
      const start = Number(b.start), dur = int(b.dur, 30, 720, 180);
      if (!Number.isFinite(start) || start < Date.now() - 30 * DAY || start > Date.now() + 400 * DAY) bad('Pick a date within the next year.');
      const starts = (Array.isArray(b.starts) ? b.starts : [start]).map(Number).filter((t) => Number.isFinite(t) && t > Date.now() - 30 * DAY && t < Date.now() + 400 * DAY).slice(0, 12);
      const n = await env.DB.prepare('SELECT COUNT(*) AS n FROM sessions WHERE group_id = ?').bind(g.id).first();
      if (n.n + starts.length > MAX_SESSIONS) bad('This group has too many raid nights saved. Delete some old ones first.');
      const data = cleanSession({ ...b.data, by: me.member ? me.member.id : '' });
      const now = Date.now();
      const ids = starts.map(() => rid(10));
      const stmts = starts.map((t, i) => env.DB.prepare('INSERT INTO sessions (id, group_id, start, dur, data, created) VALUES (?,?,?,?,?,?)')
        .bind(ids[i], g.id, t, dur, JSON.stringify(data), now));
      // Whoever schedules it is in, unless they say otherwise.
      if (me.member) for (const id of ids) stmts.push(env.DB.prepare('INSERT INTO rsvps (session_id, member_id, group_id, status, updated) VALUES (?,?,?,?,?)').bind(id, me.member.id, g.id, 'in', now));
      stmts.push(env.DB.prepare('DELETE FROM rsvps WHERE group_id = ? AND session_id IN (SELECT id FROM sessions WHERE group_id = ? AND start < ?)').bind(g.id, g.id, now - 200 * DAY));
      stmts.push(env.DB.prepare('DELETE FROM sessions WHERE group_id = ? AND start < ?').bind(g.id, now - 200 * DAY));
      stmts.push(bump(env, g.id));
      await env.DB.batch(stmts);
      return json({ ids }, 201);
    }
    const s = rest[1] ? await env.DB.prepare('SELECT * FROM sessions WHERE id = ? AND group_id = ?').bind(rest[1], g.id).first() : null;
    if (!s) bad('That raid night was removed.', 404);
    const sdata = parse(s.data, {});
    const owns = me.admin || (me.member && sdata.by === me.member.id && settings.openSched !== false);

    if (rest[2] === 'rsvp' && m === 'PUT') {
      const b = await body(req);
      // The admin may answer for someone (b.member); everyone else answers for themselves.
      const target = me.admin && b.member ? await env.DB.prepare('SELECT id FROM members WHERE id = ? AND group_id = ?').bind(str(b.member, 16), g.id).first() : me.member;
      if (!target) bad('Join the group to answer.', 403);
      if (b.status === null || b.status === '') {
        await env.DB.batch([env.DB.prepare('DELETE FROM rsvps WHERE session_id = ? AND member_id = ?').bind(s.id, target.id), bump(env, g.id)]);
      } else {
        if (!RSVP.includes(b.status)) bad('Unknown answer.');
        await env.DB.batch([
          env.DB.prepare(`INSERT INTO rsvps (session_id, member_id, group_id, status, note, updated) VALUES (?,?,?,?,?,?)
            ON CONFLICT(session_id, member_id) DO UPDATE SET status = excluded.status, note = excluded.note, updated = excluded.updated`)
            .bind(s.id, target.id, g.id, b.status, str(b.note, 100), Date.now()),
          bump(env, g.id),
        ]);
      }
      return json({ ok: true });
    }
    if (rest.length === 2 && m === 'PATCH') {
      if (!owns) bad('Only the admin or whoever scheduled it can change it.', 403);
      const b = await body(req);
      const start = b.start !== undefined && Number.isFinite(Number(b.start)) ? Number(b.start) : s.start;
      const dur = b.dur !== undefined ? int(b.dur, 30, 720, s.dur) : s.dur;
      await env.DB.batch([
        env.DB.prepare('UPDATE sessions SET start = ?, dur = ?, data = ? WHERE id = ?').bind(start, dur, JSON.stringify(cleanSession({ ...b.data, by: sdata.by }, sdata)), s.id),
        bump(env, g.id),
      ]);
      return json({ ok: true });
    }
    if (rest.length === 2 && m === 'DELETE') {
      if (!owns) bad('Only the admin or whoever scheduled it can remove it.', 403);
      await env.DB.batch([
        env.DB.prepare('DELETE FROM rsvps WHERE session_id = ?').bind(s.id),
        env.DB.prepare('DELETE FROM sessions WHERE id = ?').bind(s.id),
        bump(env, g.id),
      ]);
      return json({ ok: true });
    }
  }

  if (rest[0] === 'calendar.ics' && m === 'GET') return calendar(env, g);

  if (rest[0] === 'discord' && m === 'POST') {
    if (!me.admin) bad('Only the admin can post to Discord from here.', 403);
    return discord(req, env, g, url);
  }

  bad('Not found.', 404);
}

// ---------- calendar feed (subscribe in Google Calendar, Apple Calendar, Outlook) ----------
const icsEsc = (s) => String(s || '').replace(/\\/g, '\\\\').replace(/\n/g, '\\n').replace(/([,;])/g, '\\$1');
const icsTime = (ms) => new Date(ms).toISOString().replace(/[-:]/g, '').replace(/\.\d{3}/, '');
async function calendar(env, g) {
  const rs = await env.DB.prepare('SELECT * FROM sessions WHERE group_id = ? AND start > ? ORDER BY start').bind(g.id, Date.now() - 30 * DAY).all();
  const lines = ['BEGIN:VCALENDAR', 'VERSION:2.0', 'PRODID:-//Raid Night//EN', 'CALSCALE:GREGORIAN', 'METHOD:PUBLISH',
    `X-WR-CALNAME:${icsEsc(g.name)} raid nights`, 'REFRESH-INTERVAL;VALUE=DURATION:PT1H', 'X-PUBLISHED-TTL:PT1H'];
  for (const s of rs.results) {
    const d = parse(s.data, {});
    lines.push('BEGIN:VEVENT', `UID:${s.id}@raid-night`, `DTSTAMP:${icsTime(s.created)}`, `DTSTART:${icsTime(s.start)}`, `DTEND:${icsTime(s.start + s.dur * 60000)}`,
      `SUMMARY:${icsEsc(`${g.name}: ${d.title}${d.want ? ' (' + d.want + ')' : ''}`)}`, `DESCRIPTION:${icsEsc(d.notes)}`,
      'BEGIN:VALARM', 'ACTION:DISPLAY', 'DESCRIPTION:Raid in 30 minutes', 'TRIGGER:-PT30M', 'END:VALARM', 'END:VEVENT');
  }
  lines.push('END:VCALENDAR');
  return new Response(lines.join('\r\n'), { headers: { 'content-type': 'text/calendar; charset=utf-8', 'cache-control': 'max-age=300' } });
}

// ---------- Discord (optional: the admin pastes a channel webhook in Settings) ----------
async function discord(req, env, g, url) {
  const priv = parse(g.private, {});
  if (!priv.webhook) bad('Add a Discord webhook in Settings first.');
  const b = await body(req);
  const link = `${url.origin}/g/${g.id}`;
  let embed;
  if (b.test) {
    embed = { title: `${g.name} is connected`, description: `Raid nights from [Raid Night](${link}) can be posted to this channel.` };
  } else {
    const rs = await env.DB.prepare('SELECT * FROM sessions WHERE group_id = ? AND start + dur * 60000 > ? ORDER BY start LIMIT 8').bind(g.id, Date.now()).all();
    const list = b.session ? rs.results.filter((s) => s.id === b.session) : rs.results;
    if (!list.length) bad('There is no upcoming raid night to post.');
    // <t:...> stamps show in each reader's own time zone in Discord.
    embed = {
      title: list.length === 1 ? `${g.name}: raid night` : `${g.name}: upcoming raid nights`,
      url: link,
      description: list.map((s) => {
        const d = parse(s.data, {}), t = Math.floor(s.start / 1000);
        return `**${d.title}**${d.want ? ` · ${d.want}` : ''}\n<t:${t}:F> (<t:${t}:R>) · ${Math.round(s.dur / 6) / 10} h${d.notes ? `\n${d.notes}` : ''}`;
      }).join('\n\n').slice(0, 3800) + `\n\n[Answer on Raid Night](${link})`,
    };
  }
  embed.color = 0x6cb6ff;
  const r = await fetch(priv.webhook, {
    method: 'POST', headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ username: 'Raid Night', embeds: [embed], allowed_mentions: { parse: [] } }),
  });
  if (!r.ok) bad(`Discord did not accept the post (${r.status}). Check the webhook address in Settings.`, 502);
  return json({ ok: true });
}

// ---------- character lookups ----------
// The Lodestone needs no sign-in. FF Logs and Tomestone are used only when their keys are set (see wrangler.jsonc).
const UA = { 'user-agent': 'Mozilla/5.0 (compatible; raid-night-site)', 'accept-language': 'en-US,en;q=0.8' };

async function cached(env, key, maxAge, make) {
  const hit = await env.DB.prepare('SELECT data, fetched FROM lookups WHERE key = ?').bind(key).first();
  if (hit && Date.now() - hit.fetched < maxAge) return parse(hit.data, null);
  const data = await make();
  await env.DB.prepare('INSERT INTO lookups (key, data, fetched) VALUES (?,?,?) ON CONFLICT(key) DO UPDATE SET data = excluded.data, fetched = excluded.fetched')
    .bind(key, JSON.stringify(data), Date.now()).run();
  return data;
}
const worldDc = (s) => { const m = /([A-Za-z]+)\s*\[([A-Za-z]+)\]/.exec(s || ''); return m ? { world: m[1], dc: m[2] } : { world: (s || '').trim(), dc: '' }; };

async function lodestoneSearch(name, world) {
  const u = `https://na.finalfantasyxiv.com/lodestone/character/?q=${encodeURIComponent(`"${name}"`)}&worldname=${encodeURIComponent(world)}`;
  const r = await fetch(u, { headers: UA });
  if (!r.ok) bad('The Lodestone did not answer. Try again in a minute.', 502);
  const out = [];
  let cur = null, field = null;
  await new HTMLRewriter()
    .on('div.entry a.entry__link', { element(e) { const m = /character\/(\d+)\//.exec(e.getAttribute('href') || ''); cur = m ? { id: m[1], name: '', world: '', avatar: '' } : null; if (cur) out.push(cur); } })
    .on('div.entry .entry__chara__face img', { element(e) { if (cur && !cur.avatar) cur.avatar = lodestoneImg(e.getAttribute('src')); } })
    .on('div.entry .entry__name', { element() { field = 'name'; }, text(t) { if (cur && field === 'name') cur.name += t.text; } })
    .on('div.entry .entry__world', { element() { field = 'world'; }, text(t) { if (cur && field === 'world') cur.world += t.text; } })
    .transform(r).arrayBuffer();
  return out.filter((c) => c.name).slice(0, 8).map((c) => ({ id: c.id, name: c.name.trim(), avatar: c.avatar, ...worldDc(c.world) }));
}
async function lodestoneProfile(id) {
  const r = await fetch(`https://na.finalfantasyxiv.com/lodestone/character/${id}/`, { headers: UA });
  if (r.status === 404) bad('That character was not found on the Lodestone.', 404);
  if (!r.ok) bad('The Lodestone did not answer. Try again in a minute.', 502);
  const c = { id, name: '', world: '', avatar: '', portrait: '', title: '', jobs: [] };
  let job = null;
  await new HTMLRewriter()
    .on('.frame__chara__name', { text(t) { c.name += t.text; } })
    .on('.frame__chara__title', { text(t) { c.title += t.text; } })
    .on('.frame__chara__world', { text(t) { c.world += t.text; } })
    .on('.frame__chara__face img', { element(e) { if (!c.avatar) c.avatar = lodestoneImg(e.getAttribute('src')); } })
    .on('.character__detail__image img', { element(e) { if (!c.portrait) c.portrait = lodestoneImg(e.getAttribute('src')); } })
    // Each job is <li><img data-tooltip="Paladin">100</li> ("-" when not unlocked).
    .on('.character__level__list li', { element() { job = { name: '', level: '' }; c.jobs.push(job); }, text(t) { if (job) job.level += t.text; } })
    .on('.character__level__list li img', { element(e) { if (job) job.name = e.getAttribute('data-tooltip') || ''; } })
    .transform(r).arrayBuffer();
  const jobs = [];
  for (const j of c.jobs) {
    const code = JOB_NAMES[j.name.trim().toLowerCase()], level = parseInt(j.level, 10) || 0;
    if (code && level > 0 && !jobs.some((x) => x.job === code)) jobs.push({ job: code, level });
  }
  jobs.sort((a, b) => b.level - a.level);
  return { id, name: c.name.trim(), title: c.title.trim(), avatar: c.avatar, portrait: c.portrait, jobs, ...worldDc(c.world) };
}

async function lookup(req, env, url, seg) {
  if (req.method !== 'GET') bad('Not found.', 404);
  await limit(env, req, 'lookup', 300);
  if (seg[1] === 'character' && seg[2]) {
    if (!/^\d{1,12}$/.test(seg[2])) bad('That is not a Lodestone character number.');
    return json(await cached(env, `ls:${seg[2]}`, 6 * 3600e3, () => lodestoneProfile(seg[2])));
  }
  if (seg[1] === 'character') {
    const name = str(url.searchParams.get('name'), 40), world = str(url.searchParams.get('world'), 20).replace(/[^A-Za-z]/g, '');
    if (name.length < 3) bad("Type the character's full name.");
    return json({ results: await cached(env, `lss:${world}:${name.toLowerCase()}`, 3600e3, () => lodestoneSearch(name, world)) });
  }
  bad('Not found.', 404);
}

// A character's Lodestone picture, passed through this site. The 3D stage draws it on a card, and a browser only
// lets WebGL use a picture that comes from the page's own address. Only Lodestone picture addresses are accepted.
async function portrait(env, ctx, url) {
  const u = lodestoneImg(url.searchParams.get('u'));
  if (!u) bad('That is not a Lodestone picture.');
  const key = new Request(`${url.origin}/api/portrait?u=${encodeURIComponent(u)}`);
  const hit = await caches.default.match(key);
  if (hit) return hit;
  const up = await fetch(u, { headers: UA });
  const type = up.headers.get('content-type') || '';
  if (!up.ok || !type.startsWith('image/')) bad('The picture could not be loaded.', 502);
  const res = new Response(up.body, { headers: { 'content-type': type, 'cache-control': 'public, max-age=86400' } });
  ctx.waitUntil(caches.default.put(key, res.clone()));
  return res;
}

// FF Logs v2 (client credentials). Asks for the newest raid zone at its highest difficulty, which is the current Savage tier.
let fflogsToken = null;
async function fflogs(env, char) {
  if (!fflogsToken || fflogsToken.exp < Date.now()) {
    const r = await fetch('https://www.fflogs.com/oauth/token', {
      method: 'POST',
      headers: { authorization: 'Basic ' + btoa(`${env.FFLOGS_CLIENT_ID}:${env.FFLOGS_CLIENT_SECRET}`), 'content-type': 'application/x-www-form-urlencoded' },
      body: 'grant_type=client_credentials',
    });
    if (!r.ok) return { error: `FF Logs sign-in failed (${r.status})` };
    const t = await r.json();
    fflogsToken = { token: t.access_token, exp: Date.now() + (t.expires_in - 600) * 1000 };
  }
  const region = REGION_BY_DC[char.dc] || 'NA';
  const query = `query($n:String,$s:String,$r:String,$l:Int){characterData{character(name:$n,serverSlug:$s,serverRegion:$r,lodestoneID:$l){id zoneRankings}}}`;
  const variables = char.id ? { l: Number(char.id) } : { n: char.name, s: char.world.toLowerCase(), r: region };
  const r = await fetch('https://www.fflogs.com/api/v2/client', {
    method: 'POST', headers: { authorization: `Bearer ${fflogsToken.token}`, 'content-type': 'application/json' },
    body: JSON.stringify({ query, variables }),
  });
  if (!r.ok) return { error: `FF Logs did not answer (${r.status})` };
  const j = await r.json();
  const ch = j && j.data && j.data.characterData && j.data.characterData.character;
  if (!ch) return { error: 'No FF Logs page for this character' };
  const z = ch.zoneRankings || {};
  const num = (v) => (typeof v === 'number' ? Math.round(v * 10) / 10 : null);
  return {
    id: ch.id, zone: z.zone || null, best: num(z.bestPerformanceAverage), median: num(z.medianPerformanceAverage),
    fights: (Array.isArray(z.rankings) ? z.rankings : []).slice(0, 8).map((x) => ({
      name: str(x.encounter && x.encounter.name, 40), pct: num(x.rankPercent), kills: int(x.totalKills, 0, 99999, 0), spec: str(x.spec || x.bestSpec, 20),
    })),
  };
}

// Tomestone.gg (Bearer token). Its response has no published schema, so this reads it loosely and keeps only
// what it recognises: cleared savage/ultimate fights and the current prog point.
async function tomestone(env, char) {
  const path = char.id ? `/api/character/profile/${char.id}` : `/api/character/profile/${encodeURIComponent(char.world)}/${encodeURIComponent(char.name)}`;
  const r = await fetch('https://tomestone.gg' + path, { headers: { authorization: `Bearer ${env.TOMESTONE_TOKEN}`, accept: 'application/json' } });
  if (r.status === 404) return { error: 'No Tomestone page for this character' };
  if (!r.ok) return { error: `Tomestone did not answer (${r.status})` };
  const j = await r.json().catch(() => null);
  const enc = (j && (j.encounters || (j.data && j.data.encounters))) || {};
  const names = (list) => (Array.isArray(list) ? list : []).filter((e) => e && (e.achievement || e.activity || e.cleared || e.kills))
    .map((e) => str(e.compactName || e.name, 40)).filter(Boolean).slice(0, 12);
  const prog = (t) => (t && typeof t === 'object' && t.name ? { name: str(t.compactName || t.name, 40), point: str(String(t.percent ?? t.progPoint ?? ''), 40) } : null);
  return {
    savage: names(enc.savage), ultimate: names(enc.ultimate),
    prog: prog(enc.savageProgressionTarget) || prog(enc.ultimateProgressionTarget),
  };
}

async function refreshStats(env, data) {
  const out = { at: Date.now() };
  const on = integrations(env);
  if (!data.char || !data.char.name) return out;
  if (data.logs && on.fflogs) out.fflogs = await fflogs(env, data.char).catch(() => ({ error: 'FF Logs could not be reached' }));
  if (data.tome && on.tomestone) out.tome = await tomestone(env, data.char).catch(() => ({ error: 'Tomestone could not be reached' }));
  return out;
}

export default {
  async fetch(req, env, ctx) {
    const url = new URL(req.url);
    if (!url.pathname.startsWith('/api/')) return env.ASSETS.fetch(req);
    try {
      return await api(req, env, ctx, url);
    } catch (e) {
      if (e instanceof HttpError) return json({ error: e.message }, e.status);
      console.error(e && e.stack ? e.stack : e);
      return json({ error: 'Something went wrong on the server. Try again.' }, 500);
    }
  },
};
