// Keep only time that is gameplay in BOTH maps: node intersect.js <out.json> <a.json> <b.json>
// (used for Diablo III: the new classifier map cut down to the hand-edited map, so its hand cuts stay)
const fs = require('fs');
const [out, fa, fb] = process.argv.slice(2);
const A = JSON.parse(fs.readFileSync(fa, 'utf8')).segments, B = JSON.parse(fs.readFileSync(fb, 'utf8')).segments;
const r = [];
for (const a of A) for (const b of B) { const s = Math.max(a[0], b[0]), e = Math.min(a[1], b[1]); if (e - s >= 6) r.push([s, e]); }
r.sort((x, y) => x[0] - y[0]);
fs.writeFileSync(out, JSON.stringify({ segments: r }));
let t = 0; for (const p of r) t += p[1] - p[0];
console.log(out, r.length, 'stretches', t, 's');
