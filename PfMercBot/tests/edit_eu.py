p = 'E:/FFXIV-mods/PfMercBot/apps-script/Code.gs'
s = open(p, encoding='utf-8', newline='').read()


def rep(a, b, count=1):
    global s
    assert s.count(a) == count, (a, s.count(a))
    s = s.replace(a, b)


rep(r"""  const e = {title: '💰  NA Merc Board', url: LISTINGS_URL, color: GOLD, thumbnail: {url: GIL_ICON},
             footer: {text: 'Paying Party Finder listings · data from xivpf.com, FFLogs and the Lodestone'}};
  if (!parties.length) {
    e.description = 'Nobody on NA is paying for mercs right now.';
    return e;
  }
  const n = parties.length;
  const best = Math.max(...parties.map(maxPay));
  const perDc = DATA_CENTRES.map(dc => `${dc} **${parties.filter(l => l.dc === dc).length}**`).join('  ·  ');
  const legend = (fflogsReady_() ? '✅ leader has cleared  ·  📈 leader\'s best pull  ·  ' : '') + '🆕 new in the last 10 min';
  e.description = `### ${n} ${n === 1 ? 'party' : 'parties'} paying for help` +
                  (best ? `\nBest offer **${formatMillions(best)}**` : '') + `\n🌐 ${perDc}\n-# ${legend}`;
  return e;""", r"""  const regions = regionsOf_(DATA_CENTRES);
  const e = {title: `💰  ${regions.join(' + ')} Merc Board`, url: LISTINGS_URL, color: GOLD, thumbnail: {url: GIL_ICON},
             footer: {text: 'Paying Party Finder listings · data from xivpf.com, FFLogs and the Lodestone'}};
  if (!parties.length) {
    e.description = `Nobody on ${regions.join(' or ')} is paying for mercs right now.`;
    return e;
  }
  const n = parties.length;
  const best = Math.max(...parties.map(maxPay));
  const perDc = regions.map(r => `${REGION_FLAGS[r] || '🌐'} ` + DATA_CENTRES.filter(dc => regionOf_(dc) === r)
      .map(dc => `${dc} **${parties.filter(l => l.dc === dc).length}**`).join('  ·  ')).join('\n');
  const legend = (fflogsReady_() ? '✅ leader has cleared  ·  📈 leader\'s best pull  ·  ' : '') + '🆕 new in the last 10 min';
  e.description = `### ${n} ${n === 1 ? 'party' : 'parties'} paying for help` +
                  (best ? `\nBest offer **${formatMillions(best)}**` : '') + `\n${perDc}\n-# ${legend}`;
  return e;""")
rep("""/** One header embed plus one embed per fight""", """/** The data center's region: 'NA', 'EU' (REGIONS), or the data center itself if it's not in there. */
function regionOf_(dc) {
  return REGIONS[dc] || dc;
}

/** The regions of these data centers, in order, each once. */
function regionsOf_(dcs) {
  return [...new Set(dcs.map(regionOf_))];
}

/** "🇪🇺 Light": the data center with its region's flag. */
function dcText_(dc) {
  const flag = REGION_FLAGS[regionOf_(dc)];
  return flag ? `${flag} ${dc}` : dc;
}

/** One header embed plus one embed per fight""")
rep("""  const head = [`💰 ${pay ? formatMillions(pay) : '?'}`, `${l.filled}/${l.total}`, l.dc];""",
    """  const head = [`💰 ${pay ? formatMillions(pay) : '?'}`, `${l.filled}/${l.total}`, dcText_(l.dc)];""")
rep("""  links.push(`[FFLogs](https://www.fflogs.com/character/na/${encodeURIComponent(world.toLowerCase())}/${encodeURIComponent(name)})`);""",
    """  const region = (REGIONS[l.dc] || 'NA').toLowerCase();
  links.push(`[FFLogs](https://www.fflogs.com/character/${region}/${encodeURIComponent(world.toLowerCase())}/${encodeURIComponent(name)})`);""")
rep("""  if (changed) {
    const keys = Object.keys(ids);
    for (const k of keys.slice(0, Math.max(0, keys.length - 150))) delete ids[k];  // remember the newest 150
    props.setProperty('lodestone', JSON.stringify(ids));
  }""", """  if (changed) {
    const keys = Object.keys(ids);  // oldest first
    while (keys.length && JSON.stringify(ids).length > 8000) delete ids[keys.shift()];  // what fits in a property
    props.setProperty('lodestone', JSON.stringify(ids));
  }""")
rep("""const PROG_QUERY = `query($name: String, $server: String, $enc: Int, $limit: Int, $page: Int) {
  characterData { character(name: $name, serverSlug: $server, serverRegion: "NA") {""",
    """const PROG_QUERY = `query($name: String, $server: String, $region: String, $enc: Int, $limit: Int, $page: Int) {
  characterData { character(name: $name, serverSlug: $server, serverRegion: $region) {""")
rep("""    todo.push([l, {name, server: world.toLowerCase(), enc}]);""",
    """    todo.push([l, {name, server: world.toLowerCase(), region: REGIONS[l.dc] || 'NA', enc}]);""")
rep(r"""  const l = parseListings(fetchListings_(), NA_DATA_CENTRES).filter(isMerc).find(x => /\(Ultimate\)/.test(x.duty));
  if (!l) return console.log('No ultimate merc listing on NA right now to test with.');""",
    r"""  const l = parseListings(fetchListings_(), DATA_CENTRES).filter(isMerc).find(x => /\(Ultimate\)/.test(x.duty));
  if (!l) return console.log('No ultimate merc listing right now to test with.');""")
rep("""  const [found] = fetchProg_(token, [{name, server: world.toLowerCase(), enc}]);""",
    """  const [found] = fetchProg_(token, [{name, server: world.toLowerCase(), region: REGIONS[l.dc] || 'NA', enc}]);""")
rep("""  for (const l of board.length ? board : parseListings(fetchListings_(), NA_DATA_CENTRES).filter(isMerc)) {""",
    """  for (const l of board.length ? board : parseListings(fetchListings_(), DATA_CENTRES).filter(isMerc)) {""")
rep("""    const [f] = fetchProg_(token, [{name, server: world.toLowerCase(), enc}]);""",
    """    const [f] = fetchProg_(token, [{name, server: world.toLowerCase(), region: REGIONS[l.dc] || 'NA', enc}]);""")
rep("""  const lines = [`<@${PING_USER_ID}> 💰 **${formatMillions(maxPay(l))}**  ·  ${fightName_(l)}  ·  ${l.dc}  ·  ${l.filled}/${l.total}`];""",
    """  const lines = [`<@${PING_USER_ID}> 💰 **${formatMillions(maxPay(l))}**  ·  ${fightName_(l)}  ·  ${dcText_(l.dc)}  ·  ${l.filled}/${l.total}`];""")
open(p, 'w', encoding='utf-8', newline='').write(s)
print('ok')
