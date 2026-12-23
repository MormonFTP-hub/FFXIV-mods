// Audit a gameplay map: frames in time order, with a white bar across the top of every frame the
// map calls gameplay. Lets a person see misses and mistakes in context.
//   node audit.js <meta.json> <dir> <video id> <step seconds> [start] [end] [out name]
// 12 columns per row; frame k is at start + k*step. Also prints how much of the range is mapped.
const fs = require('fs');
const path = require('path');
const { spawnSync } = require('child_process');
const [metaFile, dir, id, stepArg, startArg, endArg, outName] = process.argv.slice(2);
const meta = JSON.parse(fs.readFileSync(metaFile, 'utf8'));
const parts = meta[id].storyboard.split('|');
let [w, h, count, cols, rows, interval, name, sigh] = parts[3].split('#');
const W = +w, H = +h; count = +count; cols = +cols; rows = +rows; const every = +interval / 1000;
const per = cols * rows;
const cache = path.join(dir, 'sb_' + id);
const sheetCache = {};
function frame(i) {
  const s = Math.floor(i / per);
  if (!sheetCache[s]) {
    const inRows = Math.ceil(Math.min(per, count - s * per) / cols);
    sheetCache[s] = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(cache, s + '.jpg'), '-vf', 'scale=' + (cols * W) + ':' + (inRows * H) + ':flags=bilinear', '-f', 'rawvideo', '-pix_fmt', 'gray', '-'], { maxBuffer: 1 << 26 }).stdout;
  }
  const buf = sheetCache[s], k = i % per, fx = (k % cols) * W, fy = Math.floor(k / cols) * H, sw = cols * W;
  const f = Buffer.alloc(W * H);
  for (let y = 0; y < H; y++) buf.copy(f, y * W, (fy + y) * sw + fx, (fy + y) * sw + fx + W);
  return f;
}
const seg = fs.existsSync(path.join(dir, id + '.json')) ? JSON.parse(fs.readFileSync(path.join(dir, id + '.json'), 'utf8')).segments : [];
const inPlay = (t) => seg.some((p) => t >= p[0] && t < p[1]);
const step = +stepArg, start = +(startArg || 0), end = +(endArg || count * every);
const times = [];
for (let t = start; t < end; t += step) times.push(t);
const C = 12, R = Math.ceil(times.length / C);
const OW = C * W, OH = R * H, img = Buffer.alloc(OW * OH);
let marked = 0;
times.forEach((t, k) => {
  const f = frame(Math.min(count - 1, Math.round(t / every)));
  const g = inPlay(t);
  if (g) { marked++; for (let y = 0; y < 6; y++) f.fill(255, y * W, y * W + W); }
  const ox = (k % C) * W, oy = Math.floor(k / C) * H;
  for (let y = 0; y < H; y++) f.copy(img, (oy + y) * OW + ox, y * W, y * W + W);
});
const out = path.join(dir, outName || (id + '_audit.jpg'));
const pgm = out + '.pgm';
fs.writeFileSync(pgm, Buffer.concat([Buffer.from('P5\n' + OW + ' ' + OH + '\n255\n'), img]));
spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', pgm, '-q:v', '4', out]);
fs.unlinkSync(pgm);
console.log(id, 'frames', times.length, 'rows', R, 'marked gameplay', marked, '(' + Math.round(marked / times.length * 100) + '%)', 'row =', C * step, 's from', start);
