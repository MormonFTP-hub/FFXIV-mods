// Per-frame measurements of the storyboard thumbnails (160x90, one every 10 s), for the classifier.
// Everything is measured inside the picture area (black side bars of a 4:3 game in a 16:9 video, or
// bars the video always has, are found once per video and left out).
//
// Groups of numbers per frame (names in the output say which is which):
//   edge  16x9 grid: share of outline pixels per cell (HUD pieces, text, how busy the picture is)
//   text  16x9 grid: share of "bright stroke next to a dark outline" pixels (subtitles, dialogue boxes, HUD digits)
//   col   8x4 grid: mean R, G, B per cell (menus, battle screens, codec screens look the same every time)
//   bars  how black the top / bottom / left / right strips of the picture are (cutscene letterbox)
//   glob  brightness, contrast, colourfulness, change from the frame before and after
// The edge maps themselves are kept too (for learned HUD templates, see classify.js).
const fs = require('fs');
const path = require('path');
const lib = require('./lib.js');

function pictureArea(frames, W, H) {
  const colSum = new Float64Array(W), rowSum = new Float64Array(H);
  let used = 0;
  for (let i = 0; i < frames.length; i += 3) {
    used++;
    const f = frames[i];
    for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) { const o = (y * W + x) * 3; const v = (f[o] + f[o + 1] + f[o + 2]) / 3; colSum[x] += v; rowSum[y] += v; }
  }
  // the picture starts where three neighbouring columns (rows) in a row are not black; the outermost
  // column or two can be bright only because the next thumbnail on the sheet bleeds in when scaling
  const c = (x) => colSum[x] / (used * H), r = (y) => rowSum[y] / (used * W);
  let X0 = 0, X1 = W, Y0 = 0, Y1 = H;
  while (X0 < W / 3 && !(c(X0) >= 10 && c(X0 + 1) >= 10 && c(X0 + 2) >= 10)) X0++;
  while (X1 > W * 2 / 3 && !(c(X1 - 1) >= 10 && c(X1 - 2) >= 10 && c(X1 - 3) >= 10)) X1--;
  while (Y0 < H / 3 && !(r(Y0) >= 10 && r(Y0 + 1) >= 10 && r(Y0 + 2) >= 10)) Y0++;
  while (Y1 > H * 2 / 3 && !(r(Y1 - 1) >= 10 && r(Y1 - 2) >= 10 && r(Y1 - 3) >= 10)) Y1--;
  // a soft edge pixel on each side of the picture is left out too
  if (X0 > 0) X0++; if (X1 < W) X1--; if (Y0 > 0) Y0++; if (Y1 < H) Y1--;
  return { X0, X1, Y0, Y1 };
}

function compute(dir, meta, id, opts = {}) {
  const s = lib.spec(meta, id, 2);
  const frames = lib.loadFrames(dir, s);
  const n = frames.length, W = s.W, H = s.H;
  const area = opts.area || pictureArea(frames, W, H);
  const { X0, X1, Y0, Y1 } = area;
  const AW = X1 - X0, AH = Y1 - Y0;
  const lum = frames.map((f) => { const g = new Uint8Array(W * H); for (let p = 0; p < W * H; p++) g[p] = (f[p * 3] * 77 + f[p * 3 + 1] * 150 + f[p * 3 + 2] * 29) >> 8; return g; });
  const edges = lum.map((g) => {
    const e = new Uint8Array(W * H);
    for (let y = Y0; y < Y1 - 1; y++) for (let x = X0; x < X1 - 1; x++) { const p = y * W + x; if (Math.abs(g[p] - g[p + 1]) + Math.abs(g[p] - g[p + W]) > 30) e[p] = 1; }
    return e;
  });
  const GX = 16, GY = 9;
  const cellOf = (x, y, gx, gy) => Math.min(gy - 1, Math.floor((y - Y0) * gy / AH)) * gx + Math.min(gx - 1, Math.floor((x - X0) * gx / AW));
  const cellCount = new Float32Array(GX * GY);
  for (let y = Y0; y < Y1; y++) for (let x = X0; x < X1; x++) cellCount[cellOf(x, y, GX, GY)]++;
  const names = [];
  for (let c = 0; c < GX * GY; c++) names.push('edge' + c);
  for (let c = 0; c < GX * GY; c++) names.push('text' + c);
  for (let c = 0; c < 32; c++) for (const ch of 'rgb') names.push('col' + c + ch);
  names.push('barTop', 'barBot', 'barLeft', 'barRight', 'lum', 'contrast', 'sat', 'diffPrev', 'diffNext');
  names.push('dark', 'bright');
  // text lines: share of sharp left-right changes per band of rows, in the middle 80% of the width
  // (a subtitle or dialogue line is a thin band with many of them)
  const HB = 30;
  for (let b = 0; b < HB; b++) names.push('hz' + b);
  // single rows in the bottom 30% and top 20%: sharp changes and dark share (text on a dark band)
  const rowsBot = Math.round(AH * 0.3), rowsTop = Math.round(AH * 0.2);
  for (let r = 0; r < rowsBot; r++) names.push('rbT' + r, 'rbD' + r);
  for (let r = 0; r < rowsTop; r++) names.push('rtT' + r, 'rtD' + r);
  const d = names.length;
  const X = new Float32Array(n * d);
  const texts = [];
  // small gray copy for frame-to-frame change
  const small = lum.map((g) => { const t = new Float32Array(32 * 18); for (let y = Y0; y < Y1; y++) for (let x = X0; x < X1; x++) t[cellOf(x, y, 32, 18)] += g[y * W + x]; return t; });
  const smallCnt = new Float32Array(32 * 18); for (let y = Y0; y < Y1; y++) for (let x = X0; x < X1; x++) smallCnt[cellOf(x, y, 32, 18)]++;
  for (const t of small) for (let c = 0; c < t.length; c++) t[c] /= smallCnt[c] || 1;
  const diff = (a, b) => { let s2 = 0; for (let c = 0; c < a.length; c++) s2 += Math.abs(a[c] - b[c]); return s2 / a.length / 255; };
  for (let i = 0; i < n; i++) {
    const f = frames[i], g = lum[i], e = edges[i], row = X.subarray(i * d, (i + 1) * d);
    const ec = new Float32Array(GX * GY), tc = new Float32Array(GX * GY), cc = new Float32Array(32 * 3), ccn = new Float32Array(32);
    const tm = new Uint8Array(W * H);
    texts.push(tm);
    let sum = 0, sum2 = 0, sat = 0, cnt = 0, dark = 0, bright = 0;
    for (let y = Y0; y < Y1; y++) for (let x = X0; x < X1; x++) {
      const p = y * W + x, c = cellOf(x, y, GX, GY);
      ec[c] += e[p];
      // bright stroke with a dark outline within 2 pixels left/right or up/down: text and HUD digits
      const v = g[p];
      if (v < 24) dark++;
      if (v > 200) bright++;
      // (thumbnail text is only 1-2 pixels thick and blurred: a stroke of 100+ next to a dark pixel counts)
      if (v >= 100 && x > X0 + 1 && x < X1 - 2 && y > Y0 + 1 && y < Y1 - 2) {
        if (Math.min(g[p - 1], g[p - 2], g[p + 1], g[p + 2]) <= Math.min(70, v - 50) || Math.min(g[p - W], g[p + W]) <= Math.min(70, v - 50)) { tc[c]++; tm[p] = 1; }
      }
      const c8 = Math.min(3, Math.floor((y - Y0) * 4 / AH)) * 8 + Math.min(7, Math.floor((x - X0) * 8 / AW));
      const o = p * 3;
      cc[c8 * 3] += f[o]; cc[c8 * 3 + 1] += f[o + 1]; cc[c8 * 3 + 2] += f[o + 2]; ccn[c8]++;
      sum += v; sum2 += v * v; cnt++;
      sat += Math.max(f[o], f[o + 1], f[o + 2]) - Math.min(f[o], f[o + 1], f[o + 2]);
    }
    let k = 0;
    for (let c = 0; c < GX * GY; c++) row[k++] = ec[c] / cellCount[c];
    for (let c = 0; c < GX * GY; c++) row[k++] = tc[c] / cellCount[c];
    for (let c = 0; c < 32; c++) for (let ch = 0; ch < 3; ch++) row[k++] = cc[c * 3 + ch] / (ccn[c] || 1) / 255;
    // letterbox: share of rows in the outer 18% that are nearly black and flat
    const darkRow = (y) => { let m = 0, mx = 0; for (let x = X0; x < X1; x++) { const v = g[y * W + x]; m += v; if (v > mx) mx = v; } return m / AW < 14 && mx < 60 ? 1 : 0; };
    const darkCol = (x) => { let m = 0, mx = 0; for (let y = Y0; y < Y1; y++) { const v = g[y * W + x]; m += v; if (v > mx) mx = v; } return m / AH < 14 && mx < 60 ? 1 : 0; };
    const bandY = Math.round(AH * 0.18), bandX = Math.round(AW * 0.12);
    let bt = 0, bb = 0, bl = 0, br = 0;
    for (let y = 0; y < bandY; y++) { bt += darkRow(Y0 + y); bb += darkRow(Y1 - 1 - y); }
    for (let x = 0; x < bandX; x++) { bl += darkCol(X0 + x); br += darkCol(X1 - 1 - x); }
    row[k++] = bt / bandY; row[k++] = bb / bandY; row[k++] = bl / bandX; row[k++] = br / bandX;
    const mean = sum / cnt;
    row[k++] = mean / 255; row[k++] = Math.sqrt(Math.max(0, sum2 / cnt - mean * mean)) / 128; row[k++] = sat / cnt / 255;
    row[k++] = i > 0 ? diff(small[i], small[i - 1]) : 0;
    row[k++] = i < n - 1 ? diff(small[i], small[i + 1]) : 0;
    row[k++] = dark / cnt; row[k++] = bright / cnt;
    const hz = new Float32Array(HB), hzn = new Float32Array(HB);
    const xa = X0 + Math.round(AW * 0.1), xb = X1 - Math.round(AW * 0.1);
    for (let y = Y0; y < Y1; y++) {
      const b = Math.min(HB - 1, Math.floor((y - Y0) * HB / AH));
      for (let x = xa; x < xb - 1; x++) { const p = y * W + x; if (Math.abs(g[p] - g[p + 1]) > 28) hz[b]++; hzn[b]++; }
    }
    for (let b = 0; b < HB; b++) row[k++] = hz[b] / (hzn[b] || 1);
    const rowStat = (y) => { let t = 0, dk = 0, m = 0; for (let x = xa; x < xb - 1; x++) { const p = y * W + x; if (Math.abs(g[p] - g[p + 1]) > 40) t++; if (g[p] < 50) dk++; m++; } return [t / m, dk / m]; };
    for (let r = 0; r < rowsBot; r++) { const [t, dk] = rowStat(Y1 - rowsBot + r); row[k++] = t; row[k++] = dk; }
    for (let r = 0; r < rowsTop; r++) { const [t, dk] = rowStat(Y0 + r); row[k++] = t; row[k++] = dk; }
  }
  return { id, n, d, step: s.step, W, H, area, names, X, edges, texts, frames };
}

// cached on disk (features only, not frames) so repeated runs are quick
function load(dir, meta, id, opts = {}) {
  const file = path.join(dir, 'feat', id + '.bin');
  const head = path.join(dir, 'feat', id + '.json');
  if (!opts.frames && fs.existsSync(file) && fs.existsSync(head)) {
    const h = JSON.parse(fs.readFileSync(head, 'utf8'));
    const b = fs.readFileSync(file);
    const X = new Float32Array(b.buffer, b.byteOffset, h.n * h.d);
    const eb = fs.readFileSync(path.join(dir, 'feat', id + '.edges'));
    const tb = fs.readFileSync(path.join(dir, 'feat', id + '.texts'));
    const edges = [], texts = []; const PX = h.W * h.H;
    for (let i = 0; i < h.n; i++) { edges.push(eb.subarray(i * PX, (i + 1) * PX)); texts.push(tb.subarray(i * PX, (i + 1) * PX)); }
    return { ...h, X, edges, texts };
  }
  const r = compute(dir, meta, id, opts);
  fs.mkdirSync(path.join(dir, 'feat'), { recursive: true });
  fs.writeFileSync(file, Buffer.from(r.X.buffer));
  fs.writeFileSync(path.join(dir, 'feat', id + '.edges'), Buffer.concat(r.edges.map((e) => Buffer.from(e.buffer))));
  fs.writeFileSync(path.join(dir, 'feat', id + '.texts'), Buffer.concat(r.texts.map((e) => Buffer.from(e.buffer))));
  fs.writeFileSync(head, JSON.stringify({ id, n: r.n, d: r.d, step: r.step, W: r.W, H: r.H, area: r.area, names: r.names }));
  return r;
}

module.exports = { compute, load, pictureArea };
