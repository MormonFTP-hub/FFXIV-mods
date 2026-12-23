// Bigger view of a few frames: node zoom.js <cache dir> <id> <frame,frame,...> [scale=3] [cols=4] [level=2]
const fs = require('fs'), path = require('path'), lib = require('./lib.js');
// list can be "marked:<map.json>" = every frame that map marks (with "fresh" as 7th argument: only
// frames with no hand label), or "cand:<lo>" = unlabelled frames scoring at least lo
let [dir, id, list, sc, cols, lvl, fresh] = process.argv.slice(2);
if (/^(marked|cand):/.test(list)) {
  const lab = new Set();
  const lf = path.join(__dirname, 'labels', id + '.txt');
  if (fs.existsSync(lf)) for (const line of fs.readFileSync(lf, 'utf8').split(/\r?\n/)) { const m = line.trim().match(/^([GS?])\s+(.*)$/); if (!m) continue; for (const part of m[2].split(/[ ,]+/)) { const r = part.match(/^(\d+)(?:-(\d+))?$/); if (r) for (let k = +r[1]; k <= (r[2] ? +r[2] : +r[1]); k++) lab.add(k); } }
  const out = [];
  if (list.startsWith('marked:')) {
    const segs = JSON.parse(fs.readFileSync(list.slice(7), 'utf8')).segments;
    for (let k = 0; k * 10 < segs[segs.length - 1][1]; k++) if (segs.some((p) => k * 10 >= p[0] && k * 10 < p[1]) && !(fresh === 'fresh' && lab.has(k))) out.push(k);
  } else {
    const sc2 = JSON.parse(fs.readFileSync(path.join(dir, 'out', id + '_scores.json'), 'utf8')).p;
    for (let k = 0; k < sc2.length; k++) if (!lab.has(k) && sc2[k] >= +list.slice(5)) out.push(k);
  }
  console.log('frames', out.length, out.slice(0, 48).join(','));
  list = out.slice(0, 48).join(',') || '0';
}
const meta = JSON.parse(fs.readFileSync(path.join(dir, 'all_meta.json'), 'utf8'));
const s = lib.spec(meta, id, +(lvl || 2));
const frames = lib.loadFrames(dir, s);
const k = +(sc || 3), W = s.W * k, H = s.H * k;
const tiles = list.split(',').map(Number).map((i) => {
  const f = frames[i], g = Buffer.alloc(W * H * 3);
  for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) { const o = ((Math.floor(y / k)) * s.W + Math.floor(x / k)) * 3; const p = (y * W + x) * 3; g[p] = f[o]; g[p + 1] = f[o + 1]; g[p + 2] = f[o + 2]; }
  return { frame: g, label: i };
});
const out = path.join(dir, 'sheets', id + '_zoom.jpg');
lib.writeSheet(out, tiles, W, H, +(cols || 4), { scale: 2, q: 2 });
console.log(out);
