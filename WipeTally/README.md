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
  was one too many in the other one. Of two people who run into each other, the one who moved.
- **What the wipe says about the mechanic before it.** An empty tower, a doll that was killed, a shield that was not broken, a
  wrong debuff at the check: the strategies say what it means and who normally sees to it.
- **Mitigation that was due.** What your group presses for that hit in good pulls, or else what the published mitigation plan
  asks for. It names who had it ready and did not press it, and whether the victim would have lived.
- The plain cases: hit by something to avoid, spreads overlapping, a tank hit without mitigation, no tank swap, low HP, a debuff
  not cleansed, a vulnerability from an earlier mistake, the wall, an add left alive, the time limit.

Deaths that only followed from an earlier one count for that earlier one, and running into the wall to start over is left
out. The box also shows in a few words how the mechanic is usually done.

What it starts with, before it has seen a pull of yours (see `WipeTally/Data/NOTICE.txt` for the sources):

- `strategies.json`: strategies and mitigation plans for all seven ultimates and the four Heavyweight savage fights, from
  public guides and sheets (NAUR, wtfdig and others). Your own group's way goes first where it differs.
- `mistakes.json`: which attacks are mistakes in 246 duties, from cactbot.
- `attacks.json`: what about 13,000 attacks are for, from the boss modules of BossMod Reborn. Less certain than the others.
- `fights.json`: how attacks went in real pulls, and where each job stood. No names.

**How good is it?** `tools/replay` runs combat logs through the same code. In 240 wipes from 18 to 22 December 2026 (TEA,
FRU, UWU, TOP), somebody owned up in party chat or was picked by hand in 54:

| | right first | in the first two | in the first three |
|---|---|---|---|
| this version (0.4) | 69% | 85% | 91% |
| the version before (0.3) | 50% | 70% | 76% |
| whoever died first / the first two to die | 35% | 61% | |
| picking at random | 14% | | |

Those 54 were looked at while making this version, so they flatter it. For a fair number, wipes nobody had looked at were
written out as plain evidence without names (`replay evidence`) and judged by separate AI reviewers who did not see the plugin's
answer (`replay versus`):

| judged by a reviewer | wipes | this version: first / first two | version 0.3 | whoever died first |
|---|---|---|---|---|
| first sample | 38 | 63% / 83% | 52% / 72% | 52% |
| second sample, after the last changes | 29 | 79% / 97% | 76% / 93% | 62% |

(The first sample counts 46 judgements, as some wipes were judged twice. What the reviewers wrote about it led to more fixes,
which is why there is a second one.) So on wipes nobody tuned for the step forward is small: clear in the first sample, one
wipe in the second.

The reviewers are a yardstick, not the truth: in 18 judgements of wipes with a known answer, they named that person
first 10 times.

What each part adds, on the 54: nothing learned and no strategies 50%, strategies only 61%, learning only 59%, both 69%
right first. The first new wipe since then where somebody owned up (TOP, 23 December) it got wrong.

The strategies for UCoB, DSR and the savage fights have not been tried on real pulls yet, those for Dancing Mad only in part.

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

`tools/strategies` holds one file per fight. `FORMAT.md` says how they are written, `check.py` finds mistakes in them (it needs
`names.json`, made by `run.ps1 names tools/strategies/names.json`), and `build.py` joins them into `strategies.json`.
