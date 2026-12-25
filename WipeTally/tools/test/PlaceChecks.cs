using System.Text;
using WipeTally;

/// <summary>Made-up pulls where the one at fault is not the one who died: places, strategies and mitigation plans.</summary>
public static class PlaceChecks
{
    private const uint Zone = 7;
    private static readonly string[] JobList = ["WAR", "PLD", "WHM", "SCH", "SAM", "DRG", "DNC", "BLM"];

    // Clock spots around the middle.
    private static (double X, double Y) Usual(int i) => (100 + (12 * Math.Sin(i * Math.PI / 4)), 100 + (12 * Math.Cos(i * Math.PI / 4)));

    private static PullLog Pull(Func<int, (double X, double Y)>? place = null)
    {
        var log = new PullLog { Territory = Zone, Length = 100 };
        for (var i = 0; i < 8; i++)
        {
            var job = JobList[i];
            log.Party.Add(new Fighter { Key = job, Name = job + " X", Job = job });
            var track = log.Tracks[job] = new Track();
            var (x, y) = (place ?? Usual)(i);
            for (var t = 0.0; t < 60; t += 0.5)
                track.Add(t, x, y);
        }

        Hit(log, 1, 99, "Opening", ["WAR"], 100, aimed: "WAR");
        return log;
    }

    private static EnemyAction Hit(PullLog log, double at, uint id, string name, string[] who, long damage, string aimed = "", string tethered = "",
        Spot? from = null, uint hp = 1000, string source = "Boss", double sourceHp = 80, string hitBy = "")
    {
        var action = new EnemyAction
        {
            At = at, Id = id, Name = name, Source = source, SourceMaxHp = 1_000_000, SourceId = (uint)(0x40000000 + log.Actions.Count), Aimed = aimed, Tethered = tethered,
            From = from ?? new Spot(100, 100), SourceHpPercent = sourceHp, SourceHitBy = hitBy,
            Targets = who.Select(w => new TargetSeen { Who = w, Damage = damage, Hp = hp, MaxHp = 1000 }).ToList(),
        };
        log.Actions.Add(action);
        return action;
    }

    private static void Die(PullLog log, double at, params string[] who)
    {
        foreach (var w in who)
            log.Deaths.Add(new DeathSeen { At = at, Who = w, Hp = 1000, MaxHp = 1000 });
    }

    public static void Run(Action<string, bool> check)
    {
        var known = new FightKnowledge();
        known.LoadLists(new MemoryStream(Encoding.UTF8.GetBytes("""{"7":{"actions":{"20":"single","21":"fail","51":"avoid"},"effects":{}}}""")));
        known.LoadStrategies(new MemoryStream(Encoding.UTF8.GetBytes("""
            {"7":{"fight":"Test","attacks":{
              "15":{"name":"Explosion","means":"A tower was left empty","blame":{"near":0.8,"nobody":0.2},"say":"One per tower"},
              "30":{"name":"Enumeration","share":3,"without":"tank"},
              "32":{"name":"Tethered Blow","for":"tank"},
              "34":{"name":"Echo","means":"The carrier was dead","blame":{"nobody":1},"carrier":"Compressed Water"},
              "36":{"name":"Gavel","means":"Wrong colour","blame":{"nobody":1}},
              "38":{"name":"First Cut","marked":["4F","51"]},
              "3A":{"name":"Cone","marked":["none"]},
              "42":{"name":"Doll Blast","twice":true},
              "93":{"name":"Doll Fed","below":25},
              "94":{"name":"Wave","nearest":true,"kind":"single"},
              "84":{"name":"Too Few","means":"A tower had too few","blame":{"near":0.8,"nobody":0.2}},
              "87":{"name":"Meteor","means":"Two lay too close","blame":{"nobody":1}},
              "85":{"name":"Spread","kind":"single","outer":["healer","ranged"],"ring":11}},
             "enraged":[{"source":"Chaser","means":"The shield was not broken","blame":{"tank":0.8,"nobody":0.2}}],
             "match":[{"at":"36","carried":"Verdict","needs":"Colour","moves":"dps","means":"had the wrong colour"}],
             "touch":[{"effect":"Colour","moves":"dps","means":"two colours met"}],
             "sides":[{"attacks":["44"],"effect":"Prey"}],
             "carried":[{"attack":"70","effect":"2BD"}],
             "inTurn":[{"attack":"80","order":["First in Line","Second in Line"],"what":"tower","also":["82"]},
                       {"attack":"81","order":["Second in Line","First in Line"],"hold":true,"alone":true,"out":10,"what":"tether"}],
             "trails":[{"attack":"86","failed":"87"}],
             "pairs":[{"attack":"90","effect":"Order","min":30,"like":"Assault","spot":13.7},{"attack":"90","effect":"Arrest","want":"near","max":5}],
             "rings":[{"attack":"91","effect":"Chain"}],
             "rows":[{"effect":"Locked","within":8.5,"attacks":["92"]}],
             "teams":[{"attack":"83","order":"AAB","each":2,"failed":"84","what":"team tower"}],
             "cones":[{"attack":"72","tower":"71","others":["73","74"],"odd":"left","baitOdd":["healer"],"baitEven":["healer","ranged"]}],
             "scripted":["63"],
             "plan":[{"name":"Big one","ids":["40"],"nth":0,"press":{"Reprisal":1,"Feint":1}}]}}
            """)));
        var text = new List<string>();

        void Case(string name, PullLog log, string first, string mustSay = "")
        {
            var verdict = FaultFinder.Judge(log, known);
            var named = verdict == null ? "" : Lessons.Named(verdict).FirstOrDefault() ?? "";
            var ok = named == first && (mustSay.Length == 0 || verdict!.Text.Contains(mustSay, StringComparison.OrdinalIgnoreCase));
            check($"places: {name}" + (ok ? "" : $" (got {verdict?.Cause}: {verdict?.Text} -> {string.Join(", ", verdict?.Suspects.Select(s => $"{s.Who} {s.Percent}") ?? [])})"), ok);
        }

        // Spread markers, one each, that went right six times.
        for (var i = 0; i < 6; i++)
        {
            var good = Pull();
            foreach (var job in JobList)
                Hit(good, 50, 20, "Spread", [job], 300, aimed: job);
            Hit(good, 55, 41, "Share", ["WAR", "PLD", "WHM", "SCH"], 300, aimed: "WHM");
            known.Learn(good);
        }

        var spread = known.Moments[Zone]["14#1"];
        check("places: learned where people stand, from good pulls only", spread is { Clean: 6, Layouts.Count: 6 });
        check("places: nobody is out of place when everyone stands as usual", spread.OutOfPlace(Kinds.Standing(Pull(), 50)).Values.All(v => v < 0.1));

        // DRG (5) stands with DNC (6); both are hit twice and DNC dies first.
        (double, double) Wrong(int i) => i == 5 ? Usual(6) : Usual(i);
        var off = spread.OutOfPlace(Kinds.Standing(Pull(Wrong), 50));
        check("places: only the one who moved is out of place", off["DRG"] > 5 && off.Where(o => o.Key != "DRG").All(o => o.Value < 1));
        // Everyone turned a quarter round except one: that one is wrong, though in the usual spot.
        off = spread.OutOfPlace(Kinds.Standing(Pull(i => i == 3 ? Usual(3) : Usual(i + 2)), 50));
        check("places: when all but one go to the other side, the one is out of place", off.Values.Count(v => v > 5) == 1);

        var log = Pull(Wrong);
        foreach (var job in JobList.Where(j => j is not ("DRG" or "DNC")))
            Hit(log, 50, 20, "Spread", [job], 300, aimed: job);
        Hit(log, 50, 20, "Spread", ["DNC", "DRG"], 700, aimed: "DNC");
        Hit(log, 50, 20, "Spread", ["DNC", "DRG"], 700, aimed: "DRG");
        Die(log, 50.5, "DNC");
        Die(log, 50.7, "DRG");
        Case("two overlap: the one who was in the wrong place, not the first to die", log, "DRG");

        // A tank's tether on a DPS.
        log = Pull();
        Hit(log, 50, 0x32, "Tethered Blow", ["PLD"], 300, aimed: "PLD", tethered: "PLD");
        Hit(log, 50, 0x32, "Tethered Blow", ["SAM"], 3000, aimed: "SAM", tethered: "SAM");
        Die(log, 50.5, "SAM");
        Case("a DPS had the tank's tether: the tank without one", log, "WAR", "tether");

        // Enumeration for three with two in it; DNC stands nearest, but a tank even nearer.
        log = Pull(i => i switch { 2 => (100, 88), 7 => (101, 88), 6 => (106, 90), 0 => (102, 90), _ => (80, 110 + i) });
        Hit(log, 50, 0x30, "Enumeration", ["WHM", "BLM"], 99999, aimed: "BLM", from: new Spot(100, 88));
        Die(log, 50.5, "WHM", "BLM");
        Case("one short in an enumeration: the nearest who belongs there, not a tank", log, "DNC", "too few");

        // An empty tower.
        log = Pull(i => i == 4 ? (112, 92) : (90, 100 + i));
        Hit(log, 50, 0x15, "Explosion", ["WAR", "PLD", "WHM", "SCH", "SAM", "DRG", "DNC", "BLM"], 5000, from: new Spot(115, 90));
        Die(log, 50.5, JobList);
        Case("an empty tower: whoever was nearest and free", log, "SAM", "tower was left empty");
        check("places: the usual way is shown", FaultFinder.Judge(log, known)!.Hint == "One per tower");

        // Limit Cut: the first cut is for mark 4F, and hits two others.
        log = Pull();
        log.Markers.Add(new MarkerSeen(40, "DRG", 0x4F));
        log.Markers.Add(new MarkerSeen(40, "SAM", 0x51));
        Hit(log, 50, 0x38, "First Cut", ["WHM", "SCH"], 2000, aimed: "WHM", from: new Spot(100, 100));
        Die(log, 50.5, "WHM", "SCH");
        Case("a numbered hit turned into two others: the one it was for", log, "DRG", "meant for");

        // Cones for people without a mark hit someone who has one.
        log = Pull();
        foreach (var job in new[] { "SAM", "DRG", "DNC", "BLM" })
            log.Markers.Add(new MarkerSeen(40, job, 0x159));
        foreach (var job in new[] { "WAR", "PLD", "WHM" })
            Hit(log, 50, 0x3A, "Cone", [job], 300, aimed: job);
        Hit(log, 50, 0x3A, "Cone", ["SCH", "DRG"], 1500, aimed: "SCH");
        Die(log, 50.5, "SCH");
        Case("a cone for unmarked people hit someone marked", log, "DRG", "without a marker");

        // Six carry a colour that fits; SAM does not.
        log = Pull();
        foreach (var (job, i) in JobList.Select((j, i) => (j, i)))
        {
            log.Effects.Add(new EffectGained(30, job, (uint)(800 + (i % 4)), "Verdict " + "ABCD"[i % 4], 60, 0));
            log.Effects.Add(new EffectGained(30, job, (uint)(900 + (i % 4)), "Colour " + (job == "SAM" ? 'B' : "ABCD"[i % 4]), 60, 0));
        }

        Hit(log, 50, 0x36, "Gavel", JobList, 0);
        Die(log, 52, JobList);
        Case("a wrong colour kills everyone: whoever had it", log, "SAM", "had the wrong colour");

        // The carrier died earlier because of a mistake; the echo kills others later.
        log = Pull();
        Hit(log, 40, 20, "Spread", ["BLM", "SAM"], 2000, aimed: "BLM");
        log.Deaths.Add(new DeathSeen { At = 40.5, Who = "BLM", Hp = 1000, MaxHp = 1000, Debuffs = [new EffectSeen(1, "Compressed Water", "", 5)] });
        Hit(log, 46, 0x34, "Echo", ["WAR", "PLD", "WHM", "SCH", "DRG", "DNC"], 5000);
        Die(log, 46.5, "WAR", "PLD", "WHM", "SCH", "DRG", "DNC");
        Case("set off by a dead carrier: back to what killed the carrier", log, FaultFinder.Judge(log, known)!.Suspects[0].Who is "BLM" or "SAM" ? FaultFinder.Judge(log, known)!.Suspects[0].Who : "BLM or SAM");

        // An enemy starts to hit five times as hard.
        log = Pull();
        for (var t = 5; t < 40; t += 3)
            Hit(log, t, 98, "", ["WAR"], 200, aimed: "WAR", source: "Chaser");
        Hit(log, 50, 98, "", ["WAR"], 1500, aimed: "WAR", source: "Chaser");
        Die(log, 50.5, "WAR");
        Case("an enemy got stronger: what the strategies say about it", log, "WAR", "shield was not broken");

        // An add killed that must live.
        log = Pull();
        var add = Hit(log, 50, 0x50, "Self-destruct", JobList, 9000, tethered: "BLM", from: new Spot(110, 100), source: "Doll", sourceHp: 0.001, hitBy: "SAM");
        add.SourceMaxHp = 40_000;
        Die(log, 50.5, JobList);
        Case("an add that must live was killed: whoever hit it last", log, "SAM", "was killed");

        // A raidwide without what the plan asks for.
        log = Pull();
        log.Mitigation.Add(new MitigationUsed(48, "WAR", "Reprisal"));
        log.Mitigation.Add(new MitigationUsed(30, "DRG", "Feint"));
        Hit(log, 50, 0x40, "Big One", JobList, 1050);
        Die(log, 50.5, "BLM");
        Case("a planned Feint was missing: whoever still had it", log, "SAM", "Feint");

        // The boss's cone goes through the group: the tank who held it.
        log = Pull();
        var swing = Hit(log, 48, 98, "", ["PLD"], 200, aimed: "PLD");
        Hit(log, 50, 0x21, "Frontal", ["SAM", "DRG", "DNC", "BLM", "SCH"], 1500, aimed: "SAM").SourceId = swing.SourceId;
        known.LoadLists(new MemoryStream(Encoding.UTF8.GetBytes("""{"7":{"actions":{"20":"single","33":"fail","51":"avoid"},"effects":{}}}""")));
        Die(log, 50.5, "SAM", "DRG", "DNC", "BLM", "SCH");
        Case("a cone through the group: the tank who had the boss", log, "PLD", "had Boss");

        check("places: called certain when the record shows it", FaultFinder.Judge(Tower(), known) is { Certain: true });
        check("places: not called certain when the group played on", FaultFinder.Judge(Tower(false), known) is { Certain: false });

        // Two tank hits at once, alone.
        log = Pull();
        Hit(log, 50, 0x60, "Swing", ["PLD"], 600, aimed: "PLD");
        Hit(log, 50, 0x61, "Strike", ["PLD"], 600, aimed: "PLD", source: "Hand");
        Die(log, 50.5, "PLD");
        Case("a tank alone in two hits without an invulnerability", log, "PLD", "at once");

        // Third and fourth on the wrong side.
        log = Pull(i => i is 0 or 2 or 4 or 6 or 3 ? (92, 98 + i) : (108, 98 + i));
        foreach (var (job, i) in new[] { "WAR", "PLD", "WHM", "SCH" }.Select((j, i) => (j, i)))
            log.Effects.Add(new EffectGained(36 + (i * 2.5), job, 41, "Prey", 60, 0));
        Hit(log, 50, 0x44, "Bow", ["WHM", "SAM", "DNC"], 3000, aimed: "DRG");
        Die(log, 50.5, "WHM", "SAM", "DNC");
        Case("fourth tether on the first side", log, "SCH", "wrong side");

        // Somebody took both blasts and took a neighbour along.
        log = Pull();
        Hit(log, 50, 0x42, "Doll Blast", ["SAM", "WHM"], 0, tethered: "BLM");
        Hit(log, 50, 0x42, "Doll Blast", ["SAM"], 0, tethered: "SAM");
        Die(log, 50.5, "DRG", "SAM");
        Case("two blasts on one person", log, "SAM", "stood in two");

        // Nobody has the number, because its owner was dead when they were given out.
        log = Pull();
        Hit(log, 30, 20, "Spread", ["BLM"], 2000, aimed: "BLM");
        Die(log, 30.5, "BLM");
        log.Markers.Add(new MarkerSeen(40, "DRG", 0x4F));
        Hit(log, 45, 0x38, "First Cut", ["DRG"], 300, aimed: "DRG");
        Hit(log, 50, 0x38, "First Cut", ["WHM", "SCH"], 2000, aimed: "WHM");
        Die(log, 50.5, "WHM", "SCH");
        Case("a number nobody has: back to the death before", log, "BLM");

        // Worn down, and one healer did nothing.
        log = Pull();
        for (var t = 40; t < 50; t++)
            log.Heals.Add(new HealSeen(t, "WHM", "DRG", 400));
        Hit(log, 50, 98, "", ["WAR"], 200, aimed: "WAR", hp: 150);
        Die(log, 50.5, "WAR");
        var worn = FaultFinder.Judge(log, known)!.Suspects;
        check("places: the healer who healed less carries more", worn.First(s => s.Who == "SCH").Percent > worn.First(s => s.Who == "WHM").Percent);

        PullLog Tower(bool ended = true)
        {
            var p = Pull();
            Hit(p, 50, 0x33, "Bad", ["SAM"], 3000, aimed: "SAM");
            Die(p, 50.6, "SAM");
            // The rest falls right after; without that it is a mistake, but not surely the end.
            if (ended)
                foreach (var (job, i) in new[] { "WAR", "PLD", "WHM", "SCH", "DRG" }.Select((j, i) => (j, i)))
                    Die(p, 53 + (i * 0.6), job);
            return p;
        }

        // Not cleansed, and one healer did more than the other.
        log = Pull();
        for (var t = 41; t < 45; t++)
            log.Mitigation.Add(new MitigationUsed(t, "WHM", "Esuna"));
        foreach (var job in new[] { "SAM", "DRG", "DNC", "BLM" })
            log.Deaths.Add(new DeathSeen { At = 50, Who = job, Hp = 1000, MaxHp = 1000, Debuffs = [new EffectSeen(700, "Throttle", "", 0.1, 0, true)] });
        Case("not cleansed: the healer who cleansed less", log, "SCH", "not cleansed");

        // A stack on whoever carries an effect: supports north-west, DPS south-east, and the carrier has to be with their half.
        PullLog Trap(double x, double y, bool killed = true)
        {
            var p = Pull(i => i == 6 ? (x, y) : i < 4 ? (95 + (i * 0.4), 95) : (104 + (i * 0.3), 105));
            p.Effects.Add(new EffectGained(40, "DNC", 0x2BD, "Trap", 10, 0));
            p.Effects.Add(new EffectGained(40, "WHM", 0x2BD, "Trap", 10, 0));
            if (killed)
                Hit(p, 50, 0x70, "Trap", ["WAR", "SCH"], 3000, aimed: "WAR");
            else
                Hit(p, 50, 0x70, "Trap", ["WAR", "SCH"], 100, aimed: "WAR");
            Die(p, killed ? 50.6 : 57, "WAR", "SCH");
            return p;
        }

        Case("a stack carried to the wrong half: the carrier", Trap(96, 99), "DNC", "from the rest of their half");
        Case("a stack carried away, deaths a little later without a hit", Trap(96, 99, false), "DNC", "from the rest of their half");
        check("places: a carrier with their half is not blamed for it", FaultFinder.Judge(Trap(105, 106), known) is { } fine && !fine.Text.Contains("rest of their half"));

        // A cone out of a tower: towers in the south, left is west when looking at the middle.
        PullLog Cone(string holder, (double, double) healer)
        {
            // WAR and SAM soak west, WHM and DRG east; SCH is the healer without a tower.
            var p = Pull(i => i switch { 0 => (94, 106), 4 => (95, 107), 2 => (106, 106), 5 => (107, 107), 3 => healer, 6 => (101, 103), 7 => (99, 103), _ => (100, 90) });
            Hit(p, 50, 0x71, "Tower", ["WAR", "SAM"], 100, aimed: "WAR", from: new Spot(94, 106));
            Hit(p, 50.05, 0x71, "Tower", ["WHM", "DRG"], 100, aimed: "WHM", from: new Spot(106, 106));
            foreach (var job in new[] { "WAR", "SAM", "WHM", "DRG" }.Where(j => j != holder))
                Hit(p, 50.6, job is "WHM" or "WAR" ? 0x73u : 0x74u, "Stack", [job], 100, aimed: job);
            Hit(p, 50.6, 0x72, "Cone", ["WHM", "DNC"], 3000, aimed: "WHM");
            Die(p, 51.2, "WHM", "DNC");
            return p;
        }

        Case("a cone nobody drew: the spare healer", Cone("SAM", (100, 112)), "SCH", "should have been nearest");
        Case("a cone in the wrong tower: whoever had it there", Cone("DRG", (100, 112)), "DRG", "it goes to the left one");

        // Things people do in turn, by a number they carry: the one who was due, whoever it killed.
        PullLog Line(string[] soaks, string[] holds, string[] caught)
        {
            var p = Pull();
            foreach (var (job, i) in new[] { "WAR", "SAM", "WHM", "DNC" }.Select((j, i) => (j, i)))
                p.Effects.Add(new EffectGained(30, job, (uint)(900 + (i / 2)), i < 2 ? "First in Line" : "Second in Line", 60, 0));
            foreach (var job in soaks)
                Hit(p, 50, 0x80, "Tower", [job], 100, aimed: job);
            foreach (var job in holds)
                Hit(p, 50, 0x81, "Blast", job == holds[0] ? [job, .. caught] : [job], 300, aimed: job);
            if (soaks.Length < 2)
                Hit(p, 50.3, 0x82, "Empty Tower", JobList, 5000);
            Die(p, 50.7, soaks.Length < 2 ? JobList : caught);
            return p;
        }

        Case("in turn: a tower whose owner was elsewhere", Line(["WAR"], ["WHM", "DNC"], []), "SAM", "did not stand in their tower");
        Case("in turn: a tether nobody took from its last holder", Line(["WAR", "SAM"], ["PLD", "DNC"], ["BLM", "DRG"]), "WHM", "did not take their tether");
        check("places: a tower somebody was due in is on record", FaultFinder.Judge(Line(["WAR"], ["WHM", "DNC"], []), known) is { OnRecord: true });
        check("places: a guess is not on record", FaultFinder.Judge(Tower(), known) is { OnRecord: false });
        check("places: in turn: nothing said when everyone did theirs", FaultFinder.Judge(Line(["WAR", "SAM"], ["WHM", "DNC"], []), known) is not { } calm || !calm.Text.Contains("in Line"));

        // The owner had it, and somebody else took it off them.
        log = Line(["WAR", "SAM"], ["PLD", "DNC"], ["BLM", "DRG"]);
        log.Tethers.AddRange([new TetherSeen(45, "WHM", 1, ""), new TetherSeen(49, "PLD", 1, "")]);
        Case("in turn: a tether taken off its owner", log, "PLD", "took the tether off WHM");

        // Two tied people: the one who should have stood with the others at the wall came in too far.
        PullLog Tied(string effect, string one, (double, double) a, string two, (double, double) b)
        {
            var p = Pull(i => JobList[i] == one ? a : JobList[i] == two ? b : JobList[i] is "WHM" or "SCH" ? (100 + i, 84) : Usual(i));
            foreach (var job in new[] { one, two })
                p.Effects.Add(new EffectGained(30, job, 60, effect, 60, 0));
            foreach (var job in new[] { "WHM", "SCH" })
                p.Effects.Add(new EffectGained(30, job, 61, "Assault", 60, 0));
            Hit(p, 50, 0x90, "Plaint", [one, two], 9000);
            Die(p, 50.5, one, two);
            return p;
        }

        Case("tied, too close: the one who left the wall", Tied("Order", "SAM", (100, 88), "DNC", (100, 111)), "SAM", "had Order and stood 23.0 yalms apart (at least 30)");
        Case("tied, too close: the one who came in from their own place", Tied("Order", "SAM", (100, 84), "DNC", (100, 106)), "DNC", "DNC was the one further in");
        Case("tied, too far apart: the one who stood further out", Tied("Arrest", "BLM", (100, 103), "DRG", (100, 112)), "DRG", "(at most 5)");
        check("places: tied: nothing said when they stood right", FaultFinder.Judge(Tied("Order", "SAM", (100, 84), "DNC", (100, 116)), known) is not { } kept || !kept.Text.Contains("had Order"));

        // Chained in a ring: with both neighbours on one side.
        PullLog Chained(string wrong)
        {
            string[] ring = ["SAM", "DRG", "WHM", "BLM"];
            var p = Pull(i => Array.IndexOf(ring, JobList[i]) is var n and >= 0 ? JobList[i] == wrong ? (100, 90) : ((Array.IndexOf(ring, wrong) + 2) % 4) == n ? (100, 112) : (96 + (2 * n), 92) : Usual(i));
            for (var n = 0; n < 4; n++)
            {
                p.Effects.Add(new EffectGained(44, ring[n], 62, "Chain", 0, 0));
                p.Tethers.Add(new TetherSeen(44, ring[n], 0, ring[(n + 1) % 4]));
            }

            Hit(p, 50, 0x91, "Fate", ring, 9000);
            Die(p, 50.5, ring);
            return p;
        }

        Case("a ring of chains: whoever stood with both neighbours", Chained("SAM"), "SAM", "the two people they were chained to");
        Case("a ring of chains: the same for another one", Chained("WHM"), "WHM", "the two people they were chained to");

        // Locked in a row, each sets off the next: one out of reach.
        log = Pull(i => i switch { 4 => (100, 95), 5 => (100, 101), 7 => (106, 112), _ => Usual(i) });
        foreach (var job in new[] { "SAM", "DRG", "BLM" })
            log.Effects.Add(new EffectGained(44, job, 63, "Locked", 60, 0));
        Hit(log, 50, 0x92, "Quake", JobList, 9000);
        Die(log, 50.5, JobList);
        Case("locked in a row: the one out of reach", log, "BLM", "yalms from the next one");
        var locked = log.Effects.Where(e => e.Name == "Locked").Max(e => e.At);
        log.Deaths.Insert(0, new DeathSeen { Who = "SAM", At = locked - 1 });
        check("places: locked in a row as a stand-in for somebody who just died: not their fault", FaultFinder.Judge(log, known) is not { } standIn || !standIn.Text.Contains("yalms from the next one"));

        log = Pull(i => i switch { 4 => (100, 95), 5 => (100, 96), 7 => (100, 108), _ => Usual(i) });
        foreach (var job in new[] { "SAM", "DRG", "BLM" })
            log.Effects.Add(new EffectGained(44, job, 63, "Locked", 60, 0));
        Hit(log, 50, 0x92, "Quake", JobList, 9000);
        Die(log, 50.5, JobList);
        check("places: locked in a row, two on one spot: one of those two", FaultFinder.Judge(log, known) is { } same && same.Text.Contains("on the same spot") && same.Suspects.Take(2).Select(s => s.Who).Order().SequenceEqual(["DRG", "SAM"]));

        // Waves everybody takes once: somebody had two, one had none.
        PullLog Rounds(double second, double near = 12)
        {
            var p = Pull(i => i == 0 ? (100, 100 + second) : i is 4 or 5 ? (100 + (i - 4.5), 100 - near) : i == 7 ? (100, 119) : Usual(i));
            foreach (var job in new[] { "WAR", "PLD", "WHM", "SCH" })
                Hit(p, 47, 0x94, "Wave", [job], 300, aimed: job);
            foreach (var job in new[] { "WAR", "SAM", "DRG", "DNC" })
                Hit(p, 50, 0x94, "Wave", job == "WAR" ? ["WAR", "PLD"] : [job], job == "WAR" ? 3000 : 300, aimed: job).Targets[0].Debuffs = [new EffectSeen(64, "Vulnerability Up")];
            Die(p, 50.5, "WAR", "PLD");
            return p;
        }

        Case("a wave twice in a row: the one who had none was too far out", Rounds(15), "BLM", "had none and was not near enough");
        Case("a wave twice in a row: somewhere in between, so it could be either", Rounds(9, 5), "BLM", "not far enough out after their own round, or");
        Case("a wave twice in a row: they had not made room", Rounds(7), "WAR", "still close in after their own round");

        // An add brought to the boss: too healthy it is a mistake, low enough it is how the fight goes.
        PullLog Fed(double percent)
        {
            var p = Pull();
            p.Tethers.Add(new TetherSeen(40, "DNC", 77, ""));
            Hit(p, 40, 98, "", ["WAR"], 100, aimed: "WAR");
            var fed = Hit(p, 50, 0x93, "Doll Fed", JobList, 700, source: "Doll", sourceHp: percent, hitBy: "SAM", hp: 1000);
            (fed.SourceMaxHp, fed.SourceId) = (40_000, 77);
            fed.Targets[2].Hp = 500;
            Die(p, 50.5, "WHM");
            return p;
        }

        Case("an add brought too healthy: whoever it was tied to", Fed(66), "DNC", "was not dealt with");
        check("places: an add brought low enough is nobody's mistake", FaultFinder.Judge(Fed(12), known) is { } fed12 && !fed12.Text.Contains("not dealt with"));

        // Several people in two blasts each: a mistake, not a run into the wall.
        log = Pull();
        foreach (var _ in new[] { 1, 2 })
            Hit(log, 50, 0x42, "Doll Blast", ["SAM", "DRG", "DNC"], 0, tethered: "SAM");
        Die(log, 50.5, "SAM", "DRG", "DNC");
        Case("two blasts on three people is no giving up", log, "SAM", "stood in two");

        // Dropped on people it never goes to: their being hit says nothing about them.
        for (var i = 0; i < 8; i++)
        {
            var good = Pull();
            foreach (var job in new[] { "SAM", "DRG", "DNC", "BLM" })
                Hit(good, 50, 45, "Stone", [job], 300, aimed: job);
            known.Learn(good);
        }

        log = Pull();
        foreach (var job in new[] { "SAM", "DRG", "DNC" })
            Hit(log, 50, 45, "Stone", [job], 300, aimed: job);
        Hit(log, 50, 45, "Stone", ["BLM", "WAR", "PLD", "SCH"], 3000, aimed: "BLM");
        Die(log, 50.5, "WAR", "PLD", "SCH");
        Case("a stone dropped on those who never get one: its owner", log, "BLM", "Stone");

        // Two teams for the towers: whoever was in the first set is A; the third set is B's.
        PullLog Teams(string[] third)
        {
            var p = Pull();
            foreach (var (at, team) in new[] { (30.0, new[] { "WAR", "SAM", "WHM", "DNC" }), (40.0, ["WAR", "SAM", "WHM", "DNC"]), (50.0, third) })
                for (var i = 0; i < team.Length; i += 2)
                    Hit(p, at + (i * 0.01), 0x83, "Team Tower", team[i..Math.Min(team.Length, i + 2)], 100, aimed: team[i], from: new Spot(94 + (6 * i), 106));
            Hit(p, 50.4, 0x84, "Too Few", JobList, 5000);
            Die(p, 51, JobList);
            return p;
        }

        Case("teams: the one of the due four who was in no tower", Teams(["PLD", "SCH", "DRG"]), "BLM", "had to be in a team tower in set 3");

        // Meteors a runner leaves behind: too close to their own last one.
        log = Pull(i => i == 5 ? (100, 82) : i == 6 ? (100, 118) : (100, 100));
        foreach (var (at, x) in new[] { (46.0, 100f), (47.4, 108f) })
        {
            Hit(log, at, 0x86, "Comet", ["DRG"], 100, aimed: "DRG", from: new Spot(x == 100f ? 100 : 103, 82));
            Hit(log, at, 0x86, "Comet", ["DNC"], 100, aimed: "DNC", from: new Spot(x, 118));
        }

        Hit(log, 49, 0x87, "Meteor", JobList, 5000);
        Die(log, 49.6, JobList);
        Case("trails: the runner who did not keep moving", log, "DRG", "only 3 yalms apart");

        // Two spreads into each other: the healer who stood on the tank's spot, or the melee who ran out to the healer's.
        PullLog Ring((double, double) both)
        {
            var p = Pull(i => i is 1 or 2 ? both : Usual(i));
            Hit(p, 50, 0x85, "Spread", ["PLD", "WHM"], 3000, aimed: "PLD");
            Hit(p, 50, 0x85, "Spread", ["WHM", "PLD"], 3000, aimed: "WHM");
            Die(p, 50.6, "PLD", "WHM");
            return p;
        }

        Case("ring: a healer on the inner spot", Ring((94, 100)), "WHM", "too far in for a healer");
        Case("ring: a tank on the outer spot", Ring((84, 100)), "PLD", "too far out for a tank");

        // Deaths that belong to the story.
        log = Pull();
        Hit(log, 50, 0x63, "Teraflare", JobList, 99999);
        Die(log, 50.5, JobList);
        check("places: scripted deaths are nobody's fault", FaultFinder.Judge(log, known) == null);

        // Stands somewhere else every time, and it goes well: a habit, not a mistake.
        var own = new FightKnowledge();
        for (var i = 0; i < 6; i++)
            own.Learn(With(Pull()));
        (double, double) Elsewhere(int i) => i == 3 ? (100, 100) : Usual(i);
        own.Learn(With(Pull(Elsewhere)));
        var again = With(Pull(Elsewhere));
        var wave = Wave.Of(again).First(w => w.Name == "Share");
        check("places: a person's own habit is not held against them",
            own.WithoutHabits(again, wave, own.Moment(Zone, wave)!.OutOfPlace(Kinds.Standing(again, 55)))["SCH"] == 0);

        PullLog With(PullLog p)
        {
            Hit(p, 55, 41, "Share", ["WAR", "PLD", "WHM", "SCH"], 300, aimed: "WHM");
            return p;
        }

        // A track keeps the corners and drops what lies on the spot.
        var track = new Track();
        for (var t = 0.0; t < 10; t += 0.1)
            track.Add(t, 100, 100);
        track.Add(11, 110, 100);
        check("places: standing still takes two points", track.Count == 3 && track.At(5) is { X: 100 } && Math.Abs(track.At(10.45)!.Value.X - 105) < 1 && track.At(30) == null);

        // What ships.
        var data = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "WipeTally", "Data");
        var shipped = FightKnowledge.Load(new MemoryStream(File.ReadAllBytes(Path.Combine(data, "fights.json"))));
        shipped.LoadStrategies(new MemoryStream(File.ReadAllBytes(Path.Combine(data, "strategies.json"))));
        check("shipped: strategies for the ultimates", new uint[] { 733, 777, 887, 968, 1122, 1238 }.All(t => shipped.StrategyFor(t) is { Attacks.Count: >= 20 }));
        check("shipped: Alexander's Drainage tethers are the tanks'", shipped.JobFor(887, 0x4827) == "tank");
        check("shipped: Limit Cut learned from good pulls agrees with the strategies",
            shipped.Moments.TryGetValue(887, out var tea) && tea["4834#2"].For() == "m:51" && shipped.Duty(887, 0x4834)!.Marked[1] == "51");
        var words = shipped.Moments.Values.SelectMany(m => m.Values).SelectMany(m => m.Layouts).SelectMany(l => l.Who).Select(w => w.Split('/')[0]).Distinct().ToList();
        check("shipped: what was learned holds jobs, no names", words.Count > 0 && words.All(w => w.Length == 3 && w.All(char.IsUpper)));

        // Anything can happen in any of the fights: whatever comes, there is an answer and it adds up.
        var dice = new Random(5);
        var (odd, judged) = ("", 0);
        foreach (var territory in shipped.StrategyTerritories)
        {
            var duties = shipped.StrategyFor(territory)!;
            var ids = duties.Attacks.Keys.Concat(duties.Plan.SelectMany(h => h.Ids)).Distinct().Select(i => Convert.ToUInt32(i, 16)).ToArray();
            for (var n = 0; n < 150 && odd.Length == 0; n++)
            {
                var wild = Wild(dice, territory, ids, duties);
                try
                {
                    var verdict = FaultFinder.Judge(wild, shipped);
                    judged++;
                    if (verdict != null && (verdict.Suspects.Any(s => s.Percent is < 0 or > 100) || verdict.Suspects.Sum(s => s.Percent) is < 60 or > 108 || verdict.Suspects.Any(s => s.Who.Length > 0 && wild.Find(s.Who) == null)))
                        odd = $"{territory}: {string.Join(", ", verdict.Suspects.Select(s => $"{s.Who} {s.Percent}"))}";
                    if (n % 10 == 0)
                        shipped.Learn(wild);
                }
                catch (Exception e)
                {
                    odd = $"{duties.Fight}: {e.GetType().Name} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("WipeTally"))?.Trim()}";
                }
            }
        }

        check($"places: {judged:N0} random pulls in {shipped.StrategyTerritories.Count()} fights, all judged" + (odd.Length > 0 ? $" ({odd})" : ""), odd.Length == 0);

        // Written and read back.
        var bytes = new MemoryStream();
        known.Save(bytes);
        bytes.Position = 0;
        var back = FightKnowledge.Load(bytes);
        check("places: layouts survive saving", back.Moments[Zone]["14#1"].OutOfPlace(Kinds.Standing(Pull(Wrong), 50))["DRG"] > 5);
        var part = new MemoryStream();
        shipped.Save(part, [887]);
        part.Position = 0;
        check("places: only the fights you played are saved", FightKnowledge.Load(part) is { Fights.Count: 1, Moments.Count: 1 } mine && mine.Fights.ContainsKey(887));
        check("places: saved knowledge names nobody", !Encoding.UTF8.GetString(bytes.ToArray()).Contains(" X"));
    }

    /// <summary>A pull where anything happens: every attack of the fight, on anyone, from anywhere, with every kind of mark, tether and effect.</summary>
    private static PullLog Wild(Random dice, uint territory, uint[] ids, Strategy duties)
    {
        string[] jobs = ["WAR", "PLD", "DRK", "GNB", "WHM", "SCH", "AST", "SGE", "SAM", "DRG", "NIN", "MNK", "RPR", "VPR", "DNC", "BRD", "MCH", "BLM", "SMN", "RDM", "PCT"];
        var log = new PullLog { Territory = territory, Length = 120 };
        var size = dice.Next(6) == 0 ? 4 : 8;
        for (var i = 0; i < size; i++)
        {
            var key = $"P{i}";
            log.Party.Add(new Fighter { Key = key, Name = key + " X", Job = jobs[dice.Next(jobs.Length)] });
            if (dice.Next(12) == 0)
                continue;
            var track = log.Tracks[key] = new Track();
            for (var t = 0.0; t < 120; t += 0.3 + (dice.NextDouble() * 3))
                track.Add(t, 80 + (dice.NextDouble() * 40), 80 + (dice.NextDouble() * 40));
        }

        string Anyone() => log.Party[dice.Next(size)].Key;
        var effects = new[] { "Compressed Water", "Throttle", "Vulnerability Up", "Magic Vulnerability Up", "Weakness", "Damage Down", "Doom" }
            .Concat(duties.Touch.SelectMany(t => new[] { t.Effect + " α", t.Effect + " β" })).Concat(duties.Match.SelectMany(m => new[] { m.Carried + " α", m.Carried + " β", m.Needs + " α", m.Needs + " β" }))
            .Concat(duties.Pairs.Select(p => p.Effect)).Concat(duties.Pairs.Select(p => p.Like).Where(l => l.Length > 0)).Concat(duties.Rings.Select(r => r.Effect)).Concat(duties.Rows.Select(r => r.Effect))
            .Concat(duties.Attacks.Values.Select(a => a.Carrier).Where(c => c.Length > 0)).ToArray();
        EffectSeen Effect() => dice.Next(effects.Length) is var e ? new EffectSeen((uint)(600 + e), effects[e], dice.Next(9) == 0 ? Anyone() : "", dice.NextDouble() * 20 * dice.Next(2), 0, dice.Next(3) == 0) : null!;
        for (var t = 1.0; t < 118; t += dice.NextDouble() * 4)
        {
            var auto = dice.Next(4) == 0;
            var action = new EnemyAction
            {
                At = t, Id = auto ? 7u : ids.Length > 0 ? ids[dice.Next(ids.Length)] : 9u, Name = auto ? "" : dice.Next(20) == 0 ? "_rsv_1_-1_1" : "Something", Source = dice.Next(5) == 0 && duties.Enraged.Count > 0 ? duties.Enraged[0].Source : dice.Next(3) == 0 ? "Add" : "Boss",
                SourceId = (uint)(0x40000000 + dice.Next(5)), SourceMaxHp = dice.Next(3) == 0 ? 0u : (uint)dice.Next(1, 9_000_000), SourceHpPercent = dice.Next(100) - 1, SourceHitBy = dice.Next(2) == 0 ? Anyone() : "",
                Aimed = dice.Next(3) == 0 ? "" : Anyone(), Tethered = dice.Next(5) == 0 ? Anyone() : "", CastSeconds = dice.Next(12), Interruptible = dice.Next(30) == 0,
                From = dice.Next(6) == 0 ? null : new Spot(80 + (dice.Next(400) / 10f), 80 + (dice.Next(400) / 10f)),
            };
            for (var hits = dice.Next(4) == 0 ? size : dice.Next(0, 4); hits > 0; hits--)
                action.Targets.Add(new TargetSeen
                {
                    Who = Anyone(), Damage = dice.Next(6) == 0 ? -1 : dice.Next(5) == 0 ? 99999 : dice.Next(2000), Hp = (uint)dice.Next(1, 1001), MaxHp = dice.Next(30) == 0 ? 0u : 1000,
                    Debuffs = Enumerable.Range(0, dice.Next(3)).Select(_ => Effect()).ToList(), Mitigation = dice.Next(3) == 0 ? [new EffectSeen(1, "Rampart")] : [],
                });
            log.Actions.Add(action);
            foreach (var hit in action.Targets.Where(h => h.Damage >= h.Hp && dice.Next(5) > 0).ToList())
                if (!log.IsDead(hit.Who, t + 0.5))
                    log.Deaths.Add(new DeathSeen { At = t + 0.5, Who = hit.Who, Hp = hit.Hp, MaxHp = hit.MaxHp, Debuffs = hit.Debuffs, Fell = dice.Next(20) == 0 ? 9 : 0, DidNothing = dice.Next(20), StoodStill = dice.Next(20) });
            if (dice.Next(3) == 0)
                log.Effects.Add(Effect() is var got ? new EffectGained(t, Anyone(), got.Id, got.Name, got.Seconds, 0) : null!);
            if (dice.Next(6) == 0)
                log.Lost.Add(new EffectLost(t, Anyone(), (uint)(600 + dice.Next(effects.Length))));
            if (dice.Next(3) == 0)
                log.Tethers.Add(new TetherSeen(t, Anyone(), dice.Next(2) == 0 ? action.SourceId : 0, dice.Next(2) == 0 ? Anyone() : ""));
            if (dice.Next(3) == 0)
                log.Markers.Add(new MarkerSeen(t, Anyone(), (uint)(0x4F + dice.Next(8))));
            if (dice.Next(3) == 0)
                log.Mitigation.Add(new MitigationUsed(t, Anyone(), new[] { "Reprisal", "Feint", "Addle", "Esuna", "Rampart", "Sacred Soil", "Holmgang" }[dice.Next(7)]));
            if (dice.Next(2) == 0)
                log.Heals.Add(new HealSeen(t, Anyone(), Anyone(), dice.Next(90000)));
            if (dice.Next(8) == 0 && log.Deaths.Count > 0 && log.Deaths[^1] is var down && log.IsDead(down.Who, t))
                log.Raises.Add((t, down.Who));
            if (dice.Next(25) == 0)
                log.Downs.Add(new EnemyDown(t, action.SourceId, "Add", Anyone()));
        }

        if (dice.Next(3) == 0)
            foreach (var p in log.Party.Where(p => !log.IsDead(p.Key, 119)).ToList())
                log.Deaths.Add(new DeathSeen { At = 119 + (dice.Next(3) / 10.0), Who = p.Key, Hp = 900, MaxHp = 1000, Debuffs = [Effect()] });
        return log;
    }
}
