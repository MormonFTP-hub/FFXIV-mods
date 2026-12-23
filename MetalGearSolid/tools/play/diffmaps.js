// Frames one map marks and another does not, as a sheet: node diffmaps.js <work dir> <id> <a.json> <b.json> [max=156]
// (shows frames inside a's stretches but outside b's)
const fs = require('fs'), path = require('path'), lib = require('./lib.js');
const [dir, id, fa, fb, mx] = process.argv.slice(2);
const meta = JSON.parse(fs.readFileSync(path.join(dir, 'all_meta.json'), 'utf8'));
const s = lib.spec(meta, id, 2), frames = lib.loadFrames(dir, s);
const A = JSON.parse(fs.readFileSync(fa, 'utf8')).segments, B = JSON.parse(fs.readFileSync(fb, 'utf8')).segments;
const inn = (segs, k) => segs.some((p) => k * s.step >= p[0] && k * s.step < p[1]);
const idx = []; for (let k = 0; k < frames.length; k++) if (inn(A, k) && !inn(B, k)) idx.push(k);
const N = Math.min(+(mx || 156), idx.length), tiles = [];
for (let j = 0; j < N; j++) { const k = idx[Math.floor((j + 0.5) * idx.length / N)]; tiles.push({ frame: frames[k], label: k }); }
const out = path.join(dir, 'sheets', id + '_diff.jpg');
if (tiles.length) lib.writeSheet(out, tiles, s.W, s.H, 12, { gap: 2 });
console.log(out, 'frames in a not b:', idx.length, 'shown', N);
