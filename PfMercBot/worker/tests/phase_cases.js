// Phase reader cases from live listings: node phase_cases.js
const bot = require('./harness');
const ctx = bot.load({fetch: () => { throw new Error('no net'); }});
const F = 'Futures Rewritten (Ultimate)', D = "Dragonsong's Reprise (Ultimate)", W = "The Weapon's Refrain (Ultimate)", T = 'The Omega Protocol (Ultimate)', M = 'Dancing Mad (Ultimate)', A = 'The Epic of Alexander (Ultimate)';
const cases = [
  [W, 'LPDU - Anihilation PROG <-- need experience.', 'P4 · Annihilation'],
  [F, 'P4 for real | no memes at P1-P3 | NAUR FMBG |', 'P4 · Usurper & Oracle'],
  [F, 'From start LPDU helpers welcome', 'P1 · Fatebreaker (fresh)'],
  [D, 'p4 > inter | lpdu', 'P4 · Eyes → Intermission'],
  [D, 'P7 to clear | ot otw | NAUR | westhogg | static WB2 | dont have it', 'P7 · Dragon-king Thordan → clear'],
  [F, 'darklit cleanup into CT | LPDU,7-1', 'P4 · Darklit Dragonsong → Crystallize Time'],
  [F, 'P3 APOC > Darklit | NAUR', 'P3 · Apocalypse → P4 · Darklit Dragonsong'],
  [F, 'P1-P4 cleanup', 'P1 · Fatebreaker → P4 · Usurper & Oracle'],
  [D, 'p6 wb2 | lpdu | mt taken', 'P6 · Wyrmsbreath 2'],
  [T, 'hello world + monitors? p5 copium????', 'P3 · Hello World → P5 · Run: Dynamis'],
  [F, 'CT Cleanup into C41 pwetty pwease? uwu', 'P4 · Crystallize Time → clear'],
  [T, 'c4me OT taken', '🏁 Clear party'],
  [W, 'supp prog to end hopefully!', 'P4 · Suppression → clear'],
  [M, 'P4 third Resolve to clear | 10 mil if p5 | 15 mil if clear', 'P4 → clear'],
  [A, 'wormhole cleanup into p4 | LPDU', 'P3 · Wormhole → P4 · Perfect Alexander'],
  [F, 'from p2 LR into intermission', 'P2 · Light Rampant → Intermission'],
  [D, 'P3 cleanup & P4 - LPDU', 'P3 · Nidhogg → P4 · Eyes'],
];
let bad = 0;
for (const [duty, description, want] of cases) {
  const got = ctx.ultPhase_({duty, description, tags: ''}).label;
  if (got !== want) { bad++; console.log(`FAIL ${description}\n  got  ${got}\n  want ${want}`); }
}
console.log(bad ? `${bad} FAILED` : `all ${cases.length} passed`);
process.exit(bad ? 1 : 0);
