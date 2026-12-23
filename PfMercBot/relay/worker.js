// pf-mercs-relay: passes the PF Merc boards' Discord bot requests on to Discord. Discord turns bot
// requests from Google's servers away ("internal network error", code 40333), so the Apps Script sends
// them here instead. Only the PF Mercs bot's own token, and only these requests, get through: the bot
// sign-in check; on #pf-mercs, reading the channel's latest messages and the 🛑 switch; on the ultimate
// board's channel, reading the latest messages, posting, editing and deleting the board's messages, its
// switches for the pings there (its own reactions, and who reacted), and finding the friend who gets those
// pings by username in that channel's server.

const BOT_ID = '1570476999628030112';  // the PF Mercs app; a bot token starts with its id in base64
const CHANNEL = '1563652844240896081';  // #pf-mercs in The Disciples
const ULT_CHANNEL = '1578413380136345682';  // the ultimate board's channel (ULT_CHANNEL_ID in Code.gs)
const STOP = '%F0%9F%9B%91';  // 🛑
const GUILD = '278401450995089411';  // The Disciples, the server both channels are in
const EMOJI = '(%[0-9A-F]{2}|[0-9#*])+';  // any emoji (🛑, ⛔, 1️⃣...), percent-encoded
const ALLOWED = [
  ['GET', new RegExp('^/api/v10/users/@me$')],
  ['GET', new RegExp(`^/api/v10/channels/${CHANNEL}/messages\\?limit=100$`)],
  ['GET', new RegExp(`^/api/v10/channels/${CHANNEL}/messages/\\d+/reactions/${STOP}\\?limit=100$`)],
  ['PUT', new RegExp(`^/api/v10/channels/${CHANNEL}/messages/\\d+/reactions/${STOP}/@me$`)],
  ['GET', new RegExp(`^/api/v10/channels/${ULT_CHANNEL}/messages\\?limit=100$`)],
  ['POST', new RegExp(`^/api/v10/channels/${ULT_CHANNEL}/messages$`)],
  ['PATCH', new RegExp(`^/api/v10/channels/${ULT_CHANNEL}/messages/\\d+$`)],
  ['DELETE', new RegExp(`^/api/v10/channels/${ULT_CHANNEL}/messages/\\d+$`)],
  ['GET', new RegExp(`^/api/v10/channels/${ULT_CHANNEL}/messages/\\d+/reactions/${EMOJI}\\?limit=100$`)],
  ['PUT', new RegExp(`^/api/v10/channels/${ULT_CHANNEL}/messages/\\d+/reactions/${EMOJI}/@me$`)],
  ['DELETE', new RegExp(`^/api/v10/channels/${ULT_CHANNEL}/messages/\\d+/reactions/${EMOJI}/@me$`)],
  ['GET', new RegExp(`^/api/v10/channels/${ULT_CHANNEL}$`)],
  ['GET', new RegExp(`^/api/v10/guilds/${GUILD}/members/search\\?query=[^&/]+&limit=10$`)],
];

const RATE_HEADERS = ['X-RateLimit-Limit', 'X-RateLimit-Remaining', 'X-RateLimit-Reset-After', 'X-RateLimit-Bucket',
                      'X-RateLimit-Scope', 'X-RateLimit-Global', 'Retry-After'];

function tokenBotId(auth) {
  const first = auth.replace(/^Bot /, '').split('.')[0] || '';
  try {
    return atob(first.replace(/-/g, '+').replace(/_/g, '/'));
  } catch (e) {
    return '';
  }
}

export default {
  async fetch(request) {
    const url = new URL(request.url);
    const path = url.pathname + url.search;
    const auth = request.headers.get('Authorization') || '';
    if (!ALLOWED.some(([method, re]) => method === request.method && re.test(path)) || tokenBotId(auth) !== BOT_ID) {
      return new Response('{"message": "not allowed"}', {status: 403, headers: {'Content-Type': 'application/json'}});
    }
    const headers = {Authorization: auth, 'User-Agent': 'DiscordBot (https://pf-mercs-relay.workers.dev, 1.0)'};
    const withBody = request.method === 'POST' || request.method === 'PATCH';
    if (withBody) headers['Content-Type'] = 'application/json';
    const reply = await fetch('https://discord.com' + path, {
      method: request.method,
      headers,
      body: withBody ? await request.text() : undefined,
    });
    // Discord's rate-limit headers go back too: the board sends only as many edits as Discord has room for.
    const out = {'Content-Type': reply.headers.get('Content-Type') || 'application/json'};
    for (const h of RATE_HEADERS) if (reply.headers.has(h)) out[h] = reply.headers.get(h);
    if (request.method !== 'GET') {  // shows in `wrangler tail` (no token or message text, just the limits)
      console.log(`${request.method} ${reply.status} ` + RATE_HEADERS.slice(0, 5).map(h => `${h.slice(12)}=${reply.headers.get(h)}`).join(' '));
    }
    if (reply.status === 429) {  // Discord's reason and wait (retry_after), for the tail too
      const text = await reply.text();
      console.log(`429: ${text.slice(0, 300)}`);
      return new Response(text, {status: reply.status, headers: out});
    }
    return new Response(reply.body, {status: reply.status, headers: out});
  },
};
