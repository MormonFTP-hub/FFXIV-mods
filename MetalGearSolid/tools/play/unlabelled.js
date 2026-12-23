// Which frames of a video have no hand label yet: node unlabelled.js <id> <frame count>
const fs = require('fs'), path = require('path');
const [id, n] = process.argv.slice(2);
const lab = {};
const f = path.join(__dirname, 'labels', id + '.txt');
if (fs.existsSync(f)) for (const l of fs.readFileSync(f, 'utf8').split(/\r?\n/)) { const m = l.trim().match(/^([GS?])\s+(.*)$/); if (!m) continue; for (const part of m[2].split(/[ ,]+/)) { const r = part.match(/^(\d+)(?:-(\d+))?$/); if (r) for (let k = +r[1]; k <= (r[2] ? +r[2] : +r[1]); k++) lab[k] = m[1]; } }
const runs = []; let a = -1;
for (let k = 0; k <= +n; k++) { const un = k < +n && !lab[k]; if (un && a < 0) a = k; if (!un && a >= 0) { runs.push([a, k - 1]); a = -1; } }
const c = { G: 0, S: 0, '?': 0 }; for (const k in lab) c[lab[k]]++;
console.log(id, 'labelled', Object.keys(lab).length, 'of', n, JSON.stringify(c), 'unlabelled runs:', runs.map((r) => r[0] + '-' + r[1]).join(' '));
