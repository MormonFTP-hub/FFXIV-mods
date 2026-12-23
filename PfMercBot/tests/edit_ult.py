p = 'E:/FFXIV-mods/PfMercBot/apps-script/Code.gs'
s = open(p, encoding='utf-8', newline='').read()
section = open('E:/FFXIV-mods/PfMercBot/tests/ult_section.js', encoding='utf-8', newline='').read()


def rep(a, b, count=1):
    global s
    assert s.count(a) == count, (a, s.count(a))
    s = s.replace(a, b)


# the ultimate board section goes before the page parsing
rep("""// --- xivpf page parsing ----""", section + "\n\n// --- xivpf page parsing ----")

# discord_ shares its rate-limit handling with the bot's sender
rep(r"""function discord_(method, path, payload, uploads) {
  const url = webhookBase_() + path + (method === 'post' ? '?wait=true' : '');
  const multipart = uploads && Object.keys(uploads).length > 0;
  let options = {method, muteHttpExceptions: true};  // a delete has no body
  if (multipart) options.payload = Object.assign({payload_json: JSON.stringify(payload)}, uploads);
  else if (payload) options = Object.assign(options, {contentType: 'application/json', payload: JSON.stringify(payload)});
  for (let attempt = 0; attempt < 4; attempt++) {
    const r = UrlFetchApp.fetch(url, options);
    const code = r.getResponseCode();
    if (code === 429) {
      let limit = null;
      try {
        limit = JSON.parse(r.getContentText());
      } catch (e) {
        // not Discord's own JSON: Cloudflare in front of Discord briefly blocking Google's shared servers
      }
      if (!limit) throw new Error('Discord is briefly blocking Google\'s servers (Cloudflare 1015); trying again next minute');
      Utilities.sleep(Math.min(Number(limit.retry_after) || 1, 10) * 1000 + 250);
      continue;
    }
    if (code >= 200 && code < 300) return code === 204 ? null : JSON.parse(r.getContentText());
    if (code === 404 && method !== 'post') return null;  // someone deleted that message; fine
    throw new Error(`Discord ${method} failed, HTTP ${code}: ${r.getContentText().slice(0, 300)}`);
  }
  throw new Error('Discord kept rate limiting');
}
""", r"""function discord_(method, path, payload, uploads) {
  const url = webhookBase_() + path + (method === 'post' ? '?wait=true' : '');
  const multipart = uploads && Object.keys(uploads).length > 0;
  let options = {method, muteHttpExceptions: true};  // a delete has no body
  if (multipart) options.payload = Object.assign({payload_json: JSON.stringify(payload)}, uploads);
  else if (payload) options = Object.assign(options, {contentType: 'application/json', payload: JSON.stringify(payload)});
  const r = fetchRetrying_(url, options);
  const code = r.getResponseCode();
  if (code >= 200 && code < 300) return code === 204 ? null : JSON.parse(r.getContentText());
  if (code === 404 && method !== 'post') return null;  // someone deleted that message; fine
  throw new Error(`Discord ${method} failed, HTTP ${code}: ${r.getContentText().slice(0, 300)}`);
}

/**
 * A message request as the bot, through the relay (the ultimate board): the reply ({} when there's
 * none), or null if the message is gone.
 */
function botSend_(method, path, payload) {
  const options = {method, headers: botHeaders_(), muteHttpExceptions: true};
  if (payload) Object.assign(options, {contentType: 'application/json', payload: JSON.stringify(payload)});
  const r = fetchRetrying_(BOT_API + path, options);
  const code = r.getResponseCode();
  if (code >= 200 && code < 300) return code === 204 ? {} : JSON.parse(r.getContentText());
  if (code === 404 && method !== 'post') return null;  // someone deleted that message; fine
  throw new Error(`Discord bot ${method} failed, HTTP ${code}: ${r.getContentText().slice(0, 300)}`);
}

/** A Discord request, waiting out its rate limits. */
function fetchRetrying_(url, options) {
  for (let attempt = 0; attempt < 4; attempt++) {
    const r = UrlFetchApp.fetch(url, options);
    if (r.getResponseCode() !== 429) return r;
    let limit = null;
    try {
      limit = JSON.parse(r.getContentText());
    } catch (e) {
      // not Discord's own JSON: Cloudflare in front of Discord briefly blocking Google's shared servers
    }
    if (!limit) throw new Error('Discord is briefly blocking Google\'s servers (Cloudflare 1015); trying again next minute');
    Utilities.sleep(Math.min(Number(limit.retry_after) || 1, 10) * 1000 + 250);
  }
  throw new Error('Discord kept rate limiting');
}
""")

# the ultimate board runs after the merc board, and its failures don't stop the merc board
rep("""  if (ultReady_()) updateUltBoard_(ults, messagesFrom_(ultRead), leaders, now, props, stored);
}""", """  if (!ultReady_()) return;
  try {
    updateUltBoard_(ults, messagesFrom_(ultRead), leaders, now, props, stored);
  } catch (e) {
    console.warn(`The ultimate board didn't update: ${e.message}`);
  }
}""")

# the off switch pauses the ultimate board too
rep("""    props.setProperty('board', JSON.stringify(Object.assign({}, state, {paused})));  // unpausing: this check updates everything
  }
  return paused;""", """    props.setProperty('board', JSON.stringify(Object.assign({}, state, {paused})));  // unpausing: this check updates everything
    try {
      ultPauseNote_(paused, props);
    } catch (e) {
      console.warn(`The ultimate board didn't show the pause: ${e.message}`);
    }
  }
  return paused;""")

# testDiscordBot checks the ultimate board's channel too
rep("""  const state = JSON.parse(props.getProperty('board') || 'null');
  const channel = channelId_(props, props.getProperties());
  if (!state || !state.timerId || !channel) return;""", """  if (ultReady_()) {
    const r = UrlFetchApp.fetch(`${BOT_API}/channels/${ULT_CHANNEL_ID}/messages?limit=100`, {headers: botHeaders_(), muteHttpExceptions: true});
    console.log(r.getResponseCode() === 200 ? 'It can read the ultimate board\\'s channel too.' :
                `It can't read the ultimate board's channel (HTTP ${r.getResponseCode()} ${r.getContentText().slice(0, 120)}): ` +
                'give it View Channel, Send Messages, Embed Links and Read Message History there, and let the relay through (README).');
  }
  const state = JSON.parse(props.getProperty('board') || 'null');
  const channel = channelId_(props, props.getProperties());
  if (!state || !state.timerId || !channel) return;""")
open(p, 'w', encoding='utf-8', newline='').write(s)
print('ok')
