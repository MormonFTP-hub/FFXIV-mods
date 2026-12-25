# Wipe Tally

A Dalamud plugin for FFXIV. After a wipe it asks who was at fault and keeps count.

- **After a wipe** a small box comes up with everyone in the party. Tick one or more names and press Save, or
  press Nobody. "Not a wipe" takes it off the count.
- **The deaths of the pull** are listed in that box, first one first, so you can judge: what hit and for how
  much, the HP that person had left, the debuffs on them, and the mitigation they had when the hit was decided
  (plus Reprisal, Addle or Feint on the enemy). Hover a death for other hits just before and other effects.
- **Who it most likely was** stands at the top of the box: what set the wipe off, up to three names with a percentage,
  and the reasons (hover). Click a name to tick it. It is a guess, and nobody is ever ticked for you. See below.
- **When someone dies** the box comes up for the running pull, so you can mark it there and then. Whoever you
  tick gets a mistake, also when the pull is no wipe; if the pull does end in a wipe, the ticks go to that wipe.
- **Right-click the small counter** (or type `/wipetally who`) to open the box yourself: for the pull that is
  running or just ended, else for the last wipe.
- **A small counter on screen** shows the number of wipes and who has how many. Drag it where you want it, then
  type `/wipetally lock`.
- **`/wipetally`** (or `/wipes`) opens the window: the tallies for this session, this duty or all time, the history
  of every wipe (where you can change a pick or remove a wipe), and the settings.

Other commands: `/wipetally add` (log a wipe now and ask who), `undo` (take the last wipe back), `new` (start a
new session), `move`, `lock`, `hide`, `show`.

## How it works out who it was

The plugin writes down the whole pull: every enemy attack and who it reached, where everyone stood, debuffs, head markers,
tethers, mitigation, adds, deaths and raises. After a wipe it looks for what set it off, and then for **whose doing that was,
which is often not the person who died**:

- **Who stood in the wrong place.** From every pull that goes well it learns where people stand for each mechanic: by job, by
  role, by head marker or by debuff, whichever fits best. When the whole group goes the other way round, it turns or mirrors
  the picture, so the one person who went to the usual side is the odd one out. Where somebody always stands somewhere else
  and it works, that is their place.
- **Whose job it was.** A tank tether on a DPS counts against the tank without one. A numbered Limit Cut hit that catches others
  counts mostly against the number it was for. A stack or tower that is one short counts against whoever was free and nearest, or
  was one too many in the other one. Of two people who run into each other, the one who moved. Of two people tied to each other
  who stood too close or too far apart, the one who was further from where that tie belongs. Somebody who took a tether off the
  person whose turn it was. In waves that everybody takes once: whoever had not walked out after theirs, or never walked in.
- **What the wipe says about the mechanic before it.** An empty tower, a doll that was killed, a shield that was not broken, a
  wrong debuff at the check: the strategies say what it means and who normally sees to it.
- **Mitigation that was due.** What your group presses for that hit in good pulls, or else what the published mitigation plan
  asks for. It names who had it ready and did not press it, and whether the victim would have lived.
- The plain cases: hit by something to avoid, spreads overlapping, a tank hit without mitigation, no tank swap, low HP, a debuff
  not cleansed, a vulnerability from an earlier mistake, the wall, an add left alive, the time limit.

Deaths that only followed from an earlier one count for that earlier one, and running into the wall to start over is left
out. The box also shows in a few words how the mechanic is usually done.

What it starts with, before it has seen a pull of yours (see `WipeTally/Data/NOTICE.txt` for the sources):

- `strategies.json`: strategies, and mitigation plans where one was published, for 33 duties: all seven ultimates, the eight
  Dawntrail extremes, M1S to M12S, the Cloud of Darkness (Chaotic), three Unreals, Quantum and the Merchant's Tale criterion.
  Your own group's way goes first where it differs. `tools/strategies/verify.py` holds the rules against real pulls.
- `mistakes.json`: which attacks are mistakes in 246 duties, from cactbot.
- `attacks.json`: what about 13,000 attacks are for, from the boss modules of BossMod Reborn. Less certain than the others.
- `fights.json`: how attacks went in about 700 real pulls, and where each job stood. No names.

When the record itself shows who it was, nobody else comes close and the pull ended right there, the box says **Almost
certain** instead of calling it a guess.

**How good is it?** It cannot be right every time: what somebody said in voice, or which of two people should have moved, is
not in the record. Wipes were written out as plain evidence without names (`replay evidence`) and judged by separate AI
reviewers who did not see the plugin's answer. A part of them was kept apart and only opened after the rules were done:

| wipes kept apart | wipes | right first | in the first two | in the first three |
|---|---|---|---|---|
| own logs (TEA, FRU, UWU, TOP), two reviewers each | 42 | 83% | 93% | 95% |
| the same with version 0.4 / 0.3 | 42 | 71% / 62% | 83% / 81% | 86% / 83% |
| other groups' logs (UCoB, UWU, DSR, TOP, FRU, savage) | 59 | 69% | 81% | 86% |
| version 0.6, new wipes (TOP, DSR, FRU; 8 own, 34 from other groups) | 42 | 76% | 83% | |

The own wipes were looked at a second time after a few late changes; the first time it was 81%, 90% and 93%. "Almost certain" is
said for about one wipe in eight. On wipes it had not seen it was right 18 of 20 times. The reviewers are a yardstick, not the
truth: they do not always agree with each other or with the person who owned up.

Version 0.6 has strict rules for things every strategy does the same way: who is due by number in Program Loop and Pantokrator,
which four take which Forsaken tower, how far apart the meteors in Sanctity of the Ward must fall. On the 34 new wipes from other
groups that was worth one wipe more than 0.5.1 (74% against 71%): right when they apply, but each is one mechanic. By fight: TOP
92%, DSR 71%, FRU 50%.

Dancing Mad is the weakest. From 18 pulls of another group, without tethers and markers in the data, the right person came first
in 47% and among the first two in 67%. Then there are 13 wipes from raid-replay's test files, where a person wrote down the cause;
7 of those point to one person clearly. Version 0.5.0 named that person first in 2 of the 7. Version 0.5.1 has rules for the two
mechanics it missed (the carrier of Double-trouble Trap, and the Spellwave cone) and gets all 7, but the rules were written after
seeing these wipes, so that says little about new ones.

**In fights it hardly knows it is worse.** On 52 wipes from 27 fights read through the FFLogs API, one per group, the right person
came first in 50% and among the first two in 67%: savage 61%, ultimates 53%, extremes 31%. Knowing how 290 other pulls of those
fights went did not help (46%): every group stands differently, and what counts is how your own group does it. So nothing learned
from FFLogs is in the plugin; it only served to check the rules: with 869 pulls read, 770 of them fit and 25 were corrected. After
that the same 52 wipes came to 53% (extremes 43%), but some of the changes were made with those wipes in view.

**On record** in the box means: the fight itself decides whose job it was (a numbered tower or tether), and the record shows it was
not done. That is a fact; that it ended the pull is still the plugin's reading (13 of 15 times it named the right person).

**The only sure thing is somebody saying so.** The plugin looks out for "mb", "that was me" and the like in party chat, up to about
two minutes after a wipe, shows it first and ticks that person. You can change it, and turn it off in Settings. A plain "sorry" is
only mentioned. In the author's own 266 wipes somebody clearly owned up 44 times (17%), and there the prediction alone had named
them 29 times. With it, the right person comes first in 82% of the judged ones instead of 76%, taking people at their word.
Only party chat is read, as it
comes by, and nothing that was written is kept.

**Why not 100%?** Two careful readers of the same wipe name the same person 85% of the time (138 of 162; 53 of 54 when both are
sure), and people who owned up were named by those readers 61% of the time, by the plugin 65%. What is missing is not in the
record. Tried on all 474 judged wipes, always on evenings and groups not seen before: a trained network for who it was (67%,
the rules 70%: not used) and one for when to trust the first name (94% on its surest tenth, "Almost certain" 93%: not used). See
`tools/ranking/train_all.py` and `trust.py`.

**Do the steps count the right amount?** Checked on 421 wipes with an answer, by switching each step off and by weighing it more and less.
Blaming whoever died gets 54% right, all steps together 73%. Nearly every weight sits where doubling or halving it changes nothing or
makes it worse. Weights of their own per fight, per kind of mistake, or for attacks with a known strategy did worse on evenings they were
not set on (291 to 305 right, one set for all 306). The one that counted too much was the lean towards your own earlier picks: it could
take over 60% of a prediction and made 10 of 243 wipes wrong while putting 5 right. Since 0.9.1 it is 30% at most (2 and 3). When the
first name is wrong, about half the time the right person is in another mistake of the same pull, so what set the wipe off is the
hardest step.

**Which mistake started it?** The moment the plugin picks matches a reviewer's in 83% of wipes; two reviewers match each other in 94%.
Tried on the wipes in between: starting from the mistake that took most of the party, from the one after a death the group could have
got over (no version won more than it lost: up to 9 better, 57 worse), weights learned from 34 to 140 signs (297 to 306 right on unseen
evenings, 306 without), a vote of 366 differently weighted versions (4 to 5 more right, nothing sure). None is in. What held, since
0.9.2, is cause and effect within one moment: whoever is thrown into the wall by an overlap, or dies of a debuff while somebody else
dropped something on people, did not start it, and whoever looked at a gaze and ran off without control did. Together 2 of 421 wipes
better, none worse. On 24 wipes judged afterwards by reviewers who did not see the answer, the first name was right in 17 of the 23
where they named somebody (16 before; the one more is the gaze, which that sample showed).

**Whose job was it?** The other half of the misses named the right mistake and the wrong person. Since 0.9.3 there are rules for that:
tied pairs too close or too far apart, chains, Titan's gaols, protean waves taken in rounds, a tether taken off somebody else, whose
doll it was. On 436 judged wipes the right person comes first in 329 instead of 318, and no right answer got lost; some of those wipes
were in view while the rules were written. So they were tried on 268 new wipes from other groups (TEA, UWU, FRU, TOP). The first name
changed in 10 of them. Two reviewers each, who did not see the answers: the first name matched theirs 10 times out of 20, 3 times
with the old rules (four wipes better, one worse, the rest split or wrong both ways). That test showed two mistakes in the rules (a
stand-in locked up for somebody who had just died; two people on one gaol spot), which were put right afterwards. In 2,500 moments
where nobody died the rules never spoke. FFLogs has no tethers between players, so the chain rule could not be tried on new wipes.

**A claim that can be kept: "9 times in 10 it is one of these".** Instead of one name, the smallest group that held the right person
at a set rate (split conformal prediction). On groups it was not set by the bar held 90.4% in fights the group had pulled a lot and
80.3% in others (2.6 names on average). One name alone kept only 82%, so 9 in 10 always comes with at least two: 91.7%, 2.5 names.
It is a rate over many wipes, not a promise about a single one. From 40 confirmed wipes on your own picks set the bar, so it holds for your group.
`tools/ranking/sureset.py`. Two other ideas did not hold (`guarantee.py`): "the only one out of place" was right 15 of 30 times, and
who has the most over an evening was the same person as for the judges on 2 of 7 evenings (always among their first two).

**What is certain is the tally:** it only counts somebody you confirmed or who said so, never a guess. "Yes, it was ..." settles a
wipe with one click.

## Looks

Settings has three: **Classic** (your own Dalamud style), **Lightless** (dark and purple with a starry header, after Lightless Sync)
and **Girlie pop** (pink and round, with hearts and sparkles). They cover the box, the window and the small counter. The stars and
hearts stand still when Dalamud is set to reduced motion. The colours are in `WipeTally/Palette.cs`; the checks hold every word
against what lies behind it. `tools/preview` draws the windows without the game: `dotnet run -c Release -- <folder>`.

## What counts as a wipe

- The duty resets (the screen fades to black after everyone dies), or
- everyone in your party has been dead for 5 seconds (not used in alliance raids).

Both usually happen for the same wipe; it is counted once. Only inside duties unless you turn that off.

A session is one raid night: after 4 hours without a wipe the next wipe starts a new one.

Everything stays on your PC, in `%APPDATA%\XIVLauncher\pluginConfigs\WipeTally` (`wipes.json`, and `fights.json` with how
attacks normally go and where each job stands, without names). Nothing is sent to
chat or anywhere else.

## Building

`dotnet build WipeTally.slnx`, then add `WipeTally\bin\Debug\WipeTally.dll` under Dev Plugin Locations in
`/xlsettings` > Experimental.

`dotnet run --project tools/test` checks the parts that don't need the game (when a wipe is counted, the counting,
reading a hit's damage, picking the hit that killed). `dotnet run --project tools/test -- statuses` sorts the
installed game's status effects into mitigation, debuff and other, to check the rules in `DeathLogic.cs`.

`tools/replay/run.ps1 score` scores the prediction on the ACT logs of this PC, `misses` lists the ones it gets wrong, `look "Dec 18
18:36"` shows a pull with everyone's positions, `show 10` prints wipes with their answer (jobs only), and `learn <file>` makes `WipeTally/Data/fights.json`. `tools/mistakes/extract.py` makes `mistakes.json` from a
cactbot checkout, and `tools/mistakes/bossmod.py` makes `attacks.json` from a BossMod Reborn checkout. The replay also takes
`report` (one line for every wipe), `--folder <a;b>` (logs of other people), `--cold` (as in a fight nobody has logged yet) and
`--lists-only` (without `attacks.json`), `--no-strategies`, and `--others` (each day judged with what the other days taught). What it
read from the logs is kept in `E:\wipetally-logs`, outside the repository, because it holds the names of players.

`tools/replay/run.ps1 fflogs <out.json>` learns from public pulls through the official FFLogs API (`--per 60` pulls of each fight,
`--fights 968;1122` only these). It needs a key from an FFLogs account, saved with `python tools/fflogs/key.py`. FFLogs' terms allow
no lasting copies: a pull is read, learned from and dropped, names are not asked for, and it waits when the hourly limit is near.

`tools/strategies` holds one file per fight. `FORMAT.md` says how they are written, `check.py` finds mistakes in them (it needs
`names.json`, made by `run.ps1 names tools/strategies/names.json`), and `build.py` joins them into `strategies.json`.
