// Sheets for looking at a video's thumbnails, in colour, with numbers on them.
//   node sheet.js <cache dir> <id> timeline <from frame> <to frame> [every] [cols] [map.json] [out]
//       frames from..to (every Nth), each labelled with its frame number (frame k = k*10 s);
//       with a map: green bar on top = marked gameplay
//   node sheet.js <cache dir> <id> marked <map.json> [how many=120] [out]
//       ONLY the frames the map marks as gameplay, evenly spread: count story frames among them
//   node sheet.js <cache dir> <id> hours [every=30] [map.json] [out]
//       whole video, one frame every N frames, 20 per row, map bar on top
// <cache dir> holds cache/sb_<id>/ and all_meta.json. Output goes to <cache dir>/sheets/.
const fs = require('fs');
const path = require('path');
const lib = require('./lib.js');

const [dir, id, mode, ...rest] = process.argv.slice(2);
const meta = JSON.parse(fs.readFileSync(path.join(dir, 'all_meta.json'), 'utf8'));
const s = lib.spec(meta, id, 2);
const frames = lib.loadFrames(dir, s);
const n = frames.length;
fs.mkdirSync(path.join(dir, 'sheets'), { recursive: true });

function loadMap(file) {
  if (!file || file === '-' || !fs.existsSync(file)) return null;
  return JSON.parse(fs.readFileSync(file, 'utf8')).segments || [];
}
// a frame k counts as marked when its time k*step falls inside a stretch
const markedAt = (segs, k) => segs && segs.some((p) => k * s.step >= p[0] && k * s.step < p[1]);

if (mode === 'timeline') {
  const from = +(rest[0] || 0), to = Math.min(n - 1, +(rest[1] || n - 1)), every = +(rest[2] || 1), C = +(rest[3] || 15);
  const segs = loadMap(rest[4]);
  // with a map from classify.js, its scores sit next to it: the frame number gets " 7" = score 0.7-0.8
  const scoreFile = rest[4] ? rest[4].replace(/\.json$/, '_scores.json') : null;
  const sc = scoreFile && fs.existsSync(scoreFile) ? JSON.parse(fs.readFileSync(scoreFile, 'utf8')).p : null;
  const tiles = [];
  for (let k = from; k <= to; k += every) tiles.push({ frame: frames[k], label: k + (sc ? '.' + Math.min(9, Math.floor(sc[k] * 10)) : ''), bar: segs ? (markedAt(segs, k) ? [0, 230, 0] : null) : null });
  const out = rest[5] || path.join(dir, 'sheets', id + '_t' + from + '-' + to + '.jpg');
  lib.writeSheet(out, tiles, s.W, s.H, C, { gap: 2 });
  console.log(out, tiles.length, 'frames');
} else if (mode === 'marked' || mode === 'unmarked') {
  // unmarked: the frames the map does NOT mark (look for missed gameplay)
  const segs = loadMap(rest[0]);
  const N = +(rest[1] || 120), C = 12;
  // "fresh" as 4th argument: leave out frames that are in labels/<id>.txt (the classifier learned from
  // them), so the sheet shows how it does on frames nobody labelled
  const skip = new Set();
  if (rest[3] === 'fresh' && fs.existsSync(path.join(__dirname, 'labels', id + '.txt'))) {
    for (const line of fs.readFileSync(path.join(__dirname, 'labels', id + '.txt'), 'utf8').split(/\r?\n/)) {
      const m = line.trim().match(/^([GS?])\s+(.*)$/); if (!m) continue;
      for (const part of m[2].split(/[ ,]+/)) { const r = part.match(/^(\d+)(?:-(\d+))?$/); if (r) for (let k = +r[1]; k <= (r[2] ? +r[2] : +r[1]); k++) skip.add(k); }
    }
  }
  const idx = [];
  for (let k = 0; k < n; k++) if (markedAt(segs, k) === (mode === 'marked') && !skip.has(k)) idx.push(k);
  const tiles = [];
  for (let j = 0; j < Math.min(N, idx.length); j++) { const k = idx[Math.floor((j + 0.5) * idx.length / Math.min(N, idx.length))]; tiles.push({ frame: frames[k], label: k }); }
  const out = rest[2] && rest[2] !== '-' ? rest[2] : path.join(dir, 'sheets', id + '_' + mode + (rest[3] === 'fresh' ? '_fresh' : '') + '.jpg');
  lib.writeSheet(out, tiles, s.W, s.H, C, { gap: 2 });
  console.log(out, mode, 'frames', idx.length, 'of', n, 'shown', tiles.length);
} else if (mode === 'audit') {
  // node sheet.js <dir> <id> audit <map.json> [page=0] [from] [to]: every frame, half size, 24 per row,
  // 24 rows per page (576 frames = 96 minutes); green bar = marked gameplay; numbers every 12 frames
  const segs = loadMap(rest[0]) || [];
  const page = +(rest[1] || 0);
  const C = 24, R = 24, per = C * R;
  const from = rest[2] != null ? +rest[2] : page * per, to = Math.min(n - 1, rest[3] != null ? +rest[3] : from + per - 1);
  const hw = s.W / 2, hh = s.H / 2;
  const half = (f) => { const g = Buffer.alloc(hw * hh * 3); for (let y = 0; y < hh; y++) for (let x = 0; x < hw; x++) for (let c = 0; c < 3; c++) { const a = ((2 * y) * s.W + 2 * x) * 3 + c; g[(y * hw + x) * 3 + c] = (f[a] + f[a + 3] + f[a + s.W * 3] + f[a + s.W * 3 + 3]) >> 2; } return g; };
  const tiles = [];
  for (let k = from; k <= to; k++) tiles.push({ frame: half(frames[k]), label: (k - from) % 12 === 0 ? k : null, bar: markedAt(segs, k) ? [0, 230, 0] : null });
  const out = rest[4] || path.join(dir, 'sheets', id + '_audit' + from + '.jpg');
  lib.writeSheet(out, tiles, hw, hh, C, { gap: 1, barH: 3 });
  let mk = 0; for (let k = from; k <= to; k++) if (markedAt(segs, k)) mk++;
  console.log(out, 'frames', from + '-' + to, 'marked', mk, '(' + Math.round(mk / (to - from + 1) * 100) + '%)');
} else if (mode === 'hours') {
  const every = +(rest[0] || 30), C = 20;
  const segs = loadMap(rest[1]);
  const tiles = [];
  for (let k = 0; k < n; k += every) tiles.push({ frame: frames[k], label: k, bar: segs ? (markedAt(segs, k) ? [0, 230, 0] : null) : null });
  const out = rest[2] || path.join(dir, 'sheets', id + '_hours.jpg');
  lib.writeSheet(out, tiles, s.W, s.H, C, { gap: 2 });
  console.log(out, tiles.length, 'frames');
}
