// Builds the ultimate board from a saved xivpf page, checks every message against Discord's 2000
// characters, and prints it (with -p). node ult_sizes.js [listings.html] [-p] [minCount]
const bot = require('./harness');
const fs = require('fs');

const args = process.argv.slice(2);
const file = args.find(a => a.endsWith('.html')) || __dirname + '/../../tests/samples/listings_1204.html';
const print = args.includes('-p');
const minCount = Number(args.find(a => /^\d+$/.test(a)) || 0);
const html = fs.readFileSync(file, 'utf8');
const ctx = bot.load({fetch: () => { throw new Error('no fetch'); }, console: {log: () => {}, warn: () => {}}});
const listings = ctx.parseListings(html, ['Aether', 'Crystal', 'Dynamis', 'Primal', 'Chaos', 'Light']);
// Same filtering as runPoll_: a listing not re-seen while its data center + category was is gone.
const groupOf = l => `${l.dc}|${l.category}`;
const lastRefresh = {};
for (const l of listings) lastRefresh[groupOf(l)] = Math.min(lastRefresh[groupOf(l)] ?? 999, l.seenAgo);
const live = {};
for (const l of listings) if (!(ctx.listingKey(l) in live) && !(l.seenAgo - lastRefresh[groupOf(l)] >= ctx.GONE_STALE_MIN)) live[ctx.listingKey(l)] = l;
const ults = ctx.ultOnePerParty_(Object.values(live).filter(ctx.isUltimate_));
const now = Date.now();
const messages = ctx.ultMessages_(ults, l => now - (ults.indexOf(l) % 7 ? 3600000 : 60000), now, minCount);
const rows = messages.reduce((n, m) => n + m.content.split('\n').filter(x => /^P\d|^ {2,}|^\S+ {2,}\S/.test(x) && !/^Prog /.test(x)).length, 0);
console.log(`${ults.length} ultimate parties, ${messages.length} messages, ${messages.reduce((n, m) => n + m.content.split('\n').length, 0)} lines`);
messages.forEach((m, i) => {
  const bad = (m.content || '').length > 2000 ? '  BAD: content over 2000' : '';
  console.log(`message ${i + 1}: ${m.content.length} chars, ${m.content.split('\n').length} lines${bad}`);
  if (print) console.log(m.content + '\n------');
});
