using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace WipeTally;

/// <summary>Keeps what is known about the fights, judges pulls with it, and learns from every pull.</summary>
public sealed class Predictor
{
    private readonly string file;
    private readonly FightKnowledge known;

    // Judging and learning happen one after the other away from the game's own thread: a long pull takes a quarter second.
    private Task work = Task.CompletedTask;
    private int asked;

    /// <summary>Duties you have pulled yourself: only those are saved, the rest comes with the plugin.</summary>
    private readonly System.Collections.Generic.HashSet<uint> played = new();

    public Predictor(string folder)
    {
        file = Path.Combine(folder, "fights.json");
        known = LoadKnown();
        using var lists = Embedded("mistakes.json");
        known.LoadLists(lists);
        using var attacks = Embedded("attacks.json");
        known.LoadAttacks(attacks);
        using var strategies = Embedded("strategies.json");
        known.LoadStrategies(strategies);
    }

    private static Stream Embedded(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);

    private FightKnowledge LoadKnown()
    {
        using var seed = Embedded("fights.json");
        var start = FightKnowledge.Load(seed);
        if (!File.Exists(file))
            return start;
        try
        {
            using var own = File.OpenRead(file);
            var learned = FightKnowledge.Load(own);
            played.UnionWith(learned.Fights.Keys);
            foreach (var (territory, fight) in start.Fights)
                learned.Fights.TryAdd(territory, fight);
            // Of two views of the same mechanic, the one that rests on more good pulls.
            foreach (var (territory, moments) in start.Moments)
            {
                if (!learned.Moments.TryGetValue(territory, out var here))
                    learned.Moments[territory] = here = new();
                foreach (var (key, moment) in moments)
                    if (!here.TryGetValue(key, out var mine) || mine.Layouts.Count < Math.Min(8, moment.Layouts.Count))
                        here[key] = moment;
            }
            return learned;
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not read what was learned about the fights; starting from what came with the plugin");
            return start;
        }
    }

    /// <summary>
    /// Find out what most likely caused this pull to go wrong. <paramref name="done"/> is called from another thread, and
    /// not at all when there is nothing to go on or something newer was asked in the meantime.
    /// </summary>
    public void Judge(PullLog? running, TallyBook book, Action<Verdict> done)
    {
        if (running == null || running.Deaths.Count == 0)
            return;
        var pull = running.Copy();
        var before = book.Records.Where(r => r.Territory == pull.Territory && r.Blamed.Count > 0 && r.Guess != null)
            .Select(r => new WipeRecord { Territory = r.Territory, Party = r.Party, Blamed = [.. r.Blamed], Guess = r.Guess }).ToList();
        var number = System.Threading.Interlocked.Increment(ref asked);
        work = work.ContinueWith(_ =>
        {
            if (number == System.Threading.Volatile.Read(ref asked) && Judge(pull, before) is { } verdict)
                done(verdict);
        }, TaskScheduler.Default);
    }

    private Verdict? Judge(PullLog pull, System.Collections.Generic.List<WipeRecord> before)
    {
        try
        {
            var verdict = FaultFinder.Judge(pull, known);
            // Your own pulls, and enough of them: the bars of SureSet were set that way.
            if (verdict != null)
                verdict.Familiar = played.Contains(pull.Territory) && known.Seen(pull.Territory) >= 10;
            if (verdict != null)
                Lessons.Apply(verdict, pull.Territory, pull.Party.Select(p => (p.Key, p.Job)).ToList(), before);
            return verdict;
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Could not judge the pull");
            return null;
        }
    }

    /// <summary>A pull is over: remember how its attacks went. No names are saved.</summary>
    public void Learn(PullLog pull) => work = work.ContinueWith(_ => LearnNow(pull), TaskScheduler.Default);

    private void LearnNow(PullLog pull)
    {
        try
        {
            known.Learn(pull);
            var bytes = new MemoryStream();
            played.Add(pull.Territory);
            known.Save(bytes, played);
            Write(bytes.ToArray());
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Could not learn from the pull");
        }
    }

    private void Write(byte[] bytes)
    {
        try
        {
            File.WriteAllBytes(file + ".new", bytes);
            File.Move(file + ".new", file, true);
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not save what was learned about the fights");
        }
    }
}
