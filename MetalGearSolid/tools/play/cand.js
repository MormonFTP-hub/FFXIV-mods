// Candidates to look at: frames nobody labelled yet whose classifier score is at least <lo>, as a sheet
// with frame numbers (so a person can label them). node cand.js <work dir> <id> <lo> [max=156]
// Prints the frame list too.
const fs = require('fs'), path = require('path'), lib = require('./lib.js');
const [dir, id, lo, mx] = process.argv.slice(2);
const meta = JSON.parse(fs.readFileSync(path.join(dir, 'all_meta.json'), 'utf8'));
const s = lib.spec(meta, id, 2);
const sc = JSON.parse(fs.readFileSync(path.join(dir, 'out', id + '_scores.json'), 'utf8')).p;
const lab = new Set();
const f = path.join(__dirname, 'labels', id + '.txt');
if (fs.existsSync(f)) for (const line of fs.readFileSync(f, 'utf8').split(/\r?\n/)) { const m = line.trim().match(/^([GS?])\s+(.*)$/); if (!m) continue; for (const part of m[2].split(/[ ,]+/)) { const r = part.match(/^(\d+)(?:-(\d+))?$/); if (r) for (let k = +r[1]; k <= (r[2] ? +r[2] : +r[1]); k++) lab.add(k); } }
const idx = []; for (let k = 0; k < sc.length; k++) if (!lab.has(k) && sc[k] >= +lo) idx.push(k);
const N = Math.min(+(mx || 156), idx.length), pick = [];
for (let j = 0; j < N; j++) pick.push(idx[Math.floor((j + 0.5) * idx.length / N)]);
if (pick.length) {
  const frames = lib.loadFrames(dir, s);
  lib.writeSheet(path.join(dir, 'sheets', id + '_cand.jpg'), pick.map((k) => ({ frame: frames[k], label: k })), s.W, s.H, 12, { gap: 2 });
}
console.log('candidates', idx.length, 'shown', N);
console.log(pick.join(','));
