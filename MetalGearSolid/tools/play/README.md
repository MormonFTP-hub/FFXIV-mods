# Gameplay maps ("Fast gameplay")

A map says which stretches of a video are gameplay, so the page can play them at 2x and keep story
(cutscenes, conversations, dialogue boxes) at normal speed. Each `<videoId>.json` here is one map:

    {"segments": [[start, end], ...], "method": "...", "markedWrong": "...", "missed": "...", "share": "..."}

Times are seconds. Stretches are sorted, do not overlap, sit inside the video and are at least 6 s long.
Nothing here is wired into the site yet: `data.js` still holds the old maps.

## The method in plain words

1. **Look at the thumbnails.** YouTube's preview pictures ("storyboards") give one 160x90 picture every
   10 s for the whole video. `sheet.js` lays them out in numbered sheets.
2. **Label by eye.** A person (here: Claude, looking at the sheets) writes `labels/<id>.txt`: lines like
   `G 27-29` (gameplay), `S 0-26` (story), `? 30` (can't tell). Frame k is the thumbnail at k*10 s.
   Labels come from four kinds of sheets: a sparse sheet over the whole video, stretches in time order,
   "candidates" (unlabelled frames the classifier thinks may be gameplay, `cand.js`), and the sheets of
   frames a map marks or leaves out (`sheet.js marked|unmarked ... fresh` shows only unlabelled ones).
3. **Classifier per video** (`classify.js`). For every frame it measures outline pixels and colour on a
   grid, bright text strokes (subtitles, dialogue boxes, HUD digits), thin busy rows (lines of text),
   letterbox bars, darkness, change from the neighbouring frames; learns from the labels where that game's
   HUDs sit (several, e.g. stage HUD, boss bar, vehicle) and where its story screens and subtitle lines sit;
   adds the same numbers for the frames around each frame; asks the 9 most similar labelled frames; and
   fits a logistic regression. It reports a cross-validation (whole 400-s blocks of labelled frames left out)
   so the error on frames it has never seen is known before the map is used.
4. **Map.** Scores are smoothed over neighbouring frames. Hand labels override the score. A stretch needs
   two gameplay frames in a row (10 s apart), may cross one doubtful frame only when gameplay follows,
   starts 3 s after its first gameplay thumbnail and stops at its last one, so the start of a cutscene is
   not sped up.
5. **Check.** For every delivered map a "marked" sheet (only marked frames, mostly ones nobody labelled)
   and an "unmarked" or audit sheet were looked at and the mistakes counted; mistakes became labels and
   the map was rebuilt.

Where an old map (made by `tools/detect_gameplay.js`) was clean and found gameplay the new one missed,
the two were joined (`union.js`, old maps kept in `old/`).

## Re-run it for one video

    set W=<a work folder, e.g. E:\FFXIV-mods\MetalGearSolid\work\play>
    node fetch.js %W% fzGn-OEW2oM                      (thumbnails; storyboard specs are in all_meta.json)
    node classify.js %W% fzGn-OEW2oM --errors          (reads labels/ and config.json, writes %W%\out\<id>.json)
    node sheet.js %W% fzGn-OEW2oM marked %W%\out\fzGn-OEW2oM.json 156 - fresh   (look at it, label mistakes)
    node sheet.js %W% fzGn-OEW2oM unmarked %W%\out\fzGn-OEW2oM.json 156 - fresh (missed gameplay?)
    node cand.js %W% fzGn-OEW2oM 0.3                    (sheet of unlabelled likely-gameplay frames + their numbers)
    node shown.js / addsheet.js                          (turn a looked-at sheet into label lines)
    node score.js fzGn-OEW2oM %W%\out\fzGn-OEW2oM.json  (agreement with the labels)
    node finish.js %W% fzGn-OEW2oM "<marked wrong>" "<missed>"   (writes tools/play/<id>.json)

For the four joined maps: `node union.js %W%\out\<id>.json %W%\out\<id>_new.json old\<id>.json` before
`finish.js`. Per-video options are in `config.json` (stricter `threshold` where the classifier alone was
unreliable). Other tools: `sheet.js timeline|audit|hours`, `zoom.js` (big view of a few frames),
`diffmaps.js` (frames one map marks and another does not), `unlabelled.js`, `sparse.js`, `overview.js`
(a few frames of many videos on one sheet), `intersect.js` (keep only time both maps mark).

## What did not work, and why

- **Captions.** The watch page still lists an English auto-generated track for most videos, but the
  timedtext URL now carries `exp=xpe` and answers 200 with an empty body (also with `fmt=json3`, also
  from a freshly fetched page): YouTube wants a proof-of-origin token that a plain request cannot give.
  The transcript panel's `get_transcript` call answers FAILED_PRECONDITION. Other routes (other player
  clients) were not tried. Jak 1 and Sonic Adventure 1 have no caption track at all.
- **HUD only (the old method).** Misses play where the game hides its HUD (Jak 1 had 22% of its
  gameplay found, now 95%) and marks talk where the HUD stays up.
- **Classifier alone on story-heavy cuts.** On the movie cuts and RPG story cuts it marks 25-75% story in
  cross-validation, because gameplay is rare there and looks like the story around it. So on those
  videos every marked frame was looked at by eye; the classifier only proposes candidates. The result
  is safe but finds only part of the gameplay.
- **Thumbnails are 10 s apart and 160x90.** Anything shorter than about 20 s cannot be mapped safely,
  and walking in FFX, FFX-2 and FF7 cannot be told from in-engine scenes at that size: only battles are
  mapped there. Level-3 thumbnails (320x180) exist for some videos but were not needed for the ones done.
- **A trap:** retraining after adding labels can mark new, never-seen frames (Chrono Cross: a second
  fresh sheet after retraining showed 13 dialogue frames). On story-heavy cuts the fix was a strict
  `threshold` (0.95-0.97 in config.json) so that only hand-labelled battles are marked.
- **Not mapped:** FF X-2 `aPHs7kduaIQ` (dark thumbnails, cross-validation 76% wrong, few clear battles),
  FF7 longer cut `YQrf5ilUj4w` (no battle seen on a 156-frame overview; field walking only), the ZOE2
  movie cut `ZYbHd4f7iLM` (sheet of every 5th frame: cutscenes and cockpit talk, no plain fighting worth
  mapping), Metal Gear Rising `yy37T18jceE` (every stretch of play in the cut has a codec window and
  subtitles on screen, so it is all story by the rule).
- **Round 2 (2 Dec).** The six remaining KefkaProduction cuts were done with the same candidate method,
  checking every marked frame enlarged (`zoom.js <dir> <id> marked:<map.json> 2 8 2 fresh`): Ground Zeroes
  22%, Peace Walker 3%, The Phantom Pain 2.5%, Portable Ops 2%, MGS4 1%; Rising none. MGS1 playthrough,
  Chrono Trigger, FF6 and Diablo III were re-sampled and tightened (codec and torture scenes, dialogue
  boxes, town interiors with people, speech bubbles labelled as story; CT and FF6 thresholds raised to
  0.9). Diablo III was then cut down to the hand-edited shipped map (`intersect.js`, shipped copy in
  `old/jxS82uE-t8Q_shipped.json`) so the hand cuts at 48:30 and 63:00 stay.
- **Section (c) checked, nothing to map** (`overview.js`, 24 frames per video, 12 for FF14): the
  cutscene compilations of ZOE1, Sonic Adventure 1 and 2, Jak 1, Daxter, Jak II, Jak 3, Jak X, The Lost
  Frontier, Diablo 1, II, III, IV and its two expansions, StarCraft II (all four), the twelve FF14 videos,
  Crisis Core, Dirge of Cerberus, FF7 Remake, INTERmission, Rebirth, Eternal Calm and Chrono Trigger "told
  in 2 hours" (narrated throughout). The SA2 compilation includes stage play, but always with subtitles on
  screen (story by the rule). StarCraft and Brood War `1O3q2Q_xZj4` and Nova Covert Ops `dFDB3uSDUDw` show
  RTS missions, but as in-mission conversations with talking portraits.
