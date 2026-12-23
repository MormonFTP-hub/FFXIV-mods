// Runs Code.gs checks against a fake xivpf (the saved snapshot), a fake Discord (webhook + bot through
// the relay) and fake Lodestone/XIVAPI, and checks both boards. node board_test.js
const gas = require('./gas');
const fs = require('fs');

const HTML = fs.readFileSync(__dirname + '/samples/listings_1204.html', 'utf8');
const BOT_ID = '1570476999628030112';
const TOKEN = Buffer.from(BOT_ID).toString('base64').replace(/=+$/, '') + '.abc.def';
const OWNER = '161345179222147072';
const MERC_CH = '1563652844240896081';
const ULT_CH = '1580000000000000001';
const HOOK = '111222333';
const BOT_API = 'https://pf-mercs-relay.lack-age-im.workers.dev/api/v10';

let fails = 0;
const ok = (cond, what) => {
  console.log(`${cond ? 'PASS' : 'FAIL'} ${what}`);
  if (!cond) fails++;
};

let nextId = 1580000000000000100n;
const newId = () => String(nextId += 1000n);
const channels = {[MERC_CH]: [], [ULT_CH]: []};  // oldest first
const reactions = {};  // message id -> [user ids]
const calls = [];
let html = HTML;

function jsonReply(code, body) {
  return gas.response(code, body);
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
  if (url === 'https://xivpf.com/listings') return gas.response(200, html);
  if (url.startsWith('https://xivapi.com/i/')) return gas.response(200, Buffer.from([137, 80, 78, 71]));
  if (url.startsWith('https://v2.xivapi.com/')) return jsonReply(200, {results: []});
  if (url.startsWith('https://na.finalfantasyxiv.com/lodestone/')) return gas.response(200, '<html></html>');
  // webhook
  const hookBase = `https://discord.com/api/webhooks/${HOOK}/fake-token_x`;
  if (url.startsWith(hookBase)) {
    const rest = url.slice(hookBase.length).replace('?wait=true', '');
    if (method === 'get' && rest === '') return jsonReply(200, {channel_id: MERC_CH});
    const list = channels[MERC_CH];
    if (method === 'post' && rest === '') {
      const m = Object.assign({id: newId(), webhook_id: HOOK, author: {id: HOOK, bot: true}}, body);
      list.push(m);
      return jsonReply(200, m);
    }
    const id = (/\/messages\/(\d+)/.exec(rest) || [])[1];
    const m = list.find(x => x.id === id);
    if (!m) return jsonReply(404, {message: 'Unknown Message'});
    if (method === 'patch') { Object.assign(m, body); return jsonReply(200, m); }
    if (method === 'delete') { list.splice(list.indexOf(m), 1); return gas.response(204, ''); }
  }
  if (url.startsWith(BOT_API)) {
    if ((o.headers || {}).Authorization !== 'Bot ' + TOKEN) return jsonReply(401, {message: 'bad token'});
    const rest = url.slice(BOT_API.length);
    if (rest === '/users/@me') return jsonReply(200, {id: BOT_ID, username: 'PF Mercs'});
    let m;
    if ((m = /^\/channels\/(\d+)\/messages\?limit=100$/.exec(rest)) && method === 'get') {
      return jsonReply(200, (channels[m[1]] || []).slice().reverse().slice(0, 100));
    }
    if ((m = /^\/channels\/(\d+)\/messages\/(\d+)\/reactions\/([^/?]+)(\/@me|\?limit=100)$/.exec(rest))) {
      if (m[4] === '/@me' && method === 'put') { (reactions[m[2]] = reactions[m[2]] || []).push(BOT_ID); return gas.response(204, ''); }
      return jsonReply(200, (reactions[m[2]] || []).map(id => ({id})));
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
      if (method === 'patch') { Object.assign(msg, body); return jsonReply(200, msg); }
      if (method === 'delete') { list.splice(list.indexOf(msg), 1); return gas.response(204, ''); }
    }
  }
  throw new Error('unexpected fetch ' + method + ' ' + url);
}

const clock = {now: Date.parse('2026-12-04T20:00:00Z')};
const ctx = gas.load({
  fetch: fakeFetch,
  clock,
  console: {log: () => {}, warn: (...a) => console.log('  warn:', ...a)},
  replace: [
    ["const WEBHOOK_URL = 'PASTE_WEBHOOK_URL_HERE';", `const WEBHOOK_URL = 'https://discord.com/api/webhooks/${HOOK}/fake-token_x';`],
    ["const DISCORD_BOT_TOKEN = 'PASTE_BOT_TOKEN_HERE';", `const DISCORD_BOT_TOKEN = '${TOKEN}';`],
    ["const ULT_CHANNEL_ID = '1578413380136345682';", "const ULT_CHANNEL_ID = '';"],
  ],
});
const check = () => { calls.length = 0; ctx.check_(true); clock.now += 60000; };
const ult = () => channels[ULT_CH];
const merc = () => channels[MERC_CH];
const ultState = () => JSON.parse(ctx.props.ult);

check();
ok(merc().length >= 2 && /NA \+ EU/.test(merc()[0].embeds[0].title), 'merc board works with the ultimate board off');
ok(ult().length === 0 && !calls.some(c => c.includes(ULT_CH)), 'nothing sent to the ultimate channel');
ok(!('ult' in ctx.props), 'no ult state');
console.log(fails ? `${fails} FAILED` : 'all passed');
