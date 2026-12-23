// shortHash_ (plain-JS MD5) must give exactly what Utilities.computeDigest(MD5, UTF-8) + base64EncodeWebSafe
// gave, or the saved hashes (who was seen, who was pinged) stop matching. node hash_test.js
const gas = require('./gas');
const crypto = require('crypto');

const ctx = gas.load({fetch: () => { throw new Error('no fetch'); }, console: {log: () => {}, warn: () => {}}});
// What Google gives: MD5 of the UTF-8 (lone surrogates as '?', like Java), web-safe base64, '=' stripped.
const google = s => crypto.createHash('md5').update(Buffer.from(s.replace(/[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]/g, '?'), 'utf8'))
  .digest('base64').replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

const samples = ['', 'a', 'abc', 'message digest', 'Woot A\'raeth @ Odin|Futures Rewritten (Ultimate)|Light',
                 '💰 15M · Dancing Mad (Ultimate) · 8/8 · ⚔️❔🛡️', '日本語のパーティ募集', 'x\uD800y', 'é'.repeat(300)];
for (let n = 0; n < 200; n++) samples.push('z'.repeat(n));  // every padding boundary (55, 56, 63, 64, 119, 120...)
let seed = 7;
const rnd = k => (seed = (seed * 1103515245 + 12345) % 2147483648) % k;
const pool = 'aZ09 _-|@()·💰🛡️日本éß\u{1F600}';
for (let n = 0; n < 2000; n++) {
  let s = '';
  for (let k = rnd(400); k > 0; k--) s += [...pool][rnd([...pool].length)];
  samples.push(s);
}
samples.push(JSON.stringify({content: 'x'.repeat(6000), embeds: [{title: 'TOP', description: '·'.repeat(4000)}]}));

let bad = 0;
for (const s of samples) {
  const got = ctx.shortHash_(s), want = google(s);
  if (got !== want) { bad++; if (bad < 5) console.log('FAIL', JSON.stringify(s.slice(0, 40)), got, want); }
}
console.log(bad ? `${bad} of ${samples.length} FAILED` : `all ${samples.length} match`);
process.exit(bad ? 1 : 0);
