// The frame numbers a "marked"/"unmarked" sheet showed (same picking as sheet.js), so they can be
// written into a label file: node shown.js <work dir> <id> <map.json> <marked|unmarked> [how many=156] [fresh]
const fs = require('fs'), path = require('path'), lib = require('./lib.js');
const [dir, id, mapf, mode, hm, fresh] = process.argv.slice(2);
const meta = JSON.parse(fs.readFileSync(path.join(dir, 'all_meta.json'), 'utf8'));
const s = lib.spec(meta, id, 2);
const segs = JSON.parse(fs.readFileSync(mapf, 'utf8')).segments;
const skip = new Set();
if (fresh === 'fresh' && fs.existsSync(path.join(__dirname, 'labels', id + '.txt'))) for (const line of fs.readFileSync(path.join(__dirname, 'labels', id + '.txt'), 'utf8').split(/\r?\n/)) { const m = line.trim().match(/^([GS?])\s+(.*)$/); if (!m) continue; for (const part of m[2].split(/[ ,]+/)) { const r = part.match(/^(\d+)(?:-(\d+))?$/); if (r) for (let k = +r[1]; k <= (r[2] ? +r[2] : +r[1]); k++) skip.add(k); } }
const idx = []; for (let k = 0; k < s.count; k++) { const mk = segs.some((p) => k * s.step >= p[0] && k * s.step < p[1]); if (mk === (mode === 'marked') && !skip.has(k)) idx.push(k); }
const N = Math.min(+(hm || 156), idx.length), out = [];
for (let j = 0; j < N; j++) out.push(idx[Math.floor((j + 0.5) * idx.length / N)]);
console.log(out.join(','));
