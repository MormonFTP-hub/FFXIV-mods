// How well a map agrees with the hand labels (labels/<id>.txt).
//   node score.js <id> <map.json> [<map.json> ...]
// For each map: of the labelled frames it marks, how many are story (marked-wrong), and of the labelled
// gameplay frames, how many it marks (found). Frame k counts as marked when k*10 s is inside a stretch.
const fs = require('fs'), path = require('path');
const [id, ...maps] = process.argv.slice(2);
const lab = {};
for (const line of fs.readFileSync(path.join(__dirname, 'labels', id + '.txt'), 'utf8').split(/\r?\n/)) {
  const m = line.trim().match(/^([GS?])\s+(.*)$/);
  if (!m) continue;
  for (const part of m[2].split(/[ ,]+/)) { const r = part.match(/^(\d+)(?:-(\d+))?$/); if (!r) continue; for (let k = +r[1]; k <= (r[2] ? +r[2] : +r[1]); k++) lab[k] = m[1]; }
}
for (const f of maps) {
  const segs = JSON.parse(fs.readFileSync(f, 'utf8')).segments;
  let tp = 0, fp = 0, fn = 0, tn = 0, unsureMarked = 0;
  const wrong = [];
  for (const k in lab) {
    const t = k * 10, mk = segs.some((p) => t >= p[0] && t < p[1]);
    if (lab[k] === 'G') { if (mk) tp++; else fn++; }
    else if (lab[k] === 'S') { if (mk) { fp++; wrong.push(k); } else tn++; }
    else if (mk) unsureMarked++;
  }
  let tot = 0; for (const p of segs) tot += p[1] - p[0];
  console.log(path.basename(path.dirname(f)) + '/' + path.basename(f), 'stretches', segs.length, 'marked s', tot, '| labelled: marked-wrong', fp + '/' + (tp + fp), '(' + (fp / Math.max(1, tp + fp) * 100).toFixed(1) + '%)', 'found', tp + '/' + (tp + fn), '(' + (tp / Math.max(1, tp + fn) * 100).toFixed(1) + '%)', 'unsure marked', unsureMarked, wrong.length ? 'story marked: ' + wrong.join(',') : '');
}
