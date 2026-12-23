(async () => {
  const OLD = "902ac2eb85186494", NEW = "2e65d414bb4c549a";
  const PH = {"WEBHOOK_URL": "const WEBHOOK_URL = 'PASTE_WEBHOOK_URL_HERE';  // double-click PASTE_WEBHOOK_URL_HERE and paste your Discord webhook URL", "FFLOGS_CLIENT_ID": "const FFLOGS_CLIENT_ID = 'PASTE_FFLOGS_CLIENT_ID';  // double-click and paste the Client ID", "FFLOGS_CLIENT_SECRET": "const FFLOGS_CLIENT_SECRET = 'PASTE_FFLOGS_CLIENT_SECRET';  // double-click and paste the Client Secret", "DISCORD_BOT_TOKEN": "const DISCORD_BOT_TOKEN = 'PASTE_BOT_TOKEN_HERE';  // double-click and paste the bot's token"};
  const HUNKS = [[104, 104, ["}", "", "/**", " * Hands the boards over to the Cloudflare version (../worker): stops the checks here, sends it what this one", " * remembers (its messages, who was seen and pinged, the switches), and it carries on from there. If it", " * doesn't take over, the checks here start again.", " */", "function moveToCloudflare() {", "  stop();", "  const lock = LockService.getScriptLock();", "  lock.waitLock(90000);  // a check that's running finishes first", "  let said = '';", "  try {", "    const all = PropertiesService.getScriptProperties().getProperties(), props = {}, cache = {};", "    for (const k of Object.keys(all)) if (/^(?:board|seen|ult|ultseen|ultping)$|^(?:img|channel):/.test(k)) props[k] = all[k];", "    for (const k of ['board-parties', 'lodestone']) {", "      const v = CacheService.getScriptCache().get(k);", "      if (v) cache[k] = v;", "    }", "    const r = UrlFetchApp.fetch('https://pf-mercs.lack-age-im.workers.dev/takeover', {", "      method: 'post', headers: botHeaders_(), contentType: 'application/json', payload: JSON.stringify({props, cache}), muteHttpExceptions: true});", "    if (r.getResponseCode() === 200) return console.log(`Handed over (${Object.keys(props).length} things to remember). The checks here are off.`);", "    said = `HTTP ${r.getResponseCode()}: ${r.getContentText().slice(0, 200)}`;", "  } catch (e) {", "    said = e.message;", "  } finally {", "    lock.releaseLock();", "  }", "  console.warn(`Not handed over (${said}): starting the checks here again`);", "  setup();"]]];
  const ed = monaco.editor.getEditors()[0];
  const model = ed.getModel();
  const sha = async s => [...new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(s)))].map(b => b.toString(16).padStart(2, '0')).join('').slice(0, 16);
  const norm = t => t.split('\n').map(l => { for (const [k, v] of Object.entries(PH)) if (l.startsWith('const ' + k + ' = ')) return v; return l; }).join('\n');
  const cur = model.getValue(1);
  const before = await sha(norm(cur));
  if (before !== OLD) return 'live is not the expected base: ' + before;
  const lines = cur.split('\n');
  for (const [i1, i2, nl] of HUNKS.slice().reverse()) lines.splice(i1, i2 - i1, ...nl);
  ed.executeEdits('deploy', [{range: model.getFullModelRange(), text: lines.join('\n')}]);
  const after = await sha(norm(model.getValue(1)));
  return {before, after, ok: after === NEW, lines: model.getLineCount()};
})()