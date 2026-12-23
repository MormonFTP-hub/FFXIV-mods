// Runs index.js (the checks every minute, what it remembers, the handover) with a fake Cloudflare around the
// real bot.js, and a tiny fake Discord. node index_test.js
const fs = require('fs');
const os = require('os');
const path = require('path');
const {pathToFileURL} = require('url');
const {run} = require('./harness');

let fails = 0;
const ok = (cond, what) => {
  console.log(`${cond ? 'PASS' : 'FAIL'} ${what}`);
  if (!cond) fails++;
};
const TOKEN = Buffer.from('1570476999628030112').toString('base64').replace(/=+$/, '') + '.abc.def';
const HOOK = 'https://discord.com/api/webhooks/111222333/fake-token_x';
const HTML = fs.readFileSync(__dirname + '/../../tests/samples/listings_1204.html', 'utf8');

run(async () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'pfmercs-'));
  const src = path.join(__dirname, '..', 'src');
  fs.writeFileSync(path.join(dir, 'bot.mjs'), fs.readFileSync(path.join(src, 'bot.js'), 'utf8'));
  fs.writeFileSync(path.join(dir, 'index.mjs'), fs.readFileSync(path.join(src, 'index.js'), 'utf8')
      .replace("import {DurableObject} from 'cloudflare:workers';", 'class DurableObject { constructor(ctx, env) { this.ctx = ctx; this.env = env; } }')
      .replace("'./bot.js'", "'./bot.mjs'"));
  const {Boards, default: worker} = await import(pathToFileURL(path.join(dir, 'index.mjs')));
  fs.rmSync(dir, {recursive: true});

  let writes = 0, alarm = null, now = Date.parse('2026-12-04T20:00:00Z');
  Date.now = () => now;
  console.warn = () => {};
  globalThis.scheduler = {wait: async ms => { now += ms; }};
  const newBot = env => {
    const store = new Map();
    alarm = null;
    writes = 0;
    const kv = {get: k => store.get(k), put: (k, v) => { writes++; store.set(k, structuredClone(v)); }, delete: k => store.delete(k),
                list: ({prefix}) => [...store].filter(([k]) => k.startsWith(prefix))};
    const b = new Boards({storage: {kv, getAlarm: async () => alarm, setAlarm: async t => { alarm = +t; }}}, env);
    return Object.assign(b, {store, asWorker: {...env, BOARDS: {idFromName: x => x, get: () => b}}});
  };
  const get = async (b, p, o) => worker.fetch(new Request('https://x.test' + p, o), b.asWorker);
  const all = {DISCORD_BOT_TOKEN: `const DISCORD_BOT_TOKEN = '${TOKEN}';  // double-click and paste the bot's token\n`,  // pasted as whole lines
               WEBHOOK_URL: `const WEBHOOK_URL = '${HOOK}';  // double-click PASTE_WEBHOOK_URL_HERE and paste\n`, RUN: '1'};
  {
    const b = newBot({DISCORD_BOT_TOKEN: TOKEN, WEBHOOK_URL: HOOK + '?wait=true', RUN: '1'}), c = newBot(all);
    ok(b.token === TOKEN && b.webhook === HOOK && c.token === TOKEN && c.webhook === HOOK, 'the secrets work on their own or as the whole line');
  }

  // the fake Discord: messages by id, the last form it got
  let id = 1580000000000000100n, form = null, sent = [], down = false;
  const channels = {hook: [], ult: []};
  const json = (body, status = 200) => new Response(JSON.stringify(body), {status, headers: {'content-type': 'application/json'}});
  globalThis.fetch = async (url, o) => {
    sent.push(`${o.method} ${url}`);
    if (!o.headers['User-Agent']) throw new Error('no User-Agent');
    if (url === 'https://xivpf.com/listings') return down ? new Response('oops', {status: 502}) : new Response(HTML);
    if (url.includes('xivapi.com/i/')) return new Response(new Uint8Array([137, 80, 78, 71]));
    if (url.includes('v2.xivapi.com')) return json({results: [{fields: {Name: decodeURIComponent(url).split('"')[1], Image: {id: 1, path_hr1: 'ui/icon/112000/112001_hr1.tex'}}}]});
    if (url.includes('lodestone')) return new Response('<html></html>');
    const list = url.includes('/webhooks/') ? channels.hook : channels.ult;
    if (/reactions/.test(url)) return o.method === 'PUT' ? new Response(null, {status: 204}) : json([]);
    let body = {};
    if (o.body instanceof FormData) form = o.body, body = JSON.parse(form.get('payload_json'));
    else if (o.body) body = JSON.parse(o.body);
    if (o.method === 'GET' && /messages\?limit/.test(url)) return json(list === channels.ult && url.includes('1578413380136345682') ? list.slice().reverse() : channels.hook.slice().reverse());
    if (o.method === 'GET') return json({channel_id: '1563652844240896081', guild_id: '1', id: '1'});
    if (o.method === 'POST') {
      const m = {id: String(id += 1000n), author: {id: '1570476999628030112'}, ...(list === channels.hook ? {webhook_id: '111222333'} : {}), ...body};
      list.push(m);
      return json(m);
    }
    const i = list.findIndex(x => url.includes('/messages/' + x.id));
    if (i < 0) return json({}, 404);
    if (o.method === 'DELETE') return list.splice(i, 1), new Response(null, {status: 204});
    return json(Object.assign(list[i], body));
  };

  // not set up yet, or not right: it says what's missing and does nothing
  for (const [env, says] of [[{RUN: '1'}, /DISCORD_BOT_TOKEN is missing; WEBHOOK_URL is missing/], [{...all, DISCORD_BOT_TOKEN: 'eHh4.a.b'}, /isn't the PF Mercs bot/],
                             [{...all, WEBHOOK_URL: 'https://example.com'}, /isn't a Discord webhook/], [{...all, RUN: '0'}, /switched off/], [all, /old bot to hand over/]]) {
    const b = newBot(env), s = await (await get(b, '/')).json();
    await b.alarm();
    ok(says.test(s.waitingFor) && alarm === null && !sent.length, `waits: ${s.waitingFor}`);
    ok(!JSON.stringify(s).includes(TOKEN) && !JSON.stringify(s).includes('fake-token'), '...without showing a secret');
  }

  // the handover: only from the bot with the same token, only once
  const b = newBot(all);
  const over = (auth, body) => get(b, '/takeover', {method: 'POST', headers: {Authorization: auth}, body: JSON.stringify(body)});
  const state = {props: {ultseen: '{"abc":[1,2]}', board: 'null'}, cache: {lodestone: '{"A B@Cerberus":"1"}'}};
  ok((await over('Bot nope', state)).status === 403 && !b.store.size, 'a stranger can\'t hand anything over');
  ok((await over('Bot ' + TOKEN, {props: {}})).status === 400 && !b.store.size, 'nothing to take over: refused');
  ok((await over('Bot ' + TOKEN, state)).status === 200 && b.store.get('p:ultseen') === state.props.ultseen && alarm === now, 'taken over: it remembers, and the first check is booked for now');
  ok((await over('Bot ' + TOKEN, state)).status === 409, 'only once');
  ok(b.services().cache.get('lodestone') === state.cache.lodestone, 'what was in the cache came along');

  // checks
  const t0 = now;
  await b.alarm();
  ok(alarm === t0 + 60000, 'the next check is booked a minute after this one started');
  let s = await (await get(b, '/')).json();
  ok(!s.waitingFor && s.checks === 1 && s.failed === 0 && s.last[0].fetches > 10 && s.mostWebRequests <= 49, `first check done (${s.last[0].fetches} web requests): ${s.last[0].error || 'no error'}`);
  ok(channels.hook.length === 2 && channels.ult.length > 5, `both boards posted (${channels.hook.length} + ${channels.ult.length} messages)`);
  ok(form && [...form.keys()].includes('files[0]') && form.get('files[0]').size === 4 && /\.png$/.test(form.get('files[0]').name), 'the pictures went along as files');
  const ids = JSON.stringify([channels.hook, channels.ult].map(l => l.map(m => m.id)));
  sent = [];
  writes = 0;
  now = alarm;
  await b.alarm();
  ok(JSON.stringify([channels.hook, channels.ult].map(l => l.map(m => m.id))) === ids && sent.filter(x => /^(POST|DELETE)/.test(x)).length === 0, `second check: the same messages, nothing posted (${sent.length} web requests)`);
  ok(writes <= 8, `few writes on a quiet check (${writes}: ${writes * 1440} a day of 100,000)`);

  // xivpf down: noted, and it carries on
  down = true;
  now = alarm;
  await b.alarm();
  s = await (await get(b, '/')).json();
  ok(/HTTP 502/.test(s.last[0].error) && s.failed === 1 && alarm === now + 60000, `a failed check is noted and the next one is booked: ${s.last[0].error}`);
  down = false;

  // it stopped somehow: the cron trigger starts it again
  alarm = null;
  await worker.scheduled({}, b.asWorker);
  ok(alarm === now, 'started again when no check was booked');
  alarm = now + 30000;
  await worker.scheduled({}, b.asWorker);
  ok(alarm === now + 30000, 'left alone when one is');

  // Cloudflare's 50 web requests a run
  b.fetches = 49;
  let stopped = '';
  await b.services().fetch('https://xivpf.com/listings', {}).catch(e => { stopped = e.message; });
  ok(/too many web requests/.test(stopped), 'stops before the 50th web request');
  ok((await get(b, '/nope')).status === 404 && (await get(b, '/', {method: 'POST'})).status === 404, 'nothing else to see');
  console.log(fails ? `${fails} FAILED` : 'all passed');
  process.exitCode = fails ? 1 : 0;
});
