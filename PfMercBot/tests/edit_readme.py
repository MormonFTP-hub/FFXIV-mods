p = 'E:/FFXIV-mods/PfMercBot/apps-script/README.md'
s = open(p, encoding='utf-8', newline='').read()


def rep(a, b, count=1):
    global s
    assert s.count(a) == count, (a, s.count(a))
    s = s.replace(a, b)


rep("""`Code.gs` keeps **one live message** in a Discord channel that lists every NA Party Finder party
paying gil for mercs.""", """`Code.gs` keeps **one live message** in a Discord channel that lists every NA and EU Party Finder
party paying gil for mercs. With the bot (below) it also keeps a second board in another channel:
**every ultimate party on NA and EU with the phase it's on** (see "The ultimate prog board").""")
rep("""- **Title card** (with the gil coin): how many parties are paying, the best offer, and a count
  per data center.""", """- **Title card** (with the gil coin): how many parties are paying, the best offer, and a count
  per data center, one line for NA and one for EU.""")
rep("""  - pay, fill (e.g. 6/8), data center, the leader's prog""", """  - pay, fill (e.g. 6/8), data center with its region's flag, the leader's prog""")
rep("""| `DATA_CENTRES` | Delete any NA data centers you don't care about. |""",
    """| `DATA_CENTRES` | The data centers to watch: NA (Aether, Crystal, Dynamis, Primal) and EU (Chaos, Light). Delete any you don't care about. Both boards use it. |""")
rep("""| `DISCORD_BOT_TOKEN` | Optional. Lets the board move back to the bottom when people type in the channel, and gives you the 🛑 on/off switch (see below). |""",
    """| `DISCORD_BOT_TOKEN` | Optional. Lets the board move back to the bottom when people type in the channel, and gives you the 🛑 on/off switch (see below). |
| `ULT_CHANNEL_ID` | Optional, needs the bot. The channel for the ultimate prog board (right-click the channel > Copy Channel ID). `''` turns it off. |""")
rep("""**The relay:** Discord turns bot requests from Google's servers away ("internal network error",
code 40333), so the script sends them through a tiny Cloudflare Worker, `../relay/worker.js`
(`BOT_API` in `Code.gs`). It only passes the PF Mercs bot's own requests, and only for reading
#pf-mercs and the 🛑 switch. To redeploy it from the repo root:
`npx wrangler deploy --config PfMercBot/relay/wrangler.jsonc`. If you use a different bot or
channel, change `BOT_ID` and `CHANNEL` at the top of `worker.js` first.""", """**The relay:** Discord turns bot requests from Google's servers away ("internal network error",
code 40333), so the script sends them through a tiny Cloudflare Worker, `../relay/worker.js`
(`BOT_API` in `Code.gs`). It only passes the PF Mercs bot's own requests: reading #pf-mercs and the
🛑 switch, and reading and posting the ultimate board in its channel. To redeploy it from the repo root:
`npx wrangler deploy --config PfMercBot/relay/wrangler.jsonc`. If you use a different bot or
channels, change `BOT_ID`, `CHANNEL` and `ULT_CHANNEL` at the top of `worker.js` first.""")
rep("""### Turning on FFLogs prog""", """### The ultimate prog board

A second board, in its own channel (`ULT_CHANNEL_ID`), lists **every** ultimate party on
`DATA_CENTRES` (paying or not), one card per ultimate and region (🇺🇸 NA, 🇪🇺 EU), with Dragonsong's
Reprise and The Omega Protocol last. Each party shows:

- **where they are**, read from the listing's text: "P3 · Blackfire", "P6 · Wyrmsbreath 2", or a
  range when they say where they're going: "P3 · Apocalypse → P4 · Darklit Dragonsong",
  "P4 · Crystallize Time → clear". It knows each ultimate's phases and the usual names for their
  mechanics (UR, CT, LR, wb2, supp, nisi, panto, synergy, ...). Listings that don't name a phase show
  🏁 Clear party (C41, "into kill"), 🔁 Reclears / totems, 📋 Static recruiting, or ❔ Phase not given;
- the fill and open roles, the data center, 💰 the pay if they're paying mercs, and 🆕 for the first
  10 minutes;
- the listing text, the `/tell`, Tomestone and FFLogs links, and when it was first listed.

Parties go earliest phase first. The bot posts it (a webhook belongs to one channel), edits only the
messages that changed, and posts it all again under anything people type in that channel. Your 🛑 in
#pf-mercs pauses this board too.

To set it up:

1. Make the channel, and give the PF Mercs bot **View Channel**, **Send Messages**, **Embed Links** and
   **Read Message History** there (channel settings > Permissions > add the bot's role).
2. Copy the channel id into `ULT_CHANNEL_ID` near the top of `Code.gs`, and into `ULT_CHANNEL` at the
   top of `../relay/worker.js`, then redeploy the relay (above) and save the script.
3. Run `testDiscordBot`: it should say it can read the ultimate board's channel. `showUltimatesNow`
   logs every ultimate listing with the phase the board reads from it.

### Turning on FFLogs prog""")
rep("""- `testDiscordBot` checks the bot token, and whether the bot can read the channel.""",
    """- `testDiscordBot` checks the bot token, and whether the bot can read the channels.
- `showUltimatesNow` logs every ultimate listing with the phase the ultimate board reads from it.""")
open(p, 'w', encoding='utf-8', newline='').write(s)
print('ok')
