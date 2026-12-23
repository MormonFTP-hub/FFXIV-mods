# Story Watch

Watch the whole story of a game series without playing it, alone or in step with friends.
Live at https://mgs-watch.lack-age-im.workers.dev

Videos play from YouTube through its own player; nothing is downloaded or re-hosted. The artwork is
drawn by our own code. Story Watch is a fan-made guide and is not connected to any game's maker.

## Run and publish

| What | How |
|---|---|
| Watch on this PC, no room | `Watch Metal Gear Solid.bat` |
| Develop, with rooms | `npx wrangler@4.156.0 dev --config MetalGearSolid/wrangler.jsonc --port 8643` from the repo root |
| Test | `node --test tests/*.test.mjs` |
| Publish | `powershell -ExecutionPolicy Bypass -File MetalGearSolid/publish.ps1` (builds, tests, uploads, checks) |
| Are all videos still up? | `node tools/check_videos.mjs` |
| Redraw icons and share picture | `node tools/make_images.mjs` |

There is nothing to install and no build step for the page.

## How it fits together

```
site/                 what the browser gets
  index.html          the frame: header, watch page, dialogs
  style.css           one house style; each series sets its own colours and title width
  js/core.js          the catalogue, what this device remembers, what is open
  js/sync.js          the YouTube player and staying in step with the room
  js/ui.js            Browse, Series, Watch, search
  js/art.js           the artwork
  js/time.js          pure time arithmetic, shared with the server and the tests
  data.js             built, do not edit
  _headers            security headers
src/
  rules.js            what a room accepts (no Cloudflare in it, so it can be tested)
  worker.js           the room itself, a Durable Object
  videos.gen.js       built, do not edit
tools/
  mgs.js, catalog.js  the series and their entries: edit these to add something
  videos.json         per video: length, chapter marks, gameplay stretches
  chapters/, play/    where the chapters and gameplay stretches come from
```

## Addresses

`#/jak` is a series, `#/jak/jak2/full` a video, `#/jak/jak2/full@754` a moment in it.
`?room=name` puts you in a room of your own; without it you are in the main room.

## Rules that must hold

1. Only a deliberate action on the page may move the group. What a player reports about itself may start or
   stop the group, never move it. (`tests/rules.test.mjs`)
2. Chapter names give nothing away. An uploader's own names stay hidden until asked for.
3. Chapter times are read off timed frames, never from memory of the story.
4. Story is never sped up on purpose: when unsure whether something is gameplay, leave it at normal speed.
5. When the sync rules change, raise `PAGE` in `core.js` and `LATEST_PAGE` in `rules.js` together, so open pages
   ask to be reloaded.
