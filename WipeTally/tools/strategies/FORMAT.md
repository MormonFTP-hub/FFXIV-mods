# Strategy files

One file per fight in `fights/`, joined into `WipeTally/Data/strategies.json` by `build.py`. They tell the plugin what each
mechanic asks of whom, so it can say who most likely caused a wipe: often not the person who died.

Only facts, in your own words. Do not copy sentences from a guide. English action names as in the game.

```json
{
  "territory": 887,
  "fight": "The Epic of Alexander (Ultimate)",
  "sources": ["https://..."],
  "attacks": {
    "4827": {
      "name": "Drainage",
      "for": "tank",
      "share": 0,
      "moves": "",
      "means": "",
      "blame": {},
      "say": "The two tanks take the tethers"
    }
  },
  "enraged": [
    { "source": "Cruise Chaser", "means": "...", "blame": { "tank": 0.4, "ranged": 0.3, "nobody": 0.3 } }
  ],
  "plan": [
    { "name": "Cascade 1", "ids": ["4826"], "nth": 1, "press": { "Reprisal": 1, "Tank party": 1 } }
  ]
}
```

`party`: how many people the fight is for, when not 8.

## `attacks`: by action number in hex, capitals, no 0x

Only attacks where a strategy tells you something. Leave out plain raidwides and everything you are not sure of.

- `name`: the action's English name (must match the game's).
- `for`: whose it is to take, in the usual strategies: `tank`, `healer`, `support` (tanks and healers), `dps`, `melee`,
  `ranged` (all ranged, casters included), `nobody` when anyone hit by it made a mistake, or `""` when it is random or anyone's. Set it only if that role takes it in
  practically every group's strategy (tank tethers, a tank swap, a healer stack that targets healers).
- `share`: how many people should be in one copy of it (a stack for 4, an enumeration for 3, a tower for 2). 0 when it is
  for one person, for everyone, or varies.
- `moves`: when two people have to meet or swap for it, which of them is the one who walks: `dps`, `support`, `tank`,
  `healer`, or `""`.
- `means`: only for attacks that show that something else went wrong (an unsoaked tower, a doll that blew up, a party
  killer that is not the plain enrage): one short sentence about what was not done. Start with a capital, no full stop.
- `blame`: together with `means`: who is normally responsible, shares adding up to 1. Keys: `tank`, `healer`, `dps`,
  `melee`, `ranged`, `hit` (those it hit first), `aimed` (the person it was aimed at or tied to), `missing` (those alive it
  did not reach), `mark:43` (whoever last had that mark over their head), `near` (whoever free was nearest to where it came from), `nobody` (not one person's fault, for example
  not enough damage).
- `say`: a short hint about what people should do for this attack, shown to the player. At most 90 characters.

- `without`: a role that stays out of it (`tank` for the enumerations in The Epic of Alexander).
- `marked`: whose it is by the mark over their head: the mark's number in hex for the first, second... time it comes
  (`["4F", "51", "53", "55"]`), or `["none"]` / `["own"]` for people without / with any mark.
- `kind`: what it really is, where `mistakes.json` or `attacks.json` have it wrong: `avoid`, `maybe`, `single`, `stack`, `tank`,
  `raid`, or `none`.
- `turns`: true when the person it is for decides which way it goes. `twice`: true when two of them within five seconds kill
  whoever takes both.
- `turn` and `after`: whose turn it was when it went undone: the effect that says so, for the first, second... time attack
  `after` came.
- `outer` and `ring`: a spread where these roles stand further from the middle than `ring` yalms, the others nearer.
- `carrier`: it comes because whoever carried this effect was dead: the plugin goes back to that death.
- `nearest`: true for something that goes to the nearest people in rounds: whoever had one walks out, the others walk in.
- `below`: an add may do this once it has less HP than this (in percent): then it was brought as it should be.

## `enraged`

For an enemy that starts to hit far harder when something is not done, although no attack says so.

`front`: groups that have to stand in front of that enemy to stop it.

## `sides`

People get `effect` one after the other; first and third go to one side with half the party, second and fourth to the other.

## `pairs`

Two people tied by `effect` who have to be `far` apart or `near` each other when `attack` comes. `min` and `max`: the yalms
the game asks for; then the pair is only at fault when it broke them, and whoever stood further in (or out) more than the other.
`like` and `spot`: one of the two stands beside the people with the effect `like`, the other `spot` yalms from the middle.

## `rings`

Four people chained in a ring by `effect` who die to `attack` when a chain is too short: whoever stood within `far` yalms
(9 when left out) of both neighbours is wrong.

## `rows`

Three people locked by `effect` who set each other off one after the other. Whoever is further than `within` yalms from the next
one is wrong. `attacks`: what people die to when it went wrong.

## `inTurn`

People do `attack` in turn, by an effect that numbers them. `order`: the effect of the people due the first, second... time.
`hold`: they have it on them (a tether, a missile) instead of standing in it. `alone`: it must hit its holder only; `out`: the
holder belongs at least this far from the middle. `what`: "tower", "tether"... for the text. `also`: other attacks people die to
when this went wrong.

## `trails`

Things a runner leaves behind (`attack`) that set off `failed` when two lie closer than `gap` yalms.

## `teams`

Towers (`attack`) two halves of the party take in a fixed `order` like AAABBBBA; whoever is in the first set is A. `each`: people
per tower. `failed`: what comes when one had too few.

## `carried` and `cones`

- `carried`: stack `attack` goes off on whoever carries `effect` (its number in hex) when it runs out, and their own half of the
  party (tanks and healers, or DPS) takes it with them. More than `far` yalms from the others (5.5) is the carrier's mistake,
  also for deaths without a hit up to `after` seconds later (14).
- `cones`: `attack` goes from somebody in a tower (`tower`) to whoever is nearest, who should be one person without a tower.
  `others` are the attacks the other people in the towers have. `odd`: the tower it goes to in the first, third... set
  (`left` or `right`, looking at the middle). `baitOdd` and `baitEven`: who draws it.

## `scripted`, `touch` and `match`

- `scripted`: attacks that kill everyone because the story says so; those deaths do not count.

- `touch`: people carrying different ones of this effect die when they meet; `moves` says who walks.
- `match`: when attack `at` comes, everyone needs the effect `needs X` that goes with the `carried X` they have.

## `plan`: who should press what, from published mitigation sheets

- `ids`: all action numbers that hit can be. `nth`: which time in the pull that action comes (0: every time).
- `press`: how many of each. Keys are only these: `Reprisal`, `Feint`, `Addle`, `Tank party` (Divine Veil, Shake It Off,
  Dark Missionary, Heart of Light), `Ranged party` (Troubadour, Tactician, Shield Samba), `Healer` (Sacred Soil, Kerachole,
  Collective Unconscious, Temperance, Neutral Sect, Expedient, Holos, Panhaima, Fey Illumination), `Tank invulnerability`,
  `Tank cooldown` (a personal one, for a tank hit).
- Only hits where a published sheet or guide says so. Write the source in `sources`.

`python check.py fights/<file>.json` says what is wrong with a file. It must come out clean.
