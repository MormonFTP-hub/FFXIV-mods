// Quick look at many videos at once: N frames spread evenly over each video, one block of rows per
// video, the block's first frame labelled with the video's number in the list (printed to the console).
// Downloads only the storyboard pages those frames sit on (thumbnails only, never video or sound).
//   node overview.js <work dir> <out.jpg> <per video> <id> [<id> ...]
const fs = require('fs'), path = require('path'), { spawnSync } = require('child_process'), lib = require('./lib.js');
const [dir, out, perArg, ...ids] = process.argv.slice(2);
const meta = JSON.parse(fs.readFileSync(path.join(dir, 'all_meta.json'), 'utf8'));
const N = +perArg, C = 12;
(async () => {
  const tiles = [];
  for (const [vi, id] of ids.entries()) {
    const s = lib.spec(meta, id, 2);
    const cache = lib.cacheDir(dir, s);
    fs.mkdirSync(cache, { recursive: true });
    const pick = []; for (let j = 0; j < N; j++) pick.push(Math.min(s.count - 1, Math.floor((j + 0.5) * s.count / N)));
    const pages = {};
    for (const k of pick) {
      const n = Math.floor(k / s.per);
      if (!pages[n]) {
        const file = path.join(cache, n + '.jpg');
        if (!fs.existsSync(file) || fs.statSync(file).size < 200) {
          const url = s.base.replace('$L', 2).replace('$N', s.name.replace('$M', n)) + '&sigh=' + s.sigh;
          const r = await fetch(url, { headers: { 'User-Agent': 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36' } });
          if (!r.ok) throw new Error('sheet ' + n + ' of ' + id + ': ' + r.status);
          fs.writeFileSync(file, Buffer.from(await r.arrayBuffer()));
        }
        const inSheet = Math.min(s.per, s.count - n * s.per), inRows = Math.ceil(inSheet / s.cols);
        pages[n] = spawnSync('ffmpeg', ['-v', 'error', '-i', file, '-vf', 'scale=' + (s.cols * s.W) + ':' + (inRows * s.H) + ':flags=bilinear', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 1 << 27 }).stdout;
      }
      const buf = pages[n], q = k % s.per, fx = (q % s.cols) * s.W, fy = Math.floor(q / s.cols) * s.H, sw = s.cols * s.W;
      const f = Buffer.alloc(160 * 90 * 3);
      for (let y = 0; y < Math.min(90, s.H); y++) buf.copy(f, y * 160 * 3, ((fy + y) * sw + fx) * 3, ((fy + y) * sw + fx + Math.min(160, s.W)) * 3);
      tiles.push({ frame: f, label: tiles.length % N === 0 ? vi + 1 : null, labelColor: [255, 80, 80] });
    }
    console.log(vi + 1, id, s.count, 'frames');
  }
  lib.writeSheet(out, tiles, 160, 90, C, { gap: 2, scale: 2 });
  console.log(out);
})().catch((e) => { console.log('FAILED', e.message); process.exit(1); });
