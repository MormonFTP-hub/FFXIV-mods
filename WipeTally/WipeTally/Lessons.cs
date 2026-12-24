using System;
using System.Collections.Generic;
using System.Linq;

namespace WipeTally;

/// <summary>
/// Learns from your picks. For each attack that set off a wipe it remembers whether you picked the person it hit, a
/// healer, a tank or someone else, and leans the next prediction for that attack the same way.
/// </summary>
public static class Lessons
{
    /// <summary>How well the predictions matched the picks.</summary>
    public static (int Wipes, int First, int FirstTwo) Score(IEnumerable<WipeRecord> records)
    {
        var (wipes, first, two) = (0, 0, 0);
        foreach (var r in records.Where(r => r is { NoWipe: false, Blamed.Count: > 0, Guess: not null }))
        {
            var named = Named(r.Guess!);
            if (named.Count == 0)
                continue;
            wipes++;
            if (r.Blamed.Contains(named[0]))
                first++;
            if (named.Take(2).Any(r.Blamed.Contains))
                two++;
        }

        return (wipes, first, two);
    }

    public static List<string> Named(Verdict verdict) => verdict.Suspects.Where(s => s.Who.Length > 0).Select(s => s.Who).ToList();

    private static string Kind(string who, string victim, string job) =>
        who == victim ? "victim" : Jobs.RoleOf(job) switch { Role.Healer => "healer", Role.Tank => "tank", _ => "other" };

    /// <summary>The most your earlier picks can take over of a prediction.</summary>
    public const double MostLean = 0.3;

    /// <summary>Lean a prediction towards what was picked before for the same attack in the same fight.</summary>
    public static void Apply(Verdict verdict, uint territory, IReadOnlyList<(string Key, string Job)> party, IEnumerable<WipeRecord> records)
    {
        if (verdict.Attack == 0 || party.Count == 0)
            return;
        var kinds = new Dictionary<string, double>();
        var n = 0;
        foreach (var r in records)
        {
            if (r.Territory != territory || r.Blamed.Count == 0 || r.Guess is not { } g || g == verdict || g.Attack != verdict.Attack || g.Cause != verdict.Cause)
                continue;
            n++;
            foreach (var key in r.Blamed)
            {
                var kind = Kind(key, g.Victim, r.Party.FirstOrDefault(p => p.Key == key)?.Job ?? "");
                kinds[kind] = kinds.GetValueOrDefault(kind) + (1.0 / r.Blamed.Count);
            }
        }

        if (n == 0)
            return;
        // A nudge, not a verdict: at up to 0.6 it made more wipes wrong than right (of 243 judged ones 5 better, 10 worse); like this 3 and 2.
        var lean = Math.Min(MostLean, n / (n + 6.0));
        var members = party.ToLookup(p => Kind(p.Key, verdict.Victim, p.Job), p => p.Key);
        var reached = kinds.Where(k => members[k.Key].Any()).ToList();
        if (reached.Count == 0)
            return;
        var total = reached.Sum(k => k.Value);
        var now = verdict.Suspects.ToDictionary(s => s.Who, s => s.Percent * (1 - lean));
        foreach (var (kind, picks) in reached)
        {
            foreach (var key in members[kind])
                now[key] = now.GetValueOrDefault(key) + (100 * lean * picks / total / members[kind].Count());
        }

        foreach (var (who, percent) in now)
        {
            if (verdict.Suspects.FirstOrDefault(s => s.Who == who) is not { } suspect)
                verdict.Suspects.Add(suspect = new Suspect { Who = who, Reasons = ["You picked someone in the same position for this attack before"] });
            suspect.Percent = (int)Math.Round(percent);
        }

        verdict.Suspects = verdict.Suspects.Where(s => s.Percent >= 3).OrderByDescending(s => s.Percent).ToList();
    }
}
