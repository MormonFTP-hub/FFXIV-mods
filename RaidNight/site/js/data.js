// Game data and the theme list. Nothing here talks to the network.

export const ROLES = {
  tank: { name: 'Tank', short: 'T' },
  healer: { name: 'Healer', short: 'H' },
  dps: { name: 'DPS', short: 'D' },
};

// code -> [name, role, sub-role]
export const JOBS = {
  PLD: ['Paladin', 'tank', 'Tank'], WAR: ['Warrior', 'tank', 'Tank'], DRK: ['Dark Knight', 'tank', 'Tank'], GNB: ['Gunbreaker', 'tank', 'Tank'],
  WHM: ['White Mage', 'healer', 'Regen healer'], AST: ['Astrologian', 'healer', 'Regen healer'],
  SCH: ['Scholar', 'healer', 'Shield healer'], SGE: ['Sage', 'healer', 'Shield healer'],
  MNK: ['Monk', 'dps', 'Melee'], DRG: ['Dragoon', 'dps', 'Melee'], NIN: ['Ninja', 'dps', 'Melee'],
  SAM: ['Samurai', 'dps', 'Melee'], RPR: ['Reaper', 'dps', 'Melee'], VPR: ['Viper', 'dps', 'Melee'],
  BRD: ['Bard', 'dps', 'Ranged'], MCH: ['Machinist', 'dps', 'Ranged'], DNC: ['Dancer', 'dps', 'Ranged'],
  BLM: ['Black Mage', 'dps', 'Caster'], SMN: ['Summoner', 'dps', 'Caster'], RDM: ['Red Mage', 'dps', 'Caster'], PCT: ['Pictomancer', 'dps', 'Caster'],
};
export const JOB_GROUPS = [
  ['Tanks', ['PLD', 'WAR', 'DRK', 'GNB']],
  ['Healers', ['WHM', 'AST', 'SCH', 'SGE']],
  ['Melee', ['MNK', 'DRG', 'NIN', 'SAM', 'RPR', 'VPR']],
  ['Ranged', ['BRD', 'MCH', 'DNC']],
  ['Casters', ['BLM', 'SMN', 'RDM', 'PCT']],
];
export const jobRole = (j) => (JOBS[j] ? JOBS[j][1] : null);
export const jobName = (j) => (JOBS[j] ? JOBS[j][0] : j);

// The Lodestone's job names -> our codes (for the character lookup).
export const JOB_BY_NAME = Object.fromEntries(Object.entries(JOBS).map(([k, v]) => [v[0].toLowerCase(), k]));

export const PARTY = {
  4: { name: 'Light party (4)', need: { tank: 1, healer: 1, dps: 2 } },
  8: { name: 'Full party (8)', need: { tank: 2, healer: 2, dps: 4 } },
};

// region -> data centre -> worlds
export const WORLDS = {
  NA: {
    Aether: ['Adamantoise', 'Cactuar', 'Faerie', 'Gilgamesh', 'Jenova', 'Midgardsormr', 'Sargatanas', 'Siren'],
    Crystal: ['Balmung', 'Brynhildr', 'Coeurl', 'Diabolos', 'Goblin', 'Malboro', 'Mateus', 'Zalera'],
    Dynamis: ['Cuchulainn', 'Golem', 'Halicarnassus', 'Kraken', 'Maduin', 'Marilith', 'Rafflesia', 'Seraph'],
    Primal: ['Behemoth', 'Excalibur', 'Exodus', 'Famfrit', 'Hyperion', 'Lamia', 'Leviathan', 'Ultros'],
  },
  EU: {
    Chaos: ['Cerberus', 'Louisoix', 'Moogle', 'Omega', 'Phantom', 'Ragnarok', 'Sagittarius', 'Spriggan'],
    Light: ['Alpha', 'Lich', 'Odin', 'Phoenix', 'Raiden', 'Shiva', 'Twintania', 'Zodiark'],
  },
  OC: {
    Materia: ['Bismarck', 'Ravana', 'Sephirot', 'Sophia', 'Zurvan'],
  },
  JP: {
    Elemental: ['Aegis', 'Atomos', 'Carbuncle', 'Garuda', 'Gungnir', 'Kujata', 'Tonberry', 'Typhon'],
    Gaia: ['Alexander', 'Bahamut', 'Durandal', 'Fenrir', 'Ifrit', 'Ridill', 'Tiamat', 'Ultima'],
    Mana: ['Anima', 'Asura', 'Chocobo', 'Hades', 'Ixion', 'Masamune', 'Pandaemonium', 'Titan'],
    Meteor: ['Belias', 'Mandragora', 'Ramuh', 'Shinryu', 'Unicorn', 'Valefor', 'Yojimbo', 'Zeromus'],
  },
};
export function worldInfo(world) {
  for (const [region, dcs] of Object.entries(WORLDS))
    for (const [dc, list] of Object.entries(dcs)) if (list.includes(world)) return { region, dc };
  return null;
}

// Fight lists a static can start from. Names are editable afterwards.
export const TIERS = [
  { id: 'heavy', name: 'AAC Heavyweight (Savage)', fights: ['M9S', 'M10S', 'M11S', 'M12S (Phase 1)', 'M12S (Phase 2)'] },
  { id: 'cruiser', name: 'AAC Cruiserweight (Savage)', fights: ['M5S', 'M6S', 'M7S', 'M8S'] },
  { id: 'lightheavy', name: 'AAC Light-heavyweight (Savage)', fights: ['M1S', 'M2S', 'M3S', 'M4S'] },
  { id: 'fru', name: 'Futures Rewritten (Ultimate)', fights: ['P1 Fatebreaker', 'P2 Usurper of Frost', 'P3 Oracle of Darkness', 'P4 Enter the Dragon', 'P5 Pandora'] },
  { id: 'top', name: 'The Omega Protocol (Ultimate)', fights: ['P1 Omega', 'P2 Omega-M/F', 'P3 Omega Reconfigured', 'P4 Blue Screen', 'P5 Run: Dynamis', 'P6 Alpha Omega'] },
  { id: 'dsr', name: "Dragonsong's Reprise (Ultimate)", fights: ['P1 Adelphel & Grinnaux', 'P2 King Thordan', 'P3 Nidhogg', 'P4 Eyes', 'P5 Alt. Thordan', 'P6 Double Dragons', 'P7 Dragon-king Thordan'] },
  { id: 'tea', name: 'The Epic of Alexander (Ultimate)', fights: ['P1 Living Liquid', 'P2 BJ & CC', 'P3 Alexander Prime', 'P4 Perfect Alexander'] },
  { id: 'uwu', name: "The Weapon's Refrain (Ultimate)", fights: ['Garuda', 'Ifrit', 'Titan', 'Lahabrea', 'Ultima'] },
  { id: 'ucob', name: 'The Unending Coil of Bahamut (Ultimate)', fights: ['Twintania', 'Nael', 'Bahamut Prime', 'Adds', 'Golden Bahamut'] },
  { id: 'custom', name: 'Something else', fights: [] },
];

// Themes. `fx` picks the drifting background effect, `fig` the 3D figure shown when a group has not chosen one,
// `sw` the three swatch colours of the theme picker, `em` the emblem, `shape` the frame and `card` the colours (name plate, lettering, frame) of a character card.
// The look itself lives in css/themes.css.
export const THEMES = [
  { id: 'ff14', name: 'Eorzea', from: 'Final Fantasy XIV', fx: 'aether', fig: 'warrior-of-light', em: 'crystal', shape: 'round', card: ['#0a1430', '#ffffff', '#e3c27a'], sw: ['#0c1630', '#6cb6ff', '#e3c27a'], rim: '#6cb6ff' },
  { id: 'limbus', name: 'Limbus', from: 'Limbus Company', fx: 'embers', fig: 'gregor', em: 'clock', shape: 'cut', card: ['#0d0a09', '#efe6d6', '#d11a36'], sw: ['#0d0a09', '#c8102e', '#d6a84a'], rim: '#ff3a2e' },
  { id: 'ff7', name: 'Midgar', from: 'Final Fantasy VII', fx: 'lifestream', fig: 'cloud', em: 'comet', shape: 'window', card: ['#0b1c5e', '#ffffff', '#35f0b4'], sw: ['#04121a', '#35f0b4', '#2a57c9'], rim: '#35f0b4' },
  { id: 'sailor', name: 'Moonlight', from: 'Sailor Moon', fx: 'stars', fig: 'sailor', em: 'crescent', shape: 'round', card: ['#2a1c63', '#fff5fb', '#f0b93a'], sw: ['#231a4d', '#ff8fc7', '#ffe27a'], rim: '#ffb3dc' },
  { id: 'stardew', name: 'Valley', from: 'Stardew Valley', fx: 'pixels', fig: 'farmer', em: 'star', shape: 'pixel', card: ['#f8e6b8', '#4a2a12', '#b84e12'], sw: ['#78c8f0', '#f6e2b3', '#6a3d1c'], rim: '#fff3c4' },
  { id: 'smt', name: "Da'at", from: 'Shin Megami Tensei V', fx: 'dust', fig: 'nahobino', em: 'sigil', shape: 'cut', card: ['#06090d', '#eef7f7', '#27e0d8'], sw: ['#0a0d12', '#27e0d8', '#d8b26a'], rim: '#27e0d8' },
  { id: 'otgw', name: 'The Unknown', from: 'Over the Garden Wall', fx: 'leaves', fig: 'wanderer', em: 'leaf', shape: 'paper', card: ['#ecdcb4', '#2a2118', '#b5451b'], sw: ['#1b1f1c', '#d9792b', '#ecdcb4'], rim: '#f0a04b' },
  { id: 'girly', name: 'Girly Pop', from: 'classic girly pop', fx: 'hearts', fig: 'popstar', em: 'heart', shape: 'sticker', card: ['#ffffff', '#c2187c', '#ff3fa4'], sw: ['#ffd9ec', '#ff3fa4', '#b06bff'], rim: '#ff7ac4' },
  { id: 'death', name: 'Memento', from: 'death', fx: 'ash', fig: 'lich-king', em: 'dagger', shape: 'square', card: ['#050505', '#dcd6c8', '#a31515'], sw: ['#070707', '#e8e2d4', '#8c1010'], rim: '#bfc7d6' },
  { id: 'pride', name: 'Pride', from: 'LGBTQ+', fx: 'confetti', fig: 'pride', em: 'heart', shape: 'round', card: ['#171129', '#ffffff', '#ffd23f'], sw: ['#1b1530', '#ff5d8f', '#39c7ff'], rim: '#ffd23f' },
];
// Emblems, drawn for this site in a 24 x 24 box: [path, how to paint it]. They mark a character card with its theme.
export const EMBLEMS = {
  crystal: ['M12 2L18 9L12 22L6 9ZM6 9H18M12 2L9.5 9L12 22L14.5 9Z', 'both'],
  clock: ['M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18zM12 6.5V12l4 2.5', 'stroke'],
  comet: ['M16 12a4 4 0 1 0 0 8a4 4 0 1 0 0-8zM12.5 12.5L3 3M11 16L3 9.5M15.5 11L9 3', 'stroke'],
  crescent: ['M19.5 14.5A8 8 0 0 1 9.5 4.5a8 8 0 1 0 10 10z', 'fill'],
  star: ['M12 2l2.9 6.3 6.9.8-5.1 4.7 1.4 6.8L12 17.2 5.9 20.6l1.4-6.8L2.2 9.1l6.9-.8z', 'fill'],
  sigil: ['M12 2l10 10-10 10L2 12zM12 7l5 5-5 5-5-5z', 'evenodd'],
  leaf: ['M12 2c5.5 4 7 10 0 20C5 12 6.5 6 12 2zM12 7v13', 'both'],
  heart: ['M12 21C5 15 3 11.5 3 8.5A4.5 4.5 0 0 1 12 6a4.5 4.5 0 0 1 9 2.5c0 3-2 6.5-9 12.5z', 'fill'],
  dagger: ['M11 2h2v5h4v2h-4v13h-2V9H7V7h4z', 'fill'],
};
export const themeById = (id) => THEMES.find((t) => t.id === id) || THEMES[0];

// Flags for the Pride theme's accent stripe.
export const FLAGS = {
  rainbow: { name: 'Rainbow', c: ['#e40303', '#ff8c00', '#ffed00', '#008026', '#24408e', '#732982'] },
  progress: { name: 'Progress', c: ['#000000', '#784f17', '#5bcefa', '#f5a9b8', '#ffffff', '#e40303', '#ff8c00', '#ffed00', '#008026', '#24408e', '#732982'] },
  trans: { name: 'Trans', c: ['#5bcefa', '#f5a9b8', '#ffffff', '#f5a9b8', '#5bcefa'] },
  bi: { name: 'Bi', c: ['#d60270', '#d60270', '#9b4f96', '#0038a8', '#0038a8'] },
  pan: { name: 'Pan', c: ['#ff218c', '#ffd800', '#21b1ff'] },
  lesbian: { name: 'Lesbian', c: ['#d52d00', '#ff9a56', '#ffffff', '#d362a4', '#a30262'] },
  gay: { name: 'Gay men', c: ['#078d70', '#26ceaa', '#98e8c1', '#ffffff', '#7bade2', '#5049cc', '#3d1a78'] },
  nonbinary: { name: 'Nonbinary', c: ['#fcf434', '#ffffff', '#9c59d1', '#2c2c2c'] },
  ace: { name: 'Ace', c: ['#000000', '#a3a3a3', '#ffffff', '#800080'] },
  aro: { name: 'Aro', c: ['#3da542', '#a7d379', '#ffffff', '#a9a9a9', '#000000'] },
  genderfluid: { name: 'Genderfluid', c: ['#ff75a2', '#ffffff', '#be18d6', '#000000', '#333ebd'] },
  intersex: { name: 'Intersex', c: ['#ffd800', '#7902aa', '#ffd800'] },
};

// Time zones offered first in the picker; every other zone the browser knows is listed under "All time zones".
export const ZONES = [
  ['America/New_York', 'Eastern', 'New York, Toronto'],
  ['America/Chicago', 'Central', 'Chicago, Dallas'],
  ['America/Denver', 'Mountain', 'Denver, Edmonton'],
  ['America/Phoenix', 'Arizona', 'Phoenix (no daylight time)'],
  ['America/Los_Angeles', 'Pacific', 'Los Angeles, Vancouver'],
  ['America/Anchorage', 'Alaska', 'Anchorage'],
  ['Pacific/Honolulu', 'Hawaii', 'Honolulu'],
  ['America/Halifax', 'Atlantic', 'Halifax'],
  ['America/St_Johns', 'Newfoundland', "St. John's"],
  ['America/Mexico_City', 'Mexico City', 'Mexico City'],
  ['America/Sao_Paulo', 'Brasília', 'São Paulo'],
  ['America/Argentina/Buenos_Aires', 'Argentina', 'Buenos Aires'],
  ['UTC', 'Server time (UTC)', 'what the game clock calls ST'],
  ['Europe/London', 'UK & Ireland', 'London, Dublin'],
  ['Europe/Paris', 'Central Europe', 'Paris, Berlin, Madrid'],
  ['Europe/Helsinki', 'Eastern Europe', 'Helsinki, Athens'],
  ['Europe/Istanbul', 'Türkiye', 'Istanbul'],
  ['Asia/Dubai', 'Gulf', 'Dubai'],
  ['Asia/Kolkata', 'India', 'Mumbai, Delhi'],
  ['Asia/Bangkok', 'Indochina', 'Bangkok, Jakarta'],
  ['Asia/Singapore', 'Singapore & Philippines', 'Singapore, Manila, Perth'],
  ['Asia/Tokyo', 'Japan & Korea', 'Tokyo, Seoul'],
  ['Australia/Brisbane', 'Queensland', 'Brisbane (no daylight time)'],
  ['Australia/Adelaide', 'Central Australia', 'Adelaide'],
  ['Australia/Sydney', 'Eastern Australia', 'Sydney, Melbourne'],
  ['Pacific/Auckland', 'New Zealand', 'Auckland'],
];

export const DAY_NAMES = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
export const DAY_SHORT = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

// What people commonly get together for, for the "pitch an idea" picker: [name, party size (0 = any), note].
// Names are only labels; anything can also be typed in by hand.
export const CATALOG = [
  { id: 'popular', name: 'Popular now', items: [
    ['M9S', 8, 'AAC Heavyweight'], ['M10S', 8, 'AAC Heavyweight'], ['M11S', 8, 'AAC Heavyweight'], ['M12S', 8, 'AAC Heavyweight'],
    ['Savage reclears', 8, 'weekly loot run'], ['Futures Rewritten (FRU)', 8, 'Ultimate'], ['Current Extreme trial', 8, 'newest EX'],
    ['Mount farm', 8, 'Extreme trials'], ['Treasure maps', 8, 'map night'], ['Alliance raid', 24, 'newest one'],
    ['Roulettes', 4, 'daily'], ['Occult Crescent', 0, 'field operation'],
  ] },
  { id: 'savage', name: 'Savage', items: [
    ['M9S', 8, 'AAC Heavyweight'], ['M10S', 8, 'AAC Heavyweight'], ['M11S', 8, 'AAC Heavyweight'], ['M12S', 8, 'AAC Heavyweight'],
    ['Savage reclears', 8, 'weekly loot run'],
    ['M5S', 8, 'AAC Cruiserweight'], ['M6S', 8, 'AAC Cruiserweight'], ['M7S', 8, 'AAC Cruiserweight'], ['M8S', 8, 'AAC Cruiserweight'],
    ['M1S', 8, 'AAC Light-heavyweight'], ['M2S', 8, 'AAC Light-heavyweight'], ['M3S', 8, 'AAC Light-heavyweight'], ['M4S', 8, 'AAC Light-heavyweight'],
    ['Pandaemonium Savage (P1S–P12S)', 8, 'Endwalker, unsynced or synced'], ['Eden Savage (E1S–E12S)', 8, 'Shadowbringers'],
    ['Omega Savage (O1S–O12S)', 8, 'Stormblood'], ['Alexander Savage (A1S–A12S)', 8, 'Heavensward'], ['Coils of Bahamut', 8, 'A Realm Reborn'],
    ['Old Savage for glamour', 8, 'unsynced'],
  ] },
  { id: 'ultimate', name: 'Ultimates', items: [
    ['Futures Rewritten (FRU)', 8, 'Dawntrail'], ['The Omega Protocol (TOP)', 8, 'Endwalker'], ["Dragonsong's Reprise (DSR)", 8, 'Endwalker'],
    ['The Epic of Alexander (TEA)', 8, 'Shadowbringers'], ["The Weapon's Refrain (UWU)", 8, 'Stormblood'], ['The Unending Coil (UCoB)', 8, 'Stormblood'],
    ['Ultimate reclear', 8, 'for a friend or a totem'],
  ] },
  { id: 'trial', name: 'Extremes & trials', items: [
    ['Current Extreme trial', 8, 'newest EX'], ['Doomtrain EX', 8, 'Dawntrail'], ['Necron EX', 8, 'Dawntrail'], ['Zelenia EX', 8, 'Dawntrail'],
    ['Sphene EX', 8, 'Dawntrail'], ['Zoraal Ja EX', 8, 'Dawntrail'], ['Valigarmanda EX', 8, 'Dawntrail'],
    ['Unreal trial', 8, 'this patch'], ['Mount farm', 8, 'Extreme trials'], ['Endwalker Extremes', 8, 'mounts'], ['Shadowbringers Extremes', 8, 'mounts'],
    ['Stormblood Extremes', 8, 'mounts'], ['Heavensward Extremes', 8, 'mounts'], ['Primal mounts (ARR)', 8, 'ponies'],
    ['Cloud of Darkness (Chaotic)', 24, 'chaotic alliance raid'],
  ] },
  { id: 'alliance', name: '24-person', items: [
    ['Alliance raid', 24, 'newest one'], ["Echoes of Vana'diel", 24, 'Dawntrail alliance raids'], ['Myths of the Realm', 24, 'Endwalker'],
    ['YoRHa: Dark Apocalypse', 24, 'Shadowbringers'], ['Return to Ivalice', 24, 'Stormblood'], ['Alliance roulette', 24, 'daily'],
    ['Cloud of Darkness (Chaotic)', 24, 'chaotic alliance raid'], ['Forked Tower: Blood', 24, 'Occult Crescent, up to 48'],
    ['Baldesion Arsenal', 24, 'Eureka, up to 56'], ['Delubrum Reginae (Savage)', 24, 'Bozja, up to 48'],
  ] },
  { id: 'dungeon', name: 'Dungeons & deep dungeons', items: [
    ['Criterion dungeon', 4, 'Another path'], ['Criterion (Savage)', 4, 'no raises'], ['Variant dungeon', 4, 'all the routes'],
    ["Pilgrim's Traverse", 4, 'deep dungeon'], ['Eureka Orthos', 4, 'deep dungeon'], ['Heaven-on-High', 4, 'deep dungeon'], ['Palace of the Dead', 4, 'deep dungeon'],
    ['Expert roulette', 4, 'daily'], ['Roulettes', 4, 'daily'], ['Levelling dungeons', 4, 'alt jobs'], ['Minimum item level, no Echo', 4, 'the hard way'],
  ] },
  { id: 'field', name: 'Field & farms', items: [
    ['Occult Crescent', 0, 'field operation'], ['Bozja & Zadnor', 0, 'relics, clusters'], ['Eureka', 0, 'relics, logos'],
    ['Treasure maps', 8, 'map night'], ['Hunt train', 0, 'A and S ranks'], ['FATE farm', 0, 'gemstones, atma'], ['Relic grind', 0, 'whatever step you are on'],
    ['Tomestone capping', 4, 'weekly'], ['Normal raid weekly', 8, 'loot tokens'], ['Wondrous Tails', 0, 'help with the journal'],
    ['Blue Mage', 8, 'spells, Masked Carnivale, raids'], ['Ocean fishing', 0, 'the boat leaves on the even hours'],
  ] },
  { id: 'casual', name: 'Casual & social', items: [
    ['Help with story (MSQ)', 4, 'dungeons and trials'], ['New player help', 0, 'unlocks, first clears'], ['Frontline', 0, 'PvP daily'],
    ['Crystalline Conflict', 0, 'PvP'], ['Gold Saucer', 0, 'GATEs, mahjong, cards'], ['Glamour & screenshots', 0, 'gpose night'],
    ['Housing & venue night', 0, 'hang out'], ['Crafting & gathering', 0, 'together'], ['Just hanging out', 0, 'voice chat'],
  ] },
];
