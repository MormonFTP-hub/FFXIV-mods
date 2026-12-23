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

The plugin writes down the whole pull: every enemy attack and who it reached, debuffs, mitigation, tethers, casts, adds,
deaths and raises. After a wipe it looks for what set it off:

- hit by something to avoid; two spreads overlapping; a stack with too few people
- a tank hit without mitigation, no tank swap, the boss on the wrong person
- low HP or missing mitigation when party damage hit; a debuff not cleansed or run out
- a hit made lethal by a vulnerability from an earlier mistake; falling off or being knocked into the wall
- an add killed that should not be, or not dealt with; a cast not interrupted; the time limit

Deaths that only followed from an earlier one count for that earlier one, and running into the wall to start over is left
out. Where a mechanic failed without a trace (a wrong debuff passed on), it says that nobody stands out.

It knows which attacks are mistakes in 246 duties from cactbot's lists, and what about 13,000 attacks are for (spread, stack,
tank hit, tower, gaze, party damage, time limit) from the boss modules of BossMod Reborn; see `WipeTally/Data/NOTICE.txt`.
The second source is less certain, so the lists and what the pulls show come before it. The plugin learns how each
attack normally goes from every pull, and leans towards the kind of person you picked before for the same attack.

**How good is it?** `tools/replay` runs combat logs through the same code. In 240 wipes from 18 to 22 December 2026 (TEA,
FRU, UWU, TOP), somebody owned up in party chat or was picked by hand in 54:

| | right first | in the first two |
|---|---|---|
| the plugin | 50% | 72% |
| whoever died first / the first two to die | 35% | 61% |
| picking at random | 14% | |

21 of those 54 were kept apart. Before they were looked at, the plugin got 33% and 57% there (by order of death: 33% and
52%). Reading them led to fixes that apply to every fight, and it now gets 38% and 71%, but that is no longer a blind test.
Leaning towards earlier answers made no difference in this test.

The attacks from BossMod Reborn did not raise these numbers (the first two went from 72% to 70%, one wipe): these fights were
already known from the lists and the logs. They are there for fights that are not. In a report of 24 UCoB pulls by another
group, 141 deaths came from a hit; the plugin knew what the attack was for 1 of them before, and 86 with this data (112 after
the reader was taught two more phrasings seen there). That says it knows the attack, not that it names the right person:
no public record of who was at fault, matched to logs, was found to test that on.

## What counts as a wipe

- The duty resets (the screen fades to black after everyone dies), or
- everyone in your party has been dead for 5 seconds (not used in alliance raids).

Both usually happen for the same wipe; it is counted once. Only inside duties unless you turn that off.

A session is one raid night: after 4 hours without a wipe the next wipe starts a new one.

Everything stays on your PC, in `%APPDATA%\XIVLauncher\pluginConfigs\WipeTally` (`wipes.json`, and `fights.json` with how
attacks normally go, without names). Nothing is sent to
chat or anywhere else.

## Building

`dotnet build WipeTally.slnx`, then add `WipeTally\bin\Debug\WipeTally.dll` under Dev Plugin Locations in
`/xlsettings` > Experimental.

`dotnet run --project tools/test` checks the parts that don't need the game (when a wipe is counted, the counting,
reading a hit's damage, picking the hit that killed). `dotnet run --project tools/test -- statuses` sorts the
installed game's status effects into mitigation, debuff and other, to check the rules in `DeathLogic.cs`.

`tools/replay/run.ps1 score` scores the prediction on the ACT logs of this PC, `show 10` prints wipes with their answer (jobs
only), and `learn <file>` makes `WipeTally/Data/fights.json`. `tools/mistakes/extract.py` makes `mistakes.json` from a
cactbot checkout, and `tools/mistakes/bossmod.py` makes `attacks.json` from a BossMod Reborn checkout. The replay also takes
`report` (one line for every wipe), `--folder <a;b>` (logs of other people), `--cold` (as in a fight nobody has logged yet) and
`--lists-only` (without `attacks.json`).
