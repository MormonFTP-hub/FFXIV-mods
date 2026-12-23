using System.Reflection;
using System.Text.Json;
using WipeTally;

/// <summary>
/// The wipes written out by `evidence`, judged by somebody else, against this version and an older build of the plugin.
/// Both learn from the pulls before each wipe, as in the other modes.
/// </summary>
public static class Versus
{
    private sealed record Judged(string Sure, List<(string Who, double Share)> Culprits, string File);
    private sealed record Row(string Wipe, string Zone, Judged[] Others, List<string> New, List<string> Old, string[] Known, string First);

    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true };
    private static readonly Dictionary<DateTime, (string Wipe, string[] Tags)> index = new();
    private static readonly Dictionary<string, List<Judged>> judged = new();
    private static readonly List<Row> rows = new();
    private static Type oldPull = null!, oldFinder = null!, oldKnown = null!;
    private static object oldKnowledge = null!;

    public static void Start(string indexFile, string oldDll, string[] verdictFiles, string lists, string attacks)
    {
        foreach (var line in File.ReadAllLines(indexFile))
        {
            var p = line.Split('|');
            index[DateTime.Parse(p[1], null, System.Globalization.DateTimeStyles.RoundtripKind)] = (p[0], p[2].Split(','));
        }

        foreach (var file in verdictFiles)
        {
            foreach (var v in JsonDocument.Parse(File.ReadAllText(file)).RootElement.EnumerateArray())
            {
                var name = $"wipe{v.GetProperty("wipe").GetInt32():00}";
                if (!judged.TryGetValue(name, out var list))
                    judged[name] = list = new();
                list.Add(new Judged(v.GetProperty("sure").GetString()!, v.GetProperty("culprits").EnumerateArray()
                    .Select(c => (c.GetProperty("who").GetString()!, c.GetProperty("share").GetDouble())).OrderByDescending(c => c.Item2).ToList(), Path.GetFileName(file)));
            }
        }

        var old = Assembly.LoadFrom(oldDll);
        (oldPull, oldFinder, oldKnown) = (old.GetType("WipeTally.PullLog")!, old.GetType("WipeTally.FaultFinder")!, old.GetType("WipeTally.FightKnowledge")!);
        oldKnowledge = Activator.CreateInstance(oldKnown)!;
        using var l = File.OpenRead(lists);
        oldKnown.GetMethod("LoadLists")!.Invoke(oldKnowledge, [l]);
        using var a = File.OpenRead(attacks);
        oldKnown.GetMethod("LoadAttacks")!.Invoke(oldKnowledge, [a]);
        // Versions from 0.4 on carry their strategies with them.
        if (oldKnown.GetMethod("LoadStrategies") is { } load && old.GetManifestResourceStream("strategies.json") is { } strategies)
            load.Invoke(oldKnowledge, [strategies]);
        Console.WriteLine($"old version: {old.GetName().Version}");
    }

    public static void Add(ReplayedPull pull, Verdict? verdict, HashSet<string> answer, FightKnowledge known)
    {
        var log = JsonSerializer.Deserialize(JsonSerializer.Serialize(pull.Log, Options), oldPull, Options)!;
        if (index.TryGetValue(pull.Start, out var which) && judged.TryGetValue(which.Wipe, out var others))
        {
            var tag = pull.Log.Party.Select((p, i) => (p.Key, Tag: which.Tags[i])).ToDictionary(p => p.Key, p => p.Tag);
            string T(string key) => key.Length == 0 ? "nobody" : tag.GetValueOrDefault(key, "?");
            var old = oldFinder.GetMethod("Judge")!.Invoke(null, [log, oldKnowledge]);
            var oldNamed = old == null ? [] : ((System.Collections.IEnumerable)old.GetType().GetProperty("Suspects")!.GetValue(old)!).Cast<object>()
                .Select(s => T((string)s.GetType().GetProperty("Who")!.GetValue(s)!)).ToList();
            rows.Add(new Row(which.Wipe, pull.Zone, others.ToArray(), verdict?.Suspects.Select(s => T(s.Who)).ToList() ?? [], oldNamed, answer.Select(T).ToArray(),
                T(pull.Log.Deaths.MinBy(d => d.At)?.Who ?? "")));
        }

        oldKnown.GetMethod("Learn")!.Invoke(oldKnowledge, [log]);
    }

    public static void Print()
    {
        static List<string> People(List<string> named) => named.Where(n => n != "nobody").ToList();
        void Line(string set, IEnumerable<(Row Row, Judged By)> some)
        {
            var all = some.Where(s => s.By.Culprits[0].Who != "nobody").ToList();
            if (all.Count == 0)
                return;
            // Somebody else's first choice; those they hold nearly as likely count too.
            bool Right((Row Row, Judged By) s, IEnumerable<string> named) => named.Any(n => s.By.Culprits.Any(c => c.Who == n && c.Share >= s.By.Culprits[0].Share * 0.85));
            string Rate(Func<Row, List<string>> of) => $"first {100.0 * all.Count(s => Right(s, People(of(s.Row)).Take(1))) / all.Count,3:0}%  first two {100.0 * all.Count(s => Right(s, People(of(s.Row)).Take(2))) / all.Count,3:0}%";
            Console.WriteLine($"{set,-34} {all.Count,3} wipes   new: {Rate(r => r.New)}   old: {Rate(r => r.Old)}   first to die: {100.0 * all.Count(s => Right(s, [s.Row.First])) / all.Count:0}%");
        }

        var fresh = rows.Where(r => r.Known.Length == 0).SelectMany(r => r.Others.Select(o => (r, o))).ToList();
        Line("not looked at before, all", fresh);
        foreach (var sure in new[] { "high", "medium", "low" })
            Line($"  {sure}", fresh.Where(f => f.o.Sure == sure));
        foreach (var zone in fresh.GroupBy(f => f.r.Zone))
            Line($"  {zone.Key}"[..Math.Min(34, zone.Key.Length + 2)], zone);
        foreach (var file in fresh.GroupBy(f => f.o.File))
            Line($"  {file.Key}", file);

        var controls = rows.Where(r => r.Known.Length > 0).SelectMany(r => r.Others.Select(o => (r, o))).ToList();
        Console.WriteLine($"wipes with a known answer: the judge named them first in {controls.Count(c => c.r.Known.Contains(c.o.Culprits[0].Who))} of {controls.Count}, in the first two {controls.Count(c => c.o.Culprits.Take(2).Any(x => c.r.Known.Contains(x.Who)))}");
        var twice = rows.Where(r => r.Others.Length > 1).ToList();
        Console.WriteLine($"judged twice: the same first choice in {twice.Count(r => r.Others[0].Culprits[0].Who == r.Others[1].Culprits[0].Who)} of {twice.Count}");
        Console.WriteLine();
        // For tools/ranking/compare.py: what the old version said about each.
        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "wipetally_versus.jsonl"), rows.Select(r => JsonSerializer.Serialize(new { wipe = r.Wipe, start = index.First(i => i.Value.Wipe == r.Wipe).Key.ToString("o"), old = r.Old })));
        foreach (var r in rows.OrderBy(r => r.Wipe))
            foreach (var o in r.Others)
                Console.WriteLine($"{r.Wipe} {(r.Known.Length > 0 ? "known " + string.Join(",", r.Known) : ""),-12} judge {o.Sure,-6} {string.Join(" ", o.Culprits.Take(3).Select(c => $"{c.Who} {c.Share:0.0}")),-34} new {string.Join(" ", r.New.Take(3)),-20} old {string.Join(" ", r.Old.Take(3))}");
    }
}
