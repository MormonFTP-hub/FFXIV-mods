// Gameplay finder, second version. Works on the preview thumbnails (one every 10 s, 160x90).
// A HUD is a set of outlines that sit in the same place while the picture behind them changes.
// Step 1 (cluster): group the frames by which outlines they share, and write a sheet with one row
//                   of sample frames per group, so a person can say which groups are gameplay.
// Step 2 (label):   given the gameplay groups, score every frame against those groups' outlines and
//                   write the gameplay stretches.
//   node detect2.js <meta.json> <dir> cluster <id> [k]
//   node detect2.js <meta.json> <dir> label <id> <groups, e.g. 0,3 or none>
const fs = require('fs');
const path = require('path');
const { spawnSync } = require('child_process');

const [metaFile, dir, mode, id, extra, opt] = process.argv.slice(2);
const meta = JSON.parse(fs.readFileSync(metaFile, 'utf8'));
fs.mkdirSync(dir, { recursive: true });
let W = 160, H = 90, PX = W * H;

async function frames() {
  const parts = meta[id].storyboard.split('|');
  const base = parts[0];
  // "hi" in the options = use the larger 320x180 previews (level 3) instead of 160x90 (level 2)
  const lvl = (opt || '').includes('hi') ? 3 : 2;
  let [w, h, count, cols, rows, interval, name, sigh] = parts[lvl + 1].split('#');
  w = +w; h = +h; count = +count; cols = +cols; rows = +rows;
  W = w; H = h; PX = W * H;
  const per = cols * rows, sheets = Math.ceil(count / per);
  const cache = path.join(dir, (lvl === 3 ? 'sb3_' : 'sb_') + id);
  fs.mkdirSync(cache, { recursive: true });
  const out = [];
  for (let s = 0; s < sheets; s++) {
    const file = path.join(cache, s + '.jpg');
    if (!fs.existsSync(file) || fs.statSync(file).size < 200) {
      const url = base.replace('$L', lvl).replace('$N', name.replace('$M', s)) + '&sigh=' + sigh;
      let ok = false;
      for (let a = 0; a < 3 && !ok; a++) {
        try {
          const r = await fetch(url, { headers: { 'User-Agent': 'Mozilla/5.0' } });
          if (r.ok) { fs.writeFileSync(file, Buffer.from(await r.arrayBuffer())); ok = true; }
        } catch (e) { /* retry */ }
      }
      if (!ok) throw new Error('could not fetch sheet ' + s);
    }
    // Sheets are not always exactly cols x W wide (a 159-wide thumbnail can sit in a 160-wide cell),
    // so scale every sheet to the size the spec promises before cutting it up.
    const inSheetRows = Math.ceil(Math.min(per, count - s * per) / cols);
    const buf = spawnSync('ffmpeg', ['-v', 'error', '-i', file, '-vf', 'scale=' + (cols * W) + ':' + (inSheetRows * H) + ':flags=bilinear', '-f', 'rawvideo', '-pix_fmt', 'gray', '-'], { maxBuffer: 1 << 26 }).stdout;
    const sw = cols * W, sh = Math.round(buf.length / sw);
    const inSheet = Math.min(per, count - s * per);
    for (let k = 0; k < inSheet; k++) {
      const fx = (k % cols) * W, fy = Math.floor(k / cols) * H;
      if (fy + H > sh) break;
      const f = new Uint8Array(PX);
      for (let y = 0; y < H; y++) f.set(buf.subarray((fy + y) * sw + fx, (fy + y) * sw + fx + W), y * W);
      out.push(f);
    }
  }
  return { list: out, step: +interval / 1000 };
}

function edges(f) {
  const e = new Uint8Array(PX);
  for (let y = 0; y < H - 1; y++) {
    for (let x = 0; x < W - 1; x++) {
      const p = y * W + x;
      if (Math.abs(f[p] - f[p + 1]) + Math.abs(f[p] - f[p + W]) > 30) e[p] = 1;
    }
  }
  return e;
}

function sheet(list, rowsOfIndexes, file) {
  const cols = 10, rows = rowsOfIndexes.length;
  const OW = cols * W, OH = rows * H, img = Buffer.alloc(OW * OH);
  rowsOfIndexes.forEach((idx, r) => {
    idx.forEach((fi, c) => {
      if (fi < 0 || c >= cols) return;
      for (let y = 0; y < H; y++) Buffer.from(list[fi].buffer, y * W, W).copy(img, (r * H + y) * OW + c * W);
    });
  });
  const pgm = file + '.pgm';
  fs.writeFileSync(pgm, Buffer.concat([Buffer.from('P5\n' + OW + ' ' + OH + '\n255\n'), img]));
  spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', pgm].concat(W > 200 ? ['-vf', 'scale=iw*0.625:-1'] : []).concat(['-q:v', '4', file]));
  fs.unlinkSync(pgm);
}

function spread(members, count) {
  const out = [];
  for (let k = 0; k < count; k++) out.push(members.length ? members[Math.floor((k + 0.5) * members.length / count)] : -1);
  return out;
}

(async () => {
  const { list, step } = await frames();
  const n = list.length;
  const E = list.map(edges);
  // Where the picture really is: a 4:3 game inside a 16:9 video has black bars at the sides, and the
  // edge of a bar must not be mistaken for a HUD.
  const colSum = new Float64Array(W), rowSum = new Float64Array(H);
  for (let i = 0; i < n; i += 4) { const f = list[i]; for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) { const v = f[y * W + x]; colSum[x] += v; rowSum[y] += v; } }
  const used = Math.ceil(n / 4);
  let X0 = 0, X1 = W, Y0 = 0, Y1 = H;
  while (X0 < W / 3 && colSum[X0] / (used * H) < 12) X0++;
  while (X1 > W * 2 / 3 && colSum[X1 - 1] / (used * H) < 12) X1--;
  while (Y0 < H / 3 && rowSum[Y0] / (used * W) < 12) Y0++;
  while (Y1 > H * 2 / 3 && rowSum[Y1 - 1] / (used * W) < 12) Y1--;
  const AW = X1 - X0, AH = Y1 - Y0;

  if (mode === 'cluster') {
    const k = +(extra || 7);
    // Features: pixels that are an outline often enough to matter, but not always (logo, border).
    const freq = new Float32Array(PX);
    for (const e of E) for (let p = 0; p < PX; p++) freq[p] += e[p];
    const feat = [];
    // "border": only look at the outer bands of the picture, where a HUD sits and the scenery matters least.
    const border = (opt || '').includes('border');
    for (let p = 0; p < PX; p++) {
      const f = freq[p] / n;
      if (f < 0.06 || f > 0.95) continue;
      if (border) {
        const y = Math.floor(p / W), x = p % W;
        if (!(y < H * 0.22 || y >= H * 0.78 || x < W * 0.2 || x >= W * 0.8)) continue;
      }
      feat.push(p);
    }
    const d = feat.length;
    const X = E.map((e) => { const v = new Uint8Array(d); for (let j = 0; j < d; j++) v[j] = e[feat[j]]; return v; });
    // k-means, seeded by spreading the first centres apart.
    const cent = [];
    const dist2 = (v, c) => { let s = 0; for (let j = 0; j < d; j++) { const t = v[j] - c[j]; s += t * t; } return s; };
    cent.push(Float32Array.from(X[Math.floor(n / 2)]));
    while (cent.length < k) {
      let best = -1, bestD = -1;
      for (let i = 0; i < n; i += 3) {
        let m = Infinity;
        for (const c of cent) m = Math.min(m, dist2(X[i], c));
        if (m > bestD) { bestD = m; best = i; }
      }
      cent.push(Float32Array.from(X[best]));
    }
    const assign = new Int32Array(n);
    for (let it = 0; it < 12; it++) {
      for (let i = 0; i < n; i++) {
        let b = 0, bd = Infinity;
        for (let c = 0; c < k; c++) { const dd = dist2(X[i], cent[c]); if (dd < bd) { bd = dd; b = c; } }
        assign[i] = b;
      }
      for (let c = 0; c < k; c++) {
        const sum = new Float32Array(d); let m = 0;
        for (let i = 0; i < n; i++) if (assign[i] === c) { m++; const v = X[i]; for (let j = 0; j < d; j++) sum[j] += v[j]; }
        if (m) { for (let j = 0; j < d; j++) sum[j] /= m; cent[c] = sum; }
      }
    }
    // Per group: its size and its template = the outline pixels nearly every member has.
    const groups = [];
    for (let c = 0; c < k; c++) {
      const members = [];
      for (let i = 0; i < n; i++) if (assign[i] === c) members.push(i);
      const tmpl = [];
      for (let j = 0; j < d; j++) if (cent[c][j] >= 0.7) tmpl.push(feat[j]);
      groups.push({ members, tmpl });
    }
    groups.sort((a, b) => b.members.length - a.members.length);
    fs.writeFileSync(path.join(dir, id + '_groups.json'), JSON.stringify(groups.map((g) => ({ size: g.members.length, tmpl: g.tmpl, members: g.members }))));
    sheet(list, groups.map((g) => spread(g.members, 10)), path.join(dir, id + '_groups.jpg'));
    console.log(id, 'frames', n, 'features', d);
    groups.forEach((g, i) => {
      // where the template sits: share of its pixels in the top / bottom / left / right quarter
      const t = g.tmpl; let top = 0, bot = 0, lef = 0, rig = 0;
      for (const p of t) { const y = Math.floor(p / W), x = p % W; if (y < H / 4) top++; if (y >= H * 3 / 4) bot++; if (x < W / 4) lef++; if (x >= W * 3 / 4) rig++; }
      const pc = (v) => t.length ? Math.round(v / t.length * 100) : 0;
      console.log(' group', i, 'frames', g.members.length, '(' + Math.round(g.members.length / n * 100) + '%)', 'template px', t.length, 'top', pc(top), 'bottom', pc(bot), 'left', pc(lef), 'right', pc(rig));
    });
    return;
  }

  if (mode === 'split') {
    // Split one mixed group in two: frames that show the overlay most of that group shares, and the rest.
    //   node detect2.js <meta> <dir> split <id> <group index> [hi]
    const file = path.join(dir, id + '_groups.json');
    const groups = JSON.parse(fs.readFileSync(file, 'utf8'));
    const gi = +extra;
    const members = groups[gi].members;
    const inBand = (p) => {
      const y = Math.floor(p / W) - Y0, x = (p % W) - X0;
      if (x < 3 || y < 3 || x >= AW - 3 || y >= AH - 3) return false;       // outside the picture, or right on its edge
      // an optional corner or edge to look in only: tl, tr, bl, br, top, bottom
      const o = opt || '';
      if (o.includes('tl')) return y < AH * 0.25 && x < AW * 0.4;
      if (o.includes('tr')) return y < AH * 0.25 && x >= AW * 0.6;
      if (o.includes('bl')) return y >= AH * 0.75 && x < AW * 0.4;
      if (o.includes('br')) return y >= AH * 0.75 && x >= AW * 0.6;
      if (o.includes('top')) return y < AH * 0.25;
      if (o.includes('bottom')) return y >= AH * 0.75;
      return y < AH * 0.25 || y >= AH * 0.75 || x < AW * 0.22 || x >= AW * 0.78;
    };
    console.log(id, 'picture area', X0 + '-' + X1, 'x', Y0 + '-' + Y1, 'of', W + 'x' + H);
    const freqOf = (set) => { const f = new Float32Array(PX); for (const i of set) { const e = E[i]; for (let p = 0; p < PX; p++) f[p] += e[p]; } for (let p = 0; p < PX; p++) f[p] /= set.length; return f; };
    // first guess: edge pixels in the outer bands that a fair share of the group has
    let f = freqOf(members);
    let tmpl = [];
    for (let p = 0; p < PX; p++) if (inBand(p) && f[p] >= 0.30 && f[p] <= 0.92) tmpl.push(p);
    let high = [], low = [], cut = 0;
    for (let round = 0; round < 4 && tmpl.length >= 10; round++) {
      const score = members.map((i) => { let h = 0; for (const p of tmpl) h += E[i][p]; return h / tmpl.length; });
      // threshold between the two humps (Otsu on 50 bins)
      const hist = new Array(50).fill(0);
      for (const v of score) hist[Math.min(49, Math.floor(v * 50))]++;
      let best = 0, bestVar = -1, total = score.length, sumAll = 0;
      for (let b = 0; b < 50; b++) sumAll += b * hist[b];
      let wB = 0, sumB = 0;
      for (let b = 0; b < 50; b++) {
        wB += hist[b]; if (!wB) continue;
        const wF = total - wB; if (!wF) break;
        sumB += b * hist[b];
        const mB = sumB / wB, mF = (sumAll - sumB) / wF;
        const v = wB * wF * (mB - mF) * (mB - mF);
        if (v > bestVar) { bestVar = v; best = b; }
      }
      cut = (best + 1) / 50;
      high = []; low = [];
      members.forEach((i, k) => (score[k] >= cut ? high : low).push(i));
      if (high.length < 10) break;
      // refine: the pixels nearly every "high" frame has and few "low" frames have
      const fh = freqOf(high), fl = low.length ? freqOf(low) : new Float32Array(PX);
      const next = [];
      for (let p = 0; p < PX; p++) if (inBand(p) && fh[p] >= 0.7 && fl[p] <= 0.35) next.push(p);
      if (next.length < 10) break;
      tmpl = next;
    }
    if (high.length < 10 || tmpl.length < 10) { console.log(id, 'group', gi, 'has no shared overlay to split on; nothing changed'); return; }
    groups[gi] = { size: low.length, tmpl: [], members: low };
    groups.push({ size: high.length, tmpl, members: high });
    fs.writeFileSync(file, JSON.stringify(groups));
    let top = 0, bot = 0, lef = 0, rig = 0;
    for (const p of tmpl) { const y = Math.floor(p / W), x = p % W; if (y < H / 4) top++; if (y >= H * 3 / 4) bot++; if (x < W / 4) lef++; if (x >= W * 3 / 4) rig++; }
    const pc = (v) => tmpl.length ? Math.round(v / tmpl.length * 100) : 0;
    console.log(id, 'group', gi, 'split at', cut.toFixed(2), '-> new group', groups.length - 1, 'with the overlay:', high.length, 'frames, template px', tmpl.length,
      'top', pc(top), 'bottom', pc(bot), 'left', pc(lef), 'right', pc(rig), '| without:', low.length, 'frames (stays group ' + gi + ')');
    sheet(list, [spread(high, 10), spread(high.slice(3), 10), spread(high.slice(7), 10), spread(low, 10), spread(low.slice(3), 10), spread(low.slice(7), 10)], path.join(dir, id + '_split.jpg'));
    return;
  }

  if (mode === 'label') {
    const groups = JSON.parse(fs.readFileSync(path.join(dir, id + '_groups.json'), 'utf8'));
    // "m:0,1" = only the frames the grouping itself put in those groups (no widening by outline match)
    const membersOnly = !!extra && extra.startsWith('m:');
    const templateOnly = !!extra && extra.startsWith('t:');
    // "t:1@0.45" = template match with its own threshold (default 0.6)
    let need = 0.6;
    let spec = membersOnly || templateOnly ? extra.slice(2) : extra;
    if (spec && spec.includes('@')) { need = parseFloat(spec.split('@')[1]); spec = spec.split('@')[0]; }
    const chosen = spec === 'none' || !spec ? [] : spec.split(',').map(Number);
    const result = { id, n, step, frac: 0, segments: [] };
    if (chosen.length) {
      // strong = clearly gameplay (in a gameplay group, or its outlines clearly there)
      // weak   = the outlines are partly there (an explosion flash, a brief menu): not enough to start
      //          a stretch, but enough to keep one going
      const strong = new Array(n).fill(false);
      const score = new Float32Array(n);
      // options in the last argument: b0 / b1 / b2 = bridge gaps of up to that many frames (default 1);
      // w55 / w75 / w90 = how much of the full match a "partly there" frame needs, in percent (default 75)
      const o = opt || '';
      const bridge = /b(\d)/.test(o) ? +o.match(/b(\d)/)[1] : 1;
      const weakShare = /w(\d\d)/.test(o) ? +o.match(/w(\d\d)/)[1] / 100 : 0.75;
      const weakNeed = Math.max(0.25, need * weakShare);
      for (const c of chosen) {
        if (!templateOnly) for (const q of groups[c].members || []) strong[q] = true;
        const t = groups[c].tmpl;
        if (membersOnly || t.length < 12) continue;
        for (let i = 0; i < n; i++) {
          let hit = 0;
          for (const p of t) hit += E[i][p];
          const v = hit / t.length;
          if (v > score[i]) score[i] = v;
          if (v >= need) strong[i] = true;
        }
      }
      const weak = strong.map((v, i) => v || (!membersOnly && score[i] >= weakNeed));
      // Bridge short gaps: one or two frames (10-20 s) without the HUD between two gameplay frames are
      // nearly always a flash, a fade or a pause, not a scene. Longer gaps are left alone.
      // ...but never across a frame that belongs to a group with its own steady screen that was not
      // named as gameplay (a radio or codec screen, a map briefing): that is story.
      const storyFrame = new Array(n).fill(false);
      groups.forEach((g, gi) => { if (!chosen.includes(gi) && g.tmpl && g.tmpl.length >= 12) for (const q of g.members || []) storyFrame[q] = true; });
      for (let q = 0; q < n; q++) {
        if (weak[q]) continue;
        let e = q, story = false;
        while (e < n && !weak[e]) { if (storyFrame[e]) story = true; e++; }
        if (!story && q > 0 && e < n && e - q <= bridge && strong[q - 1] && strong[e]) for (let z = q; z < e; z++) weak[z] = true;
        q = e;
      }
      // a story frame is never gameplay, even if the HUD outline happens to match
      for (let q = 0; q < n; q++) if (storyFrame[q] && !strong[q]) weak[q] = false;
      const sm = new Array(n).fill(false);
      let i = 0, total = 0;
      while (i < n) {
        if (!weak[i]) { i++; continue; }
        let j = i, strongCount = 0;
        while (j + 1 < n && weak[j + 1]) j++;
        // trim weak frames off both ends: a stretch begins and ends on a clear gameplay frame
        let a2 = i, b2 = j;
        while (a2 <= b2 && !strong[a2]) a2++;
        while (b2 >= a2 && !strong[b2]) b2--;
        for (let q = a2; q <= b2; q++) if (strong[q]) strongCount++;
        if (b2 - a2 >= 1 && strongCount >= 2) {
          // Start a little after the first frame, stop at the last one seen, so the moment a
          // cutscene starts is never sped up.
          const s0 = Math.round(a2 * step + 3), e0 = Math.round(b2 * step);
          if (e0 - s0 >= 6) { result.segments.push([s0, e0]); total += e0 - s0; for (let q = a2; q <= b2; q++) sm[q] = true; }
        }
        i = j + 1;
      }
      result.frac = Math.round(total / (n * step) * 1000) / 1000;
      const yes = [], no = [];
      for (let q = 0; q < n; q++) (sm[q] ? yes : no).push(q);
      sheet(list, [spread(yes, 10), spread(yes.slice(3), 10), spread(yes.slice(7), 10), spread(no, 10), spread(no.slice(3), 10), spread(no.slice(7), 10)], path.join(dir, id + '_check.jpg'));
    }
    fs.writeFileSync(path.join(dir, id + '.json'), JSON.stringify(result));
    console.log(id, 'gameplay', Math.round(result.frac * 100) + '%', 'stretches', result.segments.length);
  }
})().catch((e) => { console.log(id, 'FAILED', e.message); process.exit(1); });
