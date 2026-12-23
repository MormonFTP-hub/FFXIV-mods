// colour contact sheet: node csheet.js <meta.json> <cache dir> <id> <step> [cols=12] [start=0] [end=length]
// writes <cache dir>/<id>_c<step>_<start>.jpg; each frame labelled with its time (m:ss or h:mm:ss)
const fs = require('fs');
const path = require('path');
const { spawnSync } = require('child_process');
const [metaFile, dir, id, stepA, colsA, startA, endA] = process.argv.slice(2);
const meta = JSON.parse(fs.readFileSync(metaFile, 'utf8'));
const parts = meta[id].storyboard.split('|');
const [w, h, count, cols, rows, interval] = parts[3].split('#');
const s = { W: +w, H: +h, count: +count, cols: +cols, rows: +rows, every: +interval / 1000, per: +cols * +rows };
const step = +stepA, C = +(colsA || 12), start = +(startA || 0), end = +(endA || meta[id].length);
const cache = {};
function sheet(n) {
  if (!cache[n]) {
    const inRows = Math.ceil(Math.min(s.per, s.count - n * s.per) / s.cols);
    cache[n] = { buf: spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, 'sb_' + id, n + '.jpg'), '-vf', 'scale=' + (s.cols * s.W) + ':' + (inRows * s.H) + ':flags=bilinear', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 27 }).stdout };
  }
  return cache[n].buf;
}
function frame(i) {
  i = Math.max(0, Math.min(s.count - 1, i));
  const n = Math.floor(i / s.per), buf = sheet(n), k = i % s.per, fx = (k % s.cols) * s.W, fy = Math.floor(k / s.cols) * s.H, sw = s.cols * s.W;
  const f = Buffer.alloc(s.W * s.H * 3);
  for (let y = 0; y < s.H; y++) buf.copy(f, y * s.W * 3, ((fy + y) * sw + fx) * 3, ((fy + y) * sw + fx + s.W) * 3);
  return f;
}
const times = [];
for (let t = start; t < end; t += step) times.push(t);
const LH = 14; // label strip height
const R = Math.ceil(times.length / C), CW = s.W, CH = s.H + LH, OW = C * CW, OH = R * CH;
const img = Buffer.alloc(OW * OH * 3);
times.forEach((t, k) => {
  const f = frame(Math.round((t + 5) / s.every)), ox = (k % C) * CW, oy = Math.floor(k / C) * CH + LH;
  for (let y = 0; y < s.H; y++) f.copy(img, ((oy + y) * OW + ox) * 3, y * s.W * 3, (y + 1) * s.W * 3);
});
const out = path.join(dir, id + '_c' + step + '_' + start + '.jpg'), raw = out + '.rgb';
fs.writeFileSync(raw, img);
const fmt = (t) => { const hh = Math.floor(t / 3600), mm = Math.floor(t % 3600 / 60), ss = t % 60; return hh ? hh + '\\:' + String(mm).padStart(2, '0') + '\\:' + String(ss).padStart(2, '0') : mm + '\\:' + String(ss).padStart(2, '0'); };
const draws = times.map((t, k) => "drawtext=fontfile='C\\:/Windows/Fonts/arial.ttf':fontsize=12:fontcolor=yellow:x=" + ((k % C) * CW + 2) + ':y=' + (Math.floor(k / C) * CH + 1) + ":text='" + fmt(t) + "'").join(',');
const filt = path.join(dir, id + '_filter.txt');
const SC = +(process.argv[9] || 1);
fs.writeFileSync(filt, draws + (SC !== 1 ? ',scale=iw*' + SC + ':ih*' + SC + ':flags=lanczos' : ''));
let r = spawnSync('ffmpeg', ['-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', OW + 'x' + OH, '-i', raw, '-filter_script:v', filt, '-q:v', '3', out]);
if (r.status !== 0) { console.log('drawtext failed, plain sheet:', String(r.stderr).slice(0, 300)); spawnSync('ffmpeg', ['-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', OW + 'x' + OH, '-i', raw, '-q:v', '3', out]); }
fs.unlinkSync(raw); fs.unlinkSync(filt);
console.log(out, times.length, 'frames', R, 'rows', OW + 'x' + OH);
