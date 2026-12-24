using WipeTally;

// usage: dotnet run -- <score|report|show|learn> [options]
//   report             one line for every wipe: the cause and who (jobs only)
//   score              judge every wipe with what was known before it, compare with who owned up
//   show <n> [day]     print wipes that have an answer: what happened, the prediction, who it was (jobs only)
//   (add --others: know the fights from the other days; --cold: learn nothing on the way; --no-strategies; --lists-only: leave attacks.json out)
//   misses             the answered wipes where somebody else was named first (jobs only)
//   versus <index> <old WipeTally.dll> <verdicts.json...>   compare with somebody else's judgement of the wipes from `evidence`
//   facts <out.jsonl>  what speaks for and against everyone, for tools/ranking (jobs only)
//   why <"Dec 18 18:36"...>   the whole verdict for these pulls (jobs only)
//   look <"Dec 18 18:36"> [from to]   every attack of one pull, and where everyone stood (jobs only)
//   learn <out.json>   learn how each attack normally goes, for the plugin to start with
//   fflogs <out.json> learn from public pulls through the official FFLogs API (key: tools/fflogs/key.py); nothing of them is kept
//   (--per 60: how many pulls of each fight; --fights 968;1122: only these; --base <learned.json>: on top of that)
// --folder <a;b>: other folders with logs than your own
var options = args;
args = args.TakeWhile(a => !a.StartsWith("--")).ToArray();
var mode = args.Length > 0 ? args[0] : "score";
if (mode == "names")
{
    // names <out.json>: every action's English name by its number in hex, for tools/strategies/check.py
    File.WriteAllText(args[1], System.Text.Json.JsonSerializer.Serialize(new GameSheets().Actions.ToDictionary(a => a.Key.ToString("X"), a => a.Value)));
    return;
}

var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Advanced Combat Tracker\FFXIVLogs");
var folders = options.Contains("--folder") ? options[Array.IndexOf(options, "--folder") + 1].Split(';') : [folder];
// --frozen: only the pulls that were read before.
PullCache.Frozen = options.Contains("--frozen");
var pulls = mode == "fflogs" ? [] : folders.SelectMany(PullCache.Read).OrderBy(p => p.Start).ToList();
// --fflogs <file.json> <territory> <name>: saved FFLogs events instead of combat logs.
if (options.Contains("--fflogs"))
{
    var i = Array.IndexOf(options, "--fflogs");
    pulls = new FflogsJson(new GameSheets()).Read(options[i + 1], uint.Parse(options[i + 2]), options[i + 3]);
}


// The picks made by hand in the plugin.
var bookFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"XIVLauncher\pluginConfigs\WipeTally\wipes.json");
var picked = new Dictionary<ReplayedPull, HashSet<string>>();
foreach (var record in TallyBook.Load(bookFile).Records.Where(r => r.Blamed.Count > 0))
{
    var pull = pulls.Where(p => p.Wiped).MinBy(p => Math.Abs((p.End - record.Time).TotalSeconds));
    if (pull != null && Math.Abs((pull.End - record.Time).TotalSeconds) < 90)
        picked[pull] = record.Blamed.ToHashSet();
}

// --cold: as in a fight nobody here has logged yet. --lists-only: without the attack kinds from BossMod Reborn.
// --others: as in a fight known from other days: each day is judged with what the other days taught.
var cold = options.Contains("--cold");
var others = options.Contains("--others");
string Data(string name) => Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "WipeTally", "Data", name);
FightKnowledge Fresh()
{
    // --base <learned.json>: start from what other pulls taught (as the plugin does with its own fights.json).
    var fresh = new FightKnowledge();
    if (options.Contains("--base"))
        using (var start = File.OpenRead(options[Array.IndexOf(options, "--base") + 1]))
            fresh = FightKnowledge.Load(start);
    using (var lists = File.OpenRead(Data("mistakes.json")))
        fresh.LoadLists(lists);
    if (!options.Contains("--lists-only"))
        using (var attacks = File.OpenRead(Data("attacks.json")))
            fresh.LoadAttacks(attacks);
    if (!options.Contains("--no-strategies") && File.Exists(Data("strategies.json")))
        using (var strategies = File.OpenRead(Data("strategies.json")))
            fresh.LoadStrategies(strategies);
    if (!options.Contains("--rules-only") && File.Exists(Data("ranking.json")))
        using (var ranking = File.OpenRead(Data("ranking.json")))
            fresh.Ranking = Ranking.Load(ranking);
    return fresh;
}

var known = Fresh();

// One line of numbers about a judged wipe.
string FactsLine(ReplayedPull pull, Verdict described, IReadOnlyCollection<string> answer)
{
    // For tools/ranking: the numbers for everyone, by job. No names.
    var tags = pull.Log.Party.Select((p, i) => (p.Key, Tag: pull.Log.Party.Count(q => q.Job == p.Job) == 1 ? p.Job : p.Job + (pull.Log.Party.Take(i + 1).Count(q => q.Job == p.Job)))).ToDictionary(p => p.Key, p => p.Tag);
    tags[""] = "nobody";
    return System.Text.Json.JsonSerializer.Serialize(new
    {
        start = pull.Start.ToString("o"), zone = pull.Zone, territory = pull.Log.Territory, cause = described.Cause.ToString(), certain = described.Certain, order = described.Suspects.Select(x => new { who = tags.GetValueOrDefault(x.Who, "?"), percent = x.Percent }).ToArray(), attack = described.Attack, text = Hide(pull, described.Text),
        answer = answer.Select(a => tags.GetValueOrDefault(a, "?")).ToArray(), facts = described.Facts.ToDictionary(f => tags[f.Key], f => f.Value.Select(v => Math.Round(v, 4)).ToArray()),
    });
}

string Option(string name, string otherwise) => options.Contains(name) ? options[Array.IndexOf(options, name) + 1] : otherwise;
if (mode == "fflogs")
{
    var home = Option("--home", @"E:\wipetally-logs");
    var api = new FflogsApi(new GameSheets(), Path.Combine(home, "fflogs_key.json"), Option("--host", "https://www.fflogs.com"), Console.WriteLine);
    var wanted = Option("--fights", "") is { Length: > 0 } list ? list.Split(';').Select(uint.Parse).ToHashSet() : known.StrategyTerritories.Where(t => t != 1241).ToHashSet();
    var per = int.Parse(Option("--per", "60"));
    // Which pulls were read already: only their numbers.
    var doneFile = Path.Combine(home, "fflogs_done.txt");
    var done = File.Exists(doneFile) ? File.ReadAllLines(doneFile).ToHashSet() : new();
    var count = wanted.ToDictionary(t => t, t => done.Count(d => d.EndsWith($" {t}")));
    var dice = new Random(1223);
    // --blind <folder>: nothing is learned; one wipe of each report, the plugin's answers written down first, then the evidence.
    var blind = Option("--blind", "");
    if (blind.Length > 0)
        foreach (var t in wanted)
            count[t] = 0;
    var locked = new List<string> { System.Text.Json.JsonSerializer.Serialize(new { names = FaultFinder.FactNames }) };
    var (read, crashed) = (0, 0);
    // What the plugin says about them, counted only: cause and attack per fight.
    var said = new Dictionary<string, int>();
    var sure = 0;
    void Store()
    {
        using var file = File.Create(args[1]);
        known.Save(file);
    }

    // Where fights were found before (the tier's number and the week): there first, the search takes long for old ones.
    var placesFile = Path.Combine(home, "fflogs_places.txt");
    var known2 = File.Exists(placesFile) ? File.ReadAllLines(placesFile).Select(l => l.Split('|')).Where(p => wanted.Contains(uint.Parse(p[0]))).Select(p => long.Parse(p[1])).Distinct().ToList() : [];
    api.Waits = blind.Length == 0;
    // --again <file with "code fight territory" lines>: exactly these, for judging the same wipes with a better reader.
    if (Option("--again", "") is { Length: > 0 } againFile)
    {
        foreach (var p in File.ReadAllLines(againFile).Select(l => l.Split(' ')).Where(p => p.Length == 3))
        {
            try
            {
                if (api.Again(p[0], long.Parse(p[1]), uint.Parse(p[2])) is not { } pull || FaultFinder.Judge(pull.Log, known) is not { } answer)
                    continue;
                read++;
                locked.Add(FactsLine(pull, answer, []));
                pulls.Add(pull);
            }
            catch (OperationCanceledException e)
            {
                Console.WriteLine($"stopped: {e.Message}");
                break;
            }
        }

        Directory.CreateDirectory(blind);
        File.WriteAllLines(Path.Combine(blind, "locked.jsonl"), locked);
        Console.WriteLine($"{read} pulls read again, {api.Points.Spent:0} points used");
        return;
    }

    try
    {
    foreach (var (zone, name) in api.Zones().OrderByDescending(z => known2.Contains(z.Id)).ToList())
    {
        if (count.All(c => c.Value >= per))
            break;
        // The rest is too rare to be worth it: old tiers are only looked through while reading makes up most of the cost.
        if (api.Searching > 250 && api.Searching > api.Reading * 0.4)
        {
            Console.WriteLine($"stopped looking; short: {string.Join(", ", count.Where(c => c.Value < per).Select(c => $"{c.Key} {c.Value}"))}");
            break;
        }

        // Weeks spread over the last three years, so that many groups and strategies are in it; a tier without any of these fights is left at once.
        var found = false;
        for (var week = 0; week < 26 && (found || week < 4); week++)
        {
            var to = DateTime.UtcNow.AddDays(week < 2 ? -7 * week : -dice.Next(14, 1095));
            var (fights, _) = api.Reports(zone, to.AddDays(-7), to, 1 + dice.Next(3), wanted);
            var here = fights.Select(f => f.Territory).ToHashSet();
            found |= here.Count > 0;
            foreach (var t in here)
                File.AppendAllText(placesFile, $"{t}|{zone}|{to:yyyy-MM-dd}\n");
            // From one report the pulls that got furthest and one clear: enough to see how that group does it.
            foreach (var group in fights.GroupBy(f => (f.Code, f.Territory)))
            {
                foreach (var f in group.Where(f => !f.Kill && f.End - f.Start > 45_000).OrderByDescending(f => blind.Length > 0 ? dice.Next() : f.End - f.Start).Take(blind.Length > 0 ? 1 : 4).Concat(group.Where(f => f.Kill && blind.Length == 0).Take(1)))
                {
                    var tag = $"{f.Code} {f.Id} {f.Territory}";
                    if (count[f.Territory] >= per || done.Contains(tag))
                        continue;
                    if (api.Read(f) is not { } pull || pull.Log.Party.Count is not (4 or 8) || pull.Log.Tracks.Count < pull.Log.Party.Count)
                        continue;
                    if (blind.Length > 0)
                    {
                        if (pull.Log.Deaths.Count < 3 || FaultFinder.Judge(pull.Log, known) is not { } answer)
                            continue;
                        locked.Add(FactsLine(pull, answer, []));
                        pulls.Add(pull);
                        done.Add(tag);
                        File.AppendAllText(doneFile, tag + "\n");
                        count[f.Territory]++;
                        read++;
                        continue;
                    }

                    try
                    {
                        if (pull.Wiped && FaultFinder.Judge(pull.Log, known) is { } verdict)
                        {
                            var what = $"{f.Territory}|{verdict.Cause}|{verdict.Attack:X}|{(verdict.Suspects.FirstOrDefault()?.Who.Length > 0 ? "someone" : "nobody")}|{(verdict.Suspects.FirstOrDefault()?.Percent ?? 0) / 20 * 20}";
                            said[what] = said.GetValueOrDefault(what) + 1;
                            sure += verdict.Certain ? 1 : 0;
                        }
                    }
                    catch (Exception e)
                    {
                        crashed++;
                        Console.WriteLine($"judging failed in {f.Zone}: {e.GetType().Name} {e.StackTrace?.Split('\n')[0].Trim()}");
                    }

                    known.Learn(pull.Log);
                    done.Add(tag);
                    File.AppendAllText(doneFile, tag + "\n");
                    count[f.Territory]++;
                    if (++read % 20 == 0)
                    {
                        Store();
                        File.WriteAllLines(args[1] + ".said.txt", said.OrderByDescending(x => x.Value).Select(x => $"{x.Value}|{x.Key}"));
                        Console.WriteLine($"{read} pulls read, {sure} almost certain, {crashed} failed, {api.Points.Spent:0} of {api.Points.Limit:0} points; {string.Join(", ", count.Where(c => c.Value > 0).Select(c => $"{c.Key}: {c.Value}"))}");
                    }
                }
            }

            if (here.Count > 0 && here.All(t => count[t] >= per))
                break;
        }

        if (found)
            Console.WriteLine($"{name}: done ({api.Searching:0} points for searching, {api.Reading:0} for reading so far)");
    }
    }
    // Whatever ends it, what was read so far is used.
    catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or HttpRequestException)
    {
        Console.WriteLine($"stopped: {e.Message}");
    }

    Console.WriteLine($"{api.Points.Spent:0} of {api.Points.Limit:0} points used");
    Console.WriteLine($"{read} pulls read, {crashed} could not be judged; fights: {count.Count(c => c.Value > 0)} of {wanted.Count}");
    if (blind.Length == 0)
    {
        Store();
        File.WriteAllLines(args[1] + ".said.txt", said.OrderByDescending(x => x.Value).Select(x => $"{x.Value}|{x.Key}"));
        return;
    }

    Directory.CreateDirectory(blind);
    File.WriteAllLines(Path.Combine(blind, "locked.jsonl"), locked);
    (mode, args, options) = ("evidence", ["evidence", Path.Combine(blind, "evidence"), "99"], ["--per"]);
}

var wipes = pulls.Where(p => p.Wiped).ToList();
Console.WriteLine($"{pulls.Count} pulls, {wipes.Count} wipes, {pulls.Count(p => p.Cleared)} clears; " +
                  $"{wipes.Count(p => p.OwnedUp.Count > 0)} wipes where someone owned up, {picked.Count} picked by hand");

if (mode == "learn")
{
    foreach (var pull in pulls)
        known.Learn(pull.Log);
    // --trim: for shipping. Only fights with strategies or seen often, and only mechanics seen often enough to mean something.
    if (options.Contains("--trim"))
    {
        foreach (var t in known.Fights.Keys.Where(t => known.StrategyFor(t) == null || (pulls.Count(p => p.Log.Territory == t) < 2 && !options.Contains("--base"))).ToList())
        {
            known.Fights.Remove(t);
            known.Moments.Remove(t);
        }

        foreach (var fight in known.Moments.Values)
            foreach (var (key, moment) in fight.ToList())
            {
                if (moment.Clean < 4)
                    fight.Remove(key);
                else if (moment.Layouts.Count > 12)
                    moment.Layouts.RemoveRange(0, moment.Layouts.Count - 12);
            }
    }

    using var o = File.Create(args[1]);
    known.Save(o);
    Console.WriteLine($"{known.Fights.Count} fights, {known.Fights.Sum(f => f.Value.Count)} attacks -> {args[1]} ({o.Length:N0} bytes)");
    return;
}

string Job(ReplayedPull p, string key) => key.Length == 0 ? "(nobody)" : p.Log.Find(key)?.Job ?? "?";
string Hide(ReplayedPull p, string text)
{
    foreach (var x in p.Log.Party)
        text = text.Replace(x.Short, x.Job).Replace(x.Name, x.Job);
    return text;
}

if (mode == "evidence")
{
    // evidence <out folder> <how many>: wipes nobody owned up to, as text for somebody else to judge. No verdicts, no names.
    // evidence <folder> <how many> <earlier index>: others than those.
    var seen = args.Length > 3 ? File.ReadAllLines(args[3]).Select(l => l.Split('|')[1]).ToHashSet() : new();
    var pool = wipes.Where(p => !seen.Contains(p.Start.ToString("o")) && p.OwnedUp.Count == 0 && !picked.ContainsKey(p) && p.Log.Deaths.Count >= 3 && p.Log.Party.Count == 8 && p.Log.Tracks.Count == 8 && p.Log.Length > 25).ToList();
    var dice = new Random(args.Length > 3 ? 7 : 20261223);
    // --per: that many of each fight, fights with strategies only.
    var per = options.Contains("--per");
    if (per)
        pool = pool.GroupBy(p => (p.Log.Territory, Math.Round(p.Log.Length, 1), p.Log.Deaths.Count)).Select(g => g.First()).Where(p => known.StrategyFor(p.Log.Territory) != null).ToList();
    var some = per ? pool.GroupBy(p => p.Log.Territory).SelectMany(g => g.OrderBy(_ => dice.Next()).Take(int.Parse(args[2]))).ToList() : pool.GroupBy(p => p.Log.Territory).SelectMany(g => g.OrderBy(_ => dice.Next()).Take((int)Math.Ceiling(int.Parse(args[2]) * (g.Key == 887 ? 0.5 : g.Key == 1238 ? 0.4 : 0.05)))).ToList();
    // A few with a known answer among them, not marked as such, to see how far that somebody can be trusted.
    some.AddRange(wipes.Where(p => !seen.Contains(p.Start.ToString("o")) && (p.OwnedUp.Count > 0 || picked.ContainsKey(p)) && p.Log.Party.Count == 8 && p.Log.Tracks.Count == 8 && p.Log.Deaths.Count >= 3 && p.Log.Length > 25).OrderBy(_ => dice.Next()).Take(int.Parse(args[2]) / 4));
    some = some.OrderBy(_ => dice.Next()).ToList();
    Directory.CreateDirectory(args[1]);
    var n = 0;
    foreach (var p in some)
    {
        var log = p.Log;
        known.GiveNames(log);
        var tag = log.Party.ToDictionary(x => x.Key, x => log.Party.Count(y => y.Job == x.Job) == 1 ? x.Job : x.Job + (log.Party.Where(y => y.Job == x.Job).ToList().IndexOf(x) + 1));
        string T(string key) => tag.GetValueOrDefault(key, "?");
        var deaths = log.Deaths.OrderBy(d => d.At).ToList();
        var first = deaths.Count - 1;
        while (first > 0 && deaths[first].At - deaths[first - 1].At <= 10)
            first--;
        var (t0, t1) = (deaths[first].At - 32, Math.Min(log.Length + 1, deaths[first].At + 12));
        string Where(string key, double at) => log.IsDead(key, at) ? "dead" : log.Where(key, at) is { } s ? $"{s.X:0.0},{s.Y:0.0}" : "?";
        var lines = new List<(double At, string Text)>();
        foreach (var w in Wave.Of(log).Where(w => w.At >= t0 && w.At <= t1))
        {
            lines.Add((w.At, (w.Name.Length > 0 ? $"ATTACK {w.Name} [{w.Id:X}], time {w.Nth} in the pull: " : "auto-attack ") + string.Join(" ", w.Actions.Select(a =>
                $"<{a.Source}{(a.SourceHpPercent > 0 && w.Name.Length > 0 && a.SourceMaxHp > 1000 ? $" ({a.SourceHpPercent:0.0}% HP)" : "")}{(a.From is { } o ? $" at {o.X:0},{o.Y:0}" : "")}{(a.Aimed.Length > 0 ? ", aimed at " + T(a.Aimed) : "")}{(a.Tethered.Length > 0 ? ", tethered to " + T(a.Tethered) : "")}{(a.SourceHpPercent is >= 0 and < 0.5 ? ", has no HP left, last hit by " + T(a.SourceHitBy) : "")}: " +
                (a.Targets.Count == 0 ? "hit nobody" : string.Join(", ", a.Targets.Select(t => $"{T(t.Who)} {(t.Damage < 0 ? "no damage" : $"{100 * t.Damage / Math.Max(1, t.MaxHp)}% dmg at {100 * t.Hp / Math.Max(1, t.MaxHp)}% HP")}{(w.Name.Length > 0 && t.Mitigation.Count > 0 ? " (" + string.Join("/", t.Mitigation.Select(m => m.Name).Distinct().Take(5)) + ")" : "")}"))) + ">"))));
            if (w.Name.Length > 0)
                lines.Add((w.At + 0.001, "    stood: " + string.Join("  ", log.Party.Select(x => $"{T(x.Key)} {Where(x.Key, w.At)}"))));
        }

        lines.AddRange(log.Deaths.Where(d => d.At <= t1).Select(d => (d.At, $"*** {T(d.Who)} DIED at {Where(d.Who, d.At - 0.02)}, HP before {100 * d.Hp / Math.Max(1, d.MaxHp)}%, debuffs: {string.Join(", ", d.Debuffs.Select(e => $"{e.Name} {e.Seconds:0}s"))}" +
            // What hit them last, also for deaths before the part that is written out, and who healed them.
            (d.At < t0 ? $"; last hits: {string.Join(", ", log.Actions.Where(a => a.At > d.At - 5 && a.At <= d.At + 0.1).SelectMany(a => a.Targets.Where(t => t.Who == d.Who && t.Damage > 0).Select(t => $"{(a.Name.Length > 0 ? a.Name : "auto")} {100 * t.Damage / Math.Max(1, t.MaxHp)}% at {100 * t.Hp / Math.Max(1, t.MaxHp)}% HP")).TakeLast(3))}" : "") +
            (log.Heals.Count > 0 ? $"; healing on them in the 10 s before: {string.Join(", ", log.Party.Where(x => x.Role == Role.Healer).Select(x => $"{T(x.Key)} {100 * log.Heals.Where(h => h.Who == x.Key && h.On == d.Who && h.At > d.At - 10 && h.At <= d.At).Sum(h => h.Amount) / Math.Max(1, d.MaxHp)}% of max HP"))}" : ""))));
        lines.AddRange(log.Raises.Where(d => d.At <= t1).Select(d => (d.At, $"{T(d.Who)} was raised")));
        lines.AddRange(log.Tethers.Where(d => d.At >= t0 && d.At <= t1).Select(d => (d.At, $"tether on {T(d.Who)}{(d.Other.Length > 0 ? " with " + T(d.Other) : "")}")));
        lines.AddRange(log.Markers.Where(d => d.At >= t0 - 15 && d.At <= t1).Select(d => (d.At, $"marker {d.Id:X} over {T(d.Who)}")));
        lines.AddRange(log.Effects.Where(d => d.At >= t0 && d.At <= t1).Select(d => (d.At, $"{T(d.Who)} got {d.Name} ({d.Seconds:0}s)")));
        lines.AddRange(log.Mitigation.Where(d => d.At >= t0 && d.At <= t1).Select(d => (d.At, $"{T(d.Who)} used {d.Action}")));
        lines.AddRange(log.Downs.Where(d => d.At >= t0 && d.At <= t1).Select(d => (d.At, $"{d.Name} was killed, last hit by {T(d.By)}")));
        if (log.Heals.Count > 0)
            for (var t = t0; t < t1; t += 8)
                lines.Add((t, $"    healing done {t:0}-{t + 8:0} s: {string.Join(", ", log.Party.Where(x => x.Role == Role.Healer).Select(x => $"{T(x.Key)} {log.Heals.Where(h => h.Who == x.Key && h.At >= t && h.At < t + 8).Sum(h => h.Amount) / 1000}k"))}"));
        n++;
        File.WriteAllText(Path.Combine(args[1], $"wipe{n:00}.txt"), $"{p.Zone}, wiped after {log.Length:0} s\nParty: {string.Join(", ", log.Party.Select(x => $"{T(x.Key)} ({x.Role})"))}\nMiddle of the arena: 100,100 (north is a smaller second number)\n\n" +
            string.Join("\n", lines.OrderBy(l => l.At).Select(l => $"{l.At,6:0.0} {l.Text}")) + "\n");
        // Which wipe it was, for scoring later.
        File.AppendAllText(Path.Combine(args[1], "..", "evidence_index.txt"), $"wipe{n:00}|{p.Start:o}|{string.Join(",", tag.Values)}\n");
    }

    Console.WriteLine($"{n} wipes out of {pool.Count}: {string.Join(", ", some.GroupBy(p => p.Zone).Select(g => $"{g.Key} {g.Count()}"))}");
    return;
}

if (mode == "zones")
{
    // zones: what is in these logs
    foreach (var z in pulls.GroupBy(p => (p.Log.Territory, p.Zone)).OrderByDescending(g => g.Count(p => p.Wiped)))
        Console.WriteLine($"{z.Key.Territory,5} {z.Key.Zone,-48} {z.Count(),4} pulls {z.Count(p => p.Wiped),4} wipes {z.Count(p => p.Cleared),3} clears   people {z.Max(p => p.Log.Party.Count)}   with places {z.Count(p => p.Log.Tracks.Count >= 4)}   strategies {(known.StrategyFor(z.Key.Territory) != null ? "yes" : "no")}");
    return;
}

if (mode == "look")
{
    // look "Dec 18 18:36" [from to]: every attack of one pull in that stretch, and where everyone stood (jobs only)
    var chosen = pulls.First(p => p.Start.ToString("MMM d HH:mm") == args[1]);
    var (a0, a1) = args.Length > 3 ? (double.Parse(args[2]), double.Parse(args[3])) : (chosen.Log.Length - 25, chosen.Log.Length);
    string Place(string key, double at) => chosen.Log.IsDead(key, at) ? "dead" : chosen.Log.Where(key, at) is { } s ? $"{s.X:0.0},{s.Y:0.0}" : "?";
    var lines = new List<(double At, string Text)>();
    foreach (var w in Wave.Of(chosen.Log).Where(w => w.At >= a0 && w.At <= a1))
    {
        lines.Add((w.At, $"{(w.Name.Length > 0 ? w.Name : "auto")}#{w.Id:X} [{known.KindOf(chosen.Log.Territory, w.Id)}] " + string.Join(" ", w.Actions.Select(a =>
            $"<{(a.From is { } o ? $"{o.X:0},{o.Y:0} f{a.Facing:0.0}" : "")}{(a.Aimed.Length > 0 ? " aim " + Job(chosen, a.Aimed) : "")}{(a.Tethered.Length > 0 ? " tether " + Job(chosen, a.Tethered) : "")}: " +
            string.Join(",", a.Targets.Select(t => $"{Job(chosen, t.Who)} {(t.Damage < 0 ? "-" : t.MaxHp > 0 ? 100 * t.Damage / t.MaxHp : 0)}")) + ">"))));
        if (w.Name.Length > 0)
            lines.Add((w.At + 0.001, "    at: " + string.Join("  ", chosen.Log.Party.Select(p => $"{p.Job}({Place(p.Key, w.At)})"))));
    }

    lines.AddRange(chosen.Log.Deaths.Where(d => d.At >= a0 && d.At <= a1).Select(d => (d.At, $"** {Job(chosen, d.Who)} DIED at {Place(d.Who, d.At - 0.01)}")));
    lines.AddRange(chosen.Log.Tethers.Where(d => d.At >= a0 && d.At <= a1).Select(d => (d.At, $"-- tether {Job(chosen, d.Who)} to {(d.Other.Length > 0 ? Job(chosen, d.Other) : $"{d.Enemy:X}")}")));
    lines.AddRange(chosen.Log.Markers.Where(d => d.At >= a0 && d.At <= a1).Select(d => (d.At, $"-- marker {d.Id:X} on {Job(chosen, d.Who)}")));
    lines.AddRange(chosen.Log.Downs.Where(d => d.At >= a0 && d.At <= a1).Select(d => (d.At, $"-- {d.Name} killed by {Job(chosen, d.By)}, last hit {d.SinceHit:0.0} s before")));
    lines.AddRange(chosen.Log.Effects.Where(d => d.At >= a0 && d.At <= a1).Select(d => (d.At, $"-- {Job(chosen, d.Who)} got {d.Name}#{d.Id:X} {d.Seconds:0}s")));
    lines.AddRange(chosen.Log.Mitigation.Where(d => d.At >= a0 && d.At <= a1).Select(d => (d.At, $"-- {Job(chosen, d.Who)} used {d.Action}")));
    foreach (var (at, text) in lines.OrderBy(l => l.At))
        Console.WriteLine($"{at,6:0.0} {text}");
    return;
}

var from = args.Length > 2 && mode == "show" ? DateTime.Parse(args[2]) : DateTime.MinValue;
var limit = mode == "show" && args.Length > 1 ? int.Parse(args[1]) : 0;
var taught = new List<WipeRecord>();
var withLessons = (First: 0, Two: 0);
var byAttack = new Dictionary<string, int>();
var causes = new Dictionary<Cause, int>();
var tests = new Dictionary<string, (int N, int Top1, int Top2, int Top3, int First, int Second, double Chance)>();
var split = new DateTime(2026, 12, 21, 6, 0, 0);
var sweep = new SortedDictionary<string, (int N, int Top1, int Top2)>(StringComparer.Ordinal);
if (mode == "versus")
    Versus.Start(args[1], args[2], args[3..], Data("mistakes.json"), Data("attacks.json"));
var factLines = new List<string>();
var times = new List<double>();
var day = DateTime.MinValue;
foreach (var pull in pulls)
{
    if (others && pull.Start.AddHours(-6).Date != day)
    {
        day = pull.Start.AddHours(-6).Date;
        known = Fresh();
        foreach (var p in pulls.Where(p => p.Start.AddHours(-6).Date != day))
            known.Learn(p.Log);
    }

    // Weights are only ever compared on the tuning days.
    var answer = picked.GetValueOrDefault(pull) ?? pull.OwnedUp;
    if (mode == "sweep" && pull.Wiped && pull.Start < split && answer.Count > 0)
    {
        var (halves, slips) = (FaultFinder.HalvesIn, FaultFinder.SlipWeight);
        foreach (var h in new[] { 0.5, 1, 2, 4 })
        foreach (var w in new[] { 0.2, 0.45, 0.8 })
        {
            (FaultFinder.HalvesIn, FaultFinder.SlipWeight) = (h, w);
            var order = FaultFinder.Judge(pull.Log, known)?.Suspects.Where(x => x.Who.Length > 0).Select(x => x.Who).ToList() ?? new();
            var key = $"halves in {h} s, slip {w}";
            var t = sweep.GetValueOrDefault(key);
            sweep[key] = (t.N + 1, t.Top1 + (order.Take(1).Any(answer.Contains) ? 1 : 0), t.Top2 + (order.Take(2).Any(answer.Contains) ? 1 : 0));
        }

        (FaultFinder.HalvesIn, FaultFinder.SlipWeight) = (halves, slips);
    }

    var clock = System.Diagnostics.Stopwatch.StartNew();
    var judged = pull.Wiped ? FaultFinder.Judge(pull.Log, known) : null;
    if (pull.Wiped)
        times.Add(clock.Elapsed.TotalMilliseconds);
    if (judged is { } verdict)
    {
        causes[verdict.Cause] = causes.GetValueOrDefault(verdict.Cause) + 1;
        var attackKey = $"{verdict.Cause}:{known.Facts(pull.Log.Territory, verdict.Attack)?.Name ?? pull.Log.Actions.FirstOrDefault(a => a.Id == verdict.Attack)?.Name}#{verdict.Attack:X}";
        byAttack[attackKey] = byAttack.GetValueOrDefault(attackKey) + 1;
        var truth = picked.GetValueOrDefault(pull) ?? pull.OwnedUp;
        if (mode == "report")
        {
            Console.WriteLine($"{pull.Start:MMM d HH:mm} {pull.Log.Length,4:0}s  {verdict.Cause}: {Hide(pull, verdict.Text)}");
            Console.WriteLine($"      {string.Join(", ", verdict.Suspects.Take(3).Select(x => $"{Job(pull, x.Who)} {x.Percent}%"))}  | died: {string.Join(" ", pull.Log.Deaths.OrderBy(d => d.At).Take(5).Select(d => $"{Job(pull, d.Who)}@{d.At:0.0}"))}");
        }

        if (truth.Count > 0)
        {
            var named = verdict.Suspects.Where(s => s.Who.Length > 0).Select(s => s.Who).ToList();
            var first = pull.Log.Deaths.OrderBy(d => d.At).FirstOrDefault()?.Who ?? "";
            // The same wipes again, with what was learned from the earlier answers.
            var lesson = new WipeRecord { Territory = pull.Log.Territory, Party = pull.Log.Party.Select(p => new Person { Name = p.Key, Job = p.Job }).ToList(), Blamed = truth.ToList(), Guess = verdict };
            var leaned = FaultFinder.Judge(pull.Log, known)!;
            Lessons.Apply(leaned, pull.Log.Territory, pull.Log.Party.Select(p => (p.Key, p.Job)).ToList(), taught);
            taught.Add(lesson);
            var after = Lessons.Named(leaned);
            withLessons = (withLessons.First + (after.Take(1).Any(truth.Contains) ? 1 : 0), withLessons.Two + (after.Take(2).Any(truth.Contains) ? 1 : 0));
            if (mode == "misses" && !named.Take(1).Any(truth.Contains))
            {
                var at = named.FindIndex(truth.Contains) + 1;
                Console.WriteLine($"\n{pull.Start:MMM d HH:mm} {pull.Zone[4..12]} {pull.Log.Length:0}s  ANSWER {string.Join(",", truth.Select(t => Job(pull, t)))} (named {(at > 0 ? at + "." : "never")})  {string.Join(" / ", pull.Said.Select(x => Hide(pull, x)))}");
                Console.WriteLine($"   died: {string.Join(" ", pull.Log.Deaths.OrderBy(d => d.At).Take(6).Select(d => $"{Job(pull, d.Who)}@{d.At:0.0}"))}");
                foreach (var x in verdict.Suspects.Take(4))
                    Console.WriteLine($"   {x.Percent,3}% {Job(pull, x.Who)}  {Hide(pull, string.Join(" ; ", x.Reasons.Take(2)))}");
            }

            void Count(string set)
            {
                var t = tests.GetValueOrDefault(set);
                tests[set] = (t.N + 1, t.Top1 + (named.Take(1).Any(truth.Contains) ? 1 : 0), t.Top2 + (named.Take(2).Any(truth.Contains) ? 1 : 0),
                    t.Top3 + (named.Take(3).Any(truth.Contains) ? 1 : 0), t.First + (truth.Contains(first) ? 1 : 0),
                    t.Second + (pull.Log.Deaths.OrderBy(d => d.At).Select(d => d.Who).Distinct().Take(2).Any(truth.Contains) ? 1 : 0), t.Chance + ((double)truth.Count / pull.Log.Party.Count));
            }

            Count(pull.Start < split ? "tuned on (18-20 Dec)" : "held back (21-22 Dec)");
            Count("all");
            var top = verdict.Suspects.FirstOrDefault(x => x.Who.Length > 0)?.Percent ?? 0;
            Count(top >= 50 ? "top suspect 50%+" : top >= 30 ? "top suspect 30-49%" : "top suspect under 30%");
            Count(pull.Log.Party.Count > 0 && pull.Zone.Contains("Alexander") ? "fight: TEA" : "fight: others");
            if (limit > 0 && pull.Start >= from)
            {
                limit--;
                Console.WriteLine($"\n=== {pull.Start:MMM d HH:mm} {pull.Zone} {pull.Log.Length:0}s  ANSWER: {string.Join(",", truth.Select(t => Job(pull, t)))}  {(picked.ContainsKey(pull) ? "(picked)" : string.Join(" / ", pull.Said.Select(s => Hide(pull, s))))}");
                foreach (var d in pull.Log.Deaths.Take(5))
                {
                    var last = pull.Log.Actions.Where(a => a.At > d.At - 4 && a.At <= d.At + 0.3 && a.Targets.Any(t => t.Who == d.Who)).TakeLast(3)
                        .Select(a => { var t = a.Targets.First(x => x.Who == d.Who); return $"{a.Name}#{a.Id:X}@{a.At - d.At:0.0} n{a.Targets.Count} {t.Damage}/{t.Hp}/{t.MaxHp}{(a.Aimed.Length > 0 ? " aim " + Job(pull, a.Aimed) : "")}{(a.Tethered.Length > 0 ? " tether " + Job(pull, a.Tethered) : "")}"; });
                    Console.WriteLine($"  {d.At,6:0.0} {Job(pull, d.Who)} hp{d.Hp} [{string.Join(",", d.Debuffs.Select(e => $"{e.Name} {e.Seconds:0}"))}] {string.Join(" | ", last)}{(d.Fell > 2 ? $" fell {d.Fell:0}" : "")}");
                }

                Console.WriteLine($"  -> {verdict.Cause} at {verdict.AtSeconds}s: {Hide(pull, verdict.Text)}");
                foreach (var s in verdict.Suspects.Take(4))
                    Console.WriteLine($"     {s.Percent,3}% {Job(pull, s.Who)}  {Hide(pull, string.Join(" ; ", s.Reasons.Take(2)))}");
            }
        }
    }

    if (mode == "places" && pull.Wiped && answer.Count > 0 && pull.Log.Deaths.Count > 0)
    {
        // How far out of place the person who owned up was, against everyone else, in the attacks before the first death.
        var firstDeath = pull.Log.Deaths.Min(d => d.At);
        Console.WriteLine($"{pull.Start:MMM d HH:mm} {pull.Zone[4..12]} answer {string.Join(",", answer.Select(a => Job(pull, a)))}  first death {firstDeath:0.0}");
        foreach (var w in Wave.Of(pull.Log).Where(w => w.Name.Length > 0 && w.At > firstDeath - 9 && w.At < firstDeath + 6))
        {
            if (known.Moment(pull.Log.Territory, w) is not { } m)
                continue;
            var off = m.OutOfPlace(Kinds.Standing(pull.Log, w.At));
            Console.WriteLine($"   {w.At - firstDeath,5:0.0} {w.Name}#{w.Nth} (good {m.Clean}, {m.How}, for {m.For()}): {string.Join("  ", off.Where(x => x.Value > 1.5).OrderByDescending(x => x.Value).Select(x => $"{(answer.Contains(x.Key) ? "*" : "")}{Job(pull, x.Key)} {x.Value:0.0}"))}   of {off.Count}");
        }
    }

    if (mode == "why" && judged is { } explained && args.Skip(1).Contains(pull.Start.ToString("MMM d HH:mm")))
    {
        Console.WriteLine($"\n=== {pull.Start:MMM d HH:mm} {explained.Cause} at {explained.AtSeconds}: {Hide(pull, explained.Text)}");
        foreach (var x in explained.Suspects)
            Console.WriteLine($"  {x.Percent,3}% {Job(pull, x.Who)}  {Hide(pull, string.Join(" ;; ", x.Reasons))}");
        Console.WriteLine("  " + Hide(pull, string.Join("\n  ", explained.Story)));
    }

    if (mode == "facts" && judged is { } described)
    {
        factLines.Add(FactsLine(pull, described, answer));
    }

    if (mode == "versus")
        Versus.Add(pull, judged, answer, known);
    if (!cold)
        known.Learn(pull.Log);
}

if (mode == "versus")
{
    Versus.Print();
    return;
}

if (mode == "facts")
{
    File.WriteAllLines(args[1], factLines.Prepend(System.Text.Json.JsonSerializer.Serialize(new { names = FaultFinder.FactNames })));
    Console.WriteLine($"{factLines.Count} wipes -> {args[1]}");
    return;
}

Console.WriteLine();
Console.WriteLine("causes: " + string.Join(", ", causes.OrderByDescending(c => c.Value).Select(c => $"{c.Key} {c.Value}")));
times.Sort();
Console.WriteLine($"one wipe takes {times[times.Count / 2]:0} ms to judge, the slowest {times[^1]:0} ms");
foreach (var (key, t) in sweep)
    Console.WriteLine($"  {key}: first {t.Top1}/{t.N}, first two {t.Top2}/{t.N}");
if (mode is "causes" or "sweep")
    Console.WriteLine(string.Join("\n", byAttack.OrderByDescending(c => c.Value).Take(30).Select(c => $"  {c.Value,3} {c.Key}")));
foreach (var (set, t) in tests.OrderBy(t => t.Key))
    Console.WriteLine($"{set,-22} {t.N,3} wipes with an answer: named first {100.0 * t.Top1 / t.N:0}%, in the first two {100.0 * t.Top2 / t.N:0}%, in the first three {100.0 * t.Top3 / t.N:0}%  " +
                      $"(going by who died first {100.0 * t.First / t.N:0}%, first two to die {100.0 * t.Second / t.N:0}%, picking at random {100.0 * t.Chance / t.N:0}%)");
Console.WriteLine($"with lessons from the earlier answers: named first {withLessons.First}/{taught.Count}, in the first two {withLessons.Two}/{taught.Count}");
