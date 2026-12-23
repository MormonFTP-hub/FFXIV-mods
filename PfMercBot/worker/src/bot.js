/**
 * The PF Mercs boards: one live message in #pf-mercs listing every NA and EU Party Finder party that's paying
 * gil for mercs, grouped by fight with each duty's banner art, and a second board in ULT_CHANNEL_ID listing
 * every ultimate party with the phase it's on. It never pings anyone except the people named below.
 *
 * Runs on Cloudflare (index.js calls check_ every minute): reads https://xivpf.com/listings and edits the same
 * messages in place. Setup and deploy steps are in ../README.md.
 */
import {createHash} from 'node:crypto';
import {Buffer} from 'node:buffer';

// ============ settings ============
const MIN_PAY_MILLIONS = 0;  // only list parties offering at least this much (0 = every merc listing)
const DATA_CENTRES = ['Aether', 'Crystal', 'Dynamis', 'Primal', 'Chaos', 'Light'];  // NA, then EU: delete any you don't want
// These fights go at the bottom of the board, in this order (the last one is the very bottom).
const PIN_TO_BOTTOM = ["Dragonsong's Reprise (Ultimate)", 'The Omega Protocol (Ultimate)'];
// Pings this one Discord user (right-click your name > Copy User ID) when a party in PING_FIGHTS offers
// more than PING_OVER_MILLIONS. Nobody else is ever pinged. '' turns it off. This user is
// also the only one whose 🛑 under the countdown turns those pings off (the boards keep going).
const PING_USER_ID = '161345179222147072';
const PING_FIGHTS = ["Dragonsong's Reprise (Ultimate)", 'The Omega Protocol (Ultimate)'];
const PING_OVER_MILLIONS = 5;
// On the ultimate board (below): a line under it pings PING_USER_ID when a party comes up with both its caster
// and its phys ranged spot open (nobody on either kind of job yet, and two open slots that take them; "any DPS" counts).
// The row of switches under the board: their 🛑 stops these pings, and a fight's number stops that fight's
// (ULT_PING_FIGHTS, further down). false turns it off.
const ULT_PINGS = true;
// A friend who gets those ultimate pings too (never the merc ones): their Discord username (the bot looks
// up their id). Their own FRIEND_EMOJI on the switches stops theirs, and the numbers work for them too.
// Anyone else's does nothing. '' turns it off.
const ULT_FRIEND = 'asmrcrying';
const FRIEND_EMOJI = '⛔';
// The ultimate prog board: every ultimate party on DATA_CENTRES with the phase it's on, posted by the bot
// in this channel (right-click the channel > Copy Channel ID). '' turns it off.
const ULT_CHANNEL_ID = '1578413380136345682';
// ==================================

const LISTINGS_URL = 'https://xivpf.com/listings';
const REGIONS = {Aether: 'NA', Crystal: 'NA', Dynamis: 'NA', Primal: 'NA', Chaos: 'EU', Light: 'EU'};
const REGION_FLAGS = {NA: '🇺🇸', EU: '🇪🇺'};
const BOT_NAME = 'PF Mercs';
const GONE_AFTER_MISSES = 2;  // xivpf sometimes drops a listing for one refresh; keep it on the board through one miss
const NEW_FOR_MS = 10 * 60 * 1000;  // parties first seen this recently get a 🆕
const FORGET_MS = 3 * 3600 * 1000;  // stop remembering a party this long after it was last seen
const CHECK_EVERY_S = 60;  // how often index.js runs a check, for the "next refresh" countdown
const BOARD_LAYOUT = 3;  // bump when the layout changes, so the board is re-sent once
const LOOKUPS_PER_CHECK = 4;  // Lodestone searches per check, for new party leaders' Tomestone links
const GONE_STALE_MIN = 6;  // a listing not re-seen this long after its data center + category was refreshed is gone
const ULT_EDITS_AT_ONCE = 3;  // ultimate board edits sent together before Discord says how much room it has
const ULT_EDIT_WAIT_MS = 6000;  // the longest a check waits for room for the edits that are left (Discord: 5 per 5 s)...
const ULT_EDIT_ROUNDS = 6;  // ...and how many times
const ULT_LINE_KEEP_MIN = 15;  // the ping line is deleted this long after it pinged (its parties stay on the list)
const ULT_HINT_MIN = 30;  // how long the list says the switches were posted again
const MAX_FIGHTS = 9;  // Discord allows 10 embeds per message: the header plus 9 fights
const MAX_CHARS = 5800;  // ...and 6000 characters across all of them
const GOLD = 0xF1C40F;
const GIL_ICON = 'attachment://icon065002.png';  // the gil coin, shown on the board's header
const PAUSE_EMOJI = '🛑';  // the pings switch the bot puts under the countdown
const BOT_API = 'https://discord.com/api/v10';
const FIGHT_COLOURS = [0xE74C3C, 0x9B59B6, 0x3498DB, 0x1ABC9C, 0xE67E22, 0xE91E63, 0x2ECC71, 0x5865F2, 0xF39C12];
const ROLE_ICONS = {tank: '🛡️', healer: '💚', dps: '⚔️', flex: '❔', any: '❔'};


// --- what it runs on --------------------------------------------------------------------
// index.js hands these over (the tests hand over fakes):
//   fetch(url, {method, headers, contentType, payload}) -> {code, text, bytes, headers (lower-case names)};
//     HTTP errors come back as replies, and a payload that's an object goes as a form (with files)
//   props: strings kept for good: {all(), set(key, value), delete(key)}
//   cache: strings kept for a while: {get(key), put(key, value, seconds)}
//   sleep(ms)
let io = null;
let WEBHOOK_URL = '';  // #pf-mercs' webhook, and the PF Mercs bot's token: secrets on Cloudflare, never in this file
let DISCORD_BOT_TOKEN = '';

function configure(services, secrets) {
  io = services;
  WEBHOOK_URL = String(secrets.webhook || '').trim();
  DISCORD_BOT_TOKEN = String(secrets.token || '').trim().replace(/^Bot /, '');
}


// --- the every-minute check ----------------------------------------------------------

/** One check of both boards. A failure is logged and returned ({error}), or thrown with `throwErrors`. */
async function check_(throwErrors) {
  const startedAt = Date.now();
  stages_ = [['', startedAt]];
  sleptMs_ = 0;
  hashes_.clear();
  let error = null;
  try {
    await runPoll_(io.props, io.props.all(), startedAt);
  } catch (e) {
    if (throwErrors) throw e;
    error = e.message;
    console.warn(`Check failed: ${error}`);
  }
  logIfSlow_();
  return {error, waited: sleptMs_, stages: stagesText_()};
}

// Where a check's time went, for its log line.
let stages_ = [];
let sleptMs_ = 0;  // waiting out Discord's rate limits
function stage_(name) {
  stages_.push([name, Date.now()]);
}
/** "xivpf + channels 1.2 · leader lookups 0.0 · ...", in seconds. */
function stagesText_() {
  const s = ms => (ms / 1000).toFixed(1);
  const parts = stages_.slice(1).map(([name, t], i) => `${name} ${s(t - stages_[i][1])}`);
  return parts.join(' · ') + (sleptMs_ ? ` (Discord rate limits: ${s(sleptMs_)})` : '');
}
function logIfSlow_() {
  const total = Date.now() - stages_[0][1];
  if (total >= 20000) console.log(`Slow check, ${(total / 1000).toFixed(1)} s: ${stagesText_()}`);
}

async function runPoll_(props, stored, startedAt) {
  checkSettings_();
  const state = JSON.parse(stored.board || 'null');
  const hook = webhookId_();
  const mine = state && state.hook === hook;
  // The listings, and (as the bot) the latest messages in both boards' channels and the pings switch, all at once.
  const mercChannel = mine && botReady_() ? await channelId_(props, stored) : null;
  const switchUrl = await pingSwitchUrl_(state, props, stored);
  const [page, mercRead, ultRead, switchRead] = await fetchParallel_([
    {url: LISTINGS_URL},
    mercChannel && {url: `${BOT_API}/channels/${mercChannel}/messages?limit=100`, headers: botHeaders_()},
    ultReady_() && {url: `${BOT_API}/channels/${ULT_CHANNEL_ID}/messages?limit=100`, headers: botHeaders_()},
    switchUrl && {url: switchUrl, headers: botHeaders_()},
  ]);
  const mute = pingSwitch_(state, switchRead);  // the owner's 🛑: no pings, the boards keep going
  stage_('xivpf + channels');
  if (page.code !== 200) throw new Error(`xivpf answered HTTP ${page.code}`);
  const listings = parseListings(page.text, DATA_CENTRES);
  if (!listings.length) throw new Error('xivpf returned no listings on DATA_CENTRES (site down or changed?)');

  const now = Date.now();
  const cache = io.cache;
  const previous = JSON.parse(cache.get('board-parties') || '{}');  // last check's board, by key
  const seen = JSON.parse(stored.seen || '{}');  // key hash -> {first, last, miss}

  // xivpf keeps showing a listing until its timer runs out, even after the party fills or is taken
  // down. When someone with the plugin opens the Party Finder, every listing still up gets re-seen, so
  // a listing that wasn't re-seen while the rest of its data center + category was is gone.
  const groupOf = l => `${l.dc}|${l.category}`;
  const lastRefresh = {};  // group -> minutes since its freshest listing was seen
  for (const l of listings) lastRefresh[groupOf(l)] = Math.min(lastRefresh[groupOf(l)] ?? 999, l.seenAgo);
  const stale = l => l.seenAgo - lastRefresh[groupOf(l)] >= GONE_STALE_MIN;
  const listed = new Set(listings.map(listingKey));  // includes stale copies: those count as gone, not missing

  const live = {};  // parties that are still up, by key (a relisted party's old copy is skipped)
  for (const l of listings) if (!(listingKey(l) in live) && !stale(l)) live[listingKey(l)] = l;
  const fresh = {};  // the merc parties among them
  for (const [k, l] of Object.entries(live)) {
    if (isMerc(l) && (MIN_PAY_MILLIONS <= 0 || maxPay(l) >= MIN_PAY_MILLIONS)) fresh[k] = l;
  }
  const board = {};
  for (const [k, l] of Object.entries(fresh)) {
    const s = seen[shortHash_(k)] || (seen[shortHash_(k)] = {first: now});
    Object.assign(s, {last: now, miss: 0});
    board[k] = l;
  }
  for (const [k, l] of Object.entries(previous)) {  // keep a party that dropped off xivpf for a single check
    const s = seen[shortHash_(k)];
    if (!(k in fresh) && !listed.has(k) && s && ++s.miss < GONE_AFTER_MISSES) board[k] = l;
  }
  for (const [h, s] of Object.entries(seen)) if (now - s.last > FORGET_MS) delete seen[h];

  const firstSeen = l => seen[shortHash_(listingKey(l))].first;
  const parties = Object.values(board);
  const ults = ultReady_() ? Object.values(live).filter(isUltimate_) : [];
  const leaders = await lookupLeaders_(parties, props, stored);  // for the merc board's links (the ultimate board has none)
  stage_('leader lookups');
  // The ultimate board first, on its own: a board that fails doesn't keep the other from updating.
  let ultRest = null;  // sends the edits Discord had no room for yet, once the #pf-mercs board is done
  if (ultReady_()) {
    try {
      ultRest = await updateUltBoard_(ults, messagesFrom_(ultRead), now, props, stored);
    } catch (e) {
      console.warn(`The ultimate board didn't update: ${e.message}`);
    }
    stage_('ult: posts + clean-up');
  }
  const embeds = await buildBoard_(parties, firstSeen, leaders, now, props, stored);
  const sig = shortHash_(BOARD_LAYOUT + JSON.stringify(embeds));
  stage_('building the board');

  // Two messages: the board (the cards) and a one-line countdown under it. The board is edited only when
  // it changed (keeping the pictures it already has), the countdown every check. Edits never notify anyone.
  let boardId = mine ? state.id : null;
  let boardSig = mine ? state.sig : null;
  let pics = (mine && state.pics) || {};  // the board message's pictures: file name -> Discord attachment id
  let timerId = mine ? state.timerId : null;
  let reacted = mine ? state.reacted : null;  // the countdown that has the bot's pings switch on it
  const alerts = Object.assign({}, mine && state.alerts);  // key hash -> ping message id
  // Saved after every post, so a check that fails halfway (Discord has its moments) never loses track
  // of a message it already posted.
  const save = () => props.set('board', JSON.stringify({id: boardId, hook, sig: boardSig, pics, timerId, reacted, alerts,
                                                               muted: mute.muted, muteSeen: mute.seenOn}));
  // The channel's latest messages, read as the bot (webhooks can't): if anyone
  // typed below the board (even above a newer countdown), the board is posted again, and the pings and
  // countdown with it, so it's all back at the bottom. Our own out-of-date messages are deleted further down.
  const recent = messagesFrom_(mercRead);
  if (boardId && recent.some(m => m.webhook_id !== hook && laterId_(m.id, boardId))) {
    await discord_('delete', `/messages/${boardId}`);
    boardId = null;
  }
  let uploaded = 0;  // pictures sent with it, for the run's log
  if (boardId && boardSig !== sig) {
    const m = await sendBoard_('patch', boardId, embeds, pics);
    if (m) pics = m.pics, uploaded += m.uploaded;
    else boardId = null;
  }
  if (!boardId) {  // first board, someone deleted it, or it's moving back down
    const m = await sendBoard_('post', null, embeds, {});
    boardId = m.id;
    pics = m.pics;
    uploaded += m.uploaded;
  }
  boardSig = sig;
  save();
  stage_(mine && state.sig === sig && state.id === boardId ? 'board (unchanged)' : `sending the board (${uploaded} pictures uploaded)`);

  // Pings: a big enough offer on a PING_FIGHTS fight gets one short message mentioning PING_USER_ID
  // (only them), once per party. It's deleted when the party leaves the board, and moves under the
  // board (without pinging again) when the board is posted again. Discord ids grow with time, so
  // "older than the board" means "above it".
  const onBoard = {};  // key hash -> party
  for (const [k, l] of Object.entries(board)) onBoard[shortHash_(k)] = l;
  for (const [h, id] of Object.entries(alerts)) {
    if (h in onBoard && laterId_(id, boardId)) continue;
    await discord_('delete', `/messages/${id}`);
    delete alerts[h];
    if (h in onBoard) alerts[h] = (await discord_('post', '', pingMessage_(onBoard[h], false))).id;
    save();
  }
  for (const [h, l] of Object.entries(onBoard)) {
    if (!pingWorthy_(l) || seen[h].pinged) continue;
    if (!mute.muted) alerts[h] = (await discord_('post', '', pingMessage_(l, true))).id;
    seen[h].pinged = true;  // with pings off it's skipped for good: turning them back on doesn't bring up old parties
    save();
    props.set('seen', JSON.stringify(seen));
  }
  props.set('seen', JSON.stringify(seen));
  cache.put('board-parties', JSON.stringify(board), 21600);
  stage_('pings');
  if (ultRest) {
    try {
      await ultRest();
    } catch (e) {
      console.warn(`The ultimate board's last edits didn't go out: ${e.message}`);
    }
  }

  const t = Math.floor(now / 1000);
  const nextAt = Math.floor(startedAt / 1000) + CHECK_EVERY_S;
  const muteNote = !mute.muted ? '' : mute.seenOn === timerId ? '  ·  🔕 Pings off'
      : `  ·  🔕 Pings off (put your ${PAUSE_EMOJI} on and take it off again to turn them back on)`;
  const timer = `-# 🔄 Next refresh <t:${nextAt}:R>  ·  last refreshed <t:${t}:T>${muteNote}`;
  if (timerId && ![boardId, ...Object.values(alerts)].every(id => laterId_(timerId, id))) {  // it's above the board or a ping: replace it
    await discord_('delete', `/messages/${timerId}`);
    timerId = null;
  }
  if (timerId && !await discord_('patch', `/messages/${timerId}`, {content: timer, allowed_mentions: {parse: []}})) timerId = null;
  if (!timerId) timerId = (await discord_('post', '', {content: timer, username: BOT_NAME, allowed_mentions: {parse: []}})).id;
  save();
  if (botReady_() && reacted !== timerId && await botApi_('put', `/channels/${await channelId_(props, stored)}/messages/${timerId}/reactions/${encodeURIComponent(PAUSE_EMOJI)}/@me`)) {
    reacted = timerId;  // the pings switch, ready to click
    save();
  }
  // Anything else this webhook posted is out of date (old boards and countdowns, one-per-party alerts
  // from the first version): delete it. Messages handled above this check are skipped.
  const handled = new Set([boardId, timerId, ...Object.values(alerts), state && state.id, state && state.timerId,
                           ...Object.values((state && state.alerts) || {})]);
  for (const m of recent) if (m.webhook_id === hook && !handled.has(m.id)) await discord_('delete', `/messages/${m.id}`);

  stage_('countdown + tidying');
}

/**
 * Several fetches at once (falsy entries are skipped and come back as null). HTTP errors come back as
 * responses; a fetch that fails outright (site unreachable) throws.
 */
async function fetchParallel_(requests) {
  return Promise.all(requests.map(r => {
    if (!r) return null;
    const {url, ...options} = r;
    return io.fetch(url, options);
  }));
}

/** The messages in a channel read (GET .../messages), or [] if it didn't work. */
function messagesFrom_(r) {
  if (!r || r.code !== 200) {
    if (r && (r.code === 401 || r.code === 403)) {
      console.warn(`The Discord bot can't read a channel (HTTP ${r.code})`);
    }
    return [];
  }
  try {
    const messages = JSON.parse(r.text);
    return Array.isArray(messages) ? messages : [];
  } catch (e) {
    return [];  // not Discord's JSON (Cloudflare): try again next check
  }
}


// --- Discord webhook -------------------------------------------------------------------

function checkSettings_() {
  if (!/^https:\/\/(?:\w+\.)?discord(?:app)?\.com\/api\/webhooks\/\d+\/[\w-]+/.test(WEBHOOK_URL)) {
    throw new Error("The WEBHOOK_URL secret is missing or isn't a Discord webhook address (README)");
  }
}

function webhookBase_() {
  return WEBHOOK_URL.split('?')[0].replace(/\/+$/, '');
}

function webhookId_() {
  return webhookBase_().split('/webhooks/')[1].split('/')[0];
}

function botReady_() {
  return DISCORD_BOT_TOKEN !== '';
}

/** Whether Discord id a is newer than id b (ids are time-ordered numbers too big for JS numbers). */
function laterId_(a, b) {
  return a.length !== b.length ? a.length > b.length : a > b;
}

/** The webhook's channel id (the webhook knows it), or null if Discord didn't say. */
async function channelId_(props, stored) {
  const pk = 'channel:' + webhookId_();
  if (!stored[pk]) {
    const w = await io.fetch(webhookBase_(), {});
    if (w.code !== 200) return null;
    stored[pk] = JSON.parse(w.text).channel_id;
    props.set(pk, stored[pk]);
  }
  return stored[pk];
}

/** Discord wants bots to say who they are. */
function botHeaders_() {
  return {Authorization: 'Bot ' + DISCORD_BOT_TOKEN, 'User-Agent': 'DiscordBot (https://pf-mercs.lack-age-im.workers.dev, 1.0)'};
}

/** A Discord API call as the bot: the parsed reply ({} when there's none), or false if it failed. */
async function botApi_(method, path) {
  return botReply_(await io.fetch(BOT_API + path, {method, headers: botHeaders_()}));
}

/** A bot request's reply, parsed ({} when there's none), or false if it failed or there wasn't one. */
function botReply_(r) {
  if (!r) return false;
  const code = r.code;
  if (code === 401 || code === 403) console.warn(`The Discord bot was turned away (HTTP ${code})`);
  if (code < 200 || code >= 300) return false;
  try {
    return code === 204 ? {} : JSON.parse(r.text);
  } catch (e) {
    return false;  // not Discord's JSON (Cloudflare): try again next check
  }
}

/**
 * PING_USER_ID's switch for their pings: the bot puts a 🛑 under the countdown, and while their own 🛑 is
 * on it, no pings are sent and the countdown says so; both boards keep updating. Anyone else's 🛑 does
 * nothing. `read` is the reply from pingSwitchUrl_ (fetched with the listings).
 * Returns {muted, seenOn: the countdown their 🛑 was last seen on}.
 */
function pingSwitch_(state, read) {
  const was = {muted: Boolean(state && state.muted), seenOn: (state && state.muteSeen) || null};
  const users = botReply_(read);
  if (!state || !Array.isArray(users)) return was;  // no switch yet, or couldn't read it: it stays where it was
  if (users.some(u => u.id === PING_USER_ID)) return {muted: true, seenOn: state.timerId};
  // Not on this countdown. If it was, they took it off. A countdown posted since (it moves under the board
  // when people type) starts without their 🛑, so then the switch stays where it was.
  return state.muteSeen === state.timerId ? {muted: false, seenOn: null} : was;
}

/** Where the pings switch is read: the 🛑s under the countdown. Null when there's no switch. */
async function pingSwitchUrl_(state, props, stored) {
  if (!botReady_() || !/^\d{17,20}$/.test(PING_USER_ID) || !state || state.hook !== webhookId_() || !state.timerId) return null;
  const channel = await channelId_(props, stored);
  return channel && `${BOT_API}/channels/${channel}/messages/${state.timerId}/reactions/${encodeURIComponent(PAUSE_EMOJI)}?limit=100`;
}

async function discord_(method, path, payload, uploads) {
  const url = webhookBase_() + path + (method === 'post' ? '?wait=true' : '');
  const multipart = uploads && Object.keys(uploads).length > 0;
  let options = {method};  // a delete has no body
  if (multipart) options.payload = Object.assign({payload_json: JSON.stringify(payload)}, uploads);
  else if (payload) options = Object.assign(options, {contentType: 'application/json', payload: JSON.stringify(payload)});
  const r = await fetchRetrying_(url, options);
  const code = r.code;
  if (code >= 200 && code < 300) return code === 204 ? null : JSON.parse(r.text);
  if (code === 404 && method !== 'post') return null;  // someone deleted that message; fine
  throw new Error(`Discord ${method} failed, HTTP ${code}: ${r.text.slice(0, 300)}`);
}

/**
 * A message request as the bot (the ultimate board): the reply ({} when there's
 * none), or null if the message is gone. With `noWaiting`, false if Discord's rate limit turned it away.
 */
async function botSend_(method, path, payload, noWaiting) {
  const options = {method, headers: botHeaders_()};
  if (payload) Object.assign(options, {contentType: 'application/json', payload: JSON.stringify(payload)});
  const r = noWaiting ? await io.fetch(BOT_API + path, options) : await fetchRetrying_(BOT_API + path, options);
  const code = r.code;
  if (code === 429 && noWaiting) return false;  // rate limited: the caller tries again next check
  if (code >= 200 && code < 300) return code === 204 ? {} : JSON.parse(r.text);
  if (code === 404 && method !== 'post') return null;  // someone deleted that message; fine
  throw new Error(`Discord bot ${method} failed, HTTP ${code}: ${r.text.slice(0, 300)}`);
}

/** A Discord request, waiting out its rate limits. */
async function fetchRetrying_(url, options) {
  for (let attempt = 0; attempt < 4; attempt++) {
    const r = await io.fetch(url, options);
    if (r.code !== 429) return r;
    let limit = null;
    try {
      limit = JSON.parse(r.text);
    } catch (e) {
      // not Discord's own JSON: Cloudflare in front of Discord, briefly blocking the servers this runs on
    }
    if (!limit) throw new Error('Discord is briefly blocking these servers (Cloudflare 1015); trying again next minute');
    const wait = Math.min(Number(limit.retry_after) || 1, 10) * 1000 + 250;
    sleptMs_ += wait;
    await io.sleep(wait);
  }
  throw new Error('Discord kept rate limiting');
}

/**
 * Posts or re-sends the whole board. Discord's image proxy can't load XIVAPI, so the pictures (banners
 * and the gil icon) are uploaded with the message and referenced with attachment://. An edit keeps the
 * ones the message already has (`kept`: file name -> attachment id) and uploads only new ones: uploading
 * every picture again took 2-5 s a check. Pictures left out of `attachments` are dropped. If Discord
 * didn't show a kept picture, the edit is sent again with every picture uploaded. Returns the message
 * with `pics` (its pictures, for `kept` next time), or null if it's gone.
 */
async function sendBoard_(method, messageId, boardEmbeds, kept) {
  const embeds = JSON.parse(JSON.stringify(boardEmbeds));  // pictures that fail are dropped from this copy only
  const pictures = [];  // [embed, 'image' | 'thumbnail', file name]
  for (const e of embeds) {
    for (const key of ['thumbnail', 'image']) {
      if (e[key] && e[key].url.startsWith('attachment://')) pictures.push([e, key, e[key].url.slice('attachment://'.length)]);
    }
  }
  const attachments = [];
  const uploads = {};
  const added = new Set();
  for (const [, , file] of pictures) {
    if (added.has(file)) continue;
    if (kept && kept[file]) {
      attachments.push({id: kept[file]});
    } else {
      const blob = await iconBlob_(file);
      if (!blob) continue;
      const i = Object.keys(uploads).length;
      uploads[`files[${i}]`] = blob;
      attachments.push({id: i, filename: file});
    }
    added.add(file);
  }
  for (const [e, key, file] of pictures) {
    if (!added.has(file)) delete e[key];  // couldn't get that art this time: show it without
  }
  const body = {content: '', embeds, allowed_mentions: {parse: []}, attachments};
  if (method === 'post') body.username = BOT_NAME;
  let m;
  try {
    m = await discord_(method, method === 'post' ? '' : `/messages/${messageId}`, body, uploads);
  } catch (e) {
    if (!kept || !Object.keys(kept).length) throw e;
    console.log(`Discord turned the board's kept pictures away (${e.message.slice(0, 150)}): sent again with every picture uploaded`);
    return await sendBoard_(method, messageId, boardEmbeds, {});
  }
  if (!m) return m;
  m.uploaded = Object.keys(uploads).length;
  const shown = (m.embeds || []).every((e, i) => ['thumbnail', 'image'].every(key =>
      !(embeds[i] && embeds[i][key]) || (e[key] && /^https:/.test(e[key].url || ''))));
  if (!shown && kept && Object.keys(kept).length) {
    console.log("Discord didn't show the board's kept pictures: sent again with every picture uploaded");
    const again = await sendBoard_(method, messageId, boardEmbeds, {});
    if (again) again.uploaded += m.uploaded;
    return again;
  }
  // The pictures' attachment ids, for `kept` next time. Discord leaves pictures shown in an embed out of
  // the message's `attachments`, so they're read from the embeds' cdn links (.../attachments/channel/id/name).
  m.pics = {};
  for (const e of m.embeds || []) {
    for (const key of ['thumbnail', 'image']) {
      const x = e[key] && /\/attachments\/\d+\/(\d+)\/([^/?#]+)/.exec(e[key].url || '');
      if (x && added.has(x[2])) m.pics[x[2]] = x[1];
    }
  }
  for (const a of m.attachments || []) if (added.has(a.filename)) m.pics[a.filename] = a.id;
  return m;
}

/** A game icon as a file to upload, from the cache when it's been fetched lately. */
async function iconBlob_(file) {
  const hit = io.cache.get('icon:' + file);
  const bytes = hit ? new Uint8Array(Buffer.from(hit, 'base64')) : await fetchIcon_(file);
  if (!bytes) return null;
  if (!hit) io.cache.put('icon:' + file, Buffer.from(bytes).toString('base64'), 7 * 86400);
  return {bytes, type: 'image/png', name: file};
}

/** Downloads game icon `iconNNNNNN.png` from XIVAPI. */
async function fetchIcon_(file) {
  const id = Number(/\d+/.exec(file)[0]);
  const folder = String(Math.floor(id / 1000) * 1000).padStart(6, '0');
  try {
    const r = await io.fetch(`https://xivapi.com/i/${folder}/${String(id).padStart(6, '0')}.png`, {});
    if (r.code === 200 && r.bytes.length > 0) return r.bytes;
  } catch (e) {
    // XIVAPI unreachable: try again next time
  }
  return null;
}

// MD5 of the text, web-safe base64 without padding: parties are remembered by it (who was seen, who was
// pinged). Each check also remembers its hashes.
const hashes_ = new Map();
function shortHash_(s) {
  let h = hashes_.get(s);
  if (h === undefined) hashes_.set(s, h = createHash('md5').update(s, 'utf8').digest('base64url'));
  return h;
}


// --- the board ------------------------------------------------------------------------

/** The data center's region: 'NA', 'EU' (REGIONS), or the data center itself if it's not in there. */
function regionOf_(dc) {
  return REGIONS[dc] || dc;
}

/** The regions of these data centers, in order, each once. */
function regionsOf_(dcs) {
  return [...new Set(dcs.map(regionOf_))];
}

/** "🇪🇺 Light": the data center with its region's flag. */
function dcText_(dc) {
  const flag = REGION_FLAGS[regionOf_(dc)];
  return flag ? `${flag} ${dc}` : dc;
}

/** "🇪🇺 EU": a region with its flag. */
function regionText_(region) {
  return REGION_FLAGS[region] ? `${REGION_FLAGS[region]} ${region}` : region;
}

/** One header embed plus one embed per fight, biggest fights first (PIN_TO_BOTTOM last), each with its banner art. */
async function buildBoard_(parties, firstSeen, leaders, now, props, stored) {
  const fights = {};
  for (const l of parties) (fights[fightName_(l)] = fights[fightName_(l)] || []).push(l);
  const byPay = (a, b) => maxPay(b) - maxPay(a) || listingKey(a).localeCompare(listingKey(b));
  const pin = name => PIN_TO_BOTTOM.findIndex(p => p.toLowerCase() === name.toLowerCase());
  let groups = Object.entries(fights).map(([name, ls]) => ({name, ls: ls.sort(byPay)}))
      .sort((a, b) => b.ls.length - a.ls.length || byPay(a.ls[0], b.ls[0]));
  const pinned = groups.filter(g => pin(g.name) >= 0).sort((a, b) => pin(a.name) - pin(b.name));
  groups = groups.filter(g => pin(g.name) < 0);
  if (groups.length + pinned.length > MAX_FIGHTS) {  // more fights than Discord's embed limit: fold the smallest together
    const rest = groups.splice(Math.max(0, MAX_FIGHTS - 1 - pinned.length));
    groups.push({name: 'Other fights', ls: rest.flatMap(g => g.ls).sort(byPay), mixed: true});
  }
  groups = groups.concat(pinned);
  const used = new Set();
  for (const g of groups) {
    g.image = g.mixed ? null : await dutyImage_(g.name, props, stored);
    let c = colourIndex_(g.name);  // stable per fight, nudged along if another fight already has it
    while (used.has(c) && used.size < FIGHT_COLOURS.length) c = (c + 1) % FIGHT_COLOURS.length;
    used.add(c);
    g.colour = FIGHT_COLOURS[c];
  }

  // Shrink to fit Discord's 6000-character limit: shorter descriptions, then no profile links, then fewer rows.
  const levels = [[110, true, 24], [70, true, 24], [40, true, 24], [40, false, 24], [0, false, 24], [0, false, 5], [0, false, 2]];
  for (const [descMax, links, maxRows] of levels) {
    const opts = {descMax, links, maxRows, firstSeen, leaders, now};
    const embeds = [boardHeader_(parties)].concat(groups.map(g => fightEmbed_(g, opts)));
    if (embedChars_(embeds) <= MAX_CHARS && embeds.every(e => e.description.length <= 4096)) return embeds;
  }
  return [boardHeader_(parties)];
}

/** The board's title card. The countdown is its own message under the board (see runPoll_). */
function boardHeader_(parties) {
  const regions = regionsOf_(DATA_CENTRES);
  const e = {title: `💰  ${regions.join(' + ')} Merc Board`, url: LISTINGS_URL, color: GOLD, thumbnail: {url: GIL_ICON},
             footer: {text: 'Paying Party Finder listings · data from xivpf.com, FFLogs and the Lodestone'}};
  if (!parties.length) {
    e.description = `Nobody on ${regions.join(' or ')} is paying for mercs right now.`;
    return e;
  }
  const n = parties.length;
  const best = Math.max(...parties.map(maxPay));
  const perDc = regions.map(r => `${REGION_FLAGS[r] || '🌐'} ` + DATA_CENTRES.filter(dc => regionOf_(dc) === r)
      .map(dc => `${dc} **${parties.filter(l => l.dc === dc).length}**`).join('  ·  ')).join('\n');
  e.description = `### ${n} ${n === 1 ? 'party' : 'parties'} paying for help` +
                  (best ? `\nBest offer **${formatMillions(best)}**` : '') + `\n${perDc}\n-# 🆕 new in the last 10 min`;
  return e;
}

/** A fight's card: its parties one under another in the description (headings work there, not in fields). */
function fightEmbed_(g, opts) {
  const shown = g.ls.slice(0, opts.maxRows);
  const top = maxPay(g.ls[0]);
  const blocks = [`-# ${g.ls.length} ${g.ls.length === 1 ? 'party' : 'parties'}` + (top ? `  ·  best offer ${formatMillions(top)}` : '')];
  for (const l of shown) blocks.push(partyBlock_(l, opts, g.mixed));
  if (g.ls.length > shown.length) blocks.push(`*…and ${g.ls.length - shown.length} more on [xivpf.com](${LISTINGS_URL})*`);
  const e = {title: g.name, color: g.colour, description: blocks.join('\n\n')};
  if (g.image) e.image = {url: g.image};
  return e;
}

/**
 * One party. Top line (bold): pay, fill, data center. Then their text, open
 * roles, the /tell, and big Tomestone and FFLogs links.
 */
function partyBlock_(l, opts, showFight) {
  const pay = maxPay(l);
  const first = opts.firstSeen(l);
  const head = [`💰 ${pay ? formatMillions(pay) : '?'}`, `${l.filled}/${l.total}`, dcText_(l.dc)];
  const lines = [`**${head.join('  ·  ')}**` + (opts.now - first < NEW_FOR_MS ? '  🆕' : '')];
  if (showFight) lines.push(`**${dutyDisplay(l)}**`);
  if (opts.descMax > 0 && l.description) {
    const d = l.description.length > opts.descMax ? l.description.slice(0, opts.descMax - 1).trimEnd() + '…' : l.description;
    lines.push('> ' + escapeMarkdown(d));
  }
  const slots = openSlotsText_(l);
  lines.push((slots ? `Needs ${slots}  ·  ` : '') + `spotted <t:${Math.floor(first / 1000)}:R>`);
  lines.push('`' + tellCommand(l.creator) + '`');
  if (opts.links) lines.push('### ' + profileLinks_(l, opts.leaders));  // big, easy to hit
  return lines.join('\n');
}

function openSlotsText_(l) {
  return ['tank', 'healer', 'dps', 'any'].map(role => {
    const n = l.openSlots.filter(s => (role === 'any' ? s === 'any' || s === 'flex' : s === role)).length;
    return n > 1 ? `${ROLE_ICONS[role]}×${n}` : n ? ROLE_ICONS[role] : '';
  }).filter(Boolean).join(' ');
}

/** Tomestone (needs the leader's Lodestone id) and FFLogs (works from name + world) profile links. */
function profileLinks_(l, leaders) {
  const [name, world] = l.creator.split(' @ ');
  if (!world) return '';
  const links = [];
  const id = leaders[`${name}@${world}`];
  if (id) {
    const slug = name.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '');
    links.push(`[Tomestone](https://tomestone.gg/character/${id}/${slug})`);
  }
  const region = (REGIONS[l.dc] || 'NA').toLowerCase();
  links.push(`[FFLogs](https://www.fflogs.com/character/${region}/${encodeURIComponent(world.toLowerCase())}/${encodeURIComponent(name)})`);
  return links.join('  ·  ');
}

/**
 * Lodestone ids of the board's party leaders ("Name@World" -> id), a few new ones looked up per check.
 * Kept in the cache for 6 h from the last change, so one the Lodestone didn't have is looked up again.
 */
async function lookupLeaders_(parties, props, stored) {
  const cache = io.cache;
  const ids = JSON.parse(cache.get('lodestone') || stored.lodestone || '{}');  // '' = searched, not found
  const todo = [];
  for (const l of parties.slice().sort((a, b) => maxPay(b) - maxPay(a))) {  // best offers get their links first
    const [name, world] = l.creator.split(' @ ');
    const who = `${name}@${world}`;
    if (!world || who in ids || todo.length >= LOOKUPS_PER_CHECK || todo.some(t => t.who === who)) continue;
    todo.push({who, name, world});
  }
  if (!todo.length) return ids;
  let responses;
  try {  // all at once: a search takes about a second
    responses = await fetchParallel_(todo.map(t => ({
      url: 'https://na.finalfantasyxiv.com/lodestone/character/?q=' + encodeURIComponent(t.name) +
           '&worldname=' + encodeURIComponent(t.world),
    })));
  } catch (e) {
    return ids;  // Lodestone unreachable: try again next check
  }
  let changed = false;
  todo.forEach((t, i) => {
    const id = lodestoneIdFrom_(responses[i], t.name, t.world);
    if (id === null) return;
    ids[t.who] = id;
    changed = true;
  });
  if (changed) {
    const keys = Object.keys(ids);  // oldest first
    while (keys.length && JSON.stringify(ids).length > 90000) delete ids[keys.shift()];  // what fits in the cache
    cache.put('lodestone', JSON.stringify(ids), 21600);
  }
  return ids;
}

const RE_LODESTONE_ENTRY =
    /<a href="\/lodestone\/character\/(\d+)\/" class="entry__link">[\s\S]*?<p class="entry__name">([^<]*)<\/p><p class="entry__world">[\s\S]*?<\/i>([^<[]*)\[/g;

/** The character's id from a Lodestone search page ('' = not there, null = the search failed). */
function lodestoneIdFrom_(r, name, world) {
  if (r.code !== 200) return null;
  for (const m of r.text.matchAll(RE_LODESTONE_ENTRY)) {
    if (decodeEntities_(m[2]).trim().toLowerCase() === name.toLowerCase() &&
        decodeEntities_(m[3]).trim().toLowerCase() === world.toLowerCase()) return m[1];
  }
  return '';
}


function fightName_(l) {
  const d = dutyDisplay(l);
  return d === 'No duty set' ? 'Other paid jobs' : d;
}

function colourIndex_(name) {
  let h = 0;
  for (const ch of name) h = (h * 31 + ch.codePointAt(0)) >>> 0;
  return h % FIGHT_COLOURS.length;
}

function embedChars_(embeds) {
  let n = 0;
  for (const e of embeds) {
    n += (e.title || '').length + (e.description || '').length + ((e.footer && e.footer.text) || '').length;
    for (const f of e.fields || []) n += f.name.length + f.value.length;
  }
  return n;
}

/**
 * The duty's banner art as an attachment:// reference (sendBoard_ uploads the file), looked up on
 * XIVAPI once per duty and cached. Null if there isn't one.
 */
async function dutyImage_(duty, props, stored) {
  if (duty === 'Other paid jobs' || duty.includes(':')) return null;  // no duty, or a roulette
  const pk = 'img:' + shortHash_(duty);
  if (!(pk in stored)) {
    const core = duty.replace(/^the /i, '').replace(/"/g, '');
    const q = encodeURIComponent(`Name~"${core}"`);
    let r;
    try {
      r = await io.fetch('https://v2.xivapi.com/api/search?sheets=ContentFinderCondition&fields=Name,Image&query=' + q,
                            {});
    } catch (e) {
      return null;  // XIVAPI unreachable: try again next check
    }
    if (r.code !== 200) return null;
    const hit = (JSON.parse(r.text).results || []).find(x =>
        x.fields && x.fields.Name && x.fields.Name.toLowerCase() === duty.toLowerCase() && x.fields.Image && x.fields.Image.id > 0);
    stored[pk] = hit ? hit.fields.Image.path_hr1 : '';
    props.set(pk, stored[pk]);
  }
  const icon = /icon\/\d+\/(\d+)/.exec(stored[pk]);
  return icon ? `attachment://icon${icon[1]}.png` : null;
}

function escapeMarkdown(s) {
  return s.replace(/([\\*_~`|>])/g, '\\$1');
}

function tellCommand(creator) {
  return '/tell ' + creator.replace(' @ ', '@');
}

/** Whether a party is worth pinging PING_USER_ID about. */
function pingWorthy_(l) {
  if (!/^\d{17,20}$/.test(PING_USER_ID)) return false;
  const fight = fightName_(l).toLowerCase();
  return PING_FIGHTS.some(f => f.toLowerCase() === fight) && maxPay(l) > PING_OVER_MILLIONS;
}

/**
 * The ping: pay, fight, data center and fill, the listing text, and the /tell. Only PING_USER_ID can
 * be mentioned, and only when `notify` (a ping being moved shows the mention without pinging).
 */
function pingMessage_(l, notify) {
  const d = l.description.length > 110 ? l.description.slice(0, 109).trimEnd() + '…' : l.description;
  const lines = [`<@${PING_USER_ID}> 💰 **${formatMillions(maxPay(l))}**  ·  ${fightName_(l)}  ·  ${dcText_(l.dc)}  ·  ${l.filled}/${l.total}`];
  if (d) lines.push('> ' + escapeMarkdown(d));
  lines.push('`' + tellCommand(l.creator) + '`');
  return {content: lines.join('\n'), username: BOT_NAME, allowed_mentions: notify ? {parse: [], users: [PING_USER_ID]} : {parse: []}};
}


// --- the ultimate prog board ------------------------------------------------------------
// Every ultimate party on DATA_CENTRES, in its own channel (ULT_CHANNEL_ID), with the phase it's on going
// by its listing text. A webhook belongs to one channel, so the bot posts this board.
// One card per ultimate and region, in as many messages as that takes; only changed messages are edited.

/** Ultimates in board order. Ones not listed here come after these, then PIN_TO_BOTTOM, then ULT_LAST. */
const ULT_ORDER = ['The Unending Coil of Bahamut (Ultimate)', 'The Epic of Alexander (Ultimate)', 'Dancing Mad (Ultimate)'];
const ULT_LAST = ["The Weapon's Refrain (Ultimate)", 'Futures Rewritten (Ultimate)'];  // UwU, FRU at the very bottom
/**
 * The fights on the switches' numbers (ULT_PINGS): [short name, duty]. One not here always pings. Keep their
 * places: the reactions people have on the row go by number (the board's order is ULT_ORDER and ULT_LAST).
 */
const ULT_PING_FIGHTS = [['UCoB', 'The Unending Coil of Bahamut (Ultimate)'], ['FRU', 'Futures Rewritten (Ultimate)'],
                         ['Dancing Mad', 'Dancing Mad (Ultimate)'], ['DSR', "Dragonsong's Reprise (Ultimate)"],
                         ['TOP', 'The Omega Protocol (Ultimate)'], ['UwU', "The Weapon's Refrain (Ultimate)"],
                         ['TEA', 'The Epic of Alexander (Ultimate)']];
const NUMBER_EMOJI = ['1️⃣', '2️⃣', '3️⃣', '4️⃣', '5️⃣', '6️⃣', '7️⃣', '8️⃣', '9️⃣'];

// Each ultimate's phases, and words in listings that place a party in it: [name, where, pattern]. "where"
// is the phase plus how far into it (.5 = an intermission). Patterns match whole words of the lowercased
// listing text, and a match inside a longer one ("synergy" in "limitless synergy") doesn't count.
const ULT_PHASES = {
  'The Unending Coil of Bahamut (Ultimate)': {
    phases: ['Twintania', 'Nael', 'Bahamut Prime', 'Adds', 'Golden Bahamut'],
    marks: [
      ['Twintania', 1, 'twintania|twin|twisters?|neurolink'],
      ['Nael', 2, 'nael|quotes?|iron chariot|lunar dynamo|dalamud dive'],
      ['Bahamut Prime', 3, 'bahamut prime|bp'],
      ['Quickmarch', 3.1, 'quick ?march'],
      ['Blackfire', 3.2, 'black ?fire'],
      ['Fellruin', 3.3, 'fell ?ruin'],
      ['Heavensfall', 3.4, 'heavens ?fall'],
      ['Tenstrike', 3.5, 'ten ?strike'],
      ['Grand Octet', 3.6, 'grand octet|octet'],
      ['Adds', 4, 'adds|triple threat'],
      ['Golden Bahamut', 5, 'golden(?: bahamut)?|gb|teraflare|morn afah'],
    ],
  },
  "The Weapon's Refrain (Ultimate)": {
    phases: ['Garuda', 'Ifrit', 'Titan', 'Ultima'],
    marks: [
      ['Garuda', 1, 'garuda|mistral song|feathers'],
      ['Ifrit', 2, 'ifrit|nails|infernal'],
      ['Titan', 3, 'titan|gaols?|landslides?'],
      ['Ultima', 4, 'ultima|lahabrea|magitek|bits'],
      ['Predation', 4.1, 'predation|preds?'],
      ['Primal Roulette', 4.2, '(?:primal )?roulette'],
      ['Annihilation', 4.3, 'ann?ihilation|annie|anni'],
      ['Suppression', 4.4, 'suppression|supp?'],
      ['Enrage', 4.9, 'enrage|primal rush'],
    ],
  },
  'The Epic of Alexander (Ultimate)': {
    phases: ['Living Liquid', 'BJ/CC', 'Alexander Prime', 'Perfect Alexander'],
    marks: [
      ['Living Liquid', 1, 'living liquid|ll|cascade|hand of (?:pain|prayer|parting)|drainage|throttle'],
      ['Limit Cut', 1.8, 'limit cut|lc'],
      ['BJ/CC', 2, 'bj ?/? ?cc|brute justice|cruise chaser|whirlwind|chakrams?|super ?jump|missile|enumeration|propeller'],
      ['Nisi', 2.1, 'nisi'],
      ['Temporal Stasis', 2.5, 'temporal stasis|ts|stasis'],
      ['Alexander Prime', 3, 'alex(?:ander)? prime|ap|sacrament'],
      ['Inception', 3.1, 'inception'],
      ['Wormhole', 3.2, 'wormhole'],
      ['Perfect Alexander', 4, 'perfect alex(?:ander)?|pa|final word'],
      ['Fate Calibration α', 4.1, 'fate calibration alpha|alpha|fca'],
      ['Fate Calibration β', 4.2, 'fate calibration beta|beta|fcb'],
      ['Enrage', 4.9, 'enrage'],
    ],
  },
  "Dragonsong's Reprise (Ultimate)": {
    phases: ['Door Boss', 'Thordan', 'Nidhogg', 'Eyes', 'Alt Thordan', 'Double Dragons', 'Dragon-king Thordan'],
    marks: [
      ['Door Boss', 1, 'door ?boss|adelphel|grinnaux|charibert|holiest'],
      ['Thordan', 2, 'thordan|knights|ultimate end'],
      ['Strength of the Ward', 2.1, 'strength(?: of the ward)?|sotw'],
      ['Sanctity of the Ward', 2.2, 'sanctity(?: of the ward)?|meteors?'],
      ['Nidhogg', 3, 'nidhogg|nid|dive from grace|dfg|geirskogul'],
      ['Eyes', 4, 'eyes|orbs|steep in rage'],
      ['Intermission', 4.5, 'intermission|inter|int|spiral pierce'],
      ['Alt Thordan', 5, 'alt(?:ernate)? thordan'],
      ['Wrath of the Heavens', 5.1, 'wrath(?: of the heavens)?|woth'],
      ['Death of the Heavens', 5.2, 'death(?: of the heavens)?|doth'],
      ['Double Dragons', 6, 'double dragons?|hraesvelgr|hrae|dd|akh afah|hallowed wings|cauterize'],
      ['Wyrmsbreath 1', 6.1, 'wb ?1|wyrmsbreath 1|wyrmsbreath|wb'],
      ['Wroth Flames', 6.2, 'wroth(?: flames)?'],
      ['Wyrmsbreath 2', 6.3, 'wb ?2|wyrmsbreath 2'],
      ['Dragon-king Thordan', 7, 'dkt|dragon ?king(?: thordan)?|trinity|exaflares?|gigaflare|alternative end|morn afah|akh morn'],
      ['Enrage', 7.9, 'enrage'],
    ],
  },
  'The Omega Protocol (Ultimate)': {
    phases: ['Omega', 'Omega-M/F', 'Omega Reconfigured', 'Blue Screen', 'Run: Dynamis', 'Alpha Omega'],
    marks: [
      ['Program Loop', 1.1, 'program loop|loop'],
      ['Pantokrator', 1.2, 'pantokrator|panto'],
      ['Party Synergy', 2.1, 'party synergy|synergy'],
      ['Limitless Synergy', 2.2, 'limitless synergy|limitless|ls'],
      ['Hello World', 3.1, 'hello world|hw'],
      ['Monitors', 3.2, 'monitors?|oversampled'],
      ['Blue Screen', 4, 'blue ?screen|bsod'],
      ['Delta', 5.1, 'delta'],
      ['Sigma', 5.2, 'sigma'],
      ['Omega', 5.3, 'omega version'],
      ['Cosmo Memory', 6.1, 'alpha omega|cosmo memory'],
      ['Cosmo Arrow', 6.2, 'cosmo arrow|exasquares?'],
      ['Cosmo Dive', 6.3, 'cosmo dive'],
      ['Unlimited Wave Cannon', 6.4, 'unlimited wave cannon|uwc'],
      ['Cosmo Meteor', 6.5, 'cosmo meteor'],
      ['Magic Number', 6.6, 'magic numbers?'],
      ['Enrage', 6.9, 'enrage'],
    ],
  },
  'Futures Rewritten (Ultimate)': {
    phases: ['Fatebreaker', 'Usurper of Frost', 'Oracle of Darkness', 'Usurper & Oracle', 'Pandora'],
    marks: [
      ['Fatebreaker', 1, 'fatebreaker|cyclonic break|powder mark|burnished glory'],
      ['Utopian Sky', 1.1, 'utopian(?: sky)?'],
      ['Fall of Faith', 1.2, 'fall of faith|fof'],
      ['Diamond Dust', 2.1, 'diamond dust|dd|shiva'],
      ['Mirror Mirror', 2.2, 'mirror mirror|mirrors?'],
      ['Light Rampant', 2.3, 'light rampant|lr'],
      ['Intermission', 2.5, 'intermission|inter|int|crystals'],
      ['Ultimate Relativity', 3.1, 'ultimate relativity|relativity|ur'],
      ['Apocalypse', 3.2, 'apocalypse|apoc'],
      ['Darklit Dragonsong', 4.1, 'darklit(?: dragonsong)?|darklight'],
      ['Crystallize Time', 4.2, 'crystallize time|ct'],
      ['Pandora', 5, 'pandora|fulgent blade|paradise regained|polarizing strikes?|wings dark and light'],
      ['Enrage', 5.9, 'enrage'],
    ],
  },
};
const RE_ULT_PHASE = /\b(?:p|ph|phase) ?([1-9])( ?enrage)?\b/g;  // "P3", "phase 3", "p1 enrage"
const RE_ULT_RANGE = /\b(?:p|ph|phase) ?([1-9]) ?(?:-|~|to) ?(?:p|ph|phase)? ?([1-9])\b/g;  // "P1-P3"
const RE_ULT_CLEAR = /\b(?:c4[1-8]|c4me|clear|kill|(?:in)?to (?:the )?end)\b/g;  // "C41" = a clear for one
const RE_ULT_FARM = /\b(?:totems?|towtem|reclears?|farm(?:ing)?|weekly|speed ?runs?|mounts?)\b/;
const RE_ULT_FRESH = /\b(?:fresh|blind|first time|new to (?:the )?fight|from (?:the )?start)\b/;
const RE_ULT_STRAT = /\b(?:static|strat|using|use)\s*$/;  // "static WB2" names a strat, not where they are

function ultReady_() {
  return botReady_() && /^\d{17,20}$/.test(ULT_CHANNEL_ID);
}

function isUltimate_(l) {
  return /\(Ultimate\)$/.test(l.duty);
}

/**
 * Where a party is, going by its listing text: {rank, label}. The earliest point it mentions, to the
 * furthest ("P3 · Apocalypse → P4 · Darklit Dragonsong", "P4 · Crystallize Time → clear"); rank orders
 * the board. Clear parties, static recruiting, reclears and listings that don't say come after the prog.
 */
function ultPhase_(l) {
  const info = ULT_PHASES[l.duty] || {phases: [], marks: []};
  const text = l.description.toLowerCase();
  const named = n => `P${n}` + (info.phases[n - 1] ? ` · ${info.phases[n - 1]}` : '');
  const found = [];
  const add = (m, mark) => found.push(Object.assign({at: m.index, end: m.index + m[0].length}, mark));
  for (const [what, where, pattern] of info.marks) {
    const label = where % 1 === 0.5 ? what : `P${Math.floor(where)} · ${what}`;
    for (const m of text.matchAll(new RegExp(`\\b(?:${pattern})\\b`, 'g'))) {
      if (!RE_ULT_STRAT.test(text.slice(Math.max(0, m.index - 12), m.index))) add(m, {where, label});
    }
  }
  for (const m of text.matchAll(RE_ULT_PHASE)) {
    const n = Number(m[1]);
    add(m, m[2] ? {where: n + 0.9, label: `P${n} · Enrage`} : {where: n, label: named(n), bare: n});
  }
  for (const m of text.matchAll(RE_ULT_RANGE)) {  // "P1-P3": both ends, unless they name a phase elsewhere
    add(m, {where: Number(m[1]), label: named(Number(m[1])), range: true});
    add(m, {where: Number(m[2]), label: named(Number(m[2])), range: true});
  }
  for (const m of text.matchAll(RE_ULT_CLEAR)) add(m, {where: 99, label: 'clear'});
  let whole = found.filter(f => !found.some(g => g.at <= f.at && g.end >= f.end && g.end - g.at > f.end - f.at));
  if (whole.some(f => !f.range && f.where < 99)) whole = whole.filter(f => !f.range);
  // A plain "P3" next to one of P3's own mechanics adds nothing.
  const marks = whole.filter(f => !(f.bare && whole.some(g => !g.bare && g.where < 99 && g.where % 1 !== 0.5 && Math.floor(g.where) === f.bare)));
  const phases = marks.filter(m => m.where < 99);
  if (!phases.length) {
    if (RE_ULT_FARM.test(text) || (l.tags.includes('[Loot]') && l.tags.includes('[Duty Complete]'))) return {rank: 70, label: '🔁 Reclears / totems'};
    if (marks.length) return {rank: 50, label: '🏁 Clear party'};
    if (RE_ULT_FRESH.test(text)) return {rank: 1, label: named(1) + ' (fresh)'};
    if (/\bstatic\b/.test(text)) return {rank: 55, label: '📋 Static recruiting'};
    if (l.tags.includes('[Duty Completion]')) return {rank: 50, label: '🏁 Clear party'};
    return {rank: 60, label: '❔ Phase not given'};
  }
  const lo = phases.reduce((a, b) => (b.where < a.where ? b : a));
  const hi = marks.reduce((a, b) => (b.where > a.where ? b : a));
  const samePhase = `P${Math.floor(lo.where)} · `;  // "P4 · Darklit Dragonsong → Crystallize Time"
  const to = hi.label.startsWith(samePhase) && lo.label.startsWith(samePhase) ? hi.label.slice(samePhase.length) : hi.label;
  if (hi.label !== lo.label) return {rank: lo.where, label: `${lo.label} → ${to}`};
  return {rank: lo.where, label: lo.label + (RE_ULT_FRESH.test(text) ? ' (fresh)' : '')};
}

/** Sorts duties in board order: ULT_ORDER, any others, PIN_TO_BOTTOM, ULT_LAST. */
function ultInOrder_(a, b) {
  const place = duty => {
    const pin = PIN_TO_BOTTOM.findIndex(p => p.toLowerCase() === duty.toLowerCase());
    const i = ULT_ORDER.indexOf(duty), last = ULT_LAST.indexOf(duty);
    return last >= 0 ? 200 + last : pin >= 0 ? 100 + pin : i >= 0 ? i : 50;
  };
  return place(a) - place(b) || a.localeCompare(b);
}

/** The ultimate board's first lines. */
function ultHeader_() {
  return `## ⚔️ Ultimate parties  ·  ${regionsOf_(DATA_CENTRES).join(' + ')}\n` +
         `-# Every ultimate in Party Finder ([xivpf.com](<${LISTINGS_URL}>)), earliest phase first  ·  Open: ` +
         'T tank, H healer, M melee, R phys ranged, C caster, D any DPS, * anyone  ·  🆕 up under 10 min';
}

/**
 * The board's messages: the header, then each ultimate's parties (one row a party, every party), a table for
 * NA and one for EU under it, each ultimate starting a message of its own (so a party coming or going edits
 * only its own ultimate's messages).
 */
function ultMessages_(ults, firstSeen, now) {
  const fights = {};
  for (const l of ults) (fights[l.duty] = fights[l.duty] || []).push(l);
  const parts = [{text: ultHeader_() + (ults.length ? '' : '\n\nNobody has an ultimate party up right now.')}];
  for (const duty of Object.keys(fights).sort(ultInOrder_)) {
    ultByRegion_(ultByProg_(fights[duty]), ['Prog', 'Point', 'DC', 'Fill', 'Open', 'Pay', 'Leader', 'Description'],
                 l => now - firstSeen(l) < NEW_FOR_MS ? '🆕' : '').forEach((g, k) => {
      parts.push({title: `**${ultShort_(duty)}**  ·  ${g.region}  ·  ${g.n} ${g.n === 1 ? 'party' : 'parties'}`, table: g.table, own: !k});
    });
  }
  return ultPack_(parts).map(content => ({content, embeds: [], allowed_mentions: {parse: []}}));
}

/**
 * Keeps the ultimate board in ULT_CHANNEL_ID up to date: edits the messages that changed, posts or deletes
 * messages when it needs more or fewer, and posts it all again under anything people typed below it. The
 * row of switches above it stays where it is, with everyone's reactions. `recent` is the channel's latest
 * messages. Returns a function that sends the edits there was no room for: call it at the end of the check.
 */
async function updateUltBoard_(ults, recent, now, props, stored) {
  ults = ultOnePerParty_(ults);
  const seen = JSON.parse(stored.ultseen || '{}');  // party hash -> [first seen, last seen], in seconds
  const nowS = Math.floor(now / 1000);
  const hashOf = l => shortHash_(ultPartyKey_(l)).slice(0, 10);
  const oldHashOf = l => shortHash_(listingKey(l)).slice(0, 10);  // what it was before 6 Dec (with the data center)
  for (const l of ults) {
    const was = seen[hashOf(l)] || seen[oldHashOf(l)];
    seen[hashOf(l)] = [was ? was[0] : nowS, nowS];
  }
  for (const [h, [, last]] of Object.entries(seen)) if (nowS - last > FORGET_MS / 1000) delete seen[h];
  props.set('ultseen', JSON.stringify(seen));
  stage_('ult: saving who was seen');
  const state = JSON.parse(stored.ult || 'null');
  const mine = state && state.channel === ULT_CHANNEL_ID;
  // What each message is: 'b' a board message, 't' the list under the board ('s' the row of switches and
  // 'f' the footer, from when they were among the board's messages).
  let kinds = mine ? (state.kinds || state.ids.map((id, k) => k === state.ids.length - 1 ? 'f' : 'b')).slice() : [];
  const messages = ultMessages_(ults, l => seen[hashOf(l)][0] * 1000, now);
  const want = messages.map(() => 'b');
  stage_('ult: building');
  // The switches for the pings (the owner's 🛑, the friend's ⛔, a number per fight) on a row of their own
  // above the board, and under the board, who gets pinged for what.
  const pingState = mine ? JSON.parse(stored.ultping || 'null') : null;
  if (pingState) {  // parties noted under their hashes from before 6 Dec keep counting as noted
    const renamed = {};
    for (const l of ults) renamed[oldHashOf(l)] = hashOf(l);
    for (const [o, h] of Object.entries(renamed)) if (pingState.pinged && o in pingState.pinged && !(h in pingState.pinged)) pingState.pinged[h] = pingState.pinged[o];
    if (pingState.line) pingState.line.parties = pingState.line.parties.map(h => renamed[h] || h);
  }
  const sw = ULT_PINGS && /^\d{17,20}$/.test(PING_USER_ID) ? await ultSwitchState_(pingState, recent, nowS) : null;
  let ids = mine ? state.ids.slice() : [];
  let sigs = mine ? state.sigs.slice() : [];
  let edited = mine && state.edited ? state.edited.slice() : ids.map(() => nowS);  // when each message was last edited, in seconds
  let me = mine ? state.me : null;  // the bot's user id, from its posts
  // The row of switches, {id, sig}: one message that's kept for good (never posted again with the board), so
  // the reactions people put on it stay. The board goes under it.
  let row = mine && state.sw ? Object.assign({}, state.sw) : null;
  const save = () => props.set('ult', JSON.stringify({channel: ULT_CHANNEL_ID, ids, sigs, edited, me, kinds, sw: row}));
  const path = `/channels/${ULT_CHANNEL_ID}/messages`;
  const cut = (from, to) => {  // drops messages from the lists (deleted by the caller)
    for (const list of [ids, sigs, edited, kinds]) list.splice(from, to - from);
  };
  // A message that's gone from the channel (someone deleted it); past the 100 messages read, it can't tell.
  const there = new Set(recent.map(m => m.id));
  const oldest = recent.reduce((o, m) => (!o || laterId_(o, m.id) ? m.id : o), null);
  const gone = id => recent.length > 0 && !there.has(id) && (recent.length < 100 || laterId_(id, oldest));
  // Till 7 Dec the row was one of the board's messages, under them, and was posted again with them (without
  // anyone's reactions): it's taken out of them as it is, reactions and all.
  const s0 = kinds.indexOf('s');
  if (s0 >= 0) {
    if (!row) row = {id: ids[s0], sig: sigs[s0]};
    cut(s0, s0 + 1);
    save();
  }
  // Nothing here waits out Discord's rate limits, but the last edits a little: an edit or post Discord turns away is done next check instead, and a
  // message whose delete was turned away is cleaned up next check by the last line.
  if (ids.length && me && recent.some(m => m.author && m.author.id !== me && laterId_(m.id, ids[0]))) {
    await botDeleteAll_(path, ids);  // someone typed below it: the board moves down (the row stays where it is)
    cut(0, ids.length);
    save();
  }
  if (row && (!sw || gone(row.id) || sw.users.gone)) {  // pings off: no row; someone deleted it: a new one
    if (!sw) await botDeleteAll_(path, [row.id]);
    row = null;
    save();
  }
  if (sw) {
    const rowMsg = ultSwitchRow_(sw), rowSig = shortHash_(JSON.stringify(rowMsg));
    if (!row) {
      const m = await botSend_('post', path, rowMsg, true);
      if (m) {
        row = {id: m.id, sig: rowSig};
        me = (m.author && m.author.id) || me;
      }
    } else if (row.sig !== rowSig) {  // the friend's name became an @ (an edit keeps the reactions)
      const m = await botSend_('patch', `${path}/${row.id}`, rowMsg, true);
      if (m === null) row = null;  // someone deleted it: a new one next check
      else if (m) row.sig = rowSig;
    }
    save();
    const list = ultStatus_(sw, pingState, ults, nowS, row && row.id);
    messages.push(...list);
    want.push(...list.map(() => 't'));
  }
  // A board above the row (from before, or the row was just posted again) is posted again under it.
  if (row && ids.length && laterId_(row.id, ids[0])) {
    await botDeleteAll_(path, ids);
    cut(0, ids.length);
    save();
  }
  // Fewer board messages than before: the spare ones go (the list moves up).
  const boardHad = kinds.filter(x => x === 'b').length, boardNow = want.filter(x => x === 'b').length;
  if (boardHad > boardNow && kinds.slice(0, boardHad).every(x => x === 'b')) {
    await botDeleteAll_(path, ids.slice(boardNow, boardHad));
    cut(boardNow, boardHad);
    save();
  }
  let i = Math.min(ids.length, messages.length);
  // A message of another kind where this one goes (the old row or footer), one with the bot's reactions on
  // it (left from before), or one that's gone from the channel (someone deleted it): it and the rest are
  // posted again, so no reactions are left on it and nothing is missing.
  const reacted = new Set(recent.filter(m => (m.reactions || []).some(r => r.me)).map(m => m.id));
  for (let k = 0; k < i; k++) {
    if (kinds[k] !== want[k] || reacted.has(ids[k]) || gone(ids[k])) {
      i = k;
      break;
    }
  }
  const queue = [];  // [index, new signature] of each message that needs an edit
  for (let k = 0; k < i; k++) {
    const sig = shortHash_(JSON.stringify(messages[k]));
    if (sigs[k] !== sig) queue.push([k, sig]);
  }
  // Discord takes only 5 edits per 5 seconds in a channel: the edits go out in rounds, each as big as
  // Discord says it has room for (its X-RateLimit-Remaining), the
  // longest-unedited message first. What's left when there's no room goes at the end of the check, when
  // there's room again, and what's left after that is edited next check, first in line.
  // Discord also allows only a few edits at a time to messages over an hour old (a 429 with
  // X-RateLimit-Scope "shared", code 30046): the board's last old message was turned away check after
  // check and kept showing parties that had left. A message held back like that, or not edited for 10
  // minutes, is posted again instead (a new message is young again), with the ones after it, in order.
  queue.sort((a, b) => (edited[a[0]] || 0) - (edited[b[0]] || 0));
  const toEdit = queue.length;
  let room = ULT_EDITS_AT_ONCE, done = 0, limited = 0, held = 0;
  let roomAt = 0, atOnce = ULT_EDITS_AT_ONCE;  // when there's room again, and for how many
  const editRound = async () => {  // returns the edits that failed: [index, response]
    const round = queue.splice(0, room), failed = [];
    const replies = await fetchParallel_(round.map(([k]) => ({url: `${BOT_API}${path}/${ids[k]}`, method: 'patch', headers: botHeaders_(),
                                                        contentType: 'application/json', payload: JSON.stringify(messages[k])})));
    room = Infinity;
    round.forEach(([k, sig], n) => {
      const r = replies[n], code = r.code;
      const left = parseInt(header_(r, 'X-RateLimit-Remaining'), 10);
      room = Math.min(room, isNaN(left) ? 0 : left);  // no headers: one round per check
      const most = parseInt(header_(r, 'X-RateLimit-Limit'), 10);
      if (most > 0) atOnce = Math.min(atOnce, most);
      const reset = parseFloat(header_(r, 'X-RateLimit-Reset-After'));
      if (reset > 0) roomAt = Math.max(roomAt, Date.now() + reset * 1000);
      if (code >= 200 && code < 300) {
        sigs[k] = sig;
        edited[k] = nowS;
        done++;
      } else {
        failed.push([k, r]);
      }
    });
    return failed;
  };
  while (queue.length && room > 0) {
    for (const [k, r] of await editRound()) {
      const code = r.code;
      if (code === 429) {
        limited++;
        if (header_(r, 'X-RateLimit-Scope') === 'shared' || /"code":\s*30046/.test(r.text) || nowS - (edited[k] || 0) > 600) {
          i = Math.min(i, k);
          held++;
        } else {
          room = 0;
        }
      } else if (code === 404) {
        i = Math.min(i, k);  // someone deleted it: it and the rest are posted again
      } else {
        console.warn(`An ultimate board message didn't update, HTTP ${code}: ${r.text.slice(0, 200)}`);
      }
    }
    for (let q = queue.length - 1; q >= 0; q--) if (queue[q][0] >= i) queue.splice(q, 1);  // being posted again instead
  }
  stage_(`ult: ${done} of ${toEdit} edits${limited ? `, ${limited} rate limited` : ''}${held ? ` (${held} held back: posted again)` : ''}` +
         `${queue.length ? `, ${queue.length} left` : ''}`);
  await botDeleteAll_(path, ids.slice(i));  // not needed any more, or would be out of order
  cut(i, ids.length);
  save();
  for (; i < messages.length && (row || !sw); i++) {  // (no row yet: the board waits for it, to go under it)
    const m = await botSend_('post', path, messages[i], true);
    if (!m) break;  // rate limited: the rest goes up next check
    ids.push(m.id);
    sigs.push(shortHash_(JSON.stringify(messages[i])));
    edited.push(nowS);
    kinds.push(want[i]);
    me = (m.author && m.author.id) || me;
    save();
  }
  const pingIds = await ultPings_(ults, ids, row && row.id, hashOf, sw, pingState, props, path, nowS);
  // Anything else the bot posted here is out of date (a board whose ids got lost): delete it.
  const handled = new Set(ids.concat(mine ? state.ids : [], row ? [row.id] : [], mine && state.sw ? [state.sw.id] : [],
                                     pingIds, Object.values((pingState && pingState.alerts) || {}),
                                     pingState && pingState.alert ? [pingState.alert.id] : [],
                                     Object.values((pingState && pingState.lines) || {}).map(x => x.id),
                                     pingState && pingState.line ? [pingState.line.id] : []));
  await botDeleteAll_(path, recent.filter(m => me && m.author && m.author.id === me && !handled.has(m.id)).map(m => m.id));
  return async () => {  // the edits that are left (one that fails here is done next check)
    const before = done;
    for (let n = 0; n < ULT_EDIT_ROUNDS && queue.length && roomAt; n++) {
      const wait = roomAt - Date.now();
      if (wait > ULT_EDIT_WAIT_MS) break;
      if (wait > 0) {
        await io.sleep(wait + 50);
        sleptMs_ += wait + 50;
      }
      room = atOnce;
      let failed = 0;
      while (queue.length && room > 0) failed += (await editRound()).length;
      if (failed) break;
    }
    if (done === before && !queue.length) return;
    save();
    stage_(`ult: ${done - before} more edits${queue.length ? `, ${queue.length} left for next check` : ''}`);
  };
}

/** Who a party is on the ultimate board: its leader and fight (a leader has one party up at a time). */
function ultPartyKey_(l) {
  return l.creator ? `${l.creator}|${l.duty}` : listingKey(l);
}

/**
 * One listing per party: xivpf can have the same party on two data centers at once (seen from both), and a
 * relisted party's copy: the freshest one is kept.
 */
function ultOnePerParty_(ults) {
  const best = {};
  for (const l of ults) {
    const k = ultPartyKey_(l), b = best[k];
    if (!b || l.seenAgo < b.seenAgo || (l.seenAgo === b.seenAgo && l.dc < b.dc)) best[k] = l;
  }
  return Object.values(best);
}

/**
 * Whether a party has both its caster and its phys ranged spot open: what the list and the pings are for. An
 * ultimate party is 2 tanks, 2 healers, 2 melee, 1 phys ranged and 1 caster, so it does while nobody in it
 * plays either kind of job yet and two different open slots take them, one a caster and one a phys ranged
 * ("any DPS" slots count, but one slot can't be both).
 */
function ultWantsBoth_(l) {
  const filled = l.filledKinds || [], open = l.openKinds || [];
  if (filled.includes('C') || filled.includes('R')) return false;
  return open.some((o, i) => o.includes('C') && open.some((r, j) => j !== i && r.includes('R')));
}

/** A fight's short name for the pings: its ULT_PING_FIGHTS name, or the duty without "(Ultimate)". */
function ultShort_(duty) {
  const f = ULT_PING_FIGHTS.find(x => x[1] === duty);
  return f ? f[0] : duty.replace(/\s*\(Ultimate\)\s*$/, '');
}

/**
 * A party's prog point for the tables, in two cells so each lines up: the phase ("P3", "P1-P2") and the point
 * in it ("Inception", "Limit Cut -> Nisi"). Plain text: an emoji or an arrow would throw the columns out.
 */
function ultProgCells_(l) {
  const phase = ultPhase_(l);
  const label = phase.label.replace(/^[^\w(]+/, '').replace(/→/g, '->').trim();
  const ends = label.split(' -> ').map(s => {
    const m = /^P(\d+)(?: · |\s+)?(.*)$/.exec(s);
    return m ? {p: `P${m[1]}`, m: m[2]} : {p: '', m: s};
  });
  const a = ends[0], b = ends[ends.length - 1];
  if (!a.p && phase.rank < 50) a.p = `P${Math.floor(phase.rank)}`;  // an intermission ("Tenstrike"): the phase it's in
  const prog = b !== a && b.p && b.p !== a.p ? `${a.p}-${b.p}` : a.p;
  let point = b !== a ? (a.m ? (b.m ? `${a.m} -> ${b.m}` : a.m) : b.p ? b.m : `-> ${b.m}`) : a.m;
  point = point.trim();
  return [prog, point.length > 32 ? point.slice(0, 30) + '..' : point];
}

/** How wide a table's rows get, and the description at their end: [at least, at most], in characters. */
const ULT_ROW_WIDTH = 118, ULT_DESC_WIDTH = [28, 44];

/** The tables' columns: a party's cell in each. Plain text (an emoji would throw the columns out). */
const ULT_COLUMNS = {
  Fight: l => ultShort_(l.duty),
  Prog: l => ultProgCells_(l)[0],
  Point: l => ultProgCells_(l)[1],
  DC: l => l.dc,
  Fill: l => `${l.filled}/${l.total}`,
  Open: l => ultOpenCell_(l),
  Pay: l => !isMerc(l) ? '' : maxPay(l) ? formatMillions(maxPay(l)) : 'gil',
  Leader: l => String(l.creator || '').split(' @ ')[0].replace(/`/g, ''),
  Description: l => ultDescription_(l),
};

/**
 * A party's Party Finder text as a tidy line for the tables: the ways people split it up ("|", "||", "//",
 * " / ") all become a "·" (a "|" would look like one more column), and the game's own tags, symbols and
 * drawn-out letters ("pleaseeeeee") go.
 */
function ultDescription_(l) {
  return String(l.description || '')
      .replace(/\[(?:one player per job|duty complet(?:e|ion)|practice|loot)\]/gi, ' ')
      .replace(/[\p{So}\p{Cc}\p{Cf}\p{Co}\p{Cs}\uFE0F]/gu, ' ')
      .replace(/`/g, "'")
      .replace(/([^\d\s])\1{3,}/g, '$1$1$1')
      .replace(/\s*\|[\s|]*|\s*(?<!:)\/\/+\s*|\s+\/\s*|\s*\/\s+/g, ' · ')
      .replace(/(?:\s*·)+\s*/g, ' · ')
      .replace(/\s+/g, ' ')
      .replace(/^[\s·]+|[\s·]+$/g, '');
}

/** A text cut to n characters, after a whole word if there's one near the end, with a "…". */
function ultCut_(text, n) {
  const chars = Array.from(text);
  if (chars.length <= n) return text;
  const cut = chars.slice(0, n - 1).join(''), space = cut.lastIndexOf(' ');
  const whole = chars[n - 1] === ' ' || space < Math.max(1, cut.length - 12) ? cut : cut.slice(0, space);
  return whole.replace(/[\s·.,;:([&+>-]+$/, '') + '…';
}

/**
 * Parties as a table, one row each, for a code block (it's monospace, so the columns line up): the columns
 * named (ULT_COLUMNS; Pay only when someone pays), and mark(party) at the end of its row if given. The last
 * column isn't padded, and is cut to what keeps a row on one line on a computer (ULT_ROW_WIDTH), within
 * ULT_DESC_WIDTH. Returns the table's lines, the column names first.
 */
function ultTable_(parties, names, mark) {
  const rows = parties.map(l => names.map(n => String(ULT_COLUMNS[n](l))));
  const used = names.map((n, k) => n !== 'Pay' || rows.some(r => r[k]));
  const cells = [names].concat(rows).map(r => r.filter((x, k) => used[k]));
  const last = cells[0].length - 1;
  const widths = cells[0].slice(0, last).map((x, k) => Math.max(...cells.map(r => r[k].length)));
  const room = ULT_ROW_WIDTH - widths.reduce((n, w) => n + w + 2, 0);
  const width = Math.max(ULT_DESC_WIDTH[0], Math.min(ULT_DESC_WIDTH[1], room));
  return cells.map((r, i) => {
    const end = i && mark ? mark(parties[i - 1]) : '', text = ultCut_(r[last], width);
    return (widths.map((w, k) => r[k].padEnd(w) + '  ').join('') + text + (end && text ? '  ' : '') + end).trimEnd();
  });
}

/**
 * Parties as a table per region (NA, then EU, in the order of DATA_CENTRES), each keeping their order: [{region:
 * "🇺🇸 NA", n: how many, table: ultTable_'s lines}]. The columns are as wide in all of them, so they line up.
 */
function ultByRegion_(parties, names, mark) {
  const regions = regionsOf_(DATA_CENTRES.concat(parties.map(l => l.dc)));
  const list = regions.flatMap(r => parties.filter(l => regionOf_(l.dc) === r));
  const [head, ...rows] = ultTable_(list, names, mark);
  return regions.map(r => {
    const own = rows.filter((x, i) => regionOf_(list[i].dc) === r);
    return {region: regionText_(r), n: own.length, table: [head].concat(own)};
  }).filter(g => g.n);
}

/**
 * A party's open slots, a letter each: T tank, H healer, M melee, R phys ranged, C caster (a slot only that
 * kind can take), D one any DPS can, * one more than that can.
 */
function ultOpenCell_(l) {
  const ORDER = 'THMRCD*';
  const letter = (kinds, slot) => {
    if (!kinds) return {tank: 'T', healer: 'H', dps: 'D'}[slot] || '*';
    return kinds.length === 1 ? kinds : /^[MRC]+$/.test(kinds) ? 'D' : '*';
  };
  return (l.openKinds || []).map((k, i) => letter(k, (l.openSlots || [])[i]))
      .sort((a, b) => ORDER.indexOf(a) - ORDER.indexOf(b)).join('');
}

/** Parties in table order: earliest phase first, then by prog point, data center and listing. */
function ultByProg_(parties) {
  return parties.map(l => ({l, rank: ultPhase_(l).rank, cells: ultProgCells_(l).join(' ')}))
      .sort((a, b) => a.rank - b.rank || a.cells.localeCompare(b.cells) || a.l.dc.localeCompare(b.l.dc) ||
                      listingKey(a.l).localeCompare(listingKey(b.l)))
      .map(x => x.l);
}

/**
 * Text and tables into messages of up to 2000 characters, as few as it takes. parts: {text} or {title, table,
 * own} (table = ultTable_'s lines; own: it starts a message of its own, unless that has only text so far). A
 * table goes in a code block; one too long for its message carries on in the next, under its title and the
 * column names again. Every row is in.
 */
function ultPack_(parts) {
  const LIMIT = 1990, FENCE = '```';
  const out = [];
  let cur = '', tables = false;
  const fits = s => (cur ? cur + '\n' : '').length + s.length <= LIMIT;
  const add = s => { cur = cur ? cur + '\n' + s : s; };
  const flush = () => { if (cur) out.push(cur); cur = ''; tables = false; };
  for (const p of parts) {
    if (!p.table) {
      if (!fits(p.text)) flush();
      add(p.text);
      continue;
    }
    const [names, ...rows] = p.table;
    if (p.own && tables) flush();
    const whole = `${p.title}\n${FENCE}\n${p.table.join('\n')}\n${FENCE}`;
    if (!fits(whole) && whole.length <= LIMIT) flush();  // it fits in one message: not split
    let k = 0;
    do {
      let block = `${k ? `${p.title}  (continued)` : p.title}\n${FENCE}\n${names}`;
      if (!fits(`${block}\n${rows.slice(k, k + 5).join('\n')}\n${FENCE}`)) flush();  // no stub of a row or two
      do block += '\n' + rows[k++];  // at least one row each time (a row is far shorter than a message)
      while (k < rows.length && fits(`${block}\n${rows[k]}\n${FENCE}`));
      add(`${block}\n${FENCE}`);
      tables = true;
      if (k < rows.length) flush();
    } while (k < rows.length);
  }
  flush();
  return out.length ? out : [''];
}

/**
 * ULT_PINGS: when a party comes up with both its caster and phys ranged spot open, one line under it all
 * mentions everyone whose pings are on (PING_USER_ID unless their 🛑 is on, ULT_FRIEND unless their ⛔ is on)
 * and who hasn't stopped that party's fight (its number). There's one line at most: newer parties replace it
 * (the old one is deleted; parties that come up in the same check share it). It's edited whenever what it
 * shows changes (a party's fill or phase, or one no longer having both open or leaving: it's taken off),
 * deleted when none are left or ULT_LINE_KEEP_MIN after it pinged (its parties are on the list), and posted
 * again under the board (without pinging) when the board moves down. Parties that come up while nobody's pings are on for them
 * are only noted (never pinged later), and so are the parties already up the first time. Nothing here
 * waits out Discord's rate limits (but the short one on reactions): what's turned away is done next check.
 * The bot's switches go on their row (switchId), above the board. Returns the line's message id(s).
 */
async function ultPings_(ults, ids, switchId, hashOf, sw, ps, props, path, nowS) {
  // Earlier kinds of ping (one message per party, one line for everyone, a line each): cleared away.
  const old = Object.values((ps && ps.alerts) || {}).concat(ps && ps.alert ? [ps.alert.id] : [],
                                                            Object.values((ps && ps.lines) || {}).map(x => x.id));
  let line = (ps && ps.line) || null;  // {id, parties, users, sig, at: when it pinged, in seconds}
  if (line && !line.at) line.at = nowS;  // from before it was kept
  const lineIds = () => line ? [line.id] : [];
  if (!sw || !ids.length) {
    await botDeleteAll_(path, old.concat(sw ? [] : lineIds()));
    if (ps && !sw) props.delete('ultping');
    stage_('ult: pings (off)');
    return sw ? lineIds() : [];
  }
  await botDeleteAll_(path, old);
  const pinged = Object.assign({}, ps && ps.pinged);  // party -> when it first had both open, in seconds
  const off = sw.off, friend = sw.friend.id;
  const stopped = (u, duty) => {  // they put that fight's number on
    const i = ULT_PING_FIGHTS.findIndex(f => f[1] === duty);
    return i >= 0 && i < NUMBER_EMOJI.length && `${u} ${NUMBER_EMOJI[i]}` in off;
  };
  const who = [!(`${PING_USER_ID} ${PAUSE_EMOJI}` in off) && PING_USER_ID,  // whose pings are on
               ULT_FRIEND && friend && !(`${friend} ${FRIEND_EMOJI}` in off) && friend].filter(Boolean);
  const want = {};
  for (const l of ults) if (ultWantsBoth_(l)) want[hashOf(l)] = l;
  const fresh = Object.keys(want).filter(h => !(h in pinged));
  for (const h of fresh) pinged[h] = nowS;
  const log = [];  // for the run's log
  let posted = false;
  if (fresh.length && ps) {
    const parties = fresh.filter(h => who.some(u => !stopped(u, want[h].duty)));
    const users = who.filter(u => parties.some(h => !stopped(u, want[h].duty)));
    if (parties.length) {
      const msg = ultPingMessage_(parties.map(h => want[h]), users, true);
      const m = await botSend_('post', path, msg, true);
      if (m) {
        if (line) await botDeleteAll_(path, [line.id]);
        line = {id: m.id, parties, users, sig: shortHash_(msg.content), at: nowS};
        posted = true;
        log.push(`pinged ${users.length} for ${parties.length}`);
      } else {
        for (const h of fresh) delete pinged[h];  // rate limited: next check
      }
    }
  }
  const last = ids[ids.length - 1];  // the line goes under this
  if (line && !posted) {
    const left = line.parties.filter(h => h in want);
    if (!left.length || nowS - line.at >= ULT_LINE_KEEP_MIN * 60) {
      await botDeleteAll_(path, [line.id]);
      log.push(left.length ? `line deleted (${ULT_LINE_KEEP_MIN} min old)` : 'line deleted');
      line = null;
    } else {
      const msg = ultPingMessage_(left.map(h => want[h]), line.users, false), sig = shortHash_(msg.content);
      if (!laterId_(line.id, last)) {  // the board moved down past it: under it again, quietly
        const m = await botSend_('post', path, msg, true);
        if (m) {
          await botDeleteAll_(path, [line.id]);
          line = {id: m.id, parties: left, users: line.users, sig, at: line.at};
          log.push('line moved');
        }
      } else if (sig !== line.sig) {  // a party filled, moved on or left: the line says so (what's turned away: next check)
        const m = await botSend_('patch', `${path}/${line.id}`, msg, true);
        if (m === null) line = null;  // someone deleted it
        else if (m) line = {id: line.id, parties: left, users: line.users, sig, at: line.at};
        log.push(m ? 'line edited' : 'line edit turned away');
      }
    }
  }
  for (const [h, t] of Object.entries(pinged)) if (!(h in want) && nowS - t > FORGET_MS / 1000) delete pinged[h];
  while (JSON.stringify(pinged).length > 4000) delete pinged[Object.keys(pinged).sort((a, b) => pinged[a] - pinged[b])[0]];
  // The switches, ready to click on their row, in order (🛑, ⛔, then the numbers). What Discord turns away
  // is put on next check.
  const switches = ultSwitches_();
  let put = ultPut_(ps);
  if (put.id !== switchId) put = {id: switchId || null, n: 0, at: nowS};
  let reactions = 0;
  while (switchId && put.n < switches.length && await ultReact_(switchId, switches[put.n][0])) {
    put = {id: switchId, n: put.n + 1, at: put.at};
    reactions++;
  }
  if (reactions) log.push(`${reactions} switch reactions`);
  if (old.length) log.push(`${old.length} old deleted`);
  props.set('ultping', JSON.stringify({line, pinged, put, off, friend: sw.friend, users: sw.users}));
  stage_(`ult: pings (${log.join(', ') || 'nothing new'})`);
  return lineIds();
}

/**
 * The ping line: everyone it's for, then its parties in a table. When they don't all fit in a message it goes
 * without their descriptions (the list has them), and then has as many as fit: always all of them in practice.
 */
function ultPingMessage_(parties, users, notify) {
  const COLUMNS = ['Fight', 'Prog', 'Point', 'DC', 'Fill', 'Leader', 'Description'];
  let [names, ...rows] = ultTable_(parties, COLUMNS);
  const build = n => `${users.map(u => `<@${u}>`).join(' ')} 🔔 ${n === 1 ? 'New party' : `${n} new parties`} with the caster and phys ranged spots open` +
                     `\n\`\`\`\n${[names].concat(rows.slice(0, n)).join('\n')}\n\`\`\``;
  let n = rows.length;
  if (build(n).length > 1990) [names, ...rows] = ultTable_(parties, COLUMNS.slice(0, -1));
  while (n > 1 && build(n).length > 1990) n--;
  return {content: build(n), allowed_mentions: notify ? {parse: [], users} : {parse: []}};
}

/** The pings' switches, in the order the bot puts them on their row: [emoji, whose ('owner', 'friend', or anyone's own), fight]. */
function ultSwitches_() {
  return [[PAUSE_EMOJI, 'owner', null]]
      .concat(ULT_FRIEND ? [[FRIEND_EMOJI, 'friend', null]] : [])
      .concat(ULT_PING_FIGHTS.slice(0, NUMBER_EMOJI.length).map(([, duty], i) => [NUMBER_EMOJI[i], null, duty]));
}

/** The row the bot put its switches on, how many it put there, and when it started (seconds): {id, n, at}. */
function ultPut_(ps) {
  if (ps && ps.put) return ps.put;
  return {id: (ps && ps.reacted) || null, n: ps && ps.reacted ? 1 : 0};  // from when the 🛑 was the only one
}

/**
 * Who has which switch on: their reactions on the row the bot put its switches on. Returns {off: {"<user
 * id> <emoji>": the row it was seen on, for each switch someone has on}, friend: {id, guild, tried},
 * users: what was read}. The row stays put, but one posted again (someone deleted it) starts without
 * anyone's reactions, so then everything stays as it was: to undo one, put it on and take it off again.
 */
async function ultSwitchState_(ps, recent, nowS) {
  const off = Object.assign({}, ps && ps.off);
  if (ps && !ps.off && ps.muted) off[`${PING_USER_ID} ${PAUSE_EMOJI}`] = ps.seenOn || '0';  // the 🛑 from before
  const friend = await ultFriend_(ps, nowS);
  const on = ultPut_(ps).id;
  const read = await ultReactions_(ps, on, recent, friend);
  for (const [emoji, whose] of ultSwitches_()) {
    const r = read.e[emoji];
    if (!r) continue;  // couldn't tell: as it was
    const people = whose === 'owner' ? [PING_USER_ID] : whose === 'friend' ? [friend.id] : [PING_USER_ID, friend.id];
    for (const p of people.filter(Boolean)) {
      const key = `${p} ${emoji}`;
      if (r.u.includes(p)) off[key] = on;
      else if (off[key] === on) delete off[key];  // they took it off
    }
  }
  return {off, friend, users: read};
}

/**
 * Who has each switch on (bots left out) on the row `on`: from the reaction counts in the channel read (or
 * the row on its own, when it's further up than that), asking Discord for the users only when a count
 * changed. {on, e: {emoji: {c: count, u: [user ids]}}, gone: true if the row was deleted}; a switch it
 * couldn't read is left out. Finds the friend's id if it was still unknown.
 */
async function ultReactions_(ps, on, recent, friend) {
  const out = {on, e: {}};
  let msg = on && recent.find(m => m.id === on);
  if (on && !msg && recent.length >= 100) {
    try {
      msg = await botSend_('get', `/channels/${ULT_CHANNEL_ID}/messages/${on}`, null, true);
    } catch (e) {
      msg = false;  // couldn't tell: as it was
    }
    if (msg === null) out.gone = true;
  }
  if (!msg) return out;
  const bare = s => String(s || '').replace(/\uFE0F/g, '');
  const known = (ps && ps.users && ps.users.on === on && ps.users.e) || {};
  const ask = [];
  for (const [emoji] of ultSwitches_()) {
    const r = (msg.reactions || []).find(x => x.emoji && !x.emoji.id && bare(x.emoji.name) === bare(emoji));
    const count = r ? r.count : 0;
    if (count - (r && r.me ? 1 : 0) <= 0) out.e[emoji] = {c: count, u: []};
    else if (known[emoji] && known[emoji].c === count) out.e[emoji] = known[emoji];
    else ask.push([emoji, count]);
  }
  const url = emoji => `${BOT_API}/channels/${ULT_CHANNEL_ID}/messages/${on}/reactions/${encodeURIComponent(emoji)}?limit=100`;
  const replies = ask.length ? await fetchParallel_(ask.map(([emoji]) => ({url: url(emoji), headers: botHeaders_()}))) : [];
  ask.forEach(([emoji, count], n) => {
    const users = botReply_(replies[n]);
    if (!Array.isArray(users)) return;  // left out: that switch stays as it was
    const people = users.filter(u => !u.bot);
    const f = ULT_FRIEND && !friend.id && people.find(u => String(u.username || '').toLowerCase() === ULT_FRIEND.toLowerCase());
    if (f) friend.id = f.id;
    out.e[emoji] = {c: count, u: people.map(u => u.id)};
  });
  return out;
}

/**
 * ULT_FRIEND's Discord id, kept once known. Till then it's looked up by username in the board channel's
 * server, at most once an hour (or found when they react on the switches). {id, guild (the server, also
 * for links to the row of switches), tried}.
 */
async function ultFriend_(ps, nowS) {
  const f = (ps && ps.friend) || {};
  const friend = {id: f.id || null, guild: f.guild || null, tried: f.tried || 0};
  if ((friend.guild && (!ULT_FRIEND || friend.id)) || nowS - friend.tried < 3600) return friend;
  friend.tried = nowS;
  if (!friend.guild) {
    const c = await botApi_('get', `/channels/${ULT_CHANNEL_ID}`);
    friend.guild = (c && c.guild_id) || null;
  }
  if (!ULT_FRIEND || friend.id) return friend;
  const found = friend.guild && await botApi_('get', `/guilds/${friend.guild}/members/search?query=${encodeURIComponent(ULT_FRIEND)}&limit=10`);
  const m = Array.isArray(found) && found.find(x => x.user && String(x.user.username || '').toLowerCase() === ULT_FRIEND.toLowerCase());
  if (m) friend.id = m.user.id;
  else console.warn(`Couldn't find ${ULT_FRIEND} in the server (they get pings once found, or once they react on the switches)`);
  return friend;
}

/** The bot's reaction on a message in the ultimate board's channel. Waits out Discord's short limit on reactions. */
async function ultReact_(messageId, emoji) {
  const url = `${BOT_API}/channels/${ULT_CHANNEL_ID}/messages/${messageId}/reactions/${encodeURIComponent(emoji)}/@me`;
  for (let attempt = 0; attempt < 3; attempt++) {
    const r = await io.fetch(url, {method: 'put', headers: botHeaders_()});
    const code = r.code;
    if (code >= 200 && code < 300) return true;
    if (code !== 429) return false;
    let wait = NaN;
    try {
      wait = Number(JSON.parse(r.text).retry_after);
    } catch (e) {
      // not Discord's JSON (Cloudflare): next check
    }
    if (!(wait <= 2)) return false;
    sleptMs_ += wait * 1000 + 100;
    await io.sleep(wait * 1000 + 100);
  }
  return false;
}

/** The row of switches above the board: what each of the bot's reactions on it does. It stays put for good. */
function ultSwitchRow_(sw) {
  const them = sw.friend.id ? `<@${sw.friend.id}>` : ULT_FRIEND;
  const top = [`${PAUSE_EMOJI} = stop <@${PING_USER_ID}> pings`].concat(ULT_FRIEND ? [`${FRIEND_EMOJI} = stop ${them} pings`] : []);
  const fights = ULT_PING_FIGHTS.slice(0, NUMBER_EMOJI.length);
  const out = ['-# ' + top.join('  ·  ')];
  if (fights.length) out.push('-# Stop a fight: ' + fights.map((f, i) => `${NUMBER_EMOJI[i]} ${f[0]}`).join('  '));
  return {content: out.join('\n'), embeds: [], allowed_mentions: {parse: []}};
}

/**
 * Under the board: who gets pinged for what (and a link up to the row of switches, rowId), then every party
 * up now with both its caster and phys ranged spot open, in the fights someone gets pings for: a table per
 * fight and region (NA, then EU; earliest phase first), in as many messages as it takes. When the switches were posted again
 * (someone deleted the row), the new row doesn't have their reactions, so then it says how to undo one
 * from before (for ULT_HINT_MIN).
 */
function ultStatus_(sw, ps, ults, nowS, rowId) {
  const put = ultPut_(ps), on = put.id, off = sw.off;
  let moved = false;
  const isOff = key => {
    if (!(key in off)) return false;
    if (off[key] !== on) moved = true;
    return true;
  };
  const fights = ULT_PING_FIGHTS.slice(0, NUMBER_EMOJI.length);
  const people = [[PING_USER_ID, PAUSE_EMOJI]].concat(ULT_FRIEND ? [[sw.friend.id, FRIEND_EMOJI]] : []);
  const who = people.map(([p, stop]) => {
    if (!p) return `${ULT_FRIEND}: not found in the server yet`;
    if (isOff(`${p} ${stop}`)) return `🔕 <@${p}>: pings stopped`;
    const left = fights.filter((f, i) => !isOff(`${p} ${NUMBER_EMOJI[i]}`)).map(f => f[0]);
    if (!left.length) return `🔕 <@${p}>: every fight stopped`;
    return `🔔 <@${p}>: ` + (left.length === fights.length ? 'every fight' : left.join(', '));
  });
  const up = rowId && sw.friend.guild ? `  ·  [⬆ switches](<https://discord.com/channels/${sw.friend.guild}/${ULT_CHANNEL_ID}/${rowId}>)` : '';
  const out = ['-# ' + who.join('  ·  ') + up];
  if (moved && nowS - (put.at || 0) < ULT_HINT_MIN * 60) {
    out.push('-# (the switches were posted again: to undo one from before, put it on and take it off again)');
  }
  // The parties: every one with both open in a fight at least one of them hasn't stopped, a table per fight in board order.
  const stopped = (p, duty) => {
    const i = fights.findIndex(f => f[1] === duty);
    return i >= 0 && `${p} ${NUMBER_EMOJI[i]}` in off;
  };
  const groups = {};
  for (const l of ults) if (ultWantsBoth_(l) && people.some(([p]) => p && !stopped(p, l.duty))) (groups[l.duty] = groups[l.duty] || []).push(l);
  const parts = out.map(text => ({text}));
  const duties = Object.keys(groups).sort(ultInOrder_);
  if (!duties.length) parts.push({text: '-# No party has both its caster and phys ranged spot open right now (in the fights you get pings for).'});
  for (const duty of duties) {
    for (const g of ultByRegion_(ultByProg_(groups[duty]), ['Prog', 'Point', 'DC', 'Fill', 'Leader', 'Description'])) {
      parts.push({title: `**${ultShort_(duty)}**  ·  ${g.region}  ·  ${g.n} ${g.n === 1 ? 'party' : 'parties'} with 🔮 caster + 🏹 phys ranged open`,
                  table: g.table});
    }
  }
  return ultPack_(parts).map(content => ({content, embeds: [], allowed_mentions: {parse: []}}));
}

/** A reply's header, or null. */
function header_(r, name) {
  const v = r.headers[name.toLowerCase()];
  return v === undefined ? null : String(v);
}

/**
 * Deletes messages as the bot, all at once. The ones Discord turns away for a moment (its rate limit, a
 * wait of 2 seconds at most) are tried again after that wait, twice at most, so an old copy doesn't stand
 * till the next check; anything still left is deleted by the next check's clean-up.
 */
async function botDeleteAll_(path, ids) {
  let todo = ids.slice();
  for (let round = 0; todo.length; round++) {
    const replies = await fetchParallel_(todo.map(id => ({url: `${BOT_API}${path}/${id}`, method: 'delete', headers: botHeaders_()})));
    const again = [];
    let wait = 0;
    replies.forEach((r, n) => {
      if (r.code !== 429) return;
      let s = NaN;
      try {
        s = Number(JSON.parse(r.text).retry_after);
      } catch (e) {
        // not Discord's JSON (Cloudflare): the next check's clean-up
      }
      if (s <= 2) {
        again.push(todo[n]);
        wait = Math.max(wait, s);
      }
    });
    if (!again.length || round === 2) return;
    sleptMs_ += wait * 1000 + 100;
    await io.sleep(wait * 1000 + 100);
    todo = again;
  }
}

/**
 * For the log (`wrangler tail`): what the ultimate board's channel shows now (its last 100 messages, oldest
 * first): each bot message's kind on the board, size, reactions, text and cards. Other people's messages
 * only say they're there.
 */
async function showUltChannelNow() {
  const msgs = await botApi_('get', `/channels/${ULT_CHANNEL_ID}/messages?limit=100`);
  if (!Array.isArray(msgs)) return console.log("Couldn't read the channel");
  const stored = io.props.all();
  const state = JSON.parse(stored.ult || '{}');
  const ping = JSON.parse(stored.ultping || '{}');
  const kindOf = id => {
    const k = (state.ids || []).indexOf(id);
    if (k >= 0) return {b: 'board', s: 'switches', t: 'list', f: 'old footer'}[(state.kinds || [])[k]] || 'board?';
    if (state.sw && state.sw.id === id) return 'switches';
    return ping.line && ping.line.id === id ? 'ping line' : 'NOT TRACKED';
  };
  const all = msgs.slice().reverse();
  console.log(`${all.length} messages; ${all.filter(m => m.author && m.author.bot).length} from the bot; tracked: ` +
              `${state.sw ? 'row ' : ''}${(state.kinds || []).join('')} + ping line ${ping.line ? ping.line.id : 'none'}`);
  for (const m of all) {
    if (!(m.author && m.author.bot)) {
      console.log(`${m.id} someone's message (${(m.content || '').length} chars)`);
      continue;
    }
    const re = (m.reactions || []).map(r => `${r.emoji.name}${r.count}${r.me ? '*' : ''}`).join(' ');
    const cards = (m.embeds || []).map(e => `  [${e.title || ''}] ${(e.description || '').length} chars, ` +
                                             `${((e.description || '').match(/\n\n/g) || []).length + 1} blocks`);
    console.log([`${m.id} ${kindOf(m.id)}: ${(m.content || '').length} chars, ${(m.embeds || []).length} cards` + (re ? `, reactions ${re}` : '')]
        .concat(m.content ? [m.content] : [], cards).join('\n'));
  }
}

// --- xivpf page parsing ----------------------------------------------------------------
// The page is server-rendered with a fixed template, so each listing block is cut out
// and its fields pulled with small regexes. Only blocks on the wanted data centres are parsed.

const RE_DC = /data-centre="([^"]*)"/;
const RE_CATEGORY = /data-pf-category="([^"]*)"/;
const RE_DUTY = /<div class="duty([^"]*)">([\s\S]*?)<\/div>/;
const RE_DESC = /<div class="description">([\s\S]*?)<\/div>/;
const RE_TAG_SPAN = /<span class="desc-[^"]*">([\s\S]*?)<\/span>/g;
const RE_ITEM = /<div class="item (creator|world|expires|updated)">\s*<span class="text">([\s\S]*?)<\/span>/g;
const RE_TOTAL = /<div class="total">\s*(\d+)\s*\/\s*(\d+)/;
const RE_SLOT = /<div class="slot([^"]*)"(?:\s+title="([^"]*)")?/g;
// Which kind of player each job is, for the roles an open slot takes (its title lists the jobs it takes).
const JOB_KINDS = {T: 'GLA PLD MRD WAR DRK GNB', H: 'CNJ WHM SCH AST SGE', M: 'PGL MNK LNC DRG ROG NIN SAM RPR VPR',
                   R: 'ARC BRD MCH DNC', C: 'THM BLM ACN SMN RDM BLU PCT'};
const RE_MIN_IL = /<div class="name">\s*Min IL\s*<\/div>\s*<div class="value">([^<]*)/;

function parseListings(html, dataCentres) {
  const out = [];
  const parts = html.split('class="listing"');
  for (let i = 1; i < parts.length; i++) {
    const b = parts[i];
    const dc = (RE_DC.exec(b.slice(0, 300)) || [])[1] || '';
    if (dataCentres && !dataCentres.includes(dc)) continue;
    const duty = RE_DUTY.exec(b);
    const desc = (RE_DESC.exec(b) || [])[1] || '';
    const tags = [...desc.matchAll(RE_TAG_SPAN)].map(m => stripTags_(m[1])).join('').trim();
    const items = {};
    for (const m of b.matchAll(RE_ITEM)) items[m[1]] = decodeEntities_(m[2]).trim();
    const total = RE_TOTAL.exec(b);
    const openSlots = [];
    const openKinds = [];  // per open slot, the kinds of player it takes: 'R' = phys ranged only, 'MRC' = any DPS...
    const filledKinds = [];  // per filled slot, the kind of player in it ('T', 'H', 'M', 'R' or 'C')
    for (const m of b.matchAll(RE_SLOT)) {
      const classes = m[1].split(/\s+/).filter(Boolean);
      const jobs = (m[2] || '').split(/\s+/);
      const kinds = Object.keys(JOB_KINDS).filter(k => JOB_KINDS[k].split(' ').some(j => jobs.includes(j))).join('');
      if (classes.includes('filled')) {
        if (kinds) filledKinds.push(kinds);
        continue;
      }
      const roles = ['tank', 'healer', 'dps'].filter(r => classes.includes(r));
      if (classes.includes('empty')) openSlots.push('any');
      else if (roles.length === 1) openSlots.push(roles[0]);
      else if (roles.length) openSlots.push('flex');
      else continue;  // class="slot " with no roles is a filled slot the site couldn't name
      openKinds.push(kinds);
    }
    out.push({
      id: (/data-id="([^"]*)"/.exec(b) || [])[1] || '',
      dc,
      category: decodeEntities_((RE_CATEGORY.exec(b) || [])[1] || ''),
      duty: duty ? stripTags_(duty[2]).trim() : '',
      crossWorld: duty ? duty[1].split(/\s+/).includes('cross') : false,
      tags,
      description: stripTags_(desc.replace(RE_TAG_SPAN, '')).replace(/\s+/g, ' ').trim(),
      creator: items.creator || '',
      world: items.world || '',
      expires: items.expires || '',
      updated: items.updated || '',
      seenAgo: minutesAgo_(items.updated || ''),
      minIl: ((RE_MIN_IL.exec(b) || [])[1] || '').trim(),
      filled: total ? Number(total[1]) : 0,
      total: total ? Number(total[2]) : 0,
      openSlots,
      openKinds,
      filledKinds,
    });
  }
  return out;
}

/** Minutes from xivpf's "updated" text: "now", "32 seconds ago", "a minute ago", "12 minutes ago", "an hour ago". */
function minutesAgo_(s) {
  let m;
  if ((m = /(\d+) minutes?/.exec(s))) return Number(m[1]);
  if (/a minute/.test(s)) return 1;
  if ((m = /(\d+) hours?/.exec(s))) return 60 * Number(m[1]);
  if (/an hour/.test(s)) return 60;
  return 0;  // "now" or seconds
}

function stripTags_(s) {
  return decodeEntities_(s.replace(/<[^>]*>/g, ''));
}

function decodeEntities_(s) {
  const named = {amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: String.fromCharCode(160)};
  return s.replace(/&(#[xX][0-9a-fA-F]+|#\d+|[a-zA-Z]+);/g, (m, e) => {
    if (e[0] === '#') {
      const cp = e[1] === 'x' || e[1] === 'X' ? parseInt(e.slice(2), 16) : parseInt(e.slice(1), 10);
      try { return String.fromCodePoint(cp); } catch (err) { return m; }
    }
    return named[e.toLowerCase()] ?? m;
  });
}

function listingKey(l) {
  // Stable across relists: the same recruiter re-posting the same duty is the same party.
  return `${l.dc}|${l.creator}|${l.duty}`;
}

function dutyDisplay(l) {
  return !l.duty || l.duty === 'None' ? 'No duty set' : l.duty;
}

function fullText(l) {
  return `${l.tags} ${l.description}`.trim();
}


// --- merc detection -----------------------------------------------
// A "merc" listing is one where the recruiter pays gil for help (a clear, a phase, filling for
// an hour, farming an item). Sellers (people *charging* gil for carries) and venue/raffle/gamba
// ads also mention gil, so those are filtered out first.

const RE_SELLER = new RegExp(
  '\\b(wts|selling|sells?|seller|for sale|for sell|pricing|cheap|discount|boost(s|ing)?|' +
  'buyers?|carry services?|clear services?|dm for (prices?|info|rates))\\b', 'i');
const RE_NOT_MERC = new RegExp(
  // venues, events and gambling
  '\\b(raffles?|gamba|gamble|gambling|giveaways?|give ?away|djs?|venue|club|lounge|bar|' +
  'cafe|tavern|nightclub|lottery|lotto|drt|death ?roll|bingo|auction|bid|prizes?|' +
  'prize ?pool|tourney|tournament|contest|duels?|sign ?ups?|rp|role ?play|' +
  // paying *to* the party: loot-master farms, buy-ins
  'loot ?master|lm|buy[- ]?in|entry fee|fees?|' +
  // item trading and venue/FC job ads
  'ceruleum|materials|per stack|per 999|in bulk|fc credits?|all positions|open positions|' +
  'staff|staffing|applications?)\\b', 'i');
const RE_MERC_WORD = /\bmercs?\b|mercenar/i;
const RE_PAY_WORD = new RegExp(
  '\\bpay(s|ing|ed)?\\b|\\bpaid\\b|\\bpay ?outs?\\b|\\bbount(y|ies)\\b|\\brewards?\\b|\\bcompensat|\\btip(s|ping)?\\b|' +
  '\\b(wtb|buying)\\b.{0,25}\\b(clears?|carry|carries|kills?|help|runs?)\\b', 'i');
const RE_PAY_CONTEXT = new RegExp(
  '\\b(for|per|each|ea|pp|a pop|clears?|kills?|phases?|p\\d+|c\\d\\d|lockout|hours?|hrs?|hr|runs?|reclear|' +
  'enrage|if|see)\\b|/', 'i');

// 10m, 2 mil, 1.5M, 500k, 1kk, 3 mills, 2 milly, 20MIL. Must start with a digit so "M4S" etc. never
// match, and MGP (Gold Saucer points) isn't gil.
const RE_AMOUNT = new RegExp(
  '(?<![\\w.,])(\\d+(?:[.,]\\d+)?)\\s*(kk|k|m|mils?|mills?|milly|mili|milli|mill?ions?|millons?|mln|mio)' +
  '(?![a-z])(?!\\s*mgp\\b)', 'gi');
const RE_AMOUNT_WORDS =  // a mil, two million, half a mil
    /\b(an?|one|two|three|four|five|six|seven|eight|nine|ten|half(?:\s+an?)?)\s+(mils?|mills?|mill?ions?)\b/gi;
const WORD_MILLIONS = {a: 1, an: 1, one: 1, two: 2, three: 3, four: 4, five: 5, six: 6, seven: 7, eight: 8, nine: 9, ten: 10, half: 0.5};
const RE_AMOUNT_LONG = /(?<![\d,])(\d{1,3}(?:,\d{3}){2,})(?![\d,])/g;  // 5,000,000
const RE_AMOUNT_GIL = /(?<![\w.,])(\d[\d,]*)\s*gil\b/gi;  // 500000 gil

/** Every gil amount mentioned, in millions. */
function payAmounts(text) {
  const out = [];
  for (const m of text.matchAll(RE_AMOUNT)) {
    const n = parseFloat(m[1].replace(',', '.'));
    out.push(m[2].toLowerCase() === 'k' ? n / 1000 : n);  // "kk" is millions too
  }
  for (const m of text.matchAll(RE_AMOUNT_WORDS)) out.push(WORD_MILLIONS[m[1].toLowerCase().split(/\s+/)[0]]);
  for (const m of text.matchAll(RE_AMOUNT_LONG)) out.push(Number(m[1].replace(/,/g, '')) / 1e6);
  for (const m of text.matchAll(RE_AMOUNT_GIL)) {
    const n = Number(m[1].replace(/,/g, ''));
    out.push(n < 1000 ? n : n / 1e6);  // "5 gil" is nonsense; treat small numbers as millions
  }
  return out;
}

function mercReason(l) {
  const text = fullText(l);
  let m;
  if ((m = RE_SELLER.exec(text))) return {merc: false, why: `seller ('${m[0]}')`};
  if ((m = RE_NOT_MERC.exec(text))) return {merc: false, why: `not a merc job ('${m[0]}')`};
  if (RE_MERC_WORD.test(text)) return {merc: true, why: 'merc keyword'};
  const amounts = payAmounts(text);
  const payWord = RE_PAY_WORD.test(text);
  if (amounts.length && payWord) return {merc: true, why: 'gil amount + pay keyword'};
  if (payWord && /\bgil\b/i.test(text)) return {merc: true, why: 'paying gil'};
  const ultimate = l.duty.includes('(Ultimate)');
  if (amounts.length && (ultimate || RE_PAY_CONTEXT.test(text))) {
    // Without an explicit "paying"/"merc", "1M each" in a [Loot] farm means you pay per drop,
    // and 100M+ for a clear is a sale, not a merc fee. Ultimates have no loot to sell (and
    // often carry the Loot tag anyway): gil on one is pay for help.
    if (l.tags.includes('[Loot]') && !ultimate) return {merc: false, why: 'loot party price'};
    if (Math.max(...amounts) >= 100) return {merc: false, why: 'big amount without pay word (likely a sale)'};
    return {merc: true, why: ultimate ? 'gil amount on an ultimate' : 'gil amount for a clear/phase/hour'};
  }
  return {merc: false, why: amounts.length ? 'amount without pay context' : 'no pay mentioned'};
}

function isMerc(l) {
  return mercReason(l).merc;
}

/** Biggest amount offered, in millions (0 if none was written). */
function maxPay(l) {
  const a = payAmounts(fullText(l));
  return a.length ? Math.max(...a) : 0;
}

function formatMillions(m) {
  if (m <= 0) return 'not stated';
  if (m < 1) return `${+(m * 1000).toPrecision(6)}K`;
  return `${+m.toPrecision(6)}M`;
}

export {configure, check_, showUltChannelNow};
