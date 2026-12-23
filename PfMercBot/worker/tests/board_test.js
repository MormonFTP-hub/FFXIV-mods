// Runs bot.js checks against a fake xivpf (the saved snapshot), a fake Discord (webhook + bot) and fake Lodestone/XIVAPI, and checks both boards. node board_test.js
const bot = require('./harness');
const fs = require('fs');

const HTML = fs.readFileSync(__dirname + '/../../tests/samples/listings_1204.html', 'utf8');
const BOT_ID = '1570476999628030112';
const TOKEN = Buffer.from(BOT_ID).toString('base64').replace(/=+$/, '') + '.abc.def';
const OWNER = '161345179222147072';
const MERC_CH = '1563652844240896081';
const ULT_CH = '1580000000000000001';
const HOOK = '111222333';
const BOT_API = 'https://discord.com/api/v10';

bot.run(async () => {
let fails = 0;
const ok = (cond, what) => {
  console.log(`${cond ? 'PASS' : 'FAIL'} ${what}`);
  if (!cond) fails++;
};

let nextId = 1580000000000000100n;
const newId = () => String(nextId += 1000n);
const channels = {[MERC_CH]: [], [ULT_CH]: []};  // oldest first
const reactions = {};  // message id -> [user ids]
const GUILD = '278401450995089411';
const members = [];  // the server's members the bot can find by name: [{user: {id, username}}]
const calls = [];
let html = HTML;
let ultLimited = false;  // Discord rate-limits edits and posts in the ult channel
let ultBucket = null;  // {limit, left, resetAt}: Discord's room for edits in the ult channel, 5 s windows
let turnedAway = 0;
let heldBack = null;  // a message id Discord holds back (429, scope "shared")
let uploadsSent = 0;  // files uploaded to the webhook
let forgetKept = false;  // Discord doesn't show kept pictures on the next edit
let deletesLimited = 0;  // Discord turns this many of the next deletes in the ult channel away (429, a short wait)
let hookBlocked = false;  // Cloudflare in front of Discord turns Google's webhook calls away (1015)

// Like Discord: the message's files are the kept ones (by id) plus the new uploads, and each embed's
// attachment://name picture becomes a cdn link if the message has that file (else it's dropped). Files
// shown in an embed aren't listed in the message's `attachments` (Discord hides them there).
function attach(m, prev, body, payload) {
  const out = [];
  for (const a of body.attachments || []) {
    if (typeof a.id === 'number') {
      const blob = payload && payload[`files[${a.id}]`];
      if (!blob) throw new Error('attachment without an upload: ' + a.id);
      uploadsSent++;
      out.push({id: newId(), filename: a.filename || blob.name});
    } else {
      const old = (prev || []).find(x => x.id === a.id);
      if (!old) throw new Error('kept attachment not on the message: ' + a.id);
      out.push(Object.assign({}, old, forgetKept ? {lost: true} : {}));
    }
  }
  const used = new Set();
  for (const e of m.embeds || []) {
    for (const key of ['thumbnail', 'image']) {
      if (!e[key] || !e[key].url.startsWith('attachment://')) continue;
      const a = out.find(x => x.filename === e[key].url.slice(13) && !x.lost);
      if (a) e[key] = {url: `https://cdn.discordapp.com/attachments/1/${a.id}/${a.filename}?ex=1&hm=2`}, used.add(a.id);
      else delete e[key];
    }
  }
  for (const a of out) delete a.lost;
  m.files = out;
  m.attachments = out.filter(a => !used.has(a.id));
}

function jsonReply(code, body) {
  return bot.response(code, body);
}

// a message as Discord gives it: with its reactions (counts, and whether the bot's is one)
function withReactions(msg) {
  const r = [];
  for (const [key, who] of Object.entries(reactions)) {
    const [id, emoji] = key.split(' ');
    if (id === msg.id && who.length) r.push({emoji: {id: null, name: emoji || '🛑'}, count: who.length, me: who.includes(BOT_ID)});
  }
  return r.length ? Object.assign({}, msg, {reactions: r}) : msg;
}

function fakeFetch(url, o) {
  const method = (o.method || 'get').toLowerCase();
  calls.push(`${method} ${url}`);
  const body = o.payload && typeof o.payload === 'string' ? JSON.parse(o.payload) : o.payload && o.payload.payload_json ? JSON.parse(o.payload.payload_json) : null;
  if (body) {
    const text = JSON.stringify(body);
    if (/@here|@everyone/.test(text)) throw new Error('@here/@everyone sent: ' + text.slice(0, 200));
    if (!body.allowed_mentions && !(url.includes('/reactions/'))) throw new Error('no allowed_mentions: ' + url);
    if (body.allowed_mentions && (body.allowed_mentions.parse || []).length) throw new Error('allowed_mentions parse not empty');
    for (const e of body.embeds || []) {
      if ((e.description || '').length > 4096) throw new Error('embed description over 4096');
      if ((e.title || '').length > 256) throw new Error('embed title over 256');
    }
    if ((body.embeds || []).length > 10) throw new Error('over 10 embeds');
    const chars = (body.embeds || []).reduce((n, e) => n + (e.title || '').length + (e.description || '').length + ((e.footer && e.footer.text) || '').length, 0);
    if (chars > 6000) throw new Error('embeds over 6000 chars: ' + chars);
    if ((body.content || '').length > 2000) throw new Error('content over 2000');
  }
  if (url === 'https://xivpf.com/listings') return bot.response(200, html);
  if (url.startsWith('https://xivapi.com/i/')) return bot.response(200, Buffer.from([137, 80, 78, 71]));
  if (url.startsWith('https://v2.xivapi.com/')) {  // every duty has banner art, its icon number made from its name
    const core = decodeURIComponent(url.split('query=')[1]).replace(/^Name~"/, '').replace(/"$/, '');
    const n = 112000 + [...core].reduce((a, c) => (a * 31 + c.charCodeAt(0)) % 999, 7);
    return jsonReply(200, {results: [core, 'The ' + core].map(Name => ({fields: {Name, Image: {id: 1, path_hr1: `ui/icon/112000/${n}_hr1.tex`}}}))});
  }
  if (url.startsWith('https://na.finalfantasyxiv.com/lodestone/')) return bot.response(200, '<html></html>');
  // webhook
  const hookBase = `https://discord.com/api/webhooks/${HOOK}/fake-token_x`;
  if (url.startsWith(hookBase)) {
    if (hookBlocked) return bot.response(429, 'error code: 1015');
    const rest = url.slice(hookBase.length).replace('?wait=true', '');
    if (method === 'get' && rest === '') return jsonReply(200, {channel_id: MERC_CH});
    const list = channels[MERC_CH];
    if (method === 'post' && rest === '') {
      const m = Object.assign({id: newId(), webhook_id: HOOK, author: {id: HOOK, bot: true}}, JSON.parse(JSON.stringify(body)));
      if (body.embeds) attach(m, [], body, o.payload);
      list.push(m);
      return jsonReply(200, m);
    }
    const id = (/\/messages\/(\d+)/.exec(rest) || [])[1];
    const m = list.find(x => x.id === id);
    if (!m) return jsonReply(404, {message: 'Unknown Message'});
    if (method === 'patch') {
      const prev = m.files;
      Object.assign(m, JSON.parse(JSON.stringify(body)));
      if (body.embeds) attach(m, prev, body, o.payload);
      return jsonReply(200, m);
    }
    if (method === 'delete') { list.splice(list.indexOf(m), 1); return bot.response(204, ''); }
  }
  if (url.startsWith(BOT_API)) {
    if ((o.headers || {}).Authorization !== 'Bot ' + TOKEN) return jsonReply(401, {message: 'bad token'});
    const rest = url.slice(BOT_API.length);
    if (heldBack && method === 'patch' && rest === `/channels/${ULT_CH}/messages/${heldBack}`) {
      return bot.response(429, {message: 'You are being rate limited.', retry_after: 60, global: false},
                          {'x-ratelimit-limit': '5', 'x-ratelimit-remaining': '3', 'x-ratelimit-scope': 'shared'});
    }
    if (ultBucket && method === 'patch' && rest.startsWith(`/channels/${ULT_CH}/messages/`)) {
      if (clock.now >= ultBucket.resetAt) Object.assign(ultBucket, {left: ultBucket.limit, resetAt: clock.now + 5000});
      const headers = left => ({'x-ratelimit-limit': String(ultBucket.limit), 'x-ratelimit-remaining': String(left), 'x-ratelimit-reset-after': ((ultBucket.resetAt - clock.now) / 1000).toFixed(3)});
      if (ultBucket.left <= 0) {
        turnedAway++;
        return bot.response(429, {message: 'You are being rate limited.', retry_after: 4.2, global: false}, headers(0));
      }
      ultBucket.left--;
      const bucket = ultBucket, sentHeaders = headers(bucket.left);
      ultBucket = null;
      const r = fakeFetch(url, o);
      ultBucket = bucket;
      calls.pop();
      return bot.response(r.code, r.text, sentHeaders);
    }
    if (ultLimited && (method === 'patch' || method === 'post') && rest.startsWith(`/channels/${ULT_CH}/messages`)) {
      return jsonReply(429, {message: 'You are being rate limited.', retry_after: 5, global: false});
    }
    if (rest === '/users/@me') return jsonReply(200, {id: BOT_ID, username: 'PF Mercs'});
    let m;
    if ((m = /^\/channels\/(\d+)\/messages\?limit=100$/.exec(rest)) && method === 'get') {
      return jsonReply(200, (channels[m[1]] || []).slice().reverse().slice(0, 100).map(withReactions));
    }
    if (rest === `/channels/${ULT_CH}` && method === 'get') return jsonReply(200, {id: ULT_CH, guild_id: GUILD});
    if ((m = /^\/guilds\/(\d+)\/members\/search\?query=([^&]+)&limit=10$/.exec(rest)) && method === 'get') {
      const q = decodeURIComponent(m[2]).toLowerCase();
      return jsonReply(200, members.filter(x => m[1] === GUILD && x.user.username.toLowerCase().startsWith(q)));
    }
    if ((m = /^\/channels\/(\d+)\/messages\/(\d+)\/reactions\/([^/?]+)(\/@me|\?limit=100)$/.exec(rest))) {
      // reactions[message id] = who put a 🛑 on it; reactions['<message id> <emoji>'] for other emoji
      const key = m[3] === encodeURIComponent('🛑') ? m[2] : `${m[2]} ${decodeURIComponent(m[3])}`;
      if (m[4] === '/@me' && method === 'put') {
        if (!(reactions[key] || []).includes(BOT_ID)) (reactions[key] = reactions[key] || []).push(BOT_ID);
        return bot.response(204, '');
      }
      if (m[4] === '/@me' && method === 'delete') {
        reactions[key] = (reactions[key] || []).filter(u => u !== BOT_ID);
        return bot.response(204, '');
      }
      return jsonReply(200, (reactions[key] || []).map(u => typeof u === 'string' ? {id: u, username: 'user' + u} : u));
    }
    if ((m = /^\/channels\/(\d+)\/messages$/.exec(rest)) && method === 'post') {
      const msg = Object.assign({id: newId(), author: {id: BOT_ID, bot: true}}, body);
      channels[m[1]].push(msg);
      return jsonReply(200, msg);
    }
    if ((m = /^\/channels\/(\d+)\/messages\/(\d+)$/.exec(rest))) {
      const list = channels[m[1]];
      const msg = list.find(x => x.id === m[2]);
      if (!msg) return jsonReply(404, {message: 'Unknown Message'});
      if (method === 'get') return jsonReply(200, withReactions(msg));
      if (method === 'patch') { Object.assign(msg, body); return jsonReply(200, msg); }
      if (method === 'delete' && m[1] === ULT_CH && deletesLimited > 0) {
        deletesLimited--;
        return jsonReply(429, {message: 'You are being rate limited.', retry_after: 0.6, global: false});
      }
      if (method === 'delete') { list.splice(list.indexOf(msg), 1); return bot.response(204, ''); }
    }
  }
  throw new Error('unexpected fetch ' + method + ' ' + url);
}

const clock = {now: Date.parse('2026-12-04T20:00:00Z')};
const ctx = bot.load({
  webhook: `https://discord.com/api/webhooks/${HOOK}/fake-token_x`,
  token: TOKEN,
  fetch: fakeFetch,
  clock,
  console: {log: () => {}, warn: (...a) => console.log('  warn:', ...a)},
  replace: [
    ["const ULT_CHANNEL_ID = '1578413380136345682';", `const ULT_CHANNEL_ID = '${ULT_CH}';`],
  ],
});
const check = async () => { calls.length = 0; await ctx.check_(true); clock.now += 60000; };
const ult = () => channels[ULT_CH];
const merc = () => channels[MERC_CH];
const ultState = () => JSON.parse(ctx.props.ult);
const boardMsgs = () => ultState().ids.filter((id, k) => ultState().kinds[k] === 'b').map(id => ult().find(m => m.id === id)).filter(Boolean);
const boardText = () => JSON.stringify(boardMsgs());
const tables = m => {  // the code blocks: {names, rows}
  const out = [];
  let t = null;
  for (const x of (m.content || '').split('\n')) {
    if (x === '```') {
      if (t) out.push(t);
      t = t ? null : {names: null, rows: []};
    } else if (t) {
      if (t.names === null) t.names = x;
      else t.rows.push(x);
    }
  }
  return out;
};
const rowsOf = m => [].concat(...tables(m).map(t => t.rows.map(r => {  // each row as {column name: cell}
  const cols = t.names.split(/\s{2,}/), at = cols.map(c => t.names.indexOf(c));
  const o = {};
  cols.forEach((c, k) => { o[c] = r.slice(at[k], k + 1 < cols.length ? at[k + 1] : undefined).trim(); });
  o.isNew = / 🆕$/.test(r);
  o[cols[cols.length - 1]] = o[cols[cols.length - 1]].replace(/\s*🆕$/, '');
  return o;
})));
const boardRows = () => [].concat(...boardMsgs().map(rowsOf));
const fightTitles = () => [].concat(...boardMsgs().map(m => (m.content.match(/^\*\*[^*\n]+\*\*  ·  \S+ (?:NA|EU)  ·  \d+ part(?:y|ies).*$/gm) || [])))
    .filter(t => !t.endsWith('(continued)'));

// 1. first check: both boards posted
await check();
ok(merc().length >= 2, `merc channel has board + countdown (${merc().length} messages)`);
const board = merc()[0];
ok(/NA \+ EU Merc Board/.test(board.embeds[0].title), 'merc board title says NA + EU: ' + board.embeds[0].title);
ok(/🇪🇺 Chaos \*\*\d+\*\*  ·  Light/.test(board.embeds[0].description), 'merc header has an EU line');
ok(JSON.stringify(board.embeds).includes('🇪🇺 Light'), 'an EU party is on the merc board');
ok(/character\/eu\//.test(JSON.stringify(board.embeds)), 'EU party FFLogs link uses /eu/');
ok(ult().length >= 2, `ult channel has ${ult().length} messages`);
ok(/Stop a fight/.test(ult()[0].content) && ultState().sw.id === ult()[0].id && /^## ⚔️ Ultimate parties  ·  NA \+ EU/.test(ult()[1].content),
   'ult: the row of switches first, then the header');
const titles = fightTitles();
ok(titles.length >= 7 && boardMsgs().every(m => !(m.embeds || []).length && m.content.length <= 2000),
   `ult board: ${titles.length} fight tables over ${boardMsgs().length} messages, no cards`);
const at = name => titles.findIndex(t => t.startsWith(`**${name}**`));
ok(titles[titles.length - 1].startsWith('**FRU**'), 'FRU is last: ' + titles[titles.length - 1]);
ok(at('FRU') > at('UwU') && at('UwU') > at('TOP') && at('TOP') > at('Dancing Mad') && at('Dancing Mad') > at('UCoB') &&
   (at('TEA') < 0 || (at('TEA') > at('UCoB') && at('TEA') < at('Dancing Mad'))), 'UCoB, TEA, Dancing Mad ... TOP, UwU, FRU');
ok(at('DSR') > at('Dancing Mad') && at('DSR') < at('TOP'), 'DSR after Dancing Mad, before TOP');
const text = boardText();
ok(/P1-P2 +Enrage -> Usurper of Frost/.test(text), 'phase range shown: prog, then the point');
ok(/P6 +Wyrmsbreath 2/.test(text), 'DSR wb2 shown');
ok(/^Prog +Point +DC +Fill +Open +(Pay +)?Leader +Description$/m.test(boardMsgs().map(m => m.content).join('\n')), 'board columns: prog, point, DC, fill, open, leader, description');
{  // the Party Finder text: tidied up, cut so that a row stays on one line, and never another column
  const d = description => ctx.ultDescription_({description});
  ok(d('[One Player per Job] p3 BH cleanup | NAUR || need MT //  have it / go |') === 'p3 BH cleanup · NAUR · need MT · have it · go', 'description: one kind of divider, no tags: ' + d('[One Player per Job] p3 BH cleanup | NAUR || need MT //  have it / go |'));
  ok(d('7/8 static ♥ totem/clear ```x``` https://a.b') === "7/8 static totem/clear '''x''' https://a.b", 'description: fractions and links stay, symbols and code marks go: ' + d('7/8 static ♥ totem/clear ```x``` https://a.b'));
  ok(d('pleaseeeeeeee!!!!!! 10000000 gil') === 'pleaseee!!! 10000000 gil' && d('| |') === '' && d(undefined) === '', 'description: drawn-out letters shortened, numbers not');
  ok(ctx.ultCut_('short', 10) === 'short' && ctx.ultCut_('CT clean-up · FMBG · NAUR', 22) === 'CT clean-up · FMBG…' && ctx.ultCut_('x'.repeat(30), 10) === 'x'.repeat(9) + '…',
     'description: cut after a whole word: ' + ctx.ultCut_('CT clean-up · FMBG · NAUR', 22));
  const wide = boardMsgs().map(m => m.content.split('\n').filter(x => / \d\/\d /.test(x)).map(x => Array.from(x.replace(/ +🆕$/, '')).length)).flat();
  ok(Math.max(...wide) <= 125, `description: no row over 125 characters (${Math.max(...wide)})`);
  ok(boardRows().every(r => !/[|`]/.test(r.Description)) && boardRows().filter(r => r.Description).length > boardRows().length * 0.9, 'description: on (nearly) every row');
  // how a row ends, with and without a description
  const l = ctx.ultOnePerParty_(ctx.parseListings(HTML, ['Aether', 'Light']).filter(ctx.isUltimate_))[0];
  const row = description => ctx.ultTable_([Object.assign({}, l, {description, creator: 'A Very Long Name'}), l], ['Leader', 'Description'], () => '🆕')[1];
  ok(row('p1 prog').endsWith('  p1 prog  🆕') && /Name +🆕$/.test(row('')), 'description: 🆕 after it, or in its place');
}
const total = HTML && ctx.parseListings(HTML, ['Aether', 'Crystal', 'Dynamis', 'Primal', 'Chaos', 'Light']).filter(ctx.isUltimate_).length;
const shownParties = boardRows().length;
ok(shownParties > 30 && shownParties <= total && boardRows().every(r => r.DC && /^\d\/\d$/.test(r.Fill) && r.Leader && /^[THMRCD*]*$/.test(r.Open)),
   `ult board: a row per party, ${shownParties} (of ${total} listings incl. stale)`);
{  // NA on top, EU under it, in every fight
  const spots = {};
  let wrong = 0, both = 0;
  for (const m of boardMsgs()) {
    const heads = m.content.split('\n').filter(x => /^\*\*/.test(x));
    tables(m).forEach((t, k) => {
      const [, fight, region] = /^\*\*(.+?)\*\*  ·  (?:🇺🇸|🇪🇺) (NA|EU)  ·  \d+ part/.exec(heads[k]) || [];
      if (!fight || (/EU/.test(region) !== heads[k].includes('🇪🇺'))) wrong++;
      const at = t.names.indexOf('DC');
      if (!t.rows.every(r => ctx.regionOf_(r.slice(at).split(' ')[0]) === region)) wrong++;
      (spots[fight] = spots[fight] || []).push(region);
    });
  }
  for (const s of Object.values(spots)) {
    if (s.includes('NA') && s.includes('EU')) both++;
    if (s.indexOf('EU') >= 0 && s.lastIndexOf('NA') > s.indexOf('EU')) wrong++;
  }
  ok(!wrong && both > 3, `ult board: each fight has its NA parties on top and its EU ones under them (${both} fights with both)`);
}
ok(fightTitles().reduce((n, t) => n + Number(/  ·  (\d+) part/.exec(t)[1]), 0) === shownParties, "ult board: the fights' counts add up to the rows");
ok(boardRows().every(r => r.isNew), 'ult board: everything is 🆕 on the first check');
const firstLines = boardMsgs().reduce((n, m) => n + m.content.split('\n').length, 0);
const nTables = boardMsgs().reduce((n, m) => n + tables(m).length, 0);
ok(firstLines === shownParties + 4 * nTables + 2, `ult board: a line a party (${firstLines} lines: ${shownParties} parties, ${nTables} tables, the header)`);
console.log('  calls on first check:', calls.length);

// 2. no change: nothing re-sent on the ult board
await check();
ok(!calls.some(c => !c.startsWith('get ') && (c.includes(`/channels/${ULT_CH}/messages/`) || c.startsWith(`post ${BOT_API}/channels/${ULT_CH}`))),
   'unchanged ult board is not re-sent');
console.log('  calls on a quiet check:', calls.length, calls.map(c => c.replace(/https:\/\/[^/]+/, '').slice(0, 60)).join(' | '));

// 2b. ten minutes on: nothing is 🆕 any more (the edits take a few checks: 3 a check without Discord's rate headers)
for (let k = 0; k < 13; k++) await check();
ok(boardRows().every(r => !r.isNew), 'ult board: the 🆕 marks go after 10 minutes');

// 2c. one party leaves: only its fight's message is edited (each fight starts a message of its own)
{
  const i0 = HTML.indexOf('Perlica Fae'), a0 = HTML.lastIndexOf('class="listing"', i0), e0 = HTML.indexOf('class="listing"', i0);
  html = HTML.slice(0, a0) + HTML.slice(a0, e0).replace(/\(Ultimate\)/g, '(Extreme)') + HTML.slice(e0);
  const had = ultState().kinds.filter(x => x === 'b').length;
  await check();
  const boardIds = ultState().ids.filter((id, k) => ultState().kinds[k] === 'b');
  const edits = calls.filter(c => c.startsWith(`patch ${BOT_API}/channels/${ULT_CH}/messages/`)).map(c => c.split('/').pop()).filter(id => boardIds.includes(id));
  ok(edits.length === 1 && !boardText().includes('Perlica Fae') && boardIds.length === had,
     `one party leaves: one board message edited (${edits.length} of ${boardIds.length})`);
  ok(boardMsgs().every(m => (m.content.match(/^\*\*[^*\n]+\*\*  ·  \d+ part/gm) || []).length <= 1 || m === boardMsgs()[0]),
     'each fight starts a message of its own');
  html = HTML;
  await check();
}

// 3. someone types in the ult channel: the board moves below them, the row of switches stays where it is
const before = ultState().ids.slice(), rowBefore = ultState().sw.id;
ult().push({id: newId(), author: {id: '999', bot: false}, content: 'hi'});
await check();
ok(ult()[0].id === rowBefore && ultState().sw.id === rowBefore && ult()[1].content === 'hi' && ult().length === ultState().ids.length + 2,
   'ult board moved under the chat message, the row stayed above');
ok(ultState().ids.every(id => !before.includes(id)), 'all board messages re-posted');

// 4. someone deletes the 2nd ult message: it and later ones are posted again, in order
const ids = ultState().ids.slice();
if (ids.length >= 2) {
  ult().splice(ult().findIndex(m => m.id === ids[1]), 1);
  ult()[2].embeds.push({title: 'x', description: 'changed'});  // force a patch of board message 1 (after the row and 'hi')
  ult().find(m => m.id === ids[1]);
  // change a listing so every message's sig differs: drop all TOP listings
  html = HTML.replace(/The Omega Protocol \(Ultimate\)/g, 'The Omega Protocol (Savage)');
  await check();
  const now = ultState().ids;
  ok(now[0] === ids[0], 'first ult message kept');
  ok(now.length >= 1 && ult().slice(2).map(m => m.id).join() === now.join(), 'ult messages are in order after a deletion');
  ok(!boardText().includes('**TOP**  ·'), 'TOP table gone after its listings went');
  html = HTML;
  await check();
  ok(boardText().includes('**TOP**  ·'), 'TOP table back');
}

// 5. a stray old bot message in the ult channel is deleted
ult().push({id: newId(), author: {id: BOT_ID, bot: true}, content: 'old board'});
await check();
ok(!ult().some(m => m.content === 'old board'), 'stray old bot message deleted');

// 5b. Discord's rate limit: nothing waits it out, and what was turned away is done next check
ultLimited = true;
html = HTML.replace(/The Omega Protocol \(Ultimate\)/g, 'The Omega Protocol (Savage)');
let t0 = clock.now;
await check();
ok(clock.now - t0 === 60000, 'no waiting on a rate-limited edit');
ok(boardText().includes('**TOP**  ·'), 'rate-limited edit not applied yet');
ultLimited = false;
await check();
ok(!boardText().includes('**TOP**  ·'), 'edit applied on the next check');
html = HTML;
ultLimited = true;
ult().push({id: newId(), author: {id: '999', bot: false}, content: 'hey'});
t0 = clock.now;
await check();
ok(clock.now - t0 === 60000, 'no waiting on rate-limited posts');
ultLimited = false;
await check();
ok(ult()[ult().length - ultState().ids.length - 1].content === 'hey' && ultState().ids.length >= 1 &&
   ult().slice(-ultState().ids.length).map(m => m.id).join() === ultState().ids.join(), 'board posted under the chat message next check');
ok(boardText().includes('**TOP**  ·'), 'TOP table back after the rate limit');

// 5c. Discord's room for edits: the rest goes out in the same check as Discord makes room; what it turns away, next check
const ultPatches = () => calls.filter(c => c.startsWith(`patch ${BOT_API}/channels/${ULT_CH}/messages/`)).map(c => c.split('/').pop());
const staleAll = c => { c.props.ult = JSON.stringify(Object.assign(JSON.parse(c.props.ult), {sigs: JSON.parse(c.props.ult).sigs.map(() => 'x')})); };
const n5 = ultState().ids.length;
ultBucket = {limit: 1, left: 1, resetAt: 0};
staleAll(ctx);
turnedAway = 0;
await check();
const firstTry = ultPatches();
ok(n5 <= 9 && firstTry.length === n5 && turnedAway === 2, `room for 1 at a time: 3 tried at once (${turnedAway} turned away), then the rest one by one (${firstTry.length} of ${n5})`);
await check();
ok(ultPatches()[0] === firstTry[1], 'the message turned away is edited first next check');
for (let c = 0; c < n5; c++) await check();
ok(ultState().sigs.every(x => x !== 'x'), 'every message up to date a few checks later');
ultBucket = null;
await check();

// 5d. Discord holds one message back (scope "shared"): it and the ones after it are posted again, in order
{
  const ids5 = ultState().ids.slice();
  heldBack = ids5[0];
  staleAll(ctx);
  html = HTML.replace(/The Omega Protocol \(Ultimate\)/g, 'The Omega Protocol (Savage)');
  await check();
  const now5 = ultState().ids;
  ok(!now5.includes(ids5[0]) && now5.length >= 1 && !ult().some(m => m.id === ids5[0]), 'held-back message replaced');
  ok(ult().slice(-now5.length).map(m => m.id).join() === now5.join(), 'board still in order at the bottom');
  ok(!boardText().includes('**TOP**  ·'), 'replacement shows the new parties');
  heldBack = null;
  html = HTML;
  await check();
  ok(boardText().includes('**TOP**  ·'), 'normal edits after');
}

// 5d2. someone types and Discord turns some of the deletes away for a moment: they're done in the same check
{
  const old = ultState().ids.slice();
  ult().push({id: newId(), author: {id: '999', bot: false}, content: 'hi deletes'});
  deletesLimited = 3;
  await check();
  ok(!old.some(id => ult().some(m => m.id === id)) && deletesLimited === 0,
     'deletes turned away for a moment are tried again: no old copy left standing');
}

// 5e. Cloudflare blocks the #pf-mercs webhook for a check: that board's check fails, the ultimate board still updates
hookBlocked = true;
html = HTML.replace(/The Omega Protocol \(Ultimate\)/g, 'The Omega Protocol (Savage)');
let blockedErr = '';
try { calls.length = 0; await ctx.check_(true); } catch (e) { blockedErr = e.message; }
clock.now += 60000;
hookBlocked = false;
ok(/1015/.test(blockedErr) && !boardText().includes('**TOP**  ·'), 'webhook blocked: that check fails, the ultimate board still updates');
html = HTML;
await check();
ok(boardText().includes('**TOP**  ·'), 'webhook back: both boards carry on');

// 6. owner's 🛑 turns off only the pings: both boards keep updating
const boardState = () => JSON.parse(ctx.props.board);
const pings = () => merc().filter(m => (m.content || '').startsWith(`<@${OWNER}>`));
const timerText = () => merc().find(m => m.id === boardState().timerId).content;
const forgetPings = () => {
  const seen = JSON.parse(ctx.props.seen);
  for (const s of Object.values(seen)) delete s.pinged;
  ctx.props.seen = JSON.stringify(seen);
};
require('vm').runInContext("PING_FIGHTS.push('Dancing Mad (Ultimate)')", ctx);  // the snapshot's 8M Dancing Mad party
let timer = boardState().timerId;
reactions[timer] = (reactions[timer] || []).concat([OWNER]);
await check();
ok(pings().length === 0, 'no ping while the owner\'s 🛑 is on');
ok(calls.some(c => c.includes('xivpf')) && calls.some(c => c.includes(ULT_CH)), 'both boards still update with pings off');
ok(/Pings off/.test(timerText()) && !/put your/.test(timerText()), 'countdown says pings off');
ok(!/Paused/.test(JSON.stringify(channels)), 'nothing says paused');
reactions[timer] = [BOT_ID];
await check();
ok(pings().length === 0, 'turning pings back on doesn\'t ping old parties');
ok(!/Pings off/.test(timerText()), 'countdown back to normal');
forgetPings();
await check();
ok(pings().length >= 1 && pings()[0].allowed_mentions.users[0] === OWNER, 'a new big party pings the owner again');
// pings off, then someone types: the countdown moves under the board without the 🛑, pings stay off
reactions[boardState().timerId].push(OWNER);
await check();
merc().push({id: newId(), author: {id: '999', bot: false}, content: 'hi'});
await check();
timer = boardState().timerId;
ok(!reactions[timer].includes(OWNER) && boardState().muted, 'pings stay off after the countdown moved');
await check();
ok(/put your/.test(timerText()), 'moved countdown says how to turn pings back on');
forgetPings();
const before6 = pings().length;
await check();
ok(pings().length === before6, 'still no new ping after the move');
reactions[timer].push(OWNER);
await check();
reactions[timer] = [BOT_ID];
await check();
ok(!boardState().muted && !/Pings off/.test(timerText()), 'on and off again turns pings back on');

// 9. merc board pictures: an edit keeps the ones the message has and uploads only new ones
{
  const st = () => JSON.parse(ctx.props.board);
  const boardMsg = () => merc().find(m => m.id === st().id);
  const picsShown = () => boardMsg().embeds.filter(e => (e.image || e.thumbnail)).length;
  const before = picsShown();
  ok(before > 0 && Object.keys(st().pics || {}).length > 0, `board pictures remembered (${Object.keys(st().pics || {}).length})`);
  ctx.props.board = JSON.stringify(Object.assign(st(), {sig: 'x'}));  // as if the board changed
  uploadsSent = 0;
  await check();
  ok(uploadsSent === 0 && picsShown() === before, `edit kept the pictures, nothing uploaded (${uploadsSent} uploads, ${picsShown()} shown)`);
  forgetKept = true;
  ctx.props.board = JSON.stringify(Object.assign(st(), {sig: 'x'}));
  uploadsSent = 0;
  await check();
  forgetKept = false;
  ok(uploadsSent > 0 && picsShown() === before, `Discord dropped them: sent again with uploads (${uploadsSent} uploads, ${picsShown()} shown)`);
  // a new party with new art: only that picture is uploaded
  const pics = st().pics;
  const dropped = Object.keys(pics)[0];
  delete pics[dropped];
  ctx.props.board = JSON.stringify(Object.assign(st(), {sig: 'x', pics}));
  uploadsSent = 0;
  await check();
  ok(uploadsSent === 1 && picsShown() === before, `one picture not on the message: one upload (${uploadsSent})`);
}

// 7. properties stay small
for (const [k, v] of Object.entries(ctx.props)) if (v.length > 6000) console.log(`  note: property ${k} is ${v.length} chars`);
ok(Object.values(ctx.props).every(v => v.length < 9000), 'all properties under 9 KB');

// 8. rounds: with room for 1 to start, Discord's X-RateLimit-Remaining sizes the next round, same check
const ctx2 = bot.load({
  webhook: `https://discord.com/api/webhooks/${HOOK}/fake-token_x`,
  token: TOKEN,
  fetch: fakeFetch,
  clock,
  console: {log: () => {}, warn: (...a) => console.log('  warn:', ...a)},
  props: Object.assign({}, ctx.props),
  replace: [
    ["const ULT_CHANNEL_ID = '1578413380136345682';", `const ULT_CHANNEL_ID = '${ULT_CH}';`],
    ['const ULT_EDITS_AT_ONCE = 3;', 'const ULT_EDITS_AT_ONCE = 1;'],
  ],
});
ultBucket = {limit: 5, left: 5, resetAt: 0};
staleAll(ctx2);
turnedAway = 0;
calls.length = 0;
await ctx2.check_(true);
clock.now += 60000;
ok(ultPatches().length === n5 && turnedAway === 0, `all ${n5} edits, 1 + 4 and the rest once Discord has room again, none turned away`);
ok(JSON.parse(ctx2.props.ult).sigs.every(x => x !== 'x'), 'all up to date in one check');
// 8b. when there's room again soon enough, what's left goes at the end of the same check
{
  ok(n5 > 5 && n5 <= 10, `a second round has something to do (${n5} messages)`);
  ultBucket = {limit: 5, left: 5, resetAt: clock.now + 2000};
  staleAll(ctx2);
  turnedAway = 0;
  calls.length = 0;
  const t = clock.now;
  await ctx2.check_(true);
  ok(ultPatches().length === n5 && turnedAway === 0 && JSON.parse(ctx2.props.ult).sigs.every(x => x !== 'x'), `all ${n5} edits in one check, in two goes, none turned away`);
  ok(clock.now - t <= 2500, `after a short wait (${clock.now - t} ms)`);
  clock.now += 60000;
}
ultBucket = null;

// 10. ult pings: a line under the board pings each person when a party comes up needing its caster or phys ranged
{
  const lines = () => ult().filter(m => /^(<@\d+> )+🔔 /.test(m.content || ''));
  const lineOf = u => lines().find(m => m.content.split(' 🔔 ')[0].includes(`<@${u}>`)) || {content: '', allowed_mentions: {}};
  const users = m => JSON.stringify(m.allowed_mentions.users || []);
  const tops = m => rowsOf(m).filter(r => r.Fight === 'TOP').length;
  const ps = () => JSON.parse(ctx.props.ultping);
  const laterId = (a, b) => a.length !== b.length ? a.length > b.length : a > b;
  const footId = () => ultState().sw && ultState().sw.id;  // the row of switches
  const footer = () => ult().find(m => m.id === footId());
  const listMsgs = () => ultState().ids.filter((id, k) => ultState().kinds[k] === 't').map(id => ult().find(m => m.id === id)).filter(Boolean);
  const status = () => ({content: listMsgs().map(m => m.content).join('\n')});
  const lr = name => rowsOf(status()).find(r => r.Leader === name) || {};  // a party's row in the list
  const rowAbove = () => {  // the row of switches above the board, the list under the board
    const st = ultState();
    return Boolean(st.sw) && st.ids.length > 0 && laterId(st.ids[0], st.sw.id) && /^b+t+$/.test(st.kinds.join('')) &&
           ult().findIndex(m => m.id === st.sw.id) < ult().findIndex(m => m.id === st.ids[0]);
  };
  const noMore = () => !/…and|more on|\+\d+ more/.test(JSON.stringify(ult()));
  const head = () => status().content.split('\n')[0].replace(/  ·  \[⬆ switches\]\(<[^>]+>\)$/, '');  // (without the link up)
  const rows = () => ult().filter(m => /Stop a fight/.test(m.content || ''));
  const sw = e => {  // who has that switch on, on the row
    const key = e === '🛑' ? footId() : `${footId()} ${e}`;
    return (reactions[key] = reactions[key] || []);
  };
  const stops = () => sw('🛑');
  const take = (e, id) => { const l = sw(e); l.splice(l.findIndex(u => (u.id || u) === id), 1); };
  const ultPosts = () => calls.filter(c => c.startsWith(`post ${BOT_API}/channels/${ULT_CH}/messages`));
  const reads = () => calls.filter(c => c.startsWith('get ') && c.includes(`/channels/${ULT_CH}/messages/`) && c.includes('/reactions/'));
  const botReacted = () => ult().filter(m => Object.entries(reactions).some(([k, who]) => k.split(' ')[0] === m.id && who.includes(BOT_ID)));
  const SWITCHES = ['🛑', '⛔', '1️⃣', '2️⃣', '3️⃣', '4️⃣', '5️⃣', '6️⃣', '7️⃣'];
  // new parties: copies of a TOP listing (a reaper in; tanks, healers, melee, phys ranged, caster open) under other names
  const i0 = HTML.indexOf('Nakano Miku');
  const at = HTML.lastIndexOf('class="listing"', i0);
  const block = HTML.slice(at, HTML.indexOf('class="listing"', i0));
  const parties = (...list) => HTML.slice(0, at) +
      list.map(([name, edit]) => (edit || (b => b))(block.replace(/Nakano Miku/g, name))).join('') + HTML.slice(at);
  const fillCaster = b => b.replace('class="slot dps" title="BLM SMN RDM PCT"', 'class="slot filled dps" title="PCT"');
  const fillBoth = b => fillCaster(b).replace('class="slot dps" title="BRD MCH DNC"', 'class="slot filled dps" title="MCH"');
  const casterIn = b => b.replace('class="slot filled dps" title="RPR"', 'class="slot filled dps" title="BLM"');
  const bothIn = b => casterIn(b).replace('class="slot dps" title="BRD MCH DNC"', 'class="slot filled dps" title="DNC"');
  const ALL_DPS = 'MNK DRG NIN SAM RPR VPR BRD MCH DNC BLM SMN RDM PCT';
  const anyDps = b => b.replace('title="BRD MCH DNC"', `title="${ALL_DPS}"`).replace('title="BLM SMN RDM PCT"', `title="${ALL_DPS}"`);
  const asDsr = b => b.replace(/The Omega Protocol/g, "Dragonsong's Reprise");

  html = HTML;
  await check();
  ok(lines().length === 0, 'ult: parties already up when the pings started are never pinged');
  ok(Object.keys(ps().pinged).length >= 8, `ult: they were noted instead (${Object.keys(ps().pinged).length})`);
  ok(footer().content === `-# 🛑 = stop <@${OWNER}> pings  ·  ⛔ = stop asmrcrying pings\n` +
     '-# Stop a fight: 1️⃣ UCoB  2️⃣ FRU  3️⃣ Dancing Mad  4️⃣ DSR  5️⃣ TOP  6️⃣ UwU  7️⃣ TEA', 'ult: the row of switches: ' + footer().content);
  ok(head() === `-# 🔔 <@${OWNER}>: every fight  ·  asmrcrying: not found in the server yet`, 'ult: the list under it says who gets pinged: ' + head());
  ok(/\n\*\*TOP\*\*  ·  \S+ (?:NA|EU)  ·  \d+ part(y|ies) with 🔮 caster \+ 🏹 phys ranged open\n```\nProg +Point +DC +Fill +Leader +Description\n/
       .test(status().content), 'ult: ...then a table per fight: ' + status().content.split('\n').slice(1, 5).join(' / '));
  const onBoard = boardRows().length;
  const wanted = ctx.ultOnePerParty_(ctx.parseListings(HTML, ['Aether', 'Crystal', 'Dynamis', 'Primal', 'Chaos', 'Light'])
      .filter(l => /\(Ultimate\)$/.test(l.duty)))
      .filter(l => boardRows().some(r => r.Leader === l.creator.split(' @ ')[0] && r.DC === l.dc) && ctx.ultWantsBoth_(l));
  ok(wanted.length >= 8 && wanted.length < onBoard && rowsOf(status()).length === wanted.length &&
     wanted.every(l => rowsOf(status()).some(r => r.Leader === l.creator.split(' @ ')[0] && r.DC === l.dc)),
     `ult: the list has every party on the board with both open, and only those (${rowsOf(status()).length} of ${onBoard})`);
  ok(rowsOf(status()).every(r => r.DC && (r.Prog || r.Point) && /^\d\/\d$/.test(r.Fill) && r.Leader),
     'ult: every row has its prog point, data center, fill and leader');
  ok(listMsgs().every(m => m.content.length <= 2000) && noMore(), `ult: ${listMsgs().length} list messages, none too long, no "more"`);
  ok(rowAbove(), 'ult: the row is above the board, the list under it');
  ok(status().content.split('\n')[0].endsWith(`  ·  [⬆ switches](<https://discord.com/channels/${GUILD}/${ULT_CH}/${footId()}>)`),
     'ult: the list links up to the row');
  ok(SWITCHES.every(e => sw(e).includes(BOT_ID)), "ult: the bot's switches are all on the row");
  ok(botReacted().length === 1, "ult: the bot's reactions are on the row only");
  await check();
  ok(!reads().length && !calls.some(c => c.startsWith('put ')), 'ult: nothing on: no reaction reads, nothing put again');

  // one open slot that takes either (a melee in the caster's place): can't be both, so it doesn't count
  const oneSlot = b => b.replace('class="slot dps" title="BLM SMN RDM PCT"', 'class="slot filled dps" title="SAM"')
      .replace('title="BRD MCH DNC"', `title="${ALL_DPS}"`);
  html = parties(['Pingme Test'], ['Flexy Test', anyDps], ['Casty Test', casterIn], ['Full Test', bothIn], ['Oneslot Test', oneSlot]);
  await check();
  const p1 = lineOf(OWNER);
  ok(lines().length === 1 && p1.content.startsWith(`<@${OWNER}> 🔔 2 new parties with the caster and phys ranged spots open\n\`\`\`\nFight  Prog `),
     'ult: new parties with both open get one ping line, a table: ' + p1.content);
  const pr = n => rowsOf(p1).find(r => r.Leader === n) || {};
  ok(tops(p1) === 2 && pr('Pingme Test').DC === 'Light' && pr('Pingme Test').Fill === '1/8' && pr('Flexy Test').Leader &&
     !pr('Casty Test').Leader && !pr('Full Test').Leader && !pr('Oneslot Test').Leader,
     '"any DPS" slots count; a caster already in, both in, or one slot for both: no ping');
  ok(users(p1) === JSON.stringify([OWNER]), 'ult: only the owner is mentioned (the friend not found yet)');
  ok(ult()[ult().length - 1] === p1, 'ult: the line is under the board');
  ok(!/\/tell/.test(p1.content), 'ult: no /tell in the line');
  ok(lr('Pingme Test').Leader && lr('Flexy Test').Leader && !lr('Casty Test').Leader && !lr('Full Test').Leader && !lr('Oneslot Test').Leader,
     'ult: the list has the same ones');
  await check();
  ok(lines().length === 1 && !ultPosts().length, 'ult: no second ping for the same parties');

  // the stray clean-up leaves the line alone
  ult().push({id: newId(), author: {id: BOT_ID, bot: true}, content: 'old board 2'});
  await check();
  ok(!ult().some(m => m.content === 'old board 2') && lines().length === 1, 'ult: clean-up deletes the stray, keeps the line');

  // someone types: the board moves down, the line moves under it without pinging again; the row stays
  const rowNow = footId();
  ult().push({id: newId(), author: {id: '999', bot: false}, content: 'hi again'});
  await check();
  ok(lines().length === 1 && ult()[ult().length - 1] === lineOf(OWNER), 'ult: the line moved under the board');
  ok(users(lineOf(OWNER)) === '[]' && tops(lineOf(OWNER)) === 2, 'ult: ...without pinging again');
  ok(footId() === rowNow && SWITCHES.every(e => sw(e).includes(BOT_ID)) && !calls.some(c => c.startsWith('put ')),
     "ult: the row stays put with the bot's switches (none put again)");
  ok(rows().length === 1 && rowAbove(), 'ult: one row of switches, above the board');

  // a party fills a member: the line says so (same message); one takes its caster: it comes off the line and the list
  const plusTank = b => b.replace('class="slot tank" title="PLD WAR DRK GNB"', 'class="slot filled tank" title="WAR"')
      .replace('<div class="total">1/8</div>', '<div class="total">2/8</div>');
  const lineId = lineOf(OWNER).id;
  html = parties(['Pingme Test', plusTank], ['Flexy Test', anyDps]);
  await check();
  ok(lines().length === 1 && lineOf(OWNER).id === lineId && (rowsOf(lineOf(OWNER)).find(r => r.Leader === 'Pingme Test') || {}).Fill === '2/8' &&
     !ultPosts().length, 'ult: a party gets a member: the line is edited to say so (no new ping)');
  html = parties(['Pingme Test', plusTank], ['Flexy Test', b => anyDps(fillCaster(b))]);
  await check();
  ok(lines().length === 1 && lineOf(OWNER).id === lineId && tops(lineOf(OWNER)) === 1 && /🔔 New party/.test(lineOf(OWNER).content) &&
     !lr('Flexy Test').Leader, 'ult: a party gets its caster: off the line and the list');
  await check();
  ok(!calls.some(c => c.startsWith(`patch ${BOT_API}/channels/${ULT_CH}/messages/${lineId}`)), 'ult: nothing changed: the line is left alone');
  html = parties(['Pingme Test'], ['Two Test'], ['Three Test']);
  await check();
  ok(lines().length === 1 && tops(lineOf(OWNER)) === 2 && /🔔 2 new parties/.test(lineOf(OWNER).content) && !ult().some(m => m.id === lineId),
     'ult: two new parties share one new line, the old line is deleted');
  html = parties(['Pingme Test'], ['Two Test'], ['Three Test'], ['Four Test']);
  await check();
  ok(lines().length === 1 && tops(lineOf(OWNER)) === 1 && users(lineOf(OWNER)) === JSON.stringify([OWNER]),
     'ult: another new party replaces the line (still only one)');
  html = parties(['Pingme Test'], ['Two Test'], ['Three Test'], ['Four Test', fillCaster]);
  await check();
  ok(lines().length === 0 && !lr('Four Test').Leader, "ult: its caster joined: the line's last party is gone, so the line is deleted");
  html = parties(['Pingme Test'], ['Two Test'], ['Three Test'], ['Four Test']);
  await check();
  ok(lines().length === 0 && lr('Four Test').Leader, "ult: a party that opens both again is listed, but not pinged twice");
  html = parties(['Pingme Test'], ['Two Test'], ['Three Test'], ['Four Test'], ['Old Test']);
  await check();
  const oldLine = lineOf(OWNER).id;
  ok(lines().length === 1 && tops(lineOf(OWNER)) === 1, 'ult: one more party: a line for it');
  for (let k = 0; k < 14; k++) await check();
  ok(lines().length === 1 && lineOf(OWNER).id === oldLine, 'ult: the line is still there 14 minutes on');
  await check();
  ok(lines().length === 0 && lr('Old Test').Leader && !ultPosts().length, 'ult: 15 minutes on, the line goes; the party stays on the list');
  await check();
  ok(lines().length === 0, 'ult: ...and it is not pinged again');
  html = parties(['Pingme Test'], ['Two Test'], ['Three Test'], ['Four Test']);
  await check();

  // the owner's 🛑 on the row: no pings, the list says so
  stops().push(OWNER);
  await check();
  ok(head().startsWith(`-# 🔕 <@${OWNER}>: pings stopped`) && !/again/.test(status().content), "ult: owner's 🛑 on: the list says stopped");
  ok(!footer().content.includes('🔕'), "ult: the row itself doesn't change");
  await check();
  ok(!reads().length, 'ult: the same reactions as last check: not read again');
  html = parties(['Muted Test']);
  await check();
  ok(lines().length === 0, "ult: no ping while the owner's 🛑 is on");
  ok(calls.some(c => c.includes('xivpf')) && /Muted Test/.test(JSON.stringify(ult())), 'ult: the board still updates');
  take('🛑', OWNER);
  await check();
  ok(!(`${OWNER} 🛑` in ps().off) && !/stopped/.test(head()), 'ult: taking it off turns pings back on');
  ok(lines().length === 0, "ult: the party that came up meanwhile isn't pinged");

  // stopped, then someone types: the board moves, the row keeps the owner's 🛑
  stops().push(OWNER);
  await check();
  ult().push({id: newId(), author: {id: '999', bot: false}, content: 'hi 3'});
  await check();
  await check();
  ok(`${OWNER} 🛑` in ps().off && stops().includes(OWNER) && !/again/.test(status().content) && /^-# 🔕/.test(head()),
     "ult: someone typed: the row and the owner's 🛑 on it stay (no undo note)");
  // someone deletes the row: a new one above the board (without the 🛑), pings stay stopped
  const deletedRow = footId();
  ult().splice(ult().findIndex(m => m.id === deletedRow), 1);
  await check();
  await check();
  ok(footId() && footId() !== deletedRow && `${OWNER} 🛑` in ps().off && !stops().includes(OWNER) && rows().length === 1 && rowAbove(),
     'ult: the row deleted: a new one above the board, pings stay stopped');
  ok(/\n-# \(the switches were posted again: to undo one from before, put it on and take it off again\)\n/.test(status().content),
     'ult: ...and the list says how to undo');
  for (let k = 0; k < 30; k++) await check();
  ok(!/again/.test(status().content) && `${OWNER} 🛑` in ps().off && /^-# 🔕/.test(head()),
     'ult: half an hour on, the hint goes (pings still stopped, the list says so)');
  html = parties(['Moved Test']);
  await check();
  ok(lines().length === 0, 'ult: still no pings');
  stops().push(OWNER);
  await check();
  take('🛑', OWNER);
  await check();
  ok(!(`${OWNER} 🛑` in ps().off) && !/stopped|again/.test(status().content), 'ult: on and off again turns them back on');
  html = parties(['Back Test']);
  await check();
  ok(lines().length === 1, 'ult: a new party pings again');
  html = HTML;
  await check();
  ok(lines().length === 0, 'ult: the line is deleted when its party leaves');

  // a fight's number: stops only that fight, only for whoever put it on
  sw('5️⃣').push(OWNER);
  sw('4️⃣').push('999888777666555444');  // someone else's: does nothing
  await check();
  ok(head().startsWith(`-# 🔔 <@${OWNER}>: UCoB, FRU, Dancing Mad, DSR, UwU, TEA  ·  `), "fight: the list says the owner's TOP pings are stopped: " + head());
  html = parties(['Top Test'], ['Dsr Test', asDsr]);
  await check();
  ok(lines().length === 1 && tops(lineOf(OWNER)) === 0 && rowsOf(lineOf(OWNER)).some(r => r.Fight === 'DSR'),
     'fight: a new TOP party is skipped, a DSR one still pings: ' + lineOf(OWNER).content);
  ok(!/Top Test/.test(status().content) && /Dsr Test/.test(status().content), "fight: nobody gets TOP: it's not on the list");
  html = parties(['Top Test'], ['Dsr Test', asDsr], ['Top Two']);
  await check();
  ok(lines().length === 1 && !ultPosts().length, 'fight: only TOP came up: no ping');
  take('5️⃣', OWNER);
  await check();
  ok(head().startsWith(`-# 🔔 <@${OWNER}>: every fight`) && /Top Two/.test(status().content), 'fight: taking it off turns TOP back on');
  html = parties(['Top Test'], ['Dsr Test', asDsr], ['Top Two'], ['Top Three']);
  await check();
  ok(tops(lineOf(OWNER)) === 1, 'fight: TOP pings again');
  html = HTML;
  await check();

  // the friend (ULT_FRIEND): found by username, pinged on their own line; their ⛔ stops theirs
  const FRIEND = '222333444555666777';
  const tried = JSON.parse(ctx.props.ultping);
  tried.friend.tried = Math.floor(clock.now / 1000) - 600;  // looked up 10 minutes ago
  ctx.props.ultping = JSON.stringify(tried);
  members.push({user: {id: FRIEND, username: 'asmrcrying', global_name: 'ASMR crying'}});
  await check();
  ok(!ps().friend.id, 'friend: looked up at most once an hour');
  const st = ps();
  st.friend.tried = 0;
  ctx.props.ultping = JSON.stringify(st);
  await check();
  ok(ps().friend.id === FRIEND, 'friend: found by username in the server');
  ok(footer().content.startsWith(`-# 🛑 = stop <@${OWNER}> pings  ·  ⛔ = stop <@${FRIEND}> pings\n`), 'friend: the row @s them: ' + footer().content);
  ok(head().endsWith(`🔔 <@${FRIEND}>: every fight`), 'friend: and so does the list: ' + head());
  sw('⛔').push({id: '999888777666555444', username: 'someoneelse'});
  html = parties(['Duo Test']);
  await check();
  ok(lines().length === 1 && users(lines()[0]) === JSON.stringify([OWNER, FRIEND]) && tops(lines()[0]) === 1 &&
     lines()[0].content.startsWith(`<@${OWNER}> <@${FRIEND}> 🔔 `), "friend: a new party pings both on one line (someone else's ⛔ does nothing)");
  sw('⛔').push({id: FRIEND, username: 'asmrcrying'});
  await check();
  ok(head().includes(`🔕 <@${FRIEND}>: pings stopped`) && `${FRIEND} ⛔` in ps().off, 'friend: their ⛔ stops theirs: ' + head());
  html = parties(['Duo Test'], ['Solo Test']);
  await check();
  ok(ultPosts().length >= 1 && lines().length === 1 && users(lines()[0]) === JSON.stringify([OWNER]),  // (the list may grow by a message too)
     'friend: their ⛔ on: the new line pings only the owner');
  take('⛔', FRIEND);
  sw('6️⃣').push({id: FRIEND, username: 'asmrcrying'});  // the friend stops UwU: the owner still gets it
  await check();
  ok(!(`${FRIEND} ⛔` in ps().off) && head().endsWith(`🔔 <@${FRIEND}>: UCoB, FRU, Dancing Mad, DSR, TOP, TEA`),
     'friend: taking it off turns theirs back on; their number shows: ' + head());
  stops().push(OWNER);  // the owner's 🛑 on: only the friend
  await check();
  html = parties(['Duo Test'], ['Solo Test'], ['Friend Test']);
  await check();
  ok(ultPosts().length === 1 && lines().length === 1 && users(lines()[0]) === JSON.stringify([FRIEND]),
     "friend: owner's 🛑 on: the new line pings only the friend");
  html = parties(['Duo Test'], ['Solo Test'], ['Friend Test'], ['Uwu Test', b => b.replace(/The Omega Protocol/g, "The Weapon's Refrain")]);
  await check();
  ok(!ultPosts().length, "friend: a UwU party: the friend stopped UwU and the owner's 🛑 is on: nobody is pinged");
  ult().push({id: newId(), author: {id: '999', bot: false}, content: 'hi 4'});
  await check();
  await check();
  ok(lines().length === 1 && lines().every(m => users(m) === '[]' && laterId(m.id, footId())), 'friend: the line moved without pinging again');
  ok(`${OWNER} 🛑` in ps().off && `${FRIEND} 6️⃣` in ps().off && stops().includes(OWNER) && sw('6️⃣').some(u => (u.id || u) === FRIEND) &&
     !/again/.test(status().content), 'friend: the board moved, the row kept both their reactions');
  take('🛑', OWNER);
  take('6️⃣', FRIEND);
  await check();
  ok(!Object.keys(ps().off).length && head() === `-# 🔔 <@${OWNER}>: every fight  ·  🔔 <@${FRIEND}>: every fight` &&
     !/again/.test(status().content), 'friend: taking them off the row undoes both');
  // the list under the board goes in the board's order, FRU last; the numbers keep their fights
  {
    const as = duty => b => b.replace(/The Omega Protocol \(Ultimate\)/g, duty);
    html = parties(['Order Fru', as('Futures Rewritten (Ultimate)')], ['Order Tea', as('The Epic of Alexander (Ultimate)')],
                   ['Order Uwu', as("The Weapon's Refrain (Ultimate)")], ['Order Top'], ['Order Ucob', as('The Unending Coil of Bahamut (Ultimate)')]);
    await check();
    const places = ['UCoB', 'TEA', 'TOP', 'UwU', 'FRU'].map(f => status().content.search(new RegExp(`^\\*\\*${f}\\*\\*  ·`, 'm')));
    ok(places.every((p, i) => p >= 0 && (!i || p > places[i - 1])), 'order: the list goes UCoB, TEA, TOP, UwU, FRU: ' + places);
    ok(/1️⃣ UCoB  2️⃣ FRU  3️⃣ Dancing Mad  4️⃣ DSR  5️⃣ TOP  6️⃣ UwU  7️⃣ TEA/.test(rows()[0].content), 'order: the switches keep their numbers');
  }
  // the list under the board: NA on top, EU under it, the columns lined up in both
  {
    const inDc = (from, to) => b => b.replace(new RegExp(`data-centre="${from}"`, 'g'), `data-centre="${to}"`);
    const dc = (/data-centre="(\w+)"/.exec(block) || [])[1];
    html = parties(['Region Light', inDc(dc, 'Light')], ['Region Primal', inDc(dc, 'Primal')], ['Region Chaos', inDc(dc, 'Chaos')], ['Region Aether', inDc(dc, 'Aether')]);
    await check();
    const t = status().content;
    ok(/\*\*TOP\*\*  ·  🇺🇸 NA  ·  \d+ part/.test(t) && /\*\*TOP\*\*  ·  🇪🇺 EU  ·  \d+ part/.test(t), 'region: the list has a flag for each: ' + t.split('\n').filter(x => /^\*\*TOP/.test(x)).join(' / '));
    const spot = ['Region Aether', 'Region Primal', '🇪🇺 EU', 'Region Chaos', 'Region Light'].map(x => t.indexOf(x, t.indexOf('**TOP**')));
    ok(spot.every((p, i) => p >= 0 && (!i || p > spot[i - 1])), 'region: NA parties, then the EU ones: ' + spot);
    const heads = t.slice(t.indexOf('**TOP**')).split('\n').filter(x => /^Prog /.test(x));
    ok(heads.length >= 2 && heads[0] === heads[1], 'region: the columns line up in both');
  }
  html = HTML;
  await check();
  ok(lines().length === 0, 'all the test parties gone: no ping lines left');

  // the board grows by a message, then shrinks back: the row stays put all along
  const rowId = footId();
  const many = [];
  for (let k = 0; k < 40; k++) many.push([`Many${k} Test`]);  // enough for TOP to take a second message
  html = parties(...many);
  await check();
  await check();
  const grown = ultState().kinds.filter(x => x === 'b').length;
  ok(footId() === rowId && rows().length === 1 && rowAbove() && botReacted().length === 1 && botReacted()[0].id === rowId,
     `grow: the row stays put above the board (${grown} board messages)`);
  ok(rowsOf(status()).filter(r => /^Many\d+ Test$/.test(r.Leader)).length === 40 && listMsgs().every(m => m.content.length <= 2000) && noMore(),
     `grow: all 40 in the list (${listMsgs().length} list messages)`);
  html = HTML;
  await check();
  await check();
  const natural = ctx.ultMessages_(ctx.ultOnePerParty_(ctx.parseListings(HTML, ['Aether', 'Crystal', 'Dynamis', 'Primal', 'Chaos', 'Light'])
      .filter(l => /\(Ultimate\)$/.test(l.duty))), () => 0, clock.now).length;
  ok(grown > natural && footId() === rowId && boardMsgs().length === natural && rowAbove() && boardMsgs().every(m => m.content.length <= 2000),
     `shrink: the row stays put, the board back to ${natural} messages (from ${grown}), no spare`);
  ok(Object.values(ctx.props).every(v => v.length < 9000), 'ult: all properties still under 9 KB');

  // the bot's reaction on a board message (left from before): that message is posted again, without it
  const boardMsg = ultState().ids[1];
  reactions[boardMsg] = [BOT_ID, OWNER];
  await check();
  ok(!ult().some(m => m.id === boardMsg) && botReacted().length === 1 && botReacted()[0].id === rowId && footId() === rowId && rows().length === 1,
     'a stray reaction: its board message is posted again (the row stays put)');

  // a lot of parties: the board's card carries on in more cards, the list in more messages; every party shown
  const lots = [];
  for (let k = 0; k < 45; k++) lots.push([`Lots${k} Test`]);
  html = parties(...lots);
  await check();
  await check();
  const boardJson = JSON.stringify(ultState().ids.filter((id, k) => ultState().kinds[k] === 'b').map(id => ult().find(m => m.id === id)));
  ok(lots.every(([n]) => boardRows().some(r => r.Leader === n)) && /\*\*TOP\*\*  ·  .*\d+ parties  \(continued\)\n```\nProg /.test(boardMsgs().map(m => m.content).join('\n')),
     'lots: every party on the board, the TOP table carries on in another message');
  const lotsBoard = boardMsgs().length;
  ok(rowsOf(status()).filter(r => /^Lots\d+ Test$/.test(r.Leader)).length === 45 && listMsgs().length >= 2 &&
     listMsgs().every(m => m.content.length <= 2000) && /\(continued\)\n```\nProg /.test(status().content) && noMore(),
     `lots: all 45 in the list, over ${listMsgs().length} messages, the table carrying on under its column names`);
  const big = lines()[0] || {content: ''};
  ok(lines().length === 1 && big.content.length <= 2000 && Number((/🔔 (\d+) new parties/.exec(big.content) || [])[1]) === rowsOf(big).length,
     `lots: one ping line, its count matches its rows (${rowsOf(big).length})`);
  {
    const some = ctx.ultOnePerParty_(ctx.parseListings(html, ['Light']).filter(l => /^Lots\d+ Test/.test(l.creator)));
    const few = ctx.ultPingMessage_(some.slice(0, 3), [OWNER], true).content, more = ctx.ultPingMessage_(some.slice(0, 25), [OWNER], true).content;
    ok(/Leader +Description\n/.test(few) && rowsOf({content: few}).every(r => r.Description), 'ping line: with the descriptions');
    ok(/Leader\n/.test(more) && more.length <= 2000 && rowsOf({content: more}).length === 25, 'ping line: too many for that: all the parties, without their descriptions');
  }
  ok(rowAbove() && footId() === rowId && rows().length === 1, 'lots: still the same row of switches, the list under the board');
  html = HTML;
  await check();
  await check();
  ok(rowAbove() && listMsgs().every(m => !/Lots\d/.test(m.content)) && lines().length === 0,
     'lots: they leave: the list shrinks, the line goes');
  ok(boardMsgs().length < lotsBoard && boardMsgs().length <= natural + 1, `lots: the board shrinks back (${lotsBoard} -> ${boardMsgs().length} messages)`);

  // the same party on two data centers (seen from both, or a stale copy): one party, one row, one ping
  const onChaos = b => b.replace('data-centre="Light"', 'data-centre="Chaos"');
  html = parties(['Twice Test'], ['Twice Test', onChaos]);
  await check();
  const twiceLine = lines()[0] || {content: '', allowed_mentions: {}};
  ok(lines().length === 1 && rowsOf(twiceLine).filter(r => r.Leader === 'Twice Test').length === 1 &&
     rowsOf(status()).filter(r => r.Leader === 'Twice Test').length === 1 && (JSON.stringify(ult()).match(/Twice Test/g) || []).length === 3,
     'two data centers: one party (one ping row, one list row, one board row)');
  html = parties(['Twice Test', onChaos]);
  await check();
  ok(lines().length === 1 && (lines()[0].id === twiceLine.id || users(lines()[0]) === '[]'), 'two data centers: one copy goes: no second ping');
  html = HTML;
  await check();

  // parties noted under the hashes from before (with the data center in them) count as noted: no pings again
  const ulist = ctx.parseListings(HTML, ['Aether', 'Crystal', 'Dynamis', 'Primal', 'Chaos', 'Light']).filter(l => /\(Ultimate\)$/.test(l.duty));
  const nh = l => ctx.shortHash_(ctx.ultPartyKey_(l)).slice(0, 10), oh = l => ctx.shortHash_(ctx.listingKey(l)).slice(0, 10);
  const back = ps();
  let moved = 0;
  for (const l of ulist) {
    if (!(nh(l) in back.pinged)) continue;
    back.pinged[oh(l)] = back.pinged[nh(l)];
    delete back.pinged[nh(l)];
    moved++;
  }
  ctx.props.ultping = JSON.stringify(back);
  await check();
  ok(moved > 8 && lines().length === 0 && !ultPosts().some(() => lines().length), `old hashes: ${moved} parties carried over, none pinged again`);
}

// 11. from the one-message footer (it held the switches and the list): the switches get a row of their own,
// and the old footer and any board message with the bot's reactions are posted again
{
  const st = JSON.parse(ctx.props.ult);
  const nb = st.kinds.filter(x => x === 'b').length;
  const board = st.ids.slice(0, nb), after = [st.sw.id].concat(st.ids.slice(nb));
  const foot = {id: newId(), author: {id: BOT_ID, bot: true}, content: '-# 🛑 = stop ... Stop a fight: ...'};
  for (const id of after) ult().splice(ult().findIndex(m => m.id === id), 1);
  ult().splice(ult().findIndex(m => m.id === board[nb - 1]) + 1, 0, foot);  // the row and the list become one old footer
  ctx.props.ult = JSON.stringify({channel: st.channel, ids: board.concat(foot.id), sigs: st.sigs.slice(0, nb).concat('x'),
                                  edited: st.edited.slice(0, nb).concat(0), me: st.me});
  for (const k of Object.keys(reactions)) if (after.some(id => k.startsWith(id))) delete reactions[k];
  reactions[foot.id] = [BOT_ID, OWNER];
  reactions[`${foot.id} 5️⃣`] = [BOT_ID, OWNER];
  reactions[board[board.length - 1]] = [BOT_ID];  // the lone 🛑 on the last board message
  const ps = JSON.parse(ctx.props.ultping);
  ps.put = {id: foot.id, n: 9};
  delete ps.users;
  ctx.props.ultping = JSON.stringify(ps);
  await check();
  const now = JSON.parse(ctx.props.ult);
  const pnow = JSON.parse(ctx.props.ultping);
  const botOn = ult().filter(m => Object.entries(reactions).some(([k, who]) => k.split(' ')[0] === m.id && who.includes(BOT_ID)));
  ok(!ult().some(m => m.id === foot.id) && !ult().some(m => m.id === board[board.length - 1]), 'old footer: it and the board message with the lone 🛑 are gone');
  const laterId = (a, b) => a.length !== b.length ? a.length > b.length : a > b;
  ok(now.sw && /^b+t+$/.test(now.kinds.join('')) && laterId(now.ids[0], now.sw.id) && botOn.length === 1 && botOn[0].id === now.sw.id,
     "old footer: a row of switches above the board, the list under it; the bot's reactions only on the row");
  ok(`${OWNER} 🛑` in pnow.off && `${OWNER} 5️⃣` in pnow.off, 'old footer: what was on it stays on');
}

// 12. the older pings (one message per party, then one shared line) are cleared away
{
  const st = JSON.parse(ctx.props.ultping);
  const a = {id: newId(), author: {id: BOT_ID, bot: true}, content: `<@${OWNER}> 🔮 old style`};
  const b = {id: newId(), author: {id: BOT_ID, bot: true}, content: `<@${OWNER}> 🔮 old style 2`};
  const c = {id: newId(), author: {id: BOT_ID, bot: true}, content: `<@${OWNER}> 🔮 old line`};
  ult().push(a, b, c);
  st.alerts = {h1: a.id, h2: b.id};
  st.alert = {id: c.id, parties: ['x'], who: [OWNER]};
  ctx.props.ultping = JSON.stringify(st);
  await check();
  const now = JSON.parse(ctx.props.ultping);
  ok(![a, b, c].some(m => ult().includes(m)) && !now.alerts && !now.alert, 'older pings deleted');
}

// 13. old card messages in front of the board (from before): they go, as few messages as it takes; the row stays put
{
  html = HTML;
  await check();
  const st = JSON.parse(ctx.props.ult);
  const row = st.sw.id;
  const extra = [];
  for (let k = 0; k < 4; k++) extra.push({id: newId(), author: {id: BOT_ID, bot: true}, content: '', embeds: [{title: 'old card', description: 'x'}]});
  // four old card messages in front of the board's (as if posted before it): the board had more messages
  const first = ult().findIndex(m => m.id === st.ids[0]);
  ult().splice(first, 0, ...extra);
  ctx.props.ult = JSON.stringify(Object.assign(st, {ids: extra.map(m => m.id).concat(st.ids), sigs: extra.map(() => 'x').concat(st.sigs),
                                                    edited: extra.map(() => 0).concat(st.edited), kinds: extra.map(() => 'b').concat(st.kinds)}));
  await check();
  await check();
  await check();
  const now = JSON.parse(ctx.props.ult);
  ok(now.sw.id === row && !ult().some(m => (m.embeds || []).some(e => e.title === 'old card')),
     `old cards: gone, the row stayed put (${now.kinds.filter(x => x === 'b').length} board messages)`);
  ok(now.kinds.filter(x => x === 'b').length <= ctx.ultMessages_(ctx.ultOnePerParty_(ctx.parseListings(HTML, ['Aether', 'Crystal', 'Dynamis', 'Primal', 'Chaos', 'Light'])
      .filter(l => /\(Ultimate\)$/.test(l.duty))), () => 0, clock.now).length, 'old cards: as few board messages as it takes');
}

// 14. the row further up than the channel read (100 messages): its reactions are read on their own; it stays
{
  const ps = () => JSON.parse(ctx.props.ultping);
  const row = JSON.parse(ctx.props.ult).sw.id;
  for (let k = 0; k < 105; k++) ult().push({id: newId(), author: {id: '999', bot: false}, content: 'chat ' + k});
  await check();
  await check();
  ok(JSON.parse(ctx.props.ult).sw.id === row && ult().some(m => m.id === row), 'far up: the row stays');
  (reactions[row] = reactions[row] || []).push(OWNER);
  await check();
  ok(`${OWNER} 🛑` in ps().off && calls.includes(`get ${BOT_API}/channels/${ULT_CH}/messages/${row}`), 'far up: its reactions are still read (the row on its own)');
  reactions[row] = reactions[row].filter(u => u !== OWNER);
  await check();
  ok(!(`${OWNER} 🛑` in ps().off), 'far up: taking it off works too');
  ult().splice(ult().findIndex(m => m.id === row), 1);
  await check();
  await check();
  const now = JSON.parse(ctx.props.ult);
  ok(now.sw && now.sw.id !== row && ult().filter(m => /Stop a fight/.test(m.content || '')).length === 1 &&
     ult().findIndex(m => m.id === now.sw.id) < ult().findIndex(m => m.id === now.ids[0]), 'far up and deleted: a new row, above the board');
}

fs.writeFileSync(__dirname + '/out_channels.json', JSON.stringify(channels, null, 1));
ok(ctx.most <= 49, `never over Cloudflare's 50 web requests in a check (most: ${ctx.most})`);
console.log(fails ? `${fails} FAILED` : 'all passed');
process.exitCode = fails ? 1 : 0;
});
