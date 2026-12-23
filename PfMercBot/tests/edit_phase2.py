p = 'E:/FFXIV-mods/PfMercBot/apps-script/Code.gs'
s = open(p, encoding='utf-8', newline='').read()


def rep(a, b, count=1):
    global s
    assert s.count(a) == count, (a, s.count(a))
    s = s.replace(a, b)


rep("""      ['Annihilation', 4.3, 'annihilation|annie'],""", """      ['Annihilation', 4.3, 'ann?ihilation|annie|anni'],""")
rep("""      ['Intermission', 4.5, 'intermission|int|spiral pierce'],""", """      ['Intermission', 4.5, 'intermission|inter|int|spiral pierce'],""")
rep("""      ['Intermission', 2.5, 'intermission|int|crystals'],""", """      ['Intermission', 2.5, 'intermission|inter|int|crystals'],""")
rep("""const RE_ULT_PHASE = /\\b(?:p|ph|phase) ?([1-9])( ?enrage)?\\b/g;  // "P3", "phase 3", "p1 enrage\"""",
    """const RE_ULT_PHASE = /\\b(?:p|ph|phase) ?([1-9])( ?enrage)?\\b/g;  // "P3", "phase 3", "p1 enrage"
const RE_ULT_RANGE = /\\b(?:p|ph|phase) ?([1-9]) ?(?:-|~|to) ?(?:p|ph|phase)? ?([1-9])\\b/g;  // "P1-P3\"""")
rep("""const RE_ULT_FRESH = /\\b(?:fresh|blind|first time|new to (?:the )?fight)\\b/;""",
    """const RE_ULT_FRESH = /\\b(?:fresh|blind|first time|new to (?:the )?fight|from (?:the )?start)\\b/;
const RE_ULT_STRAT = /\\b(?:static|strat|using|use)\\s*$/;  // "static WB2" names a strat, not where they are""")
rep("""    for (const m of text.matchAll(new RegExp(`\\\\b(?:${pattern})\\\\b`, 'g'))) add(m, {where, label});
  }""", """    for (const m of text.matchAll(new RegExp(`\\\\b(?:${pattern})\\\\b`, 'g'))) {
      if (!RE_ULT_STRAT.test(text.slice(Math.max(0, m.index - 12), m.index))) add(m, {where, label});
    }
  }""")
rep("""  for (const m of text.matchAll(RE_ULT_CLEAR)) add(m, {where: 99, label: 'clear'});
  const whole = found.filter(f => !found.some(g => g.at <= f.at && g.end >= f.end && g.end - g.at > f.end - f.at));""",
    """  for (const m of text.matchAll(RE_ULT_RANGE)) {  // "P1-P3": both ends, unless they name a phase elsewhere
    add(m, {where: Number(m[1]), label: named(Number(m[1])), range: true});
    add(m, {where: Number(m[2]), label: named(Number(m[2])), range: true});
  }
  for (const m of text.matchAll(RE_ULT_CLEAR)) add(m, {where: 99, label: 'clear'});
  let whole = found.filter(f => !found.some(g => g.at <= f.at && g.end >= f.end && g.end - g.at > f.end - f.at));
  if (whole.some(f => !f.range && f.where < 99)) whole = whole.filter(f => !f.range);""")
rep("""  if (hi.label !== lo.label) return {rank: lo.where, label: `${lo.label} → ${hi.label}`};""",
    """  const samePhase = `P${Math.floor(lo.where)} · `;  // "P4 · Darklit Dragonsong → Crystallize Time"
  const to = hi.label.startsWith(samePhase) && lo.label.startsWith(samePhase) ? hi.label.slice(samePhase.length) : hi.label;
  if (hi.label !== lo.label) return {rank: lo.where, label: `${lo.label} → ${to}`};""")
open(p, 'w', encoding='utf-8', newline='').write(s)
print('ok')
