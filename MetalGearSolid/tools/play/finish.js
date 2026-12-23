// Write the delivered map for one video: tools/play/<id>.json, from the classifier's output.
//   node finish.js <work dir> <id> <marked-wrong text> <missed text> [method text]
// Checks: stretches sorted, not overlapping, inside the video, each at least 6 s.
const fs = require('fs'), path = require('path');
const [dir, id, wrong, missed, method] = process.argv.slice(2);
const meta = JSON.parse(fs.readFileSync(path.join(dir, 'all_meta.json'), 'utf8'));
const len = meta[id].length;
let segs = JSON.parse(fs.readFileSync(path.join(dir, 'out', id + '.json'), 'utf8')).segments;
segs = segs.map((p) => [Math.max(0, Math.round(p[0])), Math.min(len, Math.round(p[1]))]).filter((p) => p[1] - p[0] >= 6).sort((a, b) => a[0] - b[0]);
const out = [];
for (const p of segs) { if (out.length && p[0] <= out[out.length - 1][1]) out[out.length - 1][1] = Math.max(out[out.length - 1][1], p[1]); else out.push(p); }
let tot = 0; for (const p of out) tot += p[1] - p[0];
const doc = {
  segments: out,
  method: method || 'hand labels on storyboard thumbnails + per-video logistic regression (classify.js), stretches start 3 s after the first gameplay frame and stop at the last',
  markedWrong: wrong,
  missed,
  share: Math.round(tot / len * 1000) / 10 + '% of the video',
};
fs.writeFileSync(path.join(__dirname, id + '.json'), JSON.stringify(doc, null, 1).replace(/\[\n\s+(\d+),\n\s+(\d+)\n\s+\]/g, '[$1, $2]'));
console.log(id, out.length, 'stretches,', doc.share);
