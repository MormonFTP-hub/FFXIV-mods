// Reads `wrangler tail --format json` from stdin and prints only time, method, path and status for each
// request (never headers: they hold the bot token). node tail_filter.js < tail output
let buf = '', depth = 0, inStr = false, esc = false, start = -1;
process.stdin.setEncoding('utf8');
process.stdin.on('data', chunk => {
  for (const ch of chunk) {
    buf += ch;
    if (inStr) {
      if (esc) esc = false;
      else if (ch === '\\') esc = true;
      else if (ch === '"') inStr = false;
      continue;
    }
    if (ch === '"') inStr = true;
    else if (ch === '{') { if (depth++ === 0) start = buf.length - 1; }
    else if (ch === '}' && --depth === 0) {
      try {
        const e = JSON.parse(buf.slice(start));
        const req = (e.event && e.event.request) || {};
        const res = (e.event && e.event.response) || {};
        const path = (req.url || '').replace(/^https?:\/\/[^/]+/, '');
        const t = new Date(e.eventTimestamp || Date.now()).toLocaleTimeString();
        const extra = (e.exceptions || []).map(x => x.message).join('; ');
        console.log(`${t} ${req.method || '?'} ${path} -> ${res.status || e.outcome}${extra ? ' EXC ' + extra : ''}`);
        for (const l of e.logs || []) console.log(`    log: ${(l.message || []).join(' ')}`);
      } catch (err) {
        console.log('unparsed event');
      }
      buf = '';
    }
  }
});
