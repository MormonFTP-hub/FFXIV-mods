// Add labels for a shown list: node addsheet.js <id> <shown list> <G list> <? list> [note]
// every shown frame not in G or ? becomes S
const fs = require('fs'), path = require('path');
const [id, shown, g, q, note] = process.argv.slice(2);
const G = new Set((g || '').split(',').filter(Boolean)), Q = new Set((q || '').split(',').filter(Boolean));
const all = shown.split(',').filter(Boolean);
const S = all.filter((x) => !G.has(x) && !Q.has(x));
fs.appendFileSync(path.join(__dirname, 'labels', id + '.txt'), '# ' + (note || 'sheet') + '\n' + (G.size ? 'G ' + [...G].join(',') + '\n' : '') + (S.length ? 'S ' + S.join(',') + '\n' : '') + (Q.size ? '? ' + [...Q].join(',') + '\n' : ''));
console.log(id, 'G', G.size, 'S', S.length, '?', Q.size);
