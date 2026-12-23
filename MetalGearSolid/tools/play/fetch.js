// Download a video's storyboard thumbnails (level 2, 160x90, one every 10 s) into <work dir>/cache/sb_<id>/.
//   node fetch.js <work dir> <id> [<id> ...]
// Reads the storyboard spec from <work dir>/all_meta.json (a copy sits next to this script).
// Thumbnails only: no video or sound is ever downloaded.
const fs = require('fs'), path = require('path'), lib = require('./lib.js');
const [dir, ...ids] = process.argv.slice(2);
const metaFile = fs.existsSync(path.join(dir, 'all_meta.json')) ? path.join(dir, 'all_meta.json') : path.join(__dirname, 'all_meta.json');
if (!fs.existsSync(path.join(dir, 'all_meta.json'))) { fs.mkdirSync(dir, { recursive: true }); fs.copyFileSync(metaFile, path.join(dir, 'all_meta.json')); }
const meta = JSON.parse(fs.readFileSync(metaFile, 'utf8'));
(async () => {
  for (const id of ids) {
    try { const got = await lib.fetchSheets(dir, lib.spec(meta, id, 2)); console.log(id, 'new sheets', got); } catch (e) { console.log(id, 'FAILED', e.message); }
  }
})();
