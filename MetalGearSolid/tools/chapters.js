// Hand-made chapters for videos that have no chapter marks of their own.
//
//   node chapters.js fetch <meta.json> <cache dir> <id> [<id> ...]
//       download a video's preview thumbnails (one every 10 s)
//   node chapters.js sheet <meta.json> <cache dir> <id> [step seconds, default 300]
//       write <cache dir>/<id>_hours.jpg: one frame every 5 minutes, 12 per row, so a row is an hour
//   node chapters.js apply <meta.json> <cache dir> <videos.json> <chapters dir>
//       read <chapters dir>/<id>.txt ("h:mm  Name" per line), move each mark to the nearest scene
//       change within 2.5 minutes, and store the result in videos.json as that video's chapters
const fs = require('fs');
const path = require('path');
const { spawnSync } = require('child_process');

const [mode, metaFile, dir] = process.argv.slice(2);
const meta = JSON.parse(fs.readFileSync(metaFile, 'utf8'));

function spec(id) {
  if (!meta[id] || !meta[id].storyboard) throw new Error('no preview details for ' + id);
  const parts = meta[id].storyboard.split('|');
  const [w, h, count, cols, rows, interval, name, sigh] = parts[3].split('#');
  return { base: parts[0], W: +w, H: +h, count: +count, cols: +cols, rows: +rows, every: +interval / 1000, name, sigh, per: +cols * +rows };
}

async function fetchAll(id) {
  const s = spec(id);
  const cache = path.join(dir, 'sb_' + id);
  fs.mkdirSync(cache, { recursive: true });
  const sheets = Math.ceil(s.count / s.per);
  let got = 0;
  for (let n = 0; n < sheets; n++) {
    const file = path.join(cache, n + '.jpg');
    if (fs.existsSync(file) && fs.statSync(file).size > 200) continue;
    const url = s.base.replace('$L', 2).replace('$N', s.name.replace('$M', n)) + '&sigh=' + s.sigh;
    let ok = false;
    for (let a = 0; a < 3 && !ok; a++) {
      try {
        const r = await fetch(url, { headers: { 'User-Agent': 'Mozilla/5.0' } });
        if (r.ok) { fs.writeFileSync(file, Buffer.from(await r.arrayBuffer())); ok = true; got++; }
      } catch (e) { /* retry */ }
    }
    if (!ok) throw new Error('could not fetch sheet ' + n + ' of ' + id);
  }
  return { sheets, got };
}

function reader(id) {
  const s = spec(id);
  const cache = {};
  return {
    s,
    frame(i) {
      i = Math.max(0, Math.min(s.count - 1, i));
      const n = Math.floor(i / s.per);
      if (!cache[n]) {
        const inRows = Math.ceil(Math.min(s.per, s.count - n * s.per) / s.cols);
        cache[n] = spawnSync('ffmpeg', ['-v', 'error', '-i', path.join(dir, 'sb_' + id, n + '.jpg'), '-vf', 'scale=' + (s.cols * s.W) + ':' + (inRows * s.H) + ':flags=bilinear', '-f', 'rawvideo', '-pix_fmt', 'gray', '-'], { maxBuffer: 1 << 26 }).stdout;
      }
      const buf = cache[n], k = i % s.per, fx = (k % s.cols) * s.W, fy = Math.floor(k / s.cols) * s.H, sw = s.cols * s.W;
      const f = Buffer.alloc(s.W * s.H);
      for (let y = 0; y < s.H; y++) buf.copy(f, y * s.W, (fy + y) * sw + fx, (fy + y) * sw + fx + s.W);
      return f;
    },
  };
}

(async () => {
  if (mode === 'fetch') {
    for (const id of process.argv.slice(5)) {
      try { const r = await fetchAll(id); console.log(id, r.sheets, 'sheets,', r.got, 'new'); } catch (e) { console.log(id, 'FAILED', e.message); }
    }
    return;
  }

  if (mode === 'sheet') {
    const id = process.argv[5], step = +(process.argv[6] || 300);
    const r = reader(id), s = r.s, length = meta[id].length;
    const times = [];
    for (let t = 0; t < length; t += step) times.push(t);
    const C = 12, R = Math.ceil(times.length / C), OW = C * s.W, OH = R * s.H, img = Buffer.alloc(OW * OH);
    times.forEach((t, k) => {
      const f = r.frame(Math.round((t + 5) / s.every)), ox = (k % C) * s.W, oy = Math.floor(k / C) * s.H;
      for (let y = 0; y < s.H; y++) f.copy(img, (oy + y) * OW + ox, y * s.W, y * s.W + s.W);
    });
    const out = path.join(dir, id + '_hours.jpg'), pgm = out + '.pgm';
    fs.writeFileSync(pgm, Buffer.concat([Buffer.from('P5\n' + OW + ' ' + OH + '\n255\n'), img]));
    spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', pgm, '-q:v', '5', out]);
    fs.unlinkSync(pgm);
    console.log(id, Math.floor(length / 3600) + ':' + String(Math.floor(length % 3600 / 60)).padStart(2, '0'), 'rows', R, '(a row is', C * step / 60, 'min)');
    return;
  }

  if (mode === 'apply') {
    const videosFile = process.argv[5], chaptersDir = process.argv[6];
    const videos = JSON.parse(fs.readFileSync(videosFile, 'utf8'));
    let done = 0;
    for (const file of fs.readdirSync(chaptersDir)) {
      if (!file.endsWith('.txt')) continue;
      const id = file.slice(0, -4);
      if (!videos[id]) { console.log(id, 'is not in videos.json, skipped'); continue; }
      const want = [];
      for (const line of fs.readFileSync(path.join(chaptersDir, file), 'utf8').split(/\r?\n/)) {
        const m = line.match(/^\s*(\d+):(\d\d)\s+(.+?)\s*$/);
        if (m) want.push([(+m[1]) * 3600 + (+m[2]) * 60, m[3]]);
      }
      if (!want.length) continue;
      let r = null;
      try { r = reader(id); r.frame(0); } catch (e) { r = null; }
      const length = videos[id].length;
      const out = [];
      for (const [t, name] of want) {
        let at = t;
        if (t > 0 && r) {
          // the biggest change between two neighbouring frames within 2.5 minutes of the mark
          // The lists are now placed from frames to the minute, so only look 45 s either side
          // (less in a short video): enough to land on the cut, not enough to leave the scene.
          const win = Math.max(10, Math.min(45, length / 40));
          const s = r.s, from = Math.max(1, Math.round((t - win) / s.every)), to = Math.min(s.count - 1, Math.round((t + win) / s.every));
          let best = -1, bestAt = Math.round(t / s.every);
          let prev = r.frame(from - 1);
          for (let i = from; i <= to; i++) {
            const cur = r.frame(i);
            let d = 0;
            for (let p = 0; p < cur.length; p += 3) d += Math.abs(cur[p] - prev[p]);
            // prefer changes close to the mark when two are about as strong
            const score = d * (1 - Math.abs(i * s.every - t) / 600);
            if (score > best) { best = score; bestAt = i; }
            prev = cur;
          }
          at = Math.max(0, Math.round(bestAt * s.every - 5));
        }
        if (at >= length - Math.min(30, length / 20)) continue;
        if (out.length && at <= out[out.length - 1][0] + Math.min(60, length / 20)) continue;
        out.push([at, name]);
      }
      if (out.length && out[0][0] !== 0) out[0][0] = 0;
      videos[id].hand = out;
      done++;
      console.log(id, out.length, 'chapters' + (r ? '' : ' (no previews here: marks used as written)'));
    }
    fs.writeFileSync(videosFile, JSON.stringify(videos, null, 0));
    console.log(done, 'videos given chapters');
  }
})().catch((e) => { console.log('FAILED', e.message); process.exit(1); });
