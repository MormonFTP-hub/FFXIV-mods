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
    private Task saving = Task.CompletedTask;

    public Predictor(string folder)
    {
        file = Path.Combine(folder, "fights.json");
        known = LoadKnown();
        using var lists = Embedded("mistakes.json");
        known.LoadLists(lists);
        using var attacks = Embedded("attacks.json");
        known.LoadAttacks(attacks);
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
            foreach (var (territory, fight) in start.Fights)
                learned.Fights.TryAdd(territory, fight);
            return learned;
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not read what was learned about the fights; starting from what came with the plugin");
            return start;
        }
    }

    /// <summary>What most likely caused this pull to go wrong, or null when there is nothing to go on.</summary>
    public Verdict? Judge(PullLog? pull, TallyBook book)
    {
        if (pull == null || pull.Deaths.Count == 0)
            return null;
        try
        {
            var verdict = FaultFinder.Judge(pull, known);
            if (verdict != null)
                Lessons.Apply(verdict, pull.Territory, pull.Party.Select(p => (p.Key, p.Job)).ToList(), book.Records);
            return verdict;
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Could not judge the pull");
            return null;
        }
    }

    /// <summary>A pull is over: remember how its attacks went. No names are kept.</summary>
    public void Learn(PullLog pull)
    {
        try
        {
            known.Learn(pull);
            var bytes = new MemoryStream();
            known.Save(bytes);
            saving = saving.ContinueWith(_ => Write(bytes.ToArray()), TaskScheduler.Default);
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
