// Loads ../src/bot.js into a Node vm with fakes for what it runs on (see "what it runs on" in there), so it
// can be run and tested on the PC. const bot = require('./harness'); const ctx = bot.load({fetch, webhook, token, ...});
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const {createHash} = require('crypto');

/** A reply for the fake fetch: a body that isn't text or bytes goes as JSON. */
function response(code, body, headers) {
  const bytes = Buffer.isBuffer(body) ? body : Buffer.from(typeof body === 'string' ? body : JSON.stringify(body ?? ''), 'utf8');
  return {code, bytes: new Uint8Array(bytes), text: bytes.toString('utf8'),
          headers: Object.fromEntries(Object.entries(headers || {}).map(([k, v]) => [k.toLowerCase(), v]))};
}

/** opts: fetch(url, options) -> response(), webhook, token, clock {now}, console, props, replace [[text in bot.js, instead]]. */
function load(opts) {
  let src = fs.readFileSync(path.join(__dirname, '..', 'src', 'bot.js'), 'utf8');
  for (const [a, b] of opts.replace || []) {
    if (!src.includes(a)) throw new Error('replace target missing: ' + a);
    src = src.replace(a, b);
  }
  src = src.replace(/^import .*$/gm, '').replace(/^export \{.*\};$/m, '');
  const props = Object.assign({}, opts.props || {});
  const cacheStore = {};
  const clock = opts.clock || {now: Date.now()};
  const RealDate = Date;
  class FakeDate extends RealDate {
    constructor(...a) { if (a.length) super(...a); else super(clock.now); }
    static now() { return clock.now; }
  }
  const sandbox = {console: opts.console || console, Date: FakeDate, createHash, Buffer, encodeURIComponent, decodeURIComponent};
  vm.createContext(sandbox);
  vm.runInContext(src, sandbox, {filename: 'bot.js'});
  sandbox.most = 0;  // the most web requests any check made
  let requests = 0;
  sandbox.configure({
    fetch: async (url, o) => {
      requests++;
      const reply = opts.fetch(url, o || {});  // it happens now; the answer comes a moment later, like the real thing
      for (let i = 0; i < 3; i++) await null;
      return reply;
    },
    props: {
      all: () => Object.assign({}, props),
      set: (k, v) => { props[k] = String(v); },
      delete: k => { delete props[k]; },
    },
    cache: {
      get: k => (cacheStore[k] && cacheStore[k].until > clock.now ? cacheStore[k].v : null),
      put: (k, v, seconds) => {
        if (typeof v !== 'string' || !(seconds > 0)) throw new Error('cache.put needs text and a time');
        cacheStore[k] = {v, until: clock.now + seconds * 1000};
      },
    },
    sleep: async ms => { clock.now += ms; },
  }, {webhook: opts.webhook, token: opts.token});
  const check = sandbox.check_;
  sandbox.check_ = async (...a) => {
    requests = 0;
    try {
      return await check(...a);
    } finally {
      sandbox.most = Math.max(sandbox.most, requests);
    }
  };
  return Object.assign(sandbox, {props, cacheStore, clock});
}

/** Runs a test file's body: a crash is a failure. */
function run(body) {
  body().catch(e => {
    console.log('CRASHED', e);
    process.exitCode = 1;
  });
}

module.exports = {load, response, run};
