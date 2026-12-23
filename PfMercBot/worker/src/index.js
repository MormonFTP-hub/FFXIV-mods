/**
 * Runs the PF Mercs boards (bot.js) on Cloudflare: one Durable Object that wakes itself up every minute, does
 * a check, and keeps what the boards need to remember. A cron trigger every few minutes starts it again
 * should it ever stop.
 *
 * https://pf-mercs.lack-age-im.workers.dev shows how the last checks went (no names, no messages);
 * /show writes what the ultimate board's channel shows now to the log (`wrangler tail`).
 */
import {DurableObject} from 'cloudflare:workers';
import {configure, check_, showUltChannelNow} from './bot.js';

const EVERY_MS = 60000;
const MAX_FETCHES = 49;  // Cloudflare's free plan stops a run at 50 web requests
const HISTORY = 240;  // checks remembered for the status page
const BOT_ID = '1570476999628030112';  // the PF Mercs app; a bot token starts with its id in base64

export class Boards extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.kv = ctx.storage.kv;
    this.fetches = 0;
    // The secrets may be pasted with what's around them (the whole line of the old script): only the value counts.
    this.token = (/[\w-]{18,}\.[\w-]+\.[\w-]+/.exec(env.DISCORD_BOT_TOKEN || '') || [''])[0];
    this.webhook = (/https:\/\/(?:\w+\.)?discord(?:app)?\.com\/api\/webhooks\/\d+\/[\w-]+/.exec(env.WEBHOOK_URL || '') || [''])[0];
    configure(this.services(), {webhook: this.webhook, token: this.token});
  }

  /** What bot.js runs on (it says what each does). */
  services() {
    const kv = this.kv;
    const put = (key, value) => { if (kv.get(key) !== value) kv.put(key, value); };  // writes are what the free plan counts
    return {
      fetch: async (url, {method = 'get', headers = {}, contentType, payload} = {}) => {
        if (++this.fetches > MAX_FETCHES) throw new Error('that check needed too many web requests: the next one carries on');
        const init = {method: method.toUpperCase(), headers: {'User-Agent': 'pf-mercs-bot/1.0', ...headers}, signal: AbortSignal.timeout(20000)};
        if (payload && typeof payload === 'object') {  // a form, with files
          init.body = new FormData();
          for (const [name, x] of Object.entries(payload)) {
            if (typeof x === 'string') init.body.append(name, x);
            else init.body.append(name, new Blob([x.bytes], {type: x.type}), x.name);
          }
        } else if (payload) {
          init.body = payload;
          if (contentType) init.headers['Content-Type'] = contentType;
        }
        const r = await fetch(url, init);
        const bytes = new Uint8Array(await r.arrayBuffer());
        let text;
        return {code: r.status, bytes, headers: Object.fromEntries(r.headers), get text() { return text ??= new TextDecoder().decode(bytes); }};
      },
      props: {
        all: () => Object.fromEntries([...kv.list({prefix: 'p:'})].map(([k, v]) => [k.slice(2), v])),
        set: (k, v) => put('p:' + k, String(v)),
        delete: k => { kv.delete('p:' + k); },
      },
      cache: {
        get: k => {
          const hit = kv.get('c:' + k);
          return hit && hit.until > Date.now() ? hit.v : null;
        },
        put: (k, v, seconds) => kv.put('c:' + k, {v, until: Date.now() + seconds * 1000}),
      },
      sleep: ms => scheduler.wait(ms),
    };
  }

  /** Why it isn't checking, or '' when it should be. */
  waitingFor() {
    const secrets = [];
    if (!this.env.DISCORD_BOT_TOKEN) secrets.push('DISCORD_BOT_TOKEN is missing');
    else if (tokenBotId(this.token) !== BOT_ID) secrets.push("DISCORD_BOT_TOKEN isn't the PF Mercs bot's token");
    if (!this.env.WEBHOOK_URL) secrets.push('WEBHOOK_URL is missing');
    else if (!this.webhook) secrets.push("WEBHOOK_URL isn't a Discord webhook address");
    if (secrets.length) return secrets.join('; ');
    if (this.env.RUN !== '1') return 'switched off (RUN in wrangler.jsonc)';
    return this.kv.get('moved') ? '' : 'the old bot to hand over (moveToCloudflare in its script)';
  }

  /** Books the next check if none is booked. */
  async start() {
    if (this.waitingFor()) return;
    const next = await this.ctx.storage.getAlarm();
    if (next === null || next < Date.now() - 2 * EVERY_MS) await this.ctx.storage.setAlarm(Date.now());
  }

  /**
   * The old bot (Google) handing over, once: what it remembers (its messages, who was seen and pinged, the
   * switches). It shows it's the same bot by having the same token. Returns [status, text].
   */
  async takeOver(auth, state) {
    if (!this.token || auth !== 'Bot ' + this.token) return [403, "the two bots don't have the same token"];
    if (this.kv.get('moved')) return [409, 'already handed over'];
    const strings = o => Object.entries(o || {}).filter(([, v]) => typeof v === 'string');
    if (!strings(state && state.props).some(([k]) => k === 'ult' || k === 'board')) return [400, 'nothing to take over'];
    this.kv.put('moved', Date.now());
    const waiting = this.waitingFor();
    if (waiting) {
      this.kv.delete('moved');
      return [409, waiting];
    }
    for (const [k, v] of strings(state.props)) this.kv.put('p:' + k, v);
    for (const [k, v] of strings(state.cache)) this.kv.put('c:' + k, {v, until: Date.now() + 6 * 3600000});
    await this.start();
    return [200, 'taken over'];
  }

  async alarm() {
    if (this.waitingFor()) return;
    const at = Date.now();
    await this.ctx.storage.setAlarm(at + EVERY_MS);  // first, so a check that dies doesn't stop the boards
    this.fetches = 0;
    const {error, waited, stages} = await check_();
    const run = {at, ms: Date.now() - at, waited, fetches: this.fetches, stages};
    if (error) run.error = error;
    this.kv.put('runs', [run].concat(this.kv.get('runs') || []).slice(0, HISTORY));
  }

  async status() {
    const runs = this.kv.get('runs') || [], next = await this.ctx.storage.getAlarm();
    const gaps = runs.slice(1).map((r, i) => (runs[i].at - r.at) / 1000).sort((a, b) => a - b);
    return {
      waitingFor: this.waitingFor() || undefined,
      now: new Date().toISOString(),
      lastCheck: runs.length ? new Date(runs[0].at).toISOString() : null,
      nextCheck: next ? new Date(next).toISOString() : null,
      checks: runs.length,
      failed: runs.filter(r => r.error).length,
      secondsBetween: gaps.length ? {middle: gaps[gaps.length >> 1], longest: gaps[gaps.length - 1]} : null,
      mostWebRequests: Math.max(0, ...runs.map(r => r.fetches)),
      last: runs.slice(0, 15).map(r => ({...r, at: new Date(r.at).toISOString()})),
    };
  }

  /** The ultimate board's channel, into the log: at most every 20 seconds. */
  async show() {
    if (this.waitingFor() || Date.now() - (this.shownAt || 0) < 20000) return 'not now';
    this.shownAt = Date.now();
    this.fetches = Math.min(this.fetches, MAX_FETCHES - 1);
    await showUltChannelNow();
    return 'written to the log';
  }
}

function tokenBotId(token) {
  try {
    return atob(token.split('.')[0].replace(/-/g, '+').replace(/_/g, '/'));
  } catch (e) {
    return '';
  }
}

const boards = env => env.BOARDS.get(env.BOARDS.idFromName('main'), {locationHint: 'enam'});

export default {
  async fetch(request, env) {
    const path = new URL(request.url).pathname;
    if (request.method === 'POST' && path === '/takeover') {
      const [status, text] = await boards(env).takeOver(request.headers.get('Authorization'), await request.json().catch(() => null));
      return new Response(text, {status});
    }
    if (request.method !== 'GET') return new Response('Not found', {status: 404});
    if (path === '/') {
      await boards(env).start();
      return Response.json(await boards(env).status(), {headers: {'Cache-Control': 'no-store'}});
    }
    if (path === '/show') return new Response(await boards(env).show());
    return new Response('Not found', {status: 404});
  },
  async scheduled(event, env) {
    await boards(env).start();
  },
};
