# PF Merc Board on Google's servers (the old version)

**Switched off on 23 December 2026: the boards run on Cloudflare now, see [`../worker`](../worker/README.md).** Don't run
`setup` here while that one runs: the two would delete each other's messages.

`Code.gs` keeps **one live message** in a Discord channel that lists every NA and EU Party Finder
party paying gil for mercs. With the bot (below) it also keeps a second board in another channel:
**every ultimate party on NA and EU with the phase it's on** (see "The ultimate prog board").
It runs on Google's servers (Google Apps Script) every minute for free, with no credit card, so your
PC can be off. The merc board posts through a channel **webhook**. It never pings anyone except the
one person set in `PING_USER_ID` (see below).

What the board shows:

- **Title card** (with the gil coin): how many parties are paying, the best offer, and a count
  per data center, one line for NA and one for EU.
- **One card per fight**, biggest first, in its own colour with the duty's banner art. The fights
  in `PIN_TO_BOTTOM` always go last: Dragonsong's Reprise second to last, The Omega Protocol at the
  very bottom. Each party on a card shows:
  - pay, fill (e.g. 6/8), data center with its region's flag, the leader's prog ("📈 P5 · 18.97%" or "✅ Cleared ×3",
    only with `USE_FFLOGS` on), and 🆕 for the first 10 minutes;
  - the listing text, the open roles, and how long ago it was first spotted;
  - a copyable `/tell Name@World`, and the leader's **Tomestone** and **FFLogs** pages as big
    links on their own line. Those are plain links and use no FFLogs API points.
- **Under the board**, a one-line countdown to the next refresh ("Next refresh in 42 seconds") and
  the time of the last one.
- Parties leave the board once their listing is taken down or fills (see below). Both messages are
  edited in place, and edits never notify anyone.
- **Pings:** when a party on a `PING_FIGHTS` fight (DSR or TOP) offers more than
  `PING_OVER_MILLIONS` (5M), a short message under the board @-mentions `PING_USER_ID`, and only
  them. It shows the pay, fight, data center, fill, listing text and `/tell`. Each party is pinged
  once, and the message is deleted when the party leaves the board.

It catches the same listings as the PC bot (same rules as `../pf.py`).

## Setup (about 5 minutes)

1. **Make a webhook in Discord.** Hover the channel, click the gear (Edit Channel), then
   **Integrations > Webhooks > New Webhook > Copy Webhook URL**.
2. **Make the script.** Go to <https://script.google.com>, click **New project**, and name it.
3. **Paste the code.** Replace everything in `Code.gs` with all of [`Code.gs`](Code.gs) from this folder.
4. **Paste your webhook URL.** Near the top, double-click `PASTE_WEBHOOK_URL_HERE` to select it,
   paste the URL over it, then press **Ctrl+S**.
5. **Run `setup` once** and allow it on Google's permission screen. It needs exactly two permissions:
   "connect to an external service" (xivpf, Discord, XIVAPI, Lodestone) and "run when you are not
   present" (the every-minute check). Google calls it unverified only because it's your own script.

## Changing settings

Edit the lines at the top of `Code.gs` and save. The next check uses them.

| Setting | What it does |
|---|---|
| `MIN_PAY_MILLIONS` | Only list parties offering at least this much, e.g. `5` = 5M. `0` = every merc listing. |
| `DATA_CENTRES` | The data centers to watch: NA (Aether, Crystal, Dynamis, Primal) and EU (Chaos, Light). Delete any you don't care about. Both boards use it. |
| `PIN_TO_BOTTOM` | Fights that always go at the bottom of the board, in this order (the last is the very bottom). |
| `PING_USER_ID` | The Discord user to @-mention about big offers (in Discord: right-click your name > Copy User ID; needs Developer Mode on). `''` turns pings off. |
| `PING_FIGHTS` / `PING_OVER_MILLIONS` | Which fights ping, and the pay they have to beat (more than this many millions). |
| `DISCORD_BOT_TOKEN` | Optional. Lets the board move back to the bottom when people type in the channel, and gives you the 🛑 switch for your pings (see below). |
| `ULT_CHANNEL_ID` | Optional, needs the bot. The channel for the ultimate prog board (right-click the channel > Copy Channel ID). `''` turns it off. |
| `FFLOGS_CLIENT_ID` / `FFLOGS_CLIENT_SECRET` | Optional. With these and `USE_FFLOGS`, each leader gets their best pull on that fight, e.g. "📈 P5 · 23.44%" or "✅ Cleared ×3". |
| `USE_FFLOGS` | `false` (now) = no FFLogs lookups at all, so those keys' API points stay free for other things. `true` turns prog back on. |

### Keeping the board at the bottom, and the pings switch

When people chat in the channel, the board ends up above their messages. A webhook can only post,
not read the channel, so moving the board back down needs a small Discord bot. The same bot gives
you a switch for your pings. In #pf-mercs it only reads the channel and adds one reaction; it never posts there.

1. Open <https://discord.com/developers/applications>, click **New Application**, name it (e.g.
   "PF Mercs") and create it.
2. Open **Bot**, click **Reset Token** and copy the token. Paste it over `PASTE_BOT_TOKEN_HERE`
   near the top of `Code.gs`, then save.
3. Invite the bot to your server. Open **OAuth2 > URL Generator**, tick `bot`, then tick
   **View Channels**, **Read Message History** and **Add Reactions**. Open the link at the bottom,
   pick the server, and authorize it. It needs no other permissions, and no privileged intents.
4. Run `testDiscordBot` from the function dropdown. It should say the bot can read the channel.

From then on, a check that finds a message posted after the countdown deletes the board, pings and
countdown and posts them again below it. It also deletes any other message the webhook posted that's
out of date: old boards and countdowns, stray pings, and the one-per-party alerts from the first
version. Other people's messages are never touched.

**The relay:** Discord turns bot requests from Google's servers away ("internal network error",
code 40333), so the script sends them through a tiny Cloudflare Worker, `../relay/worker.js`
(`BOT_API` in `Code.gs`). It only passes the PF Mercs bot's own requests: reading #pf-mercs and the
🛑 switch, and reading and posting the ultimate board in its channel. To redeploy it from the repo root:
`npx wrangler deploy --config PfMercBot/relay/wrangler.jsonc`. If you use a different bot or
channels, change `BOT_ID`, `CHANNEL` and `ULT_CHANNEL` at the top of `worker.js` first.

**Pings switch:** the bot puts a 🛑 under the countdown. While *your* 🛑 (the `PING_USER_ID`
account) is on it, you get no pings and the countdown says "🔕 Pings off". Both boards keep updating.
Take your 🛑 off and pings come back for parties listed after that; big parties that came up while
pings were off don't ping late. If the countdown moves under the board while pings are off (someone
typed), the new countdown doesn't have your 🛑, so pings stay off and it says so: put your 🛑 on it
and take it off again to turn them back on. Anyone else's 🛑 does nothing.

Even without the bot, each check keeps the board, then the pings, then the countdown in that order,
and saves after every message it posts, so a check that fails halfway doesn't lose track of one. Moved pings show the mention but don't ping again. Each
move is a new message, so people with "All Messages" notifications for the channel get one when it
happens.

### The ultimate prog board

A second board, in its own channel (`ULT_CHANNEL_ID`), lists **every** ultimate party on
`DATA_CENTRES` (paying or not): for each ultimate a table for 🇺🇸 NA, and one for 🇪🇺 EU under it,
in the order UCoB, TEA, Dancing Mad, Dragonsong's Reprise, The Omega Protocol, then UwU and FRU at the
bottom, here and in the list under the board (`ULT_ORDER`, `PIN_TO_BOTTOM`, `ULT_LAST`). It's kept short: **one row a party**, in a code
block so the columns line up:

- **Prog** and **Point**: where they are, read from the listing's text ("P3  Blackfire",
  "P6  Wyrmsbreath 2", "P3-P4  Apocalypse -> Darklit Dragonsong", "P4  Crystallize Time -> clear"). It
  knows each ultimate's phases and the usual names for their mechanics (UR, CT, LR, wb2, supp, nisi,
  panto, synergy, ...). Listings that don't name a phase say Clear party (C41, "into kill"), Reclears /
  totems, Static recruiting, or Phase not given;
- **DC**, **Fill**, and **Open**: a letter per open slot (T tank, H healer, M melee, R phys ranged,
  C caster, D any DPS, * anyone);
- **Pay** (only when someone in that fight pays mercs) and **Leader**;
- **Description**: the listing's own text on one line, with 🆕 after it for the first 10 minutes. It's
  tidied up: the dividers people use (`|`, `||`, `//`) become a "·", and tags, symbols and drawn-out
  letters go. It's cut with a "…" to keep a row on one line on a computer (`ULT_ROW_WIDTH`,
  `ULT_DESC_WIDTH`).

No `/tell` or profile links here (the #pf-mercs board keeps those). Parties go earliest phase first. Every party is shown: a table too long for one message carries on in the next under its
column names. A party is its leader and fight, so a party xivpf has on two data centers at once, or
twice after a relist, is shown once (the copy seen last). The bot posts it (a webhook belongs to one
channel), edits only the messages that changed, and posts it all again under anything people type in
that channel.

**Caster + phys ranged pings (`ULT_PINGS`):** an ultimate party is 2 tanks, 2 healers, 2 melee,
1 phys ranged and 1 caster. The list and the pings are for parties with BOTH spots open: nobody in it
plays a caster or a phys ranged job yet, and two different open slots take them, one a caster and one a
phys ranged (slots open to any DPS count, but one slot can't be both).

Above the board is a row of switches (the bot's reactions on it): 🛑, ⛔, then a number per ultimate
(`ULT_PING_FIGHTS`). Your 🛑 (`PING_USER_ID`) stops your pings; the friend's ⛔ (`ULT_FRIEND`, their
Discord username: the bot finds their id in the server) stops theirs. A number stops that fight's pings
for whoever put it on, so each of you picks your own fights. Taking a reaction off undoes it. Anyone
else's reactions do nothing, and the friend never gets the #pf-mercs pings. The row is one message
that stays where it is for good: when the board moves (someone typed, it grew, Discord held an edit
back) only the board moves, so your reactions stay on the row. Under the board, a list says who gets
pinged for what (with a "⬆ switches" link up to the row), then per fight a table for 🇺🇸 NA and one for 🇪🇺 EU under it, with every party up now that has both open (in the
fights one of you hasn't stopped): prog phase ("P3", "P1-P2") and point in it ("Inception"), each in
its own column so they line up, data center, fill, leader, description. It's in code blocks so the columns line up, and takes as many messages as it needs (a fight's table
isn't split if it fits in one; a long one carries on under its column names). It is edited as parties
come, fill and go.

Every new party that makes the list pings: one message under it all @s everyone whose pings are on
for that fight (both of you on the same line), with the new parties in the same kind of table. There's
one at most: a newer party replaces it (the old one is deleted), and parties that come up together
share it. It's edited whenever what it shows changes (a party's fill or phase; a party that no longer
has both open, or leaves, comes off it), deleted when none are left or 15 minutes after it pinged
(`ULT_LINE_KEEP_MIN`; the parties stay on the list), and moves down (without pinging again) when the
board does. Each party pings once; parties already up when the pings start never do.

Each ultimate starts a message of its own, so a party coming or going only edits its own ultimate's
messages (Discord allows about 5 edits per 5 seconds). Board messages it no longer needs are deleted.
A board message someone deletes is posted again (with the ones after it) the next check. Only if
someone deletes the row itself is a new one posted (with the board under it again); the new row
doesn't have your reactions, so everything stays as it was, and for half an hour (`ULT_HINT_MIN`) the
list says to put one on and take it off again to undo it. A board message with the bot's reactions on it (left from
before) is posted again without them. Anything else the bot posted in the channel that isn't part of
the board now (old boards, old ping lines) is deleted; a delete Discord holds off for a second or two
is tried again in the same check, and anything still left goes the next check. This 🛑 and the #pf-mercs one are separate. `ULT_PINGS = false` turns these
pings off for good. The relay must allow the reactions and the member search (redeploy it after
changing `worker.js`).

To set it up:

1. Make the channel, and give the PF Mercs bot **View Channel**, **Send Messages**, **Embed Links**,
   **Add Reactions** and **Read Message History** there (channel settings > Permissions > add the bot's role).
2. Copy the channel id into `ULT_CHANNEL_ID` near the top of `Code.gs`, and into `ULT_CHANNEL` at the
   top of `../relay/worker.js`, then redeploy the relay (above) and save the script.
3. Run `testDiscordBot`: it should say it can read the ultimate board's channel. `showUltimatesNow`
   logs every ultimate listing with the phase the board reads from it.

### Turning on FFLogs prog

It's off right now (`USE_FFLOGS = false`), because the lookups use up the FFLogs API key's points.
To turn it on:

1. Sign in at <https://www.fflogs.com> (a free account works) and open <https://www.fflogs.com/api/clients/>.
2. Click **Create Client**. Use any name (e.g. "PF Merc Board") and `https://localhost` as the
   redirect URL, and leave "public client" unticked.
3. Copy the **Client ID** over `PASTE_FFLOGS_CLIENT_ID` and the **Client Secret** over
   `PASTE_FFLOGS_CLIENT_SECRET` near the top of `Code.gs`, set `USE_FFLOGS` to `true`, then save.
   The next check uses them.

How prog is worked out, to match Tomestone:

- It reads the leader's 75 most recent public FFLogs reports (3 pages of 25).
- A report holds every pull its logger saw, including other parties' pulls from the same session.
  Only pulls the leader was actually in count.
- "✅ Cleared" means they have a ranked kill, or a kill in one of those pulls. Otherwise it shows
  their furthest pull: the latest phase reached, then the least boss HP left in it.
- Leaders who don't log, or whose logs are private, show "📈 no logs". FFLogs doesn't track some
  fights (or "no duty" listings), and those show nothing.

Prog is looked up for two new leaders per check, best offers first, and cached for 6 hours. FFLogs'
free API allows 3600 points an hour, and a leader costs about 50–150. If it runs out, the board keeps
the prog it has and tries again 10 minutes later.

From the toolbar's function dropdown:
- `stop` turns the checks off (run `setup` to turn them back on).
- `showMercsNow` logs what counts as a merc listing right now, and what got skipped and why.
- `diagnoseProg` logs the board's ultimate leaders with their prog and pulls per phase, to compare
  with Tomestone.
- `testDiscordBot` checks the bot token, and whether the bot can read the channels.
- `showUltimatesNow` logs every ultimate listing with the phase the ultimate board reads from it.

## How it works, and its limits

- The listings come from xivpf.com, which only sees a data center's Party Finder once someone running
  the Remote Party Finder Dalamud plugin opens it there. Listings can show up a few minutes late or
  get missed.
- **Taken-down parties:** xivpf keeps showing a listing until its timer runs out, even after it
  fills or is taken down. Each time someone with the plugin opens the Party Finder, every listing
  still up gets re-seen. So a listing that hasn't been re-seen for 6 minutes, while the rest of its
  data center and category has, is treated as gone and leaves the board. A relisted party keeps its
  spot.
- Discord can't load images from XIVAPI, so the banners and the gil coin are uploaded with the board.
  Discord only shows previews for pictures uploaded with a message or edit, so:
  - the cards (and their pictures) are re-sent only when the board actually changes;
  - the every-minute countdown edit only touches the message text;
  - an edit keeps the pictures the message already has and uploads only new ones (if Discord drops
    a kept one, the edit is sent again with everything uploaded).
  Pictures are cached on Google's side for 6 hours.
- **Tomestone:** the script can't read prog off tomestone.gg. Tomestone shows scripts an "are you
  a human" check, and the script doesn't get around that. Instead each leader gets a link to their
  Tomestone page (looked up on the official Lodestone, a few new leaders per check) and an FFLogs
  link. The prog numbers themselves come from FFLogs' official API (see above).
- Discord sits behind Cloudflare, which now and then briefly blocks Google's shared servers
  ("error 1015"). When that happens the board skips that minute and updates on the next one. The
  ultimate board goes first and through the relay, so it still updates when the #pf-mercs webhook is
  blocked.
- Google gives free accounts 90 minutes of script runtime a day, and a trigger can't run more often
  than once a minute. The script keeps itself to 80 minutes a day, spread evenly: when checks run
  long (both boards, or a slow day on Google's side), it spaces them out, and the countdown shows
  when the next check will really run. A check's time counts from when Google fired the trigger,
  the same as the Executions page shows, and a check that took longer than 8 seconds logs one line
  there saying where the time went.
- While the budget is spacing checks out (most of the day), the every-minute trigger is swapped for
  a one-off trigger that each check books for when the next one may run, plus one every 15 minutes
  in case a booked one never fires. A minute the budget turns away still costs Google's start-up
  time, so this gets more checks out of the same 80 minutes. With a minute of budget to spare (a
  new day starts at midnight UTC) it goes back to every minute. Set `BOOK_CHECKS` to false to keep
  the plain every-minute trigger. You'll see these triggers on the Triggers page; `stop` removes
  them all and `setup` starts over.
- The ultimate board hardly waits out Discord's rate limits. Discord takes 5 edits per 5 seconds in
  a channel, so edits go out in rounds as big as Discord says it has room for. What's left goes at the
  end of the same check if there's room again within 2.5 seconds (`ULT_EDIT_WAIT_MS`), and the rest is
  edited next check, first in line. Discord also takes only a few edits at a time to messages over
  an hour old; a message it turns away for that is posted again instead (with the ones after it).
- Anyone with the webhook URL can post in that channel, and anyone with the bot token can read your
  server's channels the bot can see. Don't share the script with either pasted in.
