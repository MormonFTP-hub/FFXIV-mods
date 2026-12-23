// Sheet of ONLY the frames a map marks as gameplay, evenly spread, to count mistakes by eye.
//   node marked.js <meta.json> <dir> <video id> [how many, default 120]
const fs = require('fs'), path = require('path'), { spawnSync } = require('child_process');
const [metaFile, dir, id, howMany] = process.argv.slice(2);
const meta = JSON.parse(fs.readFileSync(metaFile, 'utf8'));
const parts = meta[id].storyboard.split('|');
let [w, h, count, cols, rows, interval] = parts[3].split('#');
const W = +w, H = +h; count = +count; cols = +cols; rows = +rows; const every = +interval / 1000, per = cols * rows;
const cache = {};
function frame(i) {
  const s = Math.floor(i / per);
  if (!cache[s]) { const inRows = Math.ceil(Math.min(per, count - s * per) / cols); cache[s] = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, 'sb_' + id, s + '.jpg'), '-vf', 'scale=' + (cols * W) + ':' + (inRows * H) + ':flags=bilinear', '-f', 'rawvideo', '-pix_fmt', 'gray', '-'], { maxBuffer: 1 << 26 }).stdout; }
  const buf = cache[s], k = i % per, fx = (k % cols) * W, fy = Math.floor(k / cols) * H, sw = cols * W, f = Buffer.alloc(W * H);
  for (let y = 0; y < H; y++) buf.copy(f, y * W, (fy + y) * sw + fx, (fy + y) * sw + fx + W);
  return f;
}
const seg = JSON.parse(fs.readFileSync(path.join(dir, id + '.json'), 'utf8')).segments;
const idx = [];
for (const p of seg) for (let i = Math.ceil(p[0] / every); i * every < p[1]; i++) idx.push(i);
const N = +(howMany || 120), C = 12, R = Math.ceil(N / C);
const img = Buffer.alloc(C * W * R * H);
for (let k = 0; k < N; k++) {
  const i = idx[Math.floor((k + 0.5) * idx.length / N)];
  const f = frame(Math.min(count - 1, i)), ox = (k % C) * W, oy = Math.floor(k / C) * H;
  for (let y = 0; y < H; y++) f.copy(img, (oy + y) * C * W + ox, y * W, y * W + W);
}
const out = path.join(dir, id + '_marked.jpg'), pgm = out + '.pgm';
fs.writeFileSync(pgm, Buffer.concat([Buffer.from('P5\n' + (C * W) + ' ' + (R * H) + '\n255\n'), img]));
spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', pgm, '-q:v', '4', out]);
fs.unlinkSync(pgm);
console.log(id, 'marked frames', idx.length, 'shown', N);
