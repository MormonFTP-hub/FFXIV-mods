// Write a label file from a sparse sheet: every Nth frame is story unless listed as gameplay or unsure.
//   node sparse.js <id> <frame count> <every> <G list> <? list> [title line]
const fs = require('fs'), path = require('path');
const [id, n, every, g, q, title] = process.argv.slice(2);
const G = g ? g.split(',').map(Number) : [], Q = q ? q.split(',').map(Number) : [], S = [];
for (let k = 0; k < +n; k += +every) if (!G.includes(k) && !Q.includes(k)) S.push(k);
const f = path.join(__dirname, 'labels', id + '.txt');
const head = fs.existsSync(f) ? fs.readFileSync(f, 'utf8') : '# ' + (title || id) + '. Labelled by eye.\n';
fs.writeFileSync(f, head + '# sparse sheet, every ' + every + 'th frame\nG ' + G.join(',') + '\nS ' + S.join(',') + '\n' + (Q.length ? '? ' + Q.join(',') + '\n' : ''));
console.log(id, 'G', G.length, 'S', S.length, '?', Q.length);
