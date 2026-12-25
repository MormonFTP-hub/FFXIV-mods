using System.Text;
using WipeTally;

/// <summary>Made-up pulls, one for each way to wipe, and who should come out on top.</summary>
public static class FaultChecks
{
    private const uint Zone = 1;
    private static readonly string[] JobList = ["WAR", "PLD", "WHM", "SCH", "SAM", "DRG", "DNC", "BLM"];

    private sealed class Made
    {
        public readonly PullLog Log = new() { Territory = Zone, Length = 100 };
        private uint nextSource = 0x40000001;

        public Made()
        {
            foreach (var job in JobList)
                Log.Party.Add(new Fighter { Key = job, Name = job + " X", Job = job });
            // The boss, so that small enemies count as adds.
            Hit(1, 99, "Opening", ["WAR"], 100, aimed: "WAR");
        }

        public EnemyAction Hit(double at, uint id, string name, string[] who, long damage, string aimed = "", uint hp = 1000,
            string source = "Boss", uint sourceHp = 1_000_000, string tethered = "", uint sourceId = 0)
        {
            var action = new EnemyAction
            {
                At = at, Id = id, Name = name, Source = source, SourceMaxHp = sourceHp, Aimed = aimed, Tethered = tethered,
                SourceId = sourceId != 0 ? sourceId : nextSource++,
                Targets = who.Select(w => new TargetSeen { Who = w, Damage = damage, Hp = hp, MaxHp = 1000 }).ToList(),
            };
            Log.Actions.Add(action);
            return action;
        }

        public DeathSeen Die(double at, string who, params EffectSeen[] debuffs)
        {
            var death = new DeathSeen { At = at, Who = who, Hp = 1000, MaxHp = 1000, Debuffs = debuffs.ToList() };
            Log.Deaths.Add(death);
            return death;
        }

        public void DieAll(double at, IEnumerable<string> who)
        {
            foreach (var w in who)
                Die(at, w);
        }
    }

    private static readonly string[] All = JobList;

    public static void Run(Action<string, bool> check)
    {
        var known = new FightKnowledge();
        known.LoadLists(new MemoryStream(Encoding.UTF8.GetBytes(
            """{"1":{"actions":{"10":"avoid","11":"single","12":"fail"},"effects":{"500":"effect"}}}""")));
        known.LoadAttacks(new MemoryStream(Encoding.UTF8.GetBytes(
            """{"10":"raid","70":"avoid","71":"maybe","72":"gaze","73":"tank","74":"stack4","75":"enrage","76":"tower","77":"tankshare","78":"single"}""")));

        void Case(string name, Made made, Cause cause, params string[] expected)
        {
            var verdict = FaultFinder.Judge(made.Log, known);
            var named = verdict == null ? new List<string>() : Lessons.Named(verdict);
            var ok = verdict?.Cause == cause && expected.All(e => named.Take(expected.Length).Contains(e)) && (expected.Length > 0 || verdict.Suspects[0].Who == "");
            check($"fault: {name}" + (ok ? "" : $" (got {verdict?.Cause}: {verdict?.Text} -> {string.Join(", ", verdict?.Suspects.Select(s => $"{s.Who} {s.Percent}") ?? [])})"), ok);
        }

        var m = new Made();
        m.Hit(50, 10, "Puddle", ["SAM"], 2000);
        m.Die(50.5, "SAM");
        Case("stood in something to avoid", m, Cause.AvoidableHit, "SAM");

        // Fights nobody here has logged: only the attack numbers are known.
        m = new Made();
        m.Hit(50, 70, "Exaflare", ["SAM"], 2000);
        m.Die(50.5, "SAM");
        Case("new fight: stood in something to avoid", m, Cause.AvoidableHit, "SAM");

        m = new Made();
        m.Hit(50, 70, "Shockwave", All, 300, hp: 250);
        m.DieAll(50.5, ["SAM", "DRG"]);
        Case("new fight: it hit everyone, so not one person's slip", m, Cause.LowHp, "WHM", "SCH");

        m = new Made();
        m.Hit(50, 72, "Petrifying Glare", ["DNC"], 1200);
        m.Die(50.5, "DNC");
        Case("new fight: did not look away", m, Cause.AvoidableHit, "DNC");

        m = new Made();
        m.Hit(50, 73, "Buster", ["WAR", "SAM"], 1200, aimed: "WAR");
        m.Die(50.5, "SAM");
        Case("new fight: stood in the tank's hit", m, Cause.AvoidableHit, "SAM");

        m = new Made();
        m.Hit(50, 74, "Akh Morn", ["WAR", "PLD", "WHM"], 1200);
        m.DieAll(50.5, ["WAR", "PLD", "WHM"]);
        Case("new fight: a stack for four with three in it", m, Cause.StackShort);

        m = new Made();
        m.Hit(50, 75, "Final Hour", All, 90000);
        m.DieAll(50.5, All);
        Case("new fight: the time limit", m, Cause.Enrage);

        m = new Made();
        m.Hit(50, 76, "Tower", ["BLM"], 1500);
        m.Die(50.5, "BLM");
        Case("new fight: died in a tower", m, Cause.FailedMechanic);

        m = new Made();
        m.Hit(50, 77, "Shared Buster", ["PLD"], 1500, aimed: "PLD");
        m.Die(50.5, "PLD");
        Case("new fight: a shared tank hit taken alone", m, Cause.StackShort);

        m = new Made();
        m.Hit(50, 78, "Spread", ["SAM", "DRG"], 1500, aimed: "DRG");
        m.DieAll(50.5, ["SAM", "DRG"]);
        Case("new fight: two spreads overlap", m, Cause.MarkerOverlap, "SAM", "DRG");

        // What the pulls show beats the second source.
        for (var i = 0; i < 5; i++)
        {
            m = new Made();
            m.Hit(50, 71, "Baited Cone", ["SAM"], 200);
            known.Learn(m.Log);
        }

        check("kinds: 'looks avoidable' is dropped once it hits people in good pulls", known.KindOf(Zone, 71) == "");
        check("kinds: the lists come first", known.KindOf(Zone, 10) == "avoid" && known.SharedBy(74) == 4 && known.KindOf(Zone, 74) == "stack");

        m = new Made();
        m.Hit(50, 11, "Spread", ["SAM", "DRG"], 1500, aimed: "DRG");
        m.Die(50.5, "SAM");
        m.Die(50.6, "DRG");
        Case("two spreads overlap", m, Cause.MarkerOverlap, "SAM", "DRG");

        m = new Made();
        m.Hit(50, 20, "Buster", ["PLD"], 1200, aimed: "PLD");
        m.Die(50.5, "PLD");
        Case("tank hit without mitigation", m, Cause.TankBuster, "PLD");

        m = new Made();
        m.Hit(50, 21, "Quake", All, 300, hp: 250);
        m.DieAll(50.5, ["SAM", "DRG"]);
        Case("party not healed up", m, Cause.LowHp, "WHM", "SCH");

        m = new Made();
        m.Die(50, "BLM", new EffectSeen(600, "Throttle", "", 0.5, 0, true));
        Case("not cleansed", m, Cause.NotCleansed, "WHM", "SCH");

        m = new Made();
        m.Die(50, "BLM").Fell = 12;
        Case("walked off", m, Cause.FellOrWall, "BLM");

        m = new Made();
        m.Log.Downs.Add(new EnemyDown(49.5, 77, "Doll", "SAM"));
        m.Hit(50, 22, "Boom", All, 99999, source: "Doll", sourceHp: 20_000, sourceId: 77);
        m.DieAll(50.5, All);
        Case("an add was killed that should not be", m, Cause.AddDied, "SAM");

        m = new Made();
        m.Hit(50, 22, "Boom", All, 99999, source: "Doll", sourceHp: 20_000, tethered: "DNC");
        m.DieAll(50.5, All);
        Case("an add was not dealt with", m, Cause.AddLeftAlive, "DNC");

        // The one it is tied to brought it here; whoever hit it last only happened to.
        m = new Made();
        m.Log.Tethers.Add(new TetherSeen(30, "DNC", 77, ""));
        m.Hit(50, 22, "Boom", All, 99999, source: "Doll", sourceHp: 20_000, sourceId: 77).SourceHitBy = "SAM";
        m.DieAll(50.5, All);
        Case("an add was not dealt with: whoever it was tied to, not its last hit", m, Cause.AddLeftAlive, "DNC");

        m = new Made();
        m.Hit(90, 23, "Doom Clock", All, 99999).CastSeconds = 10;
        m.DieAll(90.5, All);
        Case("time limit", m, Cause.Enrage);

        m = new Made();
        m.Hit(50, 24, "Beam", All, 99999).Interruptible = true;
        m.DieAll(50.5, All);
        Case("cast not interrupted", m, Cause.MissedInterrupt, "WAR", "PLD");

        m = new Made();
        m.Hit(50, 0, "", ["BLM"], 1100, aimed: "BLM");
        m.Die(50.5, "BLM");
        Case("boss on the wrong person", m, Cause.LostAggro, "WAR", "PLD");

        // First one fails, then what hits everybody kills the rest: that is on the first.
        m = new Made();
        m.Hit(50, 10, "Puddle", ["SAM"], 2000);
        m.Die(50.5, "SAM");
        m.Hit(52, 21, "Quake", All.Where(w => w != "SAM").ToArray(), 900, hp: 700);
        m.DieAll(52.5, All.Where(w => w != "SAM"));
        Case("the rest fall because of the first", m, Cause.AvoidableHit, "SAM");

        // Running into the wall to start over says nothing about who it was.
        m = new Made();
        m.Hit(50, 10, "Puddle", ["SAM"], 2000);
        m.Die(50.5, "SAM");
        var t = 55.0;
        foreach (var w in All.Where(w => w != "SAM"))
            m.Die(t += 0.8, w);
        Case("called off afterwards", m, Cause.AvoidableHit, "SAM");

        m = new Made();
        m.Die(50, "SAM");
        m.Die(50.1, "DRG");
        Case("two people touched", m, Cause.FailedMechanic, "SAM", "DRG");

        // A stack: learned from pulls where it went right.
        for (var i = 0; i < 5; i++)
        {
            var good = new Made();
            good.Hit(50, 30, "Share", ["WHM", "SAM", "DRG", "BLM"], 400, aimed: "WHM");
            known.Learn(good.Log);
        }

        check("fault: learned how many share it", known.Facts(Zone, 30) is { Clean: 5, UsualPerHit: 4 });
        m = new Made();
        m.Hit(50, 30, "Share", ["WHM", "SAM", "DRG"], 1300, aimed: "WHM");
        m.DieAll(50.5, ["WHM", "SAM", "DRG"]);
        m.Log.Party.RemoveAll(p => p.Key is "WAR" or "PLD" or "SCH" or "DNC");
        Case("one short in a stack", m, Cause.StackShort, "BLM");

        // A tank hit twice in a row: the vulnerability made it lethal.
        m = new Made();
        m.Hit(45, 25, "Cleaver", ["WAR"], 400, aimed: "WAR");
        m.Log.Effects.Add(new EffectGained(45.1, "WAR", 501, "Vulnerability Up", 30, 0));
        m.Hit(50, 25, "Cleaver", ["WAR"], 1900, aimed: "WAR").Targets[0].Debuffs.Add(new EffectSeen(501, "Vulnerability Up", "", 25));
        m.Die(50.5, "WAR");
        Case("no tank swap", m, Cause.TankSwap, "WAR", "PLD");

        // The same, but the tank had looked at a gaze and ran off without control: not the other tank's doing.
        m.Log.Effects.Add(new EffectGained(47.5, "WAR", 502, "Hysteria", 7, 0));
        var gaze = FaultFinder.Judge(m.Log, known)!;
        int Percent(Verdict v, string who) => v.Suspects.Where(s => s.Who == who).Select(s => s.Percent).FirstOrDefault();
        check("fault: lost control before dying is their own", Percent(gaze, "WAR") >= 70 && Percent(gaze, "PLD") <= 15);

        // Everybody got it: then it is part of the fight.
        foreach (var w in All.Where(w => w != "WAR"))
            m.Log.Effects.Add(new EffectGained(47.5, w, 502, "Hysteria", 7, 0));
        var part = FaultFinder.Judge(m.Log, known)!;
        check("fault: not when everybody lost control", Percent(part, "PLD") >= 30);

        // Two spreads overlap and the same attack throws a third person into the wall: that one did nothing wrong.
        m = new Made();
        m.Hit(50, 11, "Spread", ["SAM", "DRG"], 1500, aimed: "DRG");
        m.Hit(50, 11, "Spread", ["BLM"], 100, aimed: "SAM");
        m.DieAll(50.5, ["BLM", "SAM", "DRG"]);
        Case("thrown into the wall by an overlap", m, Cause.MarkerOverlap, "SAM", "DRG");

        check("fault: nothing to say about nothing", FaultFinder.Judge(new PullLog(), known) == null);

        // Learning from picks: the healer was picked for this attack three times, the plugin says the victim.
        var party = All.Select(j => (j, j)).ToList();
        Verdict Says() => new() { Cause = Cause.LowHp, Attack = 40, Victim = "SAM", Suspects = [new Suspect { Who = "SAM", Percent = 60 }, new Suspect { Who = "WHM", Percent = 20 }, new Suspect { Who = "SCH", Percent = 20 }] };
        var past = Enumerable.Range(0, 3).Select(_ => new WipeRecord
        {
            Territory = Zone, Guess = Says(), Blamed = ["WHM"], Party = All.Select(j => new Person { Name = j, Job = j }).ToList(),
        }).ToList();
        var next = Says();
        Lessons.Apply(next, Zone, party, past);
        double Healers(Verdict v) => v.Suspects.Where(s => s.Who is "WHM" or "SCH").Sum(s => s.Percent);
        check("lessons: leans to healers after three such picks", Healers(next) >= Healers(Says()) + 15);
        check("lessons: but does not overrule a clear answer", next.Suspects[0].Who == "SAM");
        var close = Says();
        (close.Suspects[0].Percent, close.Suspects[1].Percent) = (close.Suspects[1].Percent + 3, close.Suspects[1].Percent);
        Lessons.Apply(close, Zone, party, Enumerable.Repeat(past, 3).SelectMany(p => p).ToList());
        check("lessons: decides a close one", close.Suspects[0].Who is "WHM" or "SCH");
        next = Says();
        Lessons.Apply(next, 2, party, past);
        check("lessons: another fight is not touched", next.Suspects[0] is { Who: "SAM", Percent: 60 });
        check("lessons: match count", Lessons.Score(past) == (3, 0, 3));

        // The files that ship with the plugin.
        var data = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "WipeTally", "Data");
        using (var seed = File.OpenRead(Path.Combine(data, "fights.json")))
        using (var lists = File.OpenRead(Path.Combine(data, "mistakes.json")))
        {
            var shipped = FightKnowledge.Load(seed);
            shipped.LoadLists(lists);
            check("shipped: fights learned, and TEA's Protean Wave is to be avoided", shipped.Fights.Count >= 6 && shipped.ListedAs(887, 0x49B5) == "avoid");
        }

        // Saved and read back.
        var bytes = new MemoryStream();
        known.Save(bytes);
        bytes.Position = 0;
        check("fault: what was learned survives saving", FightKnowledge.Load(bytes).Facts(Zone, 30) is { Clean: 5, UsualPerHit: 4 });
    }
}
