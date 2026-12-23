# The PF Mercs boards on Cloudflare

Checks <https://xivpf.com/listings> every minute and keeps two boards up to date in Discord. It's free, and the
PC can be off.

- **#pf-mercs**: every NA and EU party paying gil for mercs, a card per fight, with a countdown under it.
- **#ultimate-prog**: every ultimate party with the phase it's on. Each fight has a table for 🇺🇸 NA and one for
  🇪🇺 EU under it. Fights go UCoB, TEA, Dancing Mad, any others, DSR, TOP, UwU, FRU. Under the board is a list, in
  the same order, of the parties with both their caster and phys ranged spots open.

Messages are edited in place. Nobody is ever pinged except the people named at the top of
[`src/bot.js`](src/bot.js) (`PING_USER_ID`, `ULT_FRIEND`), and never with @here, @everyone or a role.

## The switches

The row above the ultimate board: 🛑 stops the owner's pings, ⛔ the friend's, and a fight's number stops that
fight for whoever puts it on. The row is one message that stays for good, with everyone's reactions. The numbers
belong to `ULT_PING_FIGHTS`: don't reorder it, or people's reactions mean another fight. The 🛑 under the
#pf-mercs countdown stops the pings for big offers there.

## Is it running?

<https://pf-mercs.lack-age-im.workers.dev> shows when it last checked, how long that took and what failed. It shows
no names and no messages. `waitingFor` says why, when it isn't checking.

## Changing something

Settings and board logic are in `src/bot.js`; `src/index.js` runs it on Cloudflare. From the repo root:

```powershell
node PfMercBot/worker/tests/board_test.js
```
```powershell
npx wrangler deploy --config PfMercBot/worker/wrangler.jsonc
```

The other tests in `tests/` run the same way. `tests/ult_sizes.js page.html -p` prints the ultimate board made from a
saved xivpf page. To stop the bot, set `RUN` to `"0"` in `wrangler.jsonc` and deploy; its messages stay as they are.

## The two secrets

The #pf-mercs webhook address (`WEBHOOK_URL`) and the bot's token (`DISCORD_BOT_TOKEN`) are Cloudflare secrets, not in
any file here. To replace them, run `node PfMercBot/worker/tools/secrets.js` and open <http://localhost:8791>.

## How it runs

One Durable Object books its own next check a minute after each one starts, and keeps what the boards need to
remember: message ids, who was seen, who was pinged, the switches. A cron trigger every 5 minutes starts it again
if a check was ever missed. The free plan allows 50 web requests a check (the most in the tests is 37) and 100,000
storage writes a day (a quiet check makes 5).

Discord takes 5 edits per 5 seconds in a channel. The rest wait for room in the same check, and anything it still
turns away goes first in the next one.

The boards ran on Google before ([`../apps-script`](../apps-script/README.md), with [`../relay`](../relay) passing its
bot requests on). That version is kept but switched off: running both would have them delete each other's messages.
