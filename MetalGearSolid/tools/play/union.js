// Join the stretches of several maps: node union.js <out.json> <a.json> <b.json> [...]
// (used where an older map and the new one are both clean and each finds gameplay the other misses)
const fs = require('fs');
const [out, ...ins] = process.argv.slice(2);
let all = [];
for (const f of ins) all = all.concat(JSON.parse(fs.readFileSync(f, 'utf8')).segments);
all.sort((a, b) => a[0] - b[0]);
const m = [];
for (const p of all) { if (m.length && p[0] <= m[m.length - 1][1]) m[m.length - 1][1] = Math.max(m[m.length - 1][1], p[1]); else m.push([p[0], p[1]]); }
fs.writeFileSync(out, JSON.stringify({ segments: m }));
let t = 0; for (const p of m) t += p[1] - p[0];
console.log(out, m.length, 'stretches', t, 's');
