// A page on this PC (only this PC) with one box, for putting the bot's two secrets on Cloudflare: the
// #pf-mercs webhook address and the PF Mercs bot's token. They go straight to `wrangler secret bulk`: not
// saved here, not logged. node secrets.js, then http://localhost:8791
// (SECRETS_TEST=1: another port, and names with TEST_ in front, to try it without touching the real ones.)
const http = require('http');
const path = require('path');
const {spawn} = require('child_process');

const TEST = process.env.SECRETS_TEST === '1';
const PORT = TEST ? 8792 : 8791;
const CONFIG = path.join(__dirname, '..', 'wrangler.jsonc');

/** The two secrets in whatever was pasted (whole lines, both on one line, or just the values): '' = not there. */
function findSecrets(text) {
  const hook = /(\d{17,20})\s*\/\s*([\w-]{60,})/.exec(text);  // the address's two parts: its id and its key
  const token = /[\w-]{23,30}\.[\w-]{6}\.[\w-]{27,}/.exec(text);
  return {WEBHOOK_URL: hook ? `https://discord.com/api/webhooks/${hook[1]}/${hook[2]}` : '', DISCORD_BOT_TOKEN: token ? token[0] : ''};
}

const PAGE = String.raw`<!doctype html><html lang="en"><meta charset="utf-8"><title>PF Mercs: one paste</title>
<meta name="viewport" content="width=device-width">
<style>
  body { font: 16px/1.5 system-ui, sans-serif; background: #1e1f22; color: #e6e6e8; margin: 0; padding: 28px 24px; }
  main { max-width: 520px; margin: 0 auto; }
  h1 { font-size: 21px; margin: 0 0 6px; } p { color: #b5b8bf; margin: 0 0 16px; }
  textarea { width: 100%; height: 150px; box-sizing: border-box; font: 14px/1.5 ui-monospace, Consolas, monospace; padding: 10px 12px; border-radius: 6px;
             border: 1px solid #4a4d55; background: #2b2d31; color: inherit; resize: vertical; word-break: break-all; }
  textarea:focus { outline: 2px solid #8ea1ff; outline-offset: 1px; }
  ul { list-style: none; padding: 0; margin: 14px 0; } #say { min-height: 1.5em; font-weight: 600; }
</style>
<main><h1>Move the bot to Cloudflare</h1>
<p>Paste both here, in one go. Any format works. It saves by itself.</p>
<textarea id="box" aria-label="Paste both here" spellcheck="false" autocomplete="off" autofocus></textarea>
<ul><li id="WEBHOOK_URL">Webhook address: not found yet</li><li id="DISCORD_BOT_TOKEN">Bot token: not found yet</li></ul>
<div id="say" role="status"></div></main>
<script>
${findSecrets}
const box = document.getElementById('box'), say = document.getElementById('say');
let busy = false;
box.oninput = async () => {
  const found = findSecrets(box.value);
  for (const [name, what] of [['WEBHOOK_URL', 'Webhook address'], ['DISCORD_BOT_TOKEN', 'Bot token']]) {
    document.getElementById(name).textContent = what + ': ' + (found[name] ? 'found' : 'not found yet');
  }
  if (busy || !found.WEBHOOK_URL || !found.DISCORD_BOT_TOKEN) return;
  busy = box.disabled = true;
  say.textContent = 'Saving, about 10 seconds...';
  try {
    const r = await fetch('/save', {method: 'POST', body: JSON.stringify(found)});
    say.textContent = await r.text();
    if (r.ok) { box.value = ''; return; }
  } catch (err) { say.textContent = "That didn't work. Paste it again."; }
  busy = box.disabled = false;
};
</script></html>`;

function put(secrets) {
  return new Promise(done => {
    const p = spawn('npx --yes wrangler@4.156.0 secret bulk --config "' + CONFIG + '"', {shell: true, stdio: ['pipe', 'ignore', 'ignore'], windowsHide: true});
    p.on('error', () => done(false));
    p.on('exit', code => done(code === 0));
    p.stdin.on('error', () => {});
    p.stdin.end(JSON.stringify(secrets));
  });
}

http.createServer((req, res) => {
  const reply = (code, text, type = 'text/plain') => { res.writeHead(code, {'Content-Type': type + '; charset=utf-8', 'Cache-Control': 'no-store'}); res.end(text); };
  if (req.headers.host !== `localhost:${PORT}`) return reply(403, 'no');
  if (req.method === 'GET' && req.url === '/') return reply(200, PAGE, 'text/html');
  if (req.method !== 'POST' || req.url !== '/save' || req.headers.origin !== `http://localhost:${PORT}`) return reply(404, 'no');
  let body = '';
  req.on('data', d => { if ((body += d).length > 20000) req.destroy(); });
  req.on('end', async () => {
    const found = findSecrets(body);
    if (!found.WEBHOOK_URL || !found.DISCORD_BOT_TOKEN) return reply(400, 'One of the two is missing. Paste both again.');
    const secrets = Object.fromEntries(Object.entries(found).map(([k, v]) => [(TEST ? 'TEST_' : '') + k, v]));
    for (let n = 0; n < 3; n++) {
      if (await put(secrets)) {
        console.log('saved');
        return reply(200, 'Saved. Nothing else to do: the bot moves over by itself now.');
      }
      console.log(`try ${n + 1} failed`);
    }
    reply(500, "Cloudflare didn't take them, and nothing was changed. Paste it again.");
  });
}).listen(PORT, '127.0.0.1', () => console.log(`http://localhost:${PORT}`));
