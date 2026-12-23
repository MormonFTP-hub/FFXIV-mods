// Shared helpers for the gameplay mapper: storyboard thumbnails in colour, sheets with frame numbers.
// Thumbnails are YouTube's preview pictures ("storyboards"): level 2 = 160x90 every 10 s (every video),
// level 3 = 320x180 (only some videos have it). Nothing here downloads video or sound.
const fs = require('fs');
const path = require('path');
const { spawnSync } = require('child_process');

function spec(meta, id, level) {
  if (!meta[id] || !meta[id].storyboard) throw new Error('no storyboard spec for ' + id);
  const parts = meta[id].storyboard.split('|');
  if (!parts[level + 1]) return null;
  const [w, h, count, cols, rows, interval, name, sigh] = parts[level + 1].split('#');
  return { id, level, base: parts[0], W: +w, H: +h, count: +count, cols: +cols, rows: +rows, step: +interval / 1000, name, sigh, per: +cols * +rows, length: meta[id].length };
}

// thumbnails live in <dir>/cache/sb_<id>/ (level 2) and <dir>/cache/sb3_<id>/ (level 3)
function cacheDir(dir, s) { return path.join(dir, 'cache', (s.level === 3 ? 'sb3_' : 'sb_') + s.id); }

async function fetchSheets(dir, s) {
  const cache = cacheDir(dir, s);
  fs.mkdirSync(cache, { recursive: true });
  const sheets = Math.ceil(s.count / s.per);
  let got = 0;
  for (let n = 0; n < sheets; n++) {
    const file = path.join(cache, n + '.jpg');
    if (fs.existsSync(file) && fs.statSync(file).size > 200) continue;
    const url = s.base.replace('$L', s.level).replace('$N', s.name.replace('$M', n)) + '&sigh=' + s.sigh;
    let ok = false;
    for (let a = 0; a < 3 && !ok; a++) {
      try {
        const r = await fetch(url, { headers: { 'User-Agent': 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36' } });
        if (r.ok) { fs.writeFileSync(file, Buffer.from(await r.arrayBuffer())); ok = true; got++; }
      } catch (e) { /* retry */ }
    }
    if (!ok) throw new Error('could not fetch sheet ' + n + ' of ' + s.id);
  }
  return got;
}

// All frames of a video as RGB buffers (W*H*3 each). Sheets are scaled to the size the spec promises
// first (a 159-wide thumbnail can sit in a 160-wide cell).
function loadFrames(dir, s) {
  const cache = cacheDir(dir, s);
  const out = [];
  const sheets = Math.ceil(s.count / s.per);
  for (let n = 0; n < sheets; n++) {
    const inSheet = Math.min(s.per, s.count - n * s.per);
    const inRows = Math.ceil(inSheet / s.cols);
    const sw = s.cols * s.W, sh = inRows * s.H;
    const file = path.join(cache, n + '.jpg');
    const buf = spawnSync('ffmpeg', ['-v', 'error', '-i', file, '-vf', 'scale=' + sw + ':' + sh + ':flags=bilinear', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 27 }).stdout;
    if (!buf || buf.length < sw * sh * 3) throw new Error('bad sheet ' + file);
    for (let k = 0; k < inSheet; k++) {
      const fx = (k % s.cols) * s.W, fy = Math.floor(k / s.cols) * s.H;
      const f = Buffer.alloc(s.W * s.H * 3);
      for (let y = 0; y < s.H; y++) buf.copy(f, y * s.W * 3, ((fy + y) * sw + fx) * 3, ((fy + y) * sw + fx + s.W) * 3);
      out.push(f);
    }
  }
  return out;
}

// 3x5 digit font for frame numbers on sheets
const FONT = {
  '0': '111101101101111', '1': '010110010010111', '2': '111001111100111', '3': '111001111001111', '4': '101101111001001',
  '5': '111100111001111', '6': '111100111101111', '7': '111001001001001', '8': '111101111101111', '9': '111101111001111',
  ':': '000010000010000', '-': '000000111000000', '.': '000000000000010', 'G': '111100101101111', 'S': '111100111001111',
  '?': '111001011000010', 'x': '000101010101000',
};
function drawText(img, OW, x0, y0, text, scale, rgb) {
  let x = x0;
  for (const ch of String(text)) {
    const g = FONT[ch];
    if (g) {
      // dark box behind the glyph
      for (let yy = -1; yy < 5 * scale + 1; yy++) for (let xx = -1; xx < 3 * scale + 1; xx++) {
        const px = x + xx, py = y0 + yy; if (px < 0 || py < 0 || px >= OW) continue;
        const o = (py * OW + px) * 3; if (o + 2 < img.length) { img[o] = 0; img[o + 1] = 0; img[o + 2] = 0; }
      }
      for (let r = 0; r < 5; r++) for (let c = 0; c < 3; c++) if (g[r * 3 + c] === '1') {
        for (let yy = 0; yy < scale; yy++) for (let xx = 0; xx < scale; xx++) {
          const o = ((y0 + r * scale + yy) * OW + x + c * scale + xx) * 3; if (o + 2 < img.length) { img[o] = rgb[0]; img[o + 1] = rgb[1]; img[o + 2] = rgb[2]; }
        }
      }
    }
    x += 4 * scale;
  }
}

// tiles: [{frame: Buffer, label: string, bar: null|[r,g,b], barBottom: null|[r,g,b]}], C columns
function writeSheet(file, tiles, W, H, C, opts = {}) {
  const R = Math.ceil(tiles.length / C);
  const gap = opts.gap == null ? 2 : opts.gap;
  const OW = C * (W + gap), OH = R * (H + gap);
  const img = Buffer.alloc(OW * OH * 3, 40);
  tiles.forEach((t, k) => {
    const ox = (k % C) * (W + gap), oy = Math.floor(k / C) * (H + gap);
    if (t.frame) for (let y = 0; y < H; y++) t.frame.copy(img, ((oy + y) * OW + ox) * 3, y * W * 3, (y + 1) * W * 3);
    if (t.bar) for (let y = 0; y < (opts.barH || 5); y++) for (let x = 0; x < W; x++) { const o = ((oy + y) * OW + ox + x) * 3; img[o] = t.bar[0]; img[o + 1] = t.bar[1]; img[o + 2] = t.bar[2]; }
    if (t.barBottom) for (let y = H - (opts.barH || 5); y < H; y++) for (let x = 0; x < W; x++) { const o = ((oy + y) * OW + ox + x) * 3; img[o] = t.barBottom[0]; img[o + 1] = t.barBottom[1]; img[o + 2] = t.barBottom[2]; }
    if (t.label != null) drawText(img, OW, ox + 2, oy + (t.bar ? (opts.barH || 5) + 2 : 2), t.label, opts.scale || 1, t.labelColor || [255, 255, 0]);
  });
  const ppm = file + '.ppm';
  fs.writeFileSync(ppm, Buffer.concat([Buffer.from('P6\n' + OW + ' ' + OH + '\n255\n'), img]));
  const vf = opts.scaleOut ? ['-vf', 'scale=iw*' + opts.scaleOut + ':-1'] : [];
  spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', ppm].concat(vf).concat(['-q:v', String(opts.q || 4), file]));
  fs.unlinkSync(ppm);
  return { OW, OH, R };
}

function hms(t) { t = Math.round(t); const h = Math.floor(t / 3600), m = Math.floor(t % 3600 / 60), s = t % 60; return (h ? h + ':' + String(m).padStart(2, '0') : String(m)) + ':' + String(s).padStart(2, '0'); }

function loadData(siteData) {
  global.window = global.window || {};
  delete require.cache[require.resolve(siteData)];
  require(siteData);
  const map = {};
  for (const s of global.window.SAGAS) for (const e of s.entries) for (const v of e.versions) map[v.id] = { saga: s.name, game: e.title, name: v.name, length: v.length, play: v.play || null, note: v.note };
  return map;
}

module.exports = { spec, fetchSheets, loadFrames, writeSheet, drawText, hms, loadData, cacheDir };
