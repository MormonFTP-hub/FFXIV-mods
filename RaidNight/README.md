# Raid Night

A raid sign-up site for friends: https://raid-night.lack-age-im.workers.dev

Someone starts a group and shares its link. Anyone with the link adds themselves (no account), drags across the hours they could raid, and the page shows the time everyone is converging on. Lock a time in and it becomes a raid night people answer with one tap.

## What it does
- **Ideas**: the site is for short-term plans ("I feel like running X this week"), not a standing schedule. "Pitch an idea" opens a list of the things people commonly get together for (`CATALOG` in `site/js/data.js`: savage, ultimates, extremes and mount farms, 24-person content, dungeons and deep dungeons, field operations and farms, casual things), with search and a box for anything else. Pick one or several, then tap when you could go over the next seven days (morning / afternoon / evening / late; once for free, twice for "if needed"). Each idea becomes a card showing who is in and the time they share; "Count me in" asks a newcomer for their times the same way. A new group opens straight on this picker.
- **Together**: every person is a lane, the bars are the hours they are free, and the band marks the best stretch for the group's raid length. It says who is in, who is "only if needed", who can't, and whether the party has its tanks, healers and DPS (flex jobs count). Other good times are one click away. Filter by what people want to run.
- **My hours**: a week grid you paint by dragging. "Every week" is your usual schedule; "Just this week" is for a one-off. Next to it, everyone's hours as a heat map.
- **Time zones**: times show in Eastern until a visitor picks another zone at the top; then every time on the page shifts. Each person's usual hours are stored against their own clock, so daylight-time changes don't move them.
- **Raid nights**: RSVP (in / late / maybe / can't), countdown, party check, Google Calendar, .ics download, a calendar feed to subscribe to, Discord time stamps, and optional posting to a Discord channel through a webhook.
- **Roster**: jobs (first pick is the main), each person's local time, attendance, days away, optional character from the Lodestone.
- **Board**: fights with status, prog point, best pull and pull count; who is up for what; links and goals.
- **Themes**: ten looks, picked per visitor (the admin sets the group's default): Eorzea, Limbus, Midgar, Moonlight, Valley, Da'at, The Unknown, Girly Pop, Memento, Pride (with a choice of flag).
- **3D figure**: each theme's avatar on a small stage at the top, exported from PMP Viewer (see below); the admin can pick another. Link your character and it stands there instead, on a card styled for the theme.

## Layout
- `site/`: the page. Plain HTML, CSS and JavaScript modules, no build step. `js/app.js` starts it, `js/sched.js` holds the scheduling maths, `js/tz.js` the time zone arithmetic, `css/themes.css` the ten themes.
- `src/worker.js`: the API (groups, members, raid nights, RSVPs, calendar feed, Discord post, character lookups).
- `wrangler.jsonc`: Cloudflare settings. Data lives in a D1 database, `raid-night`; the Worker creates its tables on first use.
- `site/models/`: the figures (`.glb`), their posters and `manifest.json`.
- `tools/export_glb.py`: exports a character from PMP Viewer to `.glb`. `tools/publish.ps1`: deploys.

## Run it locally
In Claude's browser pane, start the `raid-night` entry of `.claude/launch.json`. By hand, from the repo root:

```powershell
npx wrangler@4.156.0 dev --config RaidNight/wrangler.jsonc --port 8831
```

It uses a local database under `RaidNight/.wrangler`, separate from the live one.

## Publish

```powershell
powershell -ExecutionPolicy Bypass -File RaidNight/tools/publish.ps1
```

## Optional: FF Logs and Tomestone
The Lodestone lookup (name, world, picture, job levels) needs nothing. Without the keys below, a person who ticks FF Logs or Tomestone in their profile gets a link to their page on that site. With them, their card shows the numbers.

- **FF Logs**: make a client at https://www.fflogs.com/api/clients, then from the repo root:
  ```powershell
  npx wrangler@4.156.0 secret put FFLOGS_CLIENT_ID --config RaidNight/wrangler.jsonc
  ```
  ```powershell
  npx wrangler@4.156.0 secret put FFLOGS_CLIENT_SECRET --config RaidNight/wrangler.jsonc
  ```
  Cards then show best and median parse averages for the newest raid zone, and a percentile per fight.
- **Tomestone**: make an API token in your tomestone.gg account settings, then:
  ```powershell
  npx wrangler@4.156.0 secret put TOMESTONE_TOKEN --config RaidNight/wrangler.jsonc
  ```
  Tomestone publishes its endpoints but not the shape of the answers, so `tomestone()` in `src/worker.js` reads them loosely (cleared fights and the current prog point). It has not been run against a real token yet; expect to adjust the field names once one is set.

Each person decides in their own profile whether their logs show.

## Who can do what
- The group's link is the invitation: anyone who has it can read the group and add themselves.
- The creator's browser keeps an **admin key** (Settings, "Copy admin link" moves it to another device). The admin changes settings, removes people, and can answer for someone.
- Each person's browser keeps a **token** for their own entry. "That's me" on another device hands it over; an optional PIN guards that.
- Keys travel after the `#` in a link, so they never reach a server log.

This is meant for friends. It is not an account system: someone who has the group link and no PIN in their way can claim a name.

## Figures
`tools/export_glb.py` drives PMP Viewer's own code to resolve a mod pack (or a plain game character) and writes a `.glb` with the skeleton and the game's idle animation, always with "my collection" off. Add an entry to `site/models/manifest.json` and the figure appears in Settings and in profiles. Each theme has a default figure (`fig` in `site/js/data.js`); a theme whose figure is missing shows a crystal instead.

Every theme has an avatar: Eorzea a Warrior of Light, Limbus Gregor, Midgar Cloud, Memento the Lich King, Moonlight a sailor uniform (`sailor`), and Valley, Da'at, The Unknown, Girly Pop and Pride a game character in a fitting in-game outfit (`farmer`, `nahobino`, `wanderer`, `popstar`, `pride`). `sinner`, `reaper` and `aerith` are extra figures an admin can pick. Gregor and the Lich King come from mods whose readmes say personal use only; the owner chose to show them on this site on 2026-11-28. The Sailor Moon figure is not on the site, at the owner's request the same day: it is kept in `tools/work/held` and `export_glb.py --all` skips it. To take another figure down, delete its `.glb` and `.webp` from `site/models`, remove its entry from `manifest.json`, point its theme's `fig` in `site/js/data.js` at another figure, and publish.

**Your own character on the stage.** A person who links their character in their profile sees it at the top of the page instead of the theme's avatar. FF Logs, Tomestone and the Lodestone give a picture of a character, never a 3D model, so there are two stages:

1. Straight away: their Lodestone picture on a standing card that takes the theme's frame, lettering and emblem (`em`, `shape`, `card` in `site/js/data.js`), with the theme's avatar at the corner of the name plate. The picture reaches the 3D view through `/api/portrait`, which passes Lodestone pictures only.
2. Once built on the owner's PC: a real 3D model of the character with the idle animation. Run

   ```powershell
   powershell -ExecutionPolicy Bypass -File RaidNight/tools/characters.ps1 https://raid-night.lack-age-im.workers.dev/g/<group id>
   ```

   It reads the group's linked characters, builds each one with `tools/characters.py` into `site/models/chars/<Lodestone id>.glb` (listed in `chars/index.json`) and publishes. It remembers the group links, so later runs need no arguments, and it skips characters whose gear has not changed. About 20-45 seconds for a new character.

What a Lodestone-only build gets right: race, clan, gender; the head, body, hands, legs and feet pieces the character is wearing, glamours included; the dyes on them (`tools/dyes.py` and the `tools/dyetool` helper, which runs Penumbra's own dye code); hair colour and a hidden headpiece, both read from the character's Lodestone picture and applied only when the reading is clear (`tools/fit.py`). What it does not get: hairstyle, face, skin and eye colour, face paint, weapons. The picture is too small to read those reliably (measured on the owner's own designs: skin colour right 3 times in 9, and hairstyle matching never sure enough on real pictures), so race defaults are used. `tools/work/fit/sheet.png` shows seven real characters next to their builds.

For the exact look there are two ways, and both end in the "Exact look" box of the person's profile (the admin can fill it in for them): the person copies their own design in Glamourer, or the admin copies it from Glamourer's Actors tab while standing next to them in game. A design carries race, face, hair, colours, height, gear and dyes, and the build uses all of it.

If `tools/work` was cleared, rebuild the dye helper once: `dotnet build -c Release -o ../work/dyetool` in `tools/dyetool`.

A button on the stage switches between "my character" and the theme's avatar.

## Notes
- Fan-made; not affiliated with Square Enix. The themes are original styling that nods to a mood; they use no artwork or logos from those games and shows.
- three.js 0.170 is vendored in `site/vendor` (MIT). Fonts come from Google Fonts.
