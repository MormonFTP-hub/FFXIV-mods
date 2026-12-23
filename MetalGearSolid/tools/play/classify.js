// Gameplay classifier for one video, trained on frames a person labelled by eye.
//   node classify.js <work dir> <id> [--write <out dir>] [--sheet]
// Reads  tools/play/labels/<id>.txt : lines "G 27-29" (gameplay), "S 0-26" (story), "? 30" (unsure, ignored);
//        frame k = the thumbnail at k*10 s. Later lines win over earlier ones.
//        tools/play/config.json      : per-video options (see DEFAULTS below).
// Steps: measure every frame (features.js), learn HUD / story-screen outlines from the labelled frames,
// add the same measurements of the neighbouring frames, fit a logistic regression, check it by leaving
// out whole blocks of labelled frames (cross-validation), score every frame, smooth over time, and
// turn runs of clear gameplay frames into stretches that start a little after the first gameplay frame
// and stop at the last one (so the start of a cutscene is never sped up).
const fs = require('fs');
const path = require('path');
const feat = require('./features.js');
const lib = require('./lib.js');

const HERE = __dirname;
const args = process.argv.slice(2);
const [dir, id] = args;
const outDir = args.includes('--write') ? args[args.indexOf('--write') + 1] : null;
const meta = JSON.parse(fs.readFileSync(path.join(dir, 'all_meta.json'), 'utf8'));
const config = fs.existsSync(path.join(HERE, 'config.json')) ? JSON.parse(fs.readFileSync(path.join(HERE, 'config.json'), 'utf8')) : {};
const DEFAULTS = {
  threshold: 0.8,      // a frame is gameplay when its smoothed score is at least this
  keep: 0.5,           // ...and a frame scoring at least this keeps a run going between two gameplay frames
  minRun: 2,           // frames in a run before it becomes a stretch (2 = 10 s apart, so 7 s minimum)
  lambda: 1,           // regularisation of the regression (higher = simpler)
  startPad: 3,         // seconds after the first gameplay frame where a stretch starts
  endPad: 0,           // seconds after the last gameplay frame where it stops
  storyBars: null,     // e.g. 0.6: a frame with letterbox bars this strong is story whatever the score
  forceStory: [],      // [[from frame, to frame], ...] never gameplay (checked by eye)
  forceGame: [],       // [[from frame, to frame], ...] always gameplay (checked by eye)
  window: [1, 3],      // neighbour spans for the "around this frame" measurements
};
const cfg = Object.assign({}, DEFAULTS, config[id] || {});

function readLabels(file, n) {
  const lab = new Int8Array(n).fill(-1);
  if (!fs.existsSync(file)) return lab;
  for (const line of fs.readFileSync(file, 'utf8').split(/\r?\n/)) {
    const m = line.trim().match(/^([GS?])\s+(.*)$/);
    if (!m) continue;
    const v = m[1] === 'G' ? 1 : m[1] === 'S' ? 0 : -1;
    for (const part of m[2].split(/[ ,]+/)) {
      const r = part.match(/^(\d+)(?:-(\d+))?$/);
      if (!r) continue;
      const a = +r[1], b = r[2] ? +r[2] : a;
      for (let k = a; k <= Math.min(b, n - 1); k++) lab[k] = v;
    }
  }
  return lab;
}

function freqOf(maps, list, PX) {
  const f = new Float32Array(PX);
  for (const i of list) { const e = maps[i]; for (let p = 0; p < PX; p++) f[p] += e[p]; }
  if (list.length) for (let p = 0; p < PX; p++) f[p] /= list.length;
  return f;
}

// split frames into up to k groups by their outline maps (k-means on the pixels that vary)
function groupsOf(maps, list, PX, k) {
  if (list.length < 2 * k) return [list];
  const f = freqOf(maps, list, PX);
  const px = []; for (let p = 0; p < PX; p++) if (f[p] > 0.08 && f[p] < 0.95) px.push(p);
  if (px.length < 20) return [list];
  const vec = (i) => { const v = new Float32Array(px.length); const e = maps[i]; for (let j = 0; j < px.length; j++) v[j] = e[px[j]]; return v; };
  const V = list.map(vec);
  const cent = [Float32Array.from(V[Math.floor(V.length / 2)])];
  const dist = (a, b) => { let s = 0; for (let j = 0; j < a.length; j++) { const t = a[j] - b[j]; s += t * t; } return s; };
  while (cent.length < k) { let best = 0, bd = -1; for (let i = 0; i < V.length; i += 2) { let m = Infinity; for (const c of cent) m = Math.min(m, dist(V[i], c)); if (m > bd) { bd = m; best = i; } } cent.push(Float32Array.from(V[best])); }
  const as = new Int32Array(V.length);
  for (let it = 0; it < 10; it++) {
    for (let i = 0; i < V.length; i++) { let b = 0, bd = Infinity; for (let c = 0; c < k; c++) { const dd = dist(V[i], cent[c]); if (dd < bd) { bd = dd; b = c; } } as[i] = b; }
    for (let c = 0; c < k; c++) { const s = new Float32Array(px.length); let m = 0; for (let i = 0; i < V.length; i++) if (as[i] === c) { m++; for (let j = 0; j < px.length; j++) s[j] += V[i][j]; } if (m) { for (let j = 0; j < px.length; j++) s[j] /= m; cent[c] = s; } }
  }
  const out = []; for (let c = 0; c < k; c++) out.push(list.filter((_, i) => as[i] === c));
  return out.filter((g) => g.length);
}

function learnTemplates(F, lab) {
  // HUDs: outline pixels that nearly every frame of one kind of gameplay has and few story frames have
  // (a game can have several: stage HUD, boss bar, vehicle, pinball). Story screens the other way round
  // (codec, dialogue boxes). And where text sits in story frames but not in gameplay (subtitles).
  const PX = F.W * F.H;
  const G = [], S = [];
  for (let i = 0; i < F.n; i++) { if (lab[i] === 1) G.push(i); else if (lab[i] === 0) S.push(i); }
  const out = { game: [], story: [], textStory: [], textGame: [] };
  if (G.length < 5 || S.length < 5) return out;
  const fS = freqOf(F.edges, S, PX), fG = freqOf(F.edges, G, PX);
  const pick = (fa, fb, need) => { const t = []; for (let p = 0; p < PX; p++) if (fa[p] >= need && fa[p] - fb[p] >= 0.35 && fb[p] <= 0.3) t.push(p); return t; };
  const all = pick(fG, fS, 0.45);
  if (all.length >= 10) out.game.push(all);
  for (const g of groupsOf(F.edges, G, PX, 4)) { if (g.length < 6) continue; const t = pick(freqOf(F.edges, g, PX), fS, 0.6); if (t.length >= 10) out.game.push(t); }
  for (const g of groupsOf(F.edges, S, PX, 4)) { if (g.length < 6) continue; const t = pick(freqOf(F.edges, g, PX), fG, 0.6); if (t.length >= 10) out.story.push(t); }
  const tS = freqOf(F.texts, S, PX), tG = freqOf(F.texts, G, PX);
  for (let p = 0; p < PX; p++) { if (tS[p] - tG[p] >= 0.04) out.textStory.push(p); if (tG[p] - tS[p] >= 0.1) out.textGame.push(p); }
  return out;
}

function tmplScores(maps, n, t, min) {
  const out = new Float32Array(n);
  if (t.length < (min || 8)) return out;
  for (let i = 0; i < n; i++) { let h = 0; const e = maps[i]; for (const p of t) h += e[p]; out[i] = h / t.length; }
  return out;
}

function build(F, lab) {
  const { n, d, X, names } = F;
  const T = learnTemplates(F, lab);
  const gameT = T.game.map((t) => tmplScores(F.edges, n, t));
  const storyT = T.story.map((t) => tmplScores(F.edges, n, t));
  const tg = new Float32Array(n), ts = new Float32Array(n);
  for (let i = 0; i < n; i++) { for (const a of gameT) tg[i] = Math.max(tg[i], a[i]); for (const a of storyT) ts[i] = Math.max(ts[i], a[i]); }
  const txS = tmplScores(F.texts, n, T.textStory, 5), txG = tmplScores(F.texts, n, T.textGame, 5);
  // per-frame summary channels that get neighbour versions
  const idx = (nm) => names.indexOf(nm);
  const textBottom = new Float32Array(n), textAll = new Float32Array(n), edgeAll = new Float32Array(n), bars = new Float32Array(n), dark = new Float32Array(n);
  const hzBot = new Float32Array(n), hzTop = new Float32Array(n);
  for (let i = 0; i < n; i++) {
    const r = X.subarray(i * d, (i + 1) * d);
    for (let c = 0; c < 144; c++) { const y = Math.floor(c / 16); textAll[i] += r[idx('text0') + c]; edgeAll[i] += r[idx('edge0') + c]; if (y >= 7) textBottom[i] += r[idx('text0') + c]; }
    bars[i] = Math.min(r[idx('barTop')], r[idx('barBot')]);
    dark[i] = r[idx('dark')];
    // a thin band of rows much busier left-to-right than the rows around it: a line of text
    const hz = (b) => r[idx('hz0') + Math.max(0, Math.min(29, b))];
    for (let b = 19; b < 30; b++) hzBot[i] = Math.max(hzBot[i], hz(b) - Math.max(hz(b - 3), hz(b + 3)));
    for (let b = 0; b < 8; b++) hzTop[i] = Math.max(hzTop[i], hz(b) - Math.max(hz(b - 3), hz(b + 3)));
  }
  // look-alike vote: among the 9 labelled frames that look most like this one (colour and outline
  // layout), the share that is gameplay. Frames within 6 of this one are not asked (they are the same shot).
  const knn = new Float32Array(n).fill(0.5);
  {
    const cols = []; names.forEach((nm, k) => { if (/^(edge|col)\d/.test(nm)) cols.push(k); });
    const mu = new Float64Array(cols.length), sd = new Float64Array(cols.length);
    for (let i = 0; i < n; i++) cols.forEach((k, j) => { mu[j] += X[i * d + k]; });
    for (let j = 0; j < cols.length; j++) mu[j] /= n;
    for (let i = 0; i < n; i++) cols.forEach((k, j) => { const t = X[i * d + k] - mu[j]; sd[j] += t * t; });
    for (let j = 0; j < cols.length; j++) sd[j] = Math.sqrt(sd[j] / n) || 1;
    const V = new Float32Array(n * cols.length);
    for (let i = 0; i < n; i++) cols.forEach((k, j) => { V[i * cols.length + j] = (X[i * d + k] - mu[j]) / sd[j]; });
    const L = []; for (let i = 0; i < n; i++) if (lab[i] >= 0) L.push(i);
    const K = 9, D2 = cols.length;
    if (L.length > 2 * K) {
      for (let i = 0; i < n; i++) {
        const best = [];
        for (const j of L) {
          if (Math.abs(j - i) <= 6) continue;
          let s = 0; const a = i * D2, b = j * D2;
          for (let q = 0; q < D2; q++) { const t = V[a + q] - V[b + q]; s += t * t; }
          if (best.length < K) { best.push([s, j]); best.sort((x, y) => x[0] - y[0]); } else if (s < best[K - 1][0]) { best[K - 1] = [s, j]; best.sort((x, y) => x[0] - y[0]); }
        }
        let g = 0; for (const [, j] of best) g += lab[j]; knn[i] = best.length ? g / best.length : 0.5;
      }
    }
  }
  const chans = [tg, ts, txS, txG, textBottom, textAll, bars, edgeAll, dark, hzBot, hzTop, knn];
  const chanNames = ['tmplGame', 'tmplStory', 'textStoryBand', 'textGameBand', 'textBottom', 'textAll', 'letterbox', 'edgeAll', 'dark', 'lineBottom', 'lineTop', 'lookAlike'];
  const extra = [];
  const extraNames = [];
  gameT.forEach((a, k) => { extra.push(a); extraNames.push('hud' + k); });
  storyT.forEach((a, k) => { extra.push(a); extraNames.push('storyScreen' + k); });
  chans.forEach((c, ci) => {
    extra.push(c); extraNames.push(chanNames[ci]);
    for (const w of cfg.window) {
      const mean = new Float32Array(n), mx = new Float32Array(n), mn = new Float32Array(n);
      for (let i = 0; i < n; i++) {
        let s = 0, m = -Infinity, lo = Infinity, k = 0;
        for (let j = Math.max(0, i - w); j <= Math.min(n - 1, i + w); j++) { s += c[j]; m = Math.max(m, c[j]); lo = Math.min(lo, c[j]); k++; }
        mean[i] = s / k; mx[i] = m; mn[i] = lo;
      }
      extra.push(mean, mx, mn); extraNames.push(chanNames[ci] + '_mean' + w, chanNames[ci] + '_max' + w, chanNames[ci] + '_min' + w);
    }
  });
  const D = d + extra.length;
  const Z = new Float32Array(n * D);
  for (let i = 0; i < n; i++) {
    Z.set(X.subarray(i * d, (i + 1) * d), i * D);
    for (let k = 0; k < extra.length; k++) Z[i * D + d + k] = extra[k][i];
  }
  // standardise
  const mu = new Float64Array(D), sd = new Float64Array(D);
  for (let i = 0; i < n; i++) for (let k = 0; k < D; k++) mu[k] += Z[i * D + k];
  for (let k = 0; k < D; k++) mu[k] /= n;
  for (let i = 0; i < n; i++) for (let k = 0; k < D; k++) { const t = Z[i * D + k] - mu[k]; sd[k] += t * t; }
  for (let k = 0; k < D; k++) sd[k] = Math.sqrt(sd[k] / n) || 1;
  for (let i = 0; i < n; i++) for (let k = 0; k < D; k++) Z[i * D + k] = (Z[i * D + k] - mu[k]) / sd[k];
  return { Z, D, names: names.concat(extraNames), T, tg, ts, textBottom, bars };
}

function fit(Z, D, rows, y, lambda) {
  // logistic regression, full-batch gradient descent with L2, classes weighted to balance
  const w = new Float64Array(D + 1);
  const m = rows.length;
  let pos = 0; for (const v of y) pos += v;
  const wp = m / (2 * Math.max(1, pos)), wn = m / (2 * Math.max(1, m - pos));
  const lr = 0.5;
  for (let it = 0; it < 400; it++) {
    const gr = new Float64Array(D + 1);
    for (let r = 0; r < m; r++) {
      const o = rows[r] * D;
      let z = w[D];
      for (let k = 0; k < D; k++) z += w[k] * Z[o + k];
      const p = 1 / (1 + Math.exp(-z));
      const err = (p - y[r]) * (y[r] ? wp : wn);
      for (let k = 0; k < D; k++) gr[k] += err * Z[o + k];
      gr[D] += err;
    }
    for (let k = 0; k < D; k++) w[k] -= lr * (gr[k] / m + lambda * w[k] / m);
    w[D] -= lr * gr[D] / m;
  }
  return w;
}

function predict(Z, D, w, n) {
  const p = new Float32Array(n);
  for (let i = 0; i < n; i++) { let z = w[D]; const o = i * D; for (let k = 0; k < D; k++) z += w[k] * Z[o + k]; p[i] = 1 / (1 + Math.exp(-z)); }
  return p;
}

function smooth(p) {
  // a frame's score leans a little on its neighbours: 10 s apart, a scene rarely lasts one frame
  const n = p.length, q = new Float32Array(n);
  const lo = (v) => Math.log(Math.max(1e-4, v) / Math.max(1e-4, 1 - v));
  for (let i = 0; i < n; i++) {
    let z = lo(p[i]) * 1.0, wsum = 1.0;
    if (i > 0) { z += lo(p[i - 1]) * 0.35; wsum += 0.35; }
    if (i < n - 1) { z += lo(p[i + 1]) * 0.35; wsum += 0.35; }
    q[i] = 1 / (1 + Math.exp(-z / wsum * 1.2));
  }
  return q;
}

function segmentsFrom(q, n, step, length, extraStory, extraGame) {
  const strong = new Array(n).fill(false), weak = new Array(n).fill(false);
  for (let i = 0; i < n; i++) { strong[i] = q[i] >= cfg.threshold; weak[i] = q[i] >= cfg.keep; }
  for (const [a, b] of cfg.forceGame.concat(extraGame || [])) for (let i = a; i <= Math.min(b, n - 1); i++) { strong[i] = weak[i] = true; }
  for (const [a, b] of cfg.forceStory.concat(extraStory || [])) for (let i = a; i <= Math.min(b, n - 1); i++) { strong[i] = weak[i] = false; }
  const mark = new Array(n).fill(false);
  const segs = [];
  let i = 0;
  while (i < n) {
    if (!strong[i]) { i++; continue; }
    // grow: keep going through weak frames only when a strong frame follows within the run
    let j = i;
    while (j + 1 < n && (strong[j + 1] || (weak[j + 1] && j + 2 < n && strong[j + 2]))) j++;
    if (j - i + 1 >= cfg.minRun) {
      const s0 = Math.round(i * step + cfg.startPad), e0 = Math.min(length, Math.round(j * step + cfg.endPad));
      if (e0 - s0 >= 6) { segs.push([s0, e0]); for (let k = i; k <= j; k++) mark[k] = true; }
    }
    i = j + 1;
  }
  return { segs, mark };
}

(function main() {
  const F = feat.load(dir, meta, id);
  const lab = readLabels(path.join(HERE, 'labels', id + '.txt'), F.n);
  const rows = [], y = [];
  for (let i = 0; i < F.n; i++) if (lab[i] >= 0) { rows.push(i); y.push(lab[i]); }
  const npos = y.reduce((a, b) => a + b, 0);
  console.log(id, 'frames', F.n, 'labelled', rows.length, '(gameplay', npos + ', story', rows.length - npos + ')');
  if (npos < 5 || rows.length - npos < 5) { console.log('need at least 5 frames of each kind'); return; }
  const B = build(F, lab);
  console.log('templates: HUDs', B.T.game.map((t) => t.length).join('/') || '-', 'story screens', B.T.story.map((t) => t.length).join('/') || '-', 'subtitle-band px', B.T.textStory.length, 'HUD-text px', B.T.textGame.length);
  // cross-validation by blocks of 40 frames (neighbouring frames look alike, so single frames would flatter it)
  const blocks = {};
  rows.forEach((r, k) => { const b = Math.floor(r / 40); (blocks[b] = blocks[b] || []).push(k); });
  const keys = Object.keys(blocks);
  const cvp = new Float32Array(rows.length);
  const folds = 5;
  for (let f = 0; f < folds; f++) {
    const testK = new Set(); keys.forEach((b, bi) => { if (bi % folds === f) for (const k of blocks[b]) testK.add(k); });
    if (!testK.size) continue;
    // templates are learned on the training part only
    const labTrain = Int8Array.from(lab); for (const k of testK) labTrain[rows[k]] = -1;
    const Bf = build(F, labTrain);
    const tr = [], ty = [];
    rows.forEach((r, k) => { if (!testK.has(k)) { tr.push(r); ty.push(y[k]); } });
    const w = fit(Bf.Z, Bf.D, tr, ty, cfg.lambda);
    const p = smooth(predict(Bf.Z, Bf.D, w, F.n));
    for (const k of testK) cvp[k] = p[rows[k]];
  }
  const cm = (thr) => { let tp = 0, fp = 0, fn = 0, tn = 0; rows.forEach((r, k) => { const g = cvp[k] >= thr; if (g && y[k]) tp++; else if (g) fp++; else if (y[k]) fn++; else tn++; }); return { tp, fp, fn, tn }; };
  for (const thr of [0.5, 0.65, 0.8, 0.9]) { const c = cm(thr); console.log(' cv thr', thr, 'marked-wrong', (c.fp / Math.max(1, c.tp + c.fp) * 100).toFixed(1) + '%', 'gameplay found', (c.tp / Math.max(1, c.tp + c.fn) * 100).toFixed(1) + '%', c); }
  if (args.includes('--errors')) {
    const fp = [], fn = [];
    rows.forEach((r, k) => { if (cvp[k] >= cfg.threshold && !y[k]) fp.push(r); if (cvp[k] < cfg.threshold && y[k]) fn.push(r); });
    console.log(' cv story called gameplay:', fp.join(','));
    console.log(' cv gameplay missed:', fn.join(','));
  }
  const w = fit(B.Z, B.D, rows, y, cfg.lambda);
  const p = predict(B.Z, B.D, w, F.n);
  const q = smooth(p);
  // frames a person labelled keep that label in the map (useLabels: false in config.json turns this off,
  // to see what the classifier does on its own)
  if (cfg.useLabels !== false) for (let i = 0; i < F.n; i++) { if (lab[i] === 1) q[i] = Math.max(q[i], 0.99); else if (lab[i] === 0) q[i] = 0; }
  const extraStory = [];
  if (cfg.storyBars != null) for (let i = 0; i < F.n; i++) if (B.bars[i] >= cfg.storyBars) extraStory.push([i, i]);
  const { segs, mark } = segmentsFrom(q, F.n, F.step, meta[id].length, extraStory);
  let tot = 0; for (const s of segs) tot += s[1] - s[0];
  // agreement with the labels after smoothing and runs (training data, so optimistic)
  let tp = 0, fp = 0, fn = 0; rows.forEach((r, k) => { if (mark[r] && y[k]) tp++; else if (mark[r]) fp++; else if (y[k]) fn++; });
  console.log('map:', segs.length, 'stretches,', Math.round(tot / meta[id].length * 100) + '% of the video; on labelled frames: marked-wrong', fp, 'of', tp + fp, ', gameplay missed', fn, 'of', tp + fn);
  fs.mkdirSync(path.join(dir, 'out'), { recursive: true });
  fs.writeFileSync(path.join(dir, 'out', id + '.json'), JSON.stringify({ segments: segs }));
  fs.writeFileSync(path.join(dir, 'out', id + '_scores.json'), JSON.stringify({ p: Array.from(q, (v) => Math.round(v * 1000) / 1000) }));
  // biggest weights, to see what it learned
  const top = Array.from(w.slice(0, B.D), (v, k) => [v, B.names[k]]).sort((a, b) => Math.abs(b[0]) - Math.abs(a[0])).slice(0, 12);
  console.log('strongest signs:', top.map((t) => t[1] + (t[0] > 0 ? '+' : '-') + Math.abs(t[0]).toFixed(2)).join(' '));
  if (outDir) {
    fs.mkdirSync(outDir, { recursive: true });
    fs.writeFileSync(path.join(outDir, id + '.json'), JSON.stringify({ segments: segs }));
  }
})();
