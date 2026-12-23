// --- the ultimate prog board ------------------------------------------------------------
// Every ultimate party on DATA_CENTRES, in its own channel (ULT_CHANNEL_ID), with the phase it's on going
// by its listing text. A webhook belongs to one channel, so the bot posts this board (through the relay).
// One card per ultimate and region, in as many messages as that takes; only changed messages are edited.

/** Ultimates in board order. Ones not listed here come after these, and PIN_TO_BOTTOM fights go last. */
const ULT_ORDER = ['The Unending Coil of Bahamut (Ultimate)', "The Weapon's Refrain (Ultimate)",
                   'The Epic of Alexander (Ultimate)', 'Futures Rewritten (Ultimate)', 'Dancing Mad (Ultimate)'];

// Each ultimate's phases, and words in listings that place a party in it: [name, where, pattern]. "where"
// is the phase plus how far into it (.5 = an intermission). Patterns match whole words of the lowercased
// listing text, and a match inside a longer one ("synergy" in "limitless synergy") doesn't count.
const ULT_PHASES = {
  'The Unending Coil of Bahamut (Ultimate)': {
    phases: ['Twintania', 'Nael', 'Bahamut Prime', 'Adds', 'Golden Bahamut'],
    marks: [
      ['Twintania', 1, 'twintania|twin|twisters?|neurolink'],
      ['Nael', 2, 'nael|quotes?|iron chariot|lunar dynamo|dalamud dive'],
      ['Bahamut Prime', 3, 'bahamut prime|bp'],
      ['Quickmarch', 3.1, 'quick ?march'],
      ['Blackfire', 3.2, 'black ?fire'],
      ['Fellruin', 3.3, 'fell ?ruin'],
      ['Heavensfall', 3.4, 'heavens ?fall'],
      ['Tenstrike', 3.5, 'ten ?strike'],
      ['Grand Octet', 3.6, 'grand octet|octet'],
      ['Adds', 4, 'adds|triple threat'],
      ['Golden Bahamut', 5, 'golden(?: bahamut)?|gb|teraflare|morn afah'],
    ],
  },
  "The Weapon's Refrain (Ultimate)": {
    phases: ['Garuda', 'Ifrit', 'Titan', 'Ultima'],
    marks: [
      ['Garuda', 1, 'garuda|mistral song|feathers'],
      ['Ifrit', 2, 'ifrit|nails|infernal'],
      ['Titan', 3, 'titan|gaols?|landslides?'],
      ['Ultima', 4, 'ultima|lahabrea|magitek|bits'],
      ['Predation', 4.1, 'predation|preds?'],
      ['Primal Roulette', 4.2, '(?:primal )?roulette'],
      ['Annihilation', 4.3, 'annihilation|annie'],
      ['Suppression', 4.4, 'suppression|supp?'],
      ['Enrage', 4.9, 'enrage|primal rush'],
    ],
  },
  'The Epic of Alexander (Ultimate)': {
    phases: ['Living Liquid', 'BJ/CC', 'Alexander Prime', 'Perfect Alexander'],
    marks: [
      ['Living Liquid', 1, 'living liquid|ll|cascade|hand of (?:pain|prayer|parting)|drainage|throttle'],
      ['Limit Cut', 1.8, 'limit cut|lc'],
      ['BJ/CC', 2, 'bj ?/? ?cc|brute justice|cruise chaser|whirlwind|chakrams?|super ?jump|missile|enumeration|propeller'],
      ['Nisi', 2.1, 'nisi'],
      ['Temporal Stasis', 2.5, 'temporal stasis|ts|stasis'],
      ['Alexander Prime', 3, 'alex(?:ander)? prime|ap|sacrament'],
      ['Inception', 3.1, 'inception'],
      ['Wormhole', 3.2, 'wormhole'],
      ['Perfect Alexander', 4, 'perfect alex(?:ander)?|pa|final word'],
      ['Fate Calibration α', 4.1, 'fate calibration alpha|alpha|fca'],
      ['Fate Calibration β', 4.2, 'fate calibration beta|beta|fcb'],
      ['Enrage', 4.9, 'enrage'],
    ],
  },
  "Dragonsong's Reprise (Ultimate)": {
    phases: ['Door Boss', 'Thordan', 'Nidhogg', 'Eyes', 'Alt Thordan', 'Double Dragons', 'Dragon-king Thordan'],
    marks: [
      ['Door Boss', 1, 'door ?boss|adelphel|grinnaux|charibert|holiest'],
      ['Thordan', 2, 'thordan|knights|ultimate end'],
      ['Strength of the Ward', 2.1, 'strength(?: of the ward)?|sotw'],
      ['Sanctity of the Ward', 2.2, 'sanctity(?: of the ward)?|meteors?'],
      ['Nidhogg', 3, 'nidhogg|nid|dive from grace|dfg|geirskogul'],
      ['Eyes', 4, 'eyes|orbs|steep in rage'],
      ['Intermission', 4.5, 'intermission|int|spiral pierce'],
      ['Alt Thordan', 5, 'alt(?:ernate)? thordan'],
      ['Wrath of the Heavens', 5.1, 'wrath(?: of the heavens)?|woth'],
      ['Death of the Heavens', 5.2, 'death(?: of the heavens)?|doth'],
      ['Double Dragons', 6, 'double dragons?|hraesvelgr|hrae|dd|akh afah|hallowed wings|cauterize'],
      ['Wyrmsbreath 1', 6.1, 'wb ?1|wyrmsbreath 1|wyrmsbreath|wb'],
      ['Wroth Flames', 6.2, 'wroth(?: flames)?'],
      ['Wyrmsbreath 2', 6.3, 'wb ?2|wyrmsbreath 2'],
      ['Dragon-king Thordan', 7, 'dkt|dragon ?king(?: thordan)?|trinity|exaflares?|gigaflare|alternative end|morn afah|akh morn'],
      ['Enrage', 7.9, 'enrage'],
    ],
  },
  'The Omega Protocol (Ultimate)': {
    phases: ['Omega', 'Omega-M/F', 'Omega Reconfigured', 'Blue Screen', 'Run: Dynamis', 'Alpha Omega'],
    marks: [
      ['Program Loop', 1.1, 'program loop|loop'],
      ['Pantokrator', 1.2, 'pantokrator|panto'],
      ['Party Synergy', 2.1, 'party synergy|synergy'],
      ['Limitless Synergy', 2.2, 'limitless synergy|limitless|ls'],
      ['Hello World', 3.1, 'hello world|hw'],
      ['Monitors', 3.2, 'monitors?|oversampled'],
      ['Blue Screen', 4, 'blue ?screen|bsod'],
      ['Delta', 5.1, 'delta'],
      ['Sigma', 5.2, 'sigma'],
      ['Omega', 5.3, 'omega version'],
      ['Cosmo Memory', 6.1, 'alpha omega|cosmo memory'],
      ['Cosmo Arrow', 6.2, 'cosmo arrow|exasquares?'],
      ['Cosmo Dive', 6.3, 'cosmo dive'],
      ['Unlimited Wave Cannon', 6.4, 'unlimited wave cannon|uwc'],
      ['Cosmo Meteor', 6.5, 'cosmo meteor'],
      ['Magic Number', 6.6, 'magic numbers?'],
      ['Enrage', 6.9, 'enrage'],
    ],
  },
  'Futures Rewritten (Ultimate)': {
    phases: ['Fatebreaker', 'Usurper of Frost', 'Oracle of Darkness', 'Usurper & Oracle', 'Pandora'],
    marks: [
      ['Fatebreaker', 1, 'fatebreaker|cyclonic break|powder mark|burnished glory'],
      ['Utopian Sky', 1.1, 'utopian(?: sky)?'],
      ['Fall of Faith', 1.2, 'fall of faith|fof'],
      ['Diamond Dust', 2.1, 'diamond dust|dd|shiva'],
      ['Mirror Mirror', 2.2, 'mirror mirror|mirrors?'],
      ['Light Rampant', 2.3, 'light rampant|lr'],
      ['Intermission', 2.5, 'intermission|int|crystals'],
      ['Ultimate Relativity', 3.1, 'ultimate relativity|relativity|ur'],
      ['Apocalypse', 3.2, 'apocalypse|apoc'],
      ['Darklit Dragonsong', 4.1, 'darklit(?: dragonsong)?|darklight'],
      ['Crystallize Time', 4.2, 'crystallize time|ct'],
      ['Pandora', 5, 'pandora|fulgent blade|paradise regained|polarizing strikes?|wings dark and light'],
      ['Enrage', 5.9, 'enrage'],
    ],
  },
};
const RE_ULT_PHASE = /\b(?:p|ph|phase) ?([1-9])( ?enrage)?\b/g;  // "P3", "phase 3", "p1 enrage"
const RE_ULT_CLEAR = /\b(?:c4[1-8]|c4me|clear|kill|(?:in)?to (?:the )?end)\b/g;  // "C41" = a clear for one
const RE_ULT_FARM = /\b(?:totems?|towtem|reclears?|farm(?:ing)?|weekly|speed ?runs?|mounts?)\b/;
const RE_ULT_FRESH = /\b(?:fresh|blind|first time|new to (?:the )?fight)\b/;

function ultReady_() {
  return botReady_() && /^\d{17,20}$/.test(ULT_CHANNEL_ID);
}

function isUltimate_(l) {
  return /\(Ultimate\)$/.test(l.duty);
}

/**
 * Where a party is, going by its listing text: {rank, label}. The earliest point it mentions, to the
 * furthest ("P3 · Apocalypse → P4 · Darklit Dragonsong", "P4 · Crystallize Time → clear"); rank orders
 * the board. Clear parties, static recruiting, reclears and listings that don't say come after the prog.
 */
function ultPhase_(l) {
  const info = ULT_PHASES[l.duty] || {phases: [], marks: []};
  const text = l.description.toLowerCase();
  const named = n => `P${n}` + (info.phases[n - 1] ? ` · ${info.phases[n - 1]}` : '');
  const found = [];
  const add = (m, mark) => found.push(Object.assign({at: m.index, end: m.index + m[0].length}, mark));
  for (const [what, where, pattern] of info.marks) {
    const label = where % 1 === 0.5 ? what : `P${Math.floor(where)} · ${what}`;
    for (const m of text.matchAll(new RegExp(`\\b(?:${pattern})\\b`, 'g'))) add(m, {where, label});
  }
  for (const m of text.matchAll(RE_ULT_PHASE)) {
    const n = Number(m[1]);
    add(m, m[2] ? {where: n + 0.9, label: `P${n} · Enrage`} : {where: n, label: named(n), bare: n});
  }
  for (const m of text.matchAll(RE_ULT_CLEAR)) add(m, {where: 99, label: 'clear'});
  const whole = found.filter(f => !found.some(g => g.at <= f.at && g.end >= f.end && g.end - g.at > f.end - f.at));
  // A plain "P3" next to one of P3's own mechanics adds nothing.
  const marks = whole.filter(f => !(f.bare && whole.some(g => !g.bare && g.where < 99 && g.where % 1 !== 0.5 && Math.floor(g.where) === f.bare)));
  const phases = marks.filter(m => m.where < 99);
  if (!phases.length) {
    if (RE_ULT_FARM.test(text) || (l.tags.includes('[Loot]') && l.tags.includes('[Duty Complete]'))) return {rank: 70, label: '🔁 Reclears / totems'};
    if (marks.length) return {rank: 50, label: '🏁 Clear party'};
    if (RE_ULT_FRESH.test(text)) return {rank: 1, label: named(1) + ' (fresh)'};
    if (/\bstatic\b/.test(text)) return {rank: 55, label: '📋 Static recruiting'};
    if (l.tags.includes('[Duty Completion]')) return {rank: 50, label: '🏁 Clear party'};
    return {rank: 60, label: '❔ Phase not given'};
  }
  const lo = phases.reduce((a, b) => (b.where < a.where ? b : a));
  const hi = marks.reduce((a, b) => (b.where > a.where ? b : a));
  return {rank: lo.where, label: hi.label === lo.label ? lo.label : `${lo.label} → ${hi.label}`};
}

/** The ultimate board's first lines. */
function ultHeader_() {
  return `## ⚔️ Ultimate parties  ·  ${regionsOf_(DATA_CENTRES).join(' + ')}\n` +
         `-# Every ultimate in Party Finder ([xivpf.com](<${LISTINGS_URL}>)) with the phase it's on, read from the ` +
         'listing, earliest phase first  ·  💰 paying mercs  ·  🆕 listed in the last 10 min  ·  refreshes every minute';
}

/** The board's messages: the header, then a card per ultimate and region, as many per message as fit. */
function ultMessages_(ults, firstSeen, leaders, now) {
  const fights = {};
  for (const l of ults) (fights[l.duty] = fights[l.duty] || []).push(l);
  const order = duty => {
    const pin = PIN_TO_BOTTOM.findIndex(p => p.toLowerCase() === duty.toLowerCase());
    const i = ULT_ORDER.indexOf(duty);
    return pin >= 0 ? 100 + pin : i >= 0 ? i : 50;
  };
  const embeds = [];
  for (const duty of Object.keys(fights).sort((a, b) => order(a) - order(b) || a.localeCompare(b))) {
    for (const region of regionsOf_(DATA_CENTRES)) {
      const parties = fights[duty].filter(l => regionOf_(l.dc) === region);
      if (parties.length) embeds.push(ultEmbed_(duty, region, parties, {firstSeen, leaders, now}));
    }
  }
  const messages = [];
  let chars = 0;
  for (const e of embeds) {
    const n = embedChars_([e]);
    const last = messages[messages.length - 1];
    if (last && last.embeds.length < 10 && chars + n <= MAX_CHARS) {
      last.embeds.push(e);
      chars += n;
    } else {
      messages.push({content: '', embeds: [e], allowed_mentions: {parse: []}});
      chars = n;
    }
  }
  if (!messages.length) messages.push({content: '', embeds: [], allowed_mentions: {parse: []}});
  messages[0].content = ultHeader_() + (embeds.length ? '' : '\n\nNobody has an ultimate party up right now.');
  return messages;
}

/** One ultimate's parties on one region, earliest phase first. Shrinks to fit Discord's 4096 characters. */
function ultEmbed_(duty, region, parties, opts) {
  const sorted = parties.map(l => ({l, phase: ultPhase_(l)})).sort((a, b) =>
      a.phase.rank - b.phase.rank || opts.firstSeen(b.l) - opts.firstSeen(a.l) || listingKey(a.l).localeCompare(listingKey(b.l)));
  const title = `${duty.replace(/\s*\(Ultimate\)\s*$/, '')}  ·  ${REGION_FLAGS[region] || '🌐'} ${region}`;
  const n = parties.length;
  const levels = [[100, true, 99], [60, true, 99], [60, false, 99], [0, false, 99], [0, false, 25], [0, false, 10]];
  let description = '';
  for (const [descMax, links, maxRows] of levels) {
    const shown = sorted.slice(0, maxRows);
    const blocks = [`-# ${n} ${n === 1 ? 'party' : 'parties'}`];
    for (const {l, phase} of shown) blocks.push(ultPartyBlock_(l, phase, Object.assign({descMax, links}, opts)));
    if (n > shown.length) blocks.push(`*…and ${n - shown.length} more on [xivpf.com](${LISTINGS_URL})*`);
    description = blocks.join('\n\n');
    if (description.length <= 4000) break;
  }
  return {title, color: FIGHT_COLOURS[colourIndex_(duty)], description: description.slice(0, 4096)};
}

/** One party: where they are (bold), fill and open roles, data center, pay; their text; the /tell, links, and when it went up. */
function ultPartyBlock_(l, phase, opts) {
  const first = opts.firstSeen(l);
  const slots = openSlotsText_(l);
  const head = [`**${phase.label}**`, `${l.filled}/${l.total}` + (slots ? ` needs ${slots}` : ''), l.dc];
  if (isMerc(l)) head.push(`💰 ${maxPay(l) ? formatMillions(maxPay(l)) : 'paying'}`);
  const lines = [head.join('  ·  ') + (opts.now - first < NEW_FOR_MS ? '  🆕' : '')];
  if (opts.descMax > 0 && l.description) {
    const d = l.description.length > opts.descMax ? l.description.slice(0, opts.descMax - 1).trimEnd() + '…' : l.description;
    lines.push('> ' + escapeMarkdown(d));
  }
  const tail = ['`' + tellCommand(l.creator) + '`'];
  const links = opts.links ? profileLinks_(l, opts.leaders) : '';
  if (links) tail.push(links);
  tail.push(`listed <t:${Math.floor(first / 1000)}:R>`);
  lines.push(tail.join('  ·  '));
  return lines.join('\n');
}

/**
 * Keeps the ultimate board in ULT_CHANNEL_ID up to date: edits the messages that changed, posts or deletes
 * messages when it needs more or fewer, and posts it all again under anything people typed below it.
 * `recent` is the channel's latest messages.
 */
function updateUltBoard_(ults, recent, leaders, now, props, stored) {
  const seen = JSON.parse(stored.ultseen || '{}');  // party key hash -> [first seen, last seen], in seconds
  const nowS = Math.floor(now / 1000);
  const hashOf = l => shortHash_(listingKey(l)).slice(0, 10);
  for (const l of ults) seen[hashOf(l)] = [seen[hashOf(l)] ? seen[hashOf(l)][0] : nowS, nowS];
  for (const [h, [, last]] of Object.entries(seen)) if (nowS - last > FORGET_MS / 1000) delete seen[h];
  props.setProperty('ultseen', JSON.stringify(seen));
  const messages = ultMessages_(ults, l => seen[hashOf(l)][0] * 1000, leaders, now);

  const state = JSON.parse(stored.ult || 'null');
  const mine = state && state.channel === ULT_CHANNEL_ID;
  let ids = mine ? state.ids : [];
  let sigs = mine ? state.sigs : [];
  let me = mine ? state.me : null;  // the bot's user id, from its posts
  const save = () => props.setProperty('ult', JSON.stringify({channel: ULT_CHANNEL_ID, ids, sigs, me}));
  const path = `/channels/${ULT_CHANNEL_ID}/messages`;
  if (ids.length && me && recent.some(m => m.author && m.author.id !== me && laterId_(m.id, ids[0]))) {
    for (const id of ids) botSend_('delete', `${path}/${id}`);  // someone typed below it: it all moves down
    ids = [];
    sigs = [];
    save();
  }
  let i = 0;
  for (; i < Math.min(ids.length, messages.length); i++) {
    const sig = shortHash_(JSON.stringify(messages[i]));
    if (sigs[i] === sig) continue;
    if (!botSend_('patch', `${path}/${ids[i]}`, messages[i])) break;  // someone deleted it: it and the rest are posted again
    sigs[i] = sig;
    save();
  }
  for (const id of ids.slice(i)) botSend_('delete', `${path}/${id}`);  // not needed any more, or would be out of order
  ids = ids.slice(0, i);
  sigs = sigs.slice(0, i);
  save();
  for (; i < messages.length; i++) {
    const m = botSend_('post', path, messages[i]);
    ids.push(m.id);
    sigs.push(shortHash_(JSON.stringify(messages[i])));
    me = (m.author && m.author.id) || me;
    save();
  }
  // Anything else the bot posted here is out of date (a board whose ids got lost): delete it.
  const handled = new Set(ids.concat(mine ? state.ids : []));
  for (const m of recent) if (me && m.author && m.author.id === me && !handled.has(m.id)) botSend_('delete', `${path}/${m.id}`);
}

/** While the 🛑 is on, the ultimate board says so too; it's re-sent in full once the switch is off. */
function ultPauseNote_(paused, props) {
  const state = JSON.parse(props.getProperty('ult') || 'null');
  if (!ultReady_() || !state || state.channel !== ULT_CHANNEL_ID || !state.ids.length) return;
  const note = paused ? `\n-# ⏸️ Paused <t:${Math.floor(Date.now() / 1000)}:R>: not updating until the ${PAUSE_EMOJI} switch in the merc channel is off` : '';
  botSend_('patch', `/channels/${ULT_CHANNEL_ID}/messages/${state.ids[0]}`, {content: ultHeader_() + note, allowed_mentions: {parse: []}});
  state.sigs[0] = '';
  props.setProperty('ult', JSON.stringify(state));
}

/** Run from the editor: logs every ultimate listing with the phase the board reads from it. */
function showUltimatesNow() {
  const listings = parseListings(fetchListings_(), DATA_CENTRES).filter(isUltimate_);
  console.log(`${listings.length} ultimate listings on ${DATA_CENTRES.join(', ')}`);
  for (const l of listings) console.log(`${ultPhase_(l).label} | ${l.dc} | ${dutyDisplay(l)} | ${l.description}`);
}
