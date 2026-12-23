// Loads apps-script/Code.gs into a Node vm with fake Google Apps Script services, so its functions can be
// run and tested on the PC. Usage: const gas = require('./gas'); const ctx = gas.load({fetch: (url, opts) => ...});
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const crypto = require('crypto');

function response(code, body, headers) {
  const buf = Buffer.isBuffer(body) ? body : Buffer.from(typeof body === 'string' ? body : JSON.stringify(body ?? ''), 'utf8');
  return {
    getResponseCode: () => code,
    getContentText: () => buf.toString('utf8'),
    getBlob: () => blob(buf, 'application/octet-stream', 'x'),
    getAllHeaders: () => headers || {},
  };
}

function blob(buf, type, name) {
  const b = {bytes: buf, type, name, getBytes: () => [...buf], setName: n => { b.name = n; return b; }, getName: () => b.name};
  return b;
}

function load(opts) {
  const file = opts.file || path.join(__dirname, '..', 'apps-script', 'Code.gs');
  let src = fs.readFileSync(file, 'utf8');
  for (const [a, b] of opts.replace || []) {
    if (a instanceof RegExp ? !a.test(src) : !src.includes(a)) throw new Error('replace target missing: ' + a);
    src = src.replace(a, b);
  }
  const props = Object.assign({}, opts.props || {});
  const cacheStore = {};
  const triggers = opts.triggers || [];  // {fn, id, every (minutes) or at (ms)}
  let triggerIds = 100;
  const clock = opts.clock || {now: Date.now()};
  const RealDate = Date;
  class FakeDate extends RealDate {
    constructor(...a) { if (a.length) super(...a); else super(clock.now); }
    static now() { return clock.now; }
  }
  const sandbox = {
    console: opts.console || console,
    Date: FakeDate,
    JSON, Math, Object, Array, String, Number, Boolean, RegExp, Set, Map, Error, encodeURIComponent, decodeURIComponent,
    parseInt, parseFloat, isNaN, Promise,
    UrlFetchApp: {
      fetch: (url, o) => opts.fetch(url, o || {}),
      fetchAll: reqs => reqs.map(r => opts.fetch(r.url, r)),
    },
    PropertiesService: {
      getScriptProperties: () => ({
        getProperties: () => Object.assign({}, props),
        getProperty: k => (k in props ? props[k] : null),
        setProperty: (k, v) => {
          if (String(v).length > 9000) throw new Error(`property ${k} too big: ${String(v).length}`);
          props[k] = String(v);
        },
        deleteProperty: k => { delete props[k]; },
      }),
    },
    CacheService: {
      getScriptCache: () => ({
        get: k => cacheStore[k] ?? null,
        getAll: ks => Object.fromEntries(ks.filter(k => k in cacheStore).map(k => [k, cacheStore[k]])),
        put: (k, v) => {
          if (String(v).length > 100000) throw new Error('cache value too big');
          cacheStore[k] = String(v);
        },
      }),
    },
    LockService: {getScriptLock: () => ({tryLock: () => true, releaseLock: () => {}})},
    ScriptApp: {
      getProjectTriggers: () => triggers.map(t => ({getHandlerFunction: () => t.fn, getUniqueId: () => t.id})),
      deleteTrigger: t => {
        const i = triggers.findIndex(x => x.id === t.getUniqueId());
        if (i < 0) throw new Error('no such trigger');
        triggers.splice(i, 1);
      },
      newTrigger: fn => ({timeBased: () => {
        const make = spec => ({create: () => {
          if (opts.triggerFails) throw new Error('trigger service down');
          if (triggers.length >= 20) throw new Error('too many triggers');
          const t = Object.assign({fn, id: String(++triggerIds)}, spec);
          triggers.push(t);
          return {getUniqueId: () => t.id, getHandlerFunction: () => fn};
        }});
        return {everyMinutes: n => make({every: n}), at: d => make({at: d.getTime()})};
      }}),
    },
    Utilities: {
      DigestAlgorithm: {MD5: 'md5'},
      Charset: {UTF_8: 'utf8'},
      computeDigest: (alg, s) => [...crypto.createHash(alg).update(s, 'utf8').digest()],
      base64EncodeWebSafe: bytes => Buffer.from(bytes.map(b => b & 255)).toString('base64').replace(/\+/g, '-').replace(/\//g, '_'),
      base64Encode: bytes => Buffer.from(bytes.map(b => b & 255)).toString('base64'),
      base64Decode: s => [...Buffer.from(s, 'base64')],
      newBlob: (bytes, type, name) => blob(Buffer.from(bytes.map(b => b & 255)), type, name),
      sleep: ms => { clock.now += ms; },
    },
  };
  vm.createContext(sandbox);
  vm.runInContext(src + '\n;this.__exports = {' + (opts.exports || []).join(',') + '};', sandbox, {filename: 'Code.gs'});
  sandbox.props = props;
  sandbox.cacheStore = cacheStore;
  sandbox.clock = clock;
  sandbox.triggers = triggers;
  return sandbox;
}

module.exports = {load, response, blob};
