using WipeTally;

// "statuses": sorts the installed game's own status effects, to see what the death report would call mitigation.
if (args.Length > 0 && args[0] == "statuses")
{
    StatusCheck.Run(args.Skip(1).ToArray());
    return 0;
}

var failed = 0;
var passed = 0;

void Check(string what, bool ok)
{
    if (ok)
    {
        passed++;
        return;
    }

    failed++;
    Console.WriteLine("FAIL  " + what);
}

// Plays a fight frame by frame (4 frames a second) and returns the wipes seen as (second, pull length).
List<(int At, int Pull)> Play(int seconds, Func<int, bool> combat, Func<int, bool> allDead, int[] dutyWipedAt,
    bool watchDeaths = true, Func<int, uint>? zone = null)
{
    var detector = new WipeDetector();
    var seen = new List<(int, int)>();
    for (long ms = 0; ms <= seconds * 1000L; ms += 250)
    {
        var s = (int)(ms / 1000);
        var pull = detector.Update(ms, combat(s), allDead(s), watchDeaths, zone?.Invoke(s) ?? 1);
        if (ms % 1000 == 0 && dutyWipedAt.Contains(s))
            pull ??= detector.OnDutyWiped(ms);
        if (pull.HasValue)
            seen.Add((s, pull.Value));
    }

    return seen;
}

// 1. A raid wipe: everyone dead at 180 s, the duty says "wiped" at 184 s. Then a second pull that wipes with no
//    word from the duty.
{
    var seen = Play(400,
        combat: s => (s >= 10 && s < 181) || (s >= 230 && s < 301),
        allDead: s => (s >= 180 && s < 195) || (s >= 300 && s < 320),
        dutyWipedAt: [184]);
    Check("raid wipe: two wipes", seen.Count == 2);
    Check("raid wipe: first at the duty's word, 174 s pull", seen.Count > 0 && seen[0] == (184, 174));
    Check("raid wipe: second after 5 s all dead, 75 s pull", seen.Count > 1 && seen[1] == (305, 75));
}

// 2. A kill: fighting stops with people standing. Nothing.
{
    var seen = Play(600, s => s >= 10 && s < 400, _ => false, []);
    Check("kill: no wipe", seen.Count == 0);
}

// 3. A cutscene between phases drops the fight for 8 s: still one pull.
{
    var seen = Play(400, s => (s >= 10 && s < 100) || (s >= 108 && s < 200), s => s >= 200 && s < 215, [203]);
    Check("phase break: one wipe, pull counted from the first engage", seen.Count == 1 && seen[0] == (203, 193));
}

// 4. Alliance raid: your party lying dead is not a wipe; the duty's word is.
{
    var none = Play(300, s => s >= 10 && s < 200, s => s >= 100 && s < 160, [], watchDeaths: false);
    Check("alliance: own party dead is no wipe", none.Count == 0);
    var one = Play(300, s => s >= 10 && s < 200, s => s >= 190, [196], watchDeaths: false);
    Check("alliance: the duty's word counts", one.Count == 1 && one[0] == (196, 186));
}

// 5. The duty says "wiped" while people are still falling over: counted once.
{
    var seen = Play(300, s => s >= 10 && s < 122, s => s >= 121 && s < 140, [120]);
    Check("duty first, deaths after: one wipe", seen.Count == 1 && seen[0].At == 120);
}

// 6. Everyone is down for 3 s, then someone takes a raise: no wipe.
{
    var seen = Play(300, s => s >= 10 && s < 250, s => s >= 100 && s < 103, []);
    Check("raise in time: no wipe", seen.Count == 0);
}

// 7. Leaving the zone in the middle forgets the pull.
{
    var seen = Play(300, s => s >= 10 && s < 100, s => s >= 99 && s < 130, [], zone: s => s < 101 ? 1u : 2u);
    Check("zone change: no wipe", seen.Count == 0);
}

// 8. Three wipes in a row, each seen both ways: three, not six.
{
    var seen = Play(700,
        combat: s => (s % 200) >= 10 && (s % 200) < 150,
        allDead: s => (s % 200) >= 149 && (s % 200) < 170,
        dutyWipedAt: [153, 353, 553]);
    Check("three pulls: three wipes", seen.Count == 3 && seen.All(w => w.Pull == 143));
}

// The counting.
{
    Person P(string name, string job, string world = "Gilgamesh") => new() { Name = name, Job = job, World = world };
    List<Person> Party() => [P("Alice Aster", "WAR"), P("Bob Birch", "WHM"), P("Alice Cedar", "BLM"), P("Bob Birch", "SGE", "Cactuar")];

    var book = new TallyBook();
    var night1 = new DateTime(2026, 12, 18, 20, 0, 0);

    var a = book.Add(night1, "The Epic of Alexander (Ultimate)", 887, 120, Party(), false, 4);
    a.Blamed = ["Alice Aster@Gilgamesh"];
    var b = book.Add(night1.AddMinutes(10), "The Epic of Alexander (Ultimate)", 887, 300, Party(), false, 4);
    b.Blamed = ["Alice Aster@Gilgamesh", "Bob Birch@Cactuar"];
    book.Add(night1.AddMinutes(20), "The Epic of Alexander (Ultimate)", 887, 45, Party(), false, 4);

    var now1 = night1.AddMinutes(30);
    var session = book.Count(TallyScope.Session, now1, 887, 4);
    Check("count: 3 wipes, 1 with nobody", session.Wipes == 3 && session.Nobody == 1);
    Check("count: Alice 2 first", session.Rows.Count == 2 && session.Rows[0] is { Name: "Alice Aster", Count: 2, Job: "WAR" });
    Check("count: the Cactuar Bob, not the Gilgamesh one", session.Rows[1] is { Name: "Bob Birch", World: "Cactuar", Count: 1 });

    // The next evening: the old session is over before any new wipe, and the first wipe starts a new one.
    var night2 = night1.AddHours(24);
    Check("session: over the next day", book.Count(TallyScope.Session, night2, 887, 4).Wipes == 0);
    var c = book.Add(night2, "Futures Rewritten (Ultimate)", 1238, 60, Party(), false, 4);
    c.Blamed = ["Alice Cedar@Gilgamesh"];
    var session2 = book.Count(TallyScope.Session, night2.AddMinutes(1), 1238, 4);
    Check("session: new one holds only the new wipe", session2.Wipes == 1 && session2.Rows.Single().Name == "Alice Cedar");
    Check("all time: 4 wipes", book.Count(TallyScope.AllTime, night2, 1238, 4).Wipes == 4);
    Check("this duty: 3 in the first", book.Count(TallyScope.ThisDuty, night2, 887, 4).Wipes == 3);
    Check("ids go up", c.Id == 4);

    var all = book.Count(TallyScope.AllTime, night2, 0, 4);
    var names = TallyBook.ShortNames(all.Rows);
    Check("short names: shared first names get an initial",
        names.SequenceEqual(new[] { "Alice A.", "Alice C.", "Bob" }));

    book.StartSession(night2.AddMinutes(5));
    Check("new session by hand: empty", book.Count(TallyScope.Session, night2.AddMinutes(6), 1238, 4).Wipes == 0);

    var file = Path.Combine(Path.GetTempPath(), $"wipetally-test-{Guid.NewGuid():N}.json");
    try
    {
        book.Save(file);
        var back = TallyBook.Load(file);
        Check("save and load: same wipes", back.Records.Count == 4 && back.Records[1].Blamed.Count == 2
              && back.Records[1].Party[3].Key == "Bob Birch@Cactuar" && back.SessionStart == book.SessionStart);
        File.WriteAllText(file, "{ not json");
        var fresh = TallyBook.Load(file);
        Check("unreadable file: empty book, old file kept aside",
            fresh.Records.Count == 0 && !File.Exists(file) && Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + ".unreadable-*").Length == 1);
    }
    finally
    {
        foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*"))
            File.Delete(f);
    }

    book.Remove(a);
    Check("remove: Alice A. down to 1", book.Count(TallyScope.AllTime, night2, 0, 4).Rows.First(r => r.Name == "Alice Aster").Count == 1);
    Check("text", TallyBook.AsText("All time", book.Count(TallyScope.AllTime, night2, 0, 4)).StartsWith("All time: 3 wipes"));
    Check("pull length", TallyBook.PullLength(193) == "3:13" && TallyBook.PullLength(0) == "");
}

// The death report's logic.
{
    // What one action did to one target: eight entries of eight bytes. Kind 3 is damage; flag 0x40 adds 65536 x the fifth byte.
    byte[] Effects(params (byte Kind, byte High, byte Flags, ushort Value)[] entries)
    {
        var bytes = new byte[64];
        for (var i = 0; i < entries.Length; i++)
        {
            bytes[i * 8] = entries[i].Kind;
            bytes[(i * 8) + 4] = entries[i].High;
            bytes[(i * 8) + 5] = entries[i].Flags;
            bytes[(i * 8) + 6] = (byte)(entries[i].Value & 0xFF);
            bytes[(i * 8) + 7] = (byte)(entries[i].Value >> 8);
        }

        return bytes;
    }

    Check("damage: plain", DeathLogic.Damage(Effects((3, 0, 0, 41234))) == 41234);
    Check("damage: big number", DeathLogic.Damage(Effects((3, 2, 0x40, 21268))) == (2 * 65536) + 21268);
    Check("damage: blocked and parried count", DeathLogic.Damage(Effects((5, 0, 0, 100), (6, 0, 0, 50))) == 150);
    Check("damage: a debuff only is no damage", DeathLogic.Damage(Effects((14, 0, 0, 2941))) == -1);
    Check("damage: a miss is no damage", DeathLogic.Damage(Effects((1, 0, 0, 0))) == -1);
    Check("damage: zero damage is damage", DeathLogic.Damage(Effects((3, 0, 0, 0))) == 0);

    var raidwide = new HitSeen(10_000, "Raidwide", "Boss", 60_000);
    var tankbuster = new HitSeen(11_500, "Buster", "Boss", 180_000);
    var auto = new HitSeen(12_000, "Attack", "Boss", 20_000);
    var doom = new HitSeen(12_400, "Doom", "Boss", 0);
    var old = new HitSeen(2_000, "Opener", "Boss", 999_999);
    Check("killer: the latest hit big enough", DeathLogic.Killer([old, raidwide, tankbuster, auto], 12_600, 90_000) == tankbuster);
    Check("killer: none big enough, the latest that hurt", DeathLogic.Killer([raidwide, auto, doom], 12_600, 500_000) == auto);
    Check("killer: only a no-damage hit", DeathLogic.Killer([doom], 12_600, 90_000) == doom);
    Check("killer: nothing recent", DeathLogic.Killer([old], 12_600, 90_000) == null);

    Check("status: Rampart by its text", DeathLogic.Classify(1, "Rampart", "Damage taken is reduced.") == StatusKind.Mitigation);
    Check("status: a shield", DeathLogic.Classify(1, "Galvanize", "A magicked barrier is nullifying damage.") == StatusKind.Mitigation);
    Check("status: by name alone", DeathLogic.Classify(1, "Holmgang", "") == StatusKind.Mitigation);
    Check("status: harmful stays a debuff", DeathLogic.Classify(2, "Vulnerability Up", "Damage taken is increased.") == StatusKind.Debuff);
    Check("status: food is other", DeathLogic.Classify(1, "Well Fed", "Bonuses to attributes.") == StatusKind.Other);
    Check("status: unmarked from the fight is a debuff", DeathLogic.Classify(0, "Looper", "") == StatusKind.Debuff);
    Check("enemy: Reprisal", DeathLogic.WeakensEnemy("Reprisal", "Damage dealt is reduced."));
    Check("enemy: not Vulnerability Up", !DeathLogic.WeakensEnemy("Vulnerability Up", "Damage taken is increased."));

    // A wipe record with a death in it survives a save.
    var book2 = new TallyBook();
    var rec = book2.Add(new DateTime(2026, 12, 20, 20, 0, 0), "Test", 1, 60, [new Person { Name = "A B", World = "W", Job = "WAR" }], false, 4);
    rec.Deaths.Add(new DeathNote
    {
        Who = "A B@W", AtSeconds = 42, Hp = 90_000, MaxHp = 120_000, KilledBy = "Buster", Damage = 180_000,
        Mitigation = [new StatusNote { Id = 1191, Name = "Rampart", Seconds = 12 }],
        Debuffs = [new StatusNote { Id = 1, Name = "Vulnerability Up", Stacks = 2, Seconds = 9 }],
    });
    var file2 = Path.Combine(Path.GetTempPath(), $"wipetally-test-{Guid.NewGuid():N}.json");
    try
    {
        book2.Save(file2);
        var d = TallyBook.Load(file2).Records[0].Deaths.Single();
        Check("deaths: saved and read back", d is { Who: "A B@W", AtSeconds: 42, Damage: 180_000 }
              && d.Mitigation.Single().ToString() == "Rampart 12s" && d.Debuffs.Single().ToString() == "Vulnerability Up x2 9s");
    }
    finally
    {
        File.Delete(file2);
    }
}

// Mistakes marked in a pull that was no wipe: the people count, the wipe count does not.
{
    var day = new DateTime(2026, 12, 20, 20, 0, 0);
    var ann = new Person { Name = "Ann A", World = "W", Job = "WAR" };
    var bob = new Person { Name = "Bob B", World = "W", Job = "WHM" };
    var book3 = new TallyBook();
    var wipe = book3.Add(day, "Test", 1, 60, [ann, bob], false, 4);
    wipe.Blamed = [ann.Key];

    var draft = new WipeRecord { Duty = "Test", Territory = 1, Party = [ann, bob], NoWipe = true, Blamed = [bob.Key] };
    Check("mistake: a draft is not in the book", draft.Id == 0 && book3.Records.Count == 1);
    book3.Adopt(draft, day.AddMinutes(5), 4);
    Check("mistake: adopted with the next id", draft.Id == 2 && book3.Records.Count == 2 && draft.Time == day.AddMinutes(5));
    book3.Adopt(draft, day.AddMinutes(6), 4);
    Check("mistake: adopting twice adds nothing", book3.Records.Count == 2);

    var t = book3.Count(TallyScope.Session, day.AddMinutes(10), 1, 4);
    Check("mistake: not a wipe", t.Wipes == 1 && t.Mistakes == 1 && t.Nobody == 0);
    Check("mistake: the person is counted", t.Rows.Count == 2 && t.Rows.Single(r => r.Key == bob.Key).Count == 1);

    var empty = new WipeRecord { Duty = "Test", Territory = 1, Party = [ann], NoWipe = true };
    book3.Adopt(empty, day.AddMinutes(7), 4);
    t = book3.Count(TallyScope.Session, day.AddMinutes(10), 1, 4);
    Check("mistake: one with nobody picked counts for nothing", t.Wipes == 1 && t.Mistakes == 1 && t.Nobody == 0);

    // The pull ends in a wipe after all: the same record becomes the wipe.
    draft.NoWipe = false;
    t = book3.Count(TallyScope.Session, day.AddMinutes(10), 1, 4);
    Check("mistake: turned into a wipe", t.Wipes == 2 && t.Mistakes == 0 && t.Rows.Single(r => r.Key == bob.Key).Count == 1);

    book3.Remove(draft);
    Check("mistake: removed is out of the book again", draft.Id == 0 && book3.Records.Count == 2);
    Check("text: mistakes are named", TallyBook.AsText("X", new Tally { Wipes = 2, Mistakes = 1 }).StartsWith("X: 2 wipes, 1 mistake without a wipe"));

    // A pull is "running" from its start until it is won, left or counted as a wipe.
    var d = new WipeDetector();
    d.Update(0, false, false, true, 1);
    Check("running: not before a fight", !d.PullRunning);
    d.Update(1_000, true, false, true, 1);
    Check("running: in a fight", d.PullRunning && d.PullNumber == 1);
    d.Update(60_000, true, true, true, 1);
    d.Update(66_000, true, true, true, 1);
    Check("running: not after the wipe", !d.PullRunning);
}

// Every word has to be readable on what lies behind it, in every look, over a dark and over a bright place in the game.
foreach (var look in new[] { Look.Lightless, Look.GirliePop })
{
    var p = Palette.Of(look)!;
    var (night, snow) = (new System.Numerics.Vector4(0.05f, 0.05f, 0.08f, 1), new System.Numerics.Vector4(0.9f, 0.92f, 0.95f, 1));
    foreach (var behind in new[] { night, snow })
    {
        var place = behind == night ? "dark" : "bright";
        var words = new (string Name, System.Numerics.Vector4 Text, System.Numerics.Vector4 Back, double Least)[]
        {
            ("text", p.Text, p.Window, 4.5), ("quiet text", p.Muted, p.Window, 3.5), ("numbers", p.Accent, p.Window, 4.5), ("good", p.Good, p.Window, 4.5), ("bad", p.Bad, p.Window, 4.5),
            ("warning", p.Warn, p.Window, 4.5), ("tooltip", p.Text, p.Popup, 4.5), ("button", p.Text, p.Button, 4.5), ("button under the mouse", p.Text, p.ButtonHover, 3.5),
            ("button held", p.Text, p.ButtonActive, 3.5), ("chosen tab", p.Text, p.TabActive, 3.5), ("table head", p.Text, p.TableHeader, 4.5), ("bar", p.Text, p.Bar, 4.5),
            ("header, top", p.BandText, p.BandTop, 4.5), ("header, bottom", p.BandText, p.BandBottom, 4.5), ("header, quiet", p.BandMuted, p.BandTop, 3.5),
        };
        foreach (var w in words)
        {
            var ratio = Palette.Contrast(w.Text, w.Back, behind);
            Check($"{look}: {w.Name} reads well over a {place} place ({ratio:0.0})", ratio >= w.Least);
        }
    }

    // The counter is as see-through as you set it; at its usual strength over the dark, and solid.
    Check($"{look}: the counter reads well", Palette.Contrast(p.CounterText, p.Counter with { W = 0.45f }, night) >= 4.5 && Palette.Contrast(p.CounterAccent, p.Counter, night) >= 4.5);
}

Check("looks: Classic leaves everything to Dalamud", Palette.Of(Look.Classic) == null);

// What people write in party chat after a wipe.
foreach (var text in new[]
         {
             "mb", "MB", "mb mb", "yeah mb", "that was mb", "my bad", "My bad. Missed the swap", "#mybad", "my b ;w;", "that was me", "it was me", "think that was me", "ye is my bad i moved to early",
             "i got too close to the stack mb", "sorry idk, i skipped a mechanic", "sorry my bad", "that's on me", "thats on me sorry", "my fault", "me", "i messed up my mits", "i forgot to bait", "yeah i think it was me mb",
         })
    Check($"chat: \"{text}\" is owning up", OwnUp.Read(text) == Owning.Clear);
foreach (var text in new[] { "sorry", "Sorry!", "oops", "sry", "srry i saw 4 in the other side", "super sorry", "im so so sorry", "whoops" })
    Check($"chat: \"{text}\" is only a sorry", OwnUp.Read(text) == Owning.Sorry);
foreach (var text in new[]
         {
             "", "gg", "not my fault", "that wasn't me", "was that me?", "is it my bad?", "i dont think that was me but maybe it was #mybad", "i thought i messed up the pass", "i missed RC but am ready :3", "sorry brb",
             "sorry gotta go", "sorry one sec, food", "no mb needed", "someone just told me", "me too", "wait for me", "buff on me please", "can someone repair me", "my brain turned off there",
         })
    Check($"chat: \"{text}\" is not owning up", OwnUp.Read(text) is Owning.None);

// "One of these": the smallest group that holds the right person at the promised rate.
{
    Verdict Shares(params int[] percent) => new() { Familiar = true, Suspects = percent.Select((p, i) => new Suspect { Who = $"p{i}", Percent = p }).ToList() };
    var usual = SureSet.For(true, []);
    Check("one of these: 9 in 10 in fights you know, 8 in 10 in others", usual is { Of10: 9, Own: false } && SureSet.For(false, []).Of10 == 8);
    Check("one of these: never one name alone for 9 in 10", SureSet.Names(Shares(85, 5, 5, 5), usual).SequenceEqual(["p0", "p1"]));
    Check("one of these: one name can do for 8 in 10", SureSet.Names(Shares(85, 5, 5, 5), SureSet.For(false, [])).SequenceEqual(["p0"]));
    Check("one of these: more names when it is open", SureSet.Names(Shares(40, 35, 15, 10), usual).Count == 3);
    Check("one of these: silent when it takes half the party", SureSet.Names(Shares(14, 13, 13, 12, 12, 12, 12, 12), usual).Count == 0);
    Check("one of these: nobody is not a person", SureSet.Names(new Verdict { Suspects = [new Suspect { Who = "", Percent = 50 }, new Suspect { Who = "a", Percent = 50 }] }, usual).SequenceEqual(["a"]));

    // Your own picks take over: here the first name is right 95 times in 100, so one name is enough.
    WipeRecord Wipe(Verdict guess, string who) => new() { Guess = guess, Blamed = [who] };
    var easy = Enumerable.Range(0, 100).Select(i => Wipe(Shares(50, 30, 20), i % 20 == 0 ? "p1" : "p0")).ToList();
    var own = SureSet.For(true, easy);
    Check("one of these: your own picks set the bar", own is { Own: true, Of10: 9 } && SureSet.Names(Shares(50, 30, 20), own).Count == 2);
    Check("one of these: not before there are enough", !SureSet.For(true, easy.Take(SureSet.OwnEnough - 1)).Own);
    var hard = Enumerable.Range(0, 100).Select(i => Wipe(Shares(50, 30, 20), i % 4 == 0 ? "p9" : "p2")).ToList();
    Check("one of these: promises less when less can be kept", SureSet.For(true, hard) is { Own: true, Of10: 7 });

    // The promise itself, on picks it was not set by: people drawn by chance, right by chance.
    var dice = new Random(5);
    List<WipeRecord> Drawn(int n) => Enumerable.Range(0, n).Select(_ =>
    {
        var p = Enumerable.Range(0, 5).Select(_ => dice.Next(1, 60)).OrderDescending().ToArray();
        var at = dice.NextDouble() < 0.6 ? 0 : dice.Next(0, 5);
        return Wipe(Shares(p), $"p{at}");
    }).ToList();
    var (kept, tried) = (0, 0);
    for (var round = 0; round < 60; round++)
    {
        var bar = SureSet.For(true, Drawn(120));
        foreach (var r in Drawn(60))
        {
            tried++;
            kept += SureSet.Down(r.Guess!, r.Blamed) <= bar.Down + 1e-9 ? 1 : 0;
        }
    }

    Check($"one of these: keeps its promise on new wipes ({100.0 * kept / tried:0.0}% for 9 in 10)", (double)kept / tried is > 0.885 and < 0.95);
}

FaultChecks.Run(Check);
PlaceChecks.Run(Check);

Console.WriteLine(failed == 0 ? $"All {passed} checks passed." : $"{failed} of {passed + failed} checks FAILED.");
return failed == 0 ? 0 : 1;
