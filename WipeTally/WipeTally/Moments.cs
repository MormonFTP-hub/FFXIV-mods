using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace WipeTally;

/// <summary>Where everyone stood at one moment of a pull that went right. Only jobs, marks and effects; no names.</summary>
public sealed class Layout
{
    /// <summary>x, y from the middle, in half yalms, one pair per person.</summary>
    public List<int> At { get; set; } = new();

    /// <summary>For the same people: "WAR", "WAR/4F" or "WAR//Compressed Water" (job, mark, effects).</summary>
    public List<string> Who { get; set; } = new();
}

/// <summary>
/// One attack at its n-th time in a pull, as it goes when it goes right: where people stand, who it hits, and which
/// mitigation is up. People are only known by what they were at that moment: a job, a role, the mark over their head,
/// an effect they carried. Holds no names of players.
/// </summary>
public sealed class MomentFacts
{
    public const int LayoutsKept = 16;
    private const int Enough = 5;
    private const double Lost = 9;

    public int Clean { get; set; }

    public List<Layout> Layouts { get; set; } = new();

    /// <summary>How often each kind of person was hit, and how often there was someone of that kind.</summary>
    public Dictionary<string, int> Hit { get; set; } = new();
    public Dictionary<string, int> There { get; set; } = new();

    /// <summary>Mitigation pressed for it, as "WAR:Reprisal".</summary>
    public Dictionary<string, int> Pressed { get; set; } = new();
    public Dictionary<string, int> JobsThere { get; set; } = new();

    /// <summary>One person of a layout, ready to compare.</summary>
    private readonly record struct Stand(double X, double Y, string Job, string Mark, string Effects);

    private enum By { Role, Job, Mark, Effects }

    [JsonIgnore] private (By Mode, double Usual)? how;
    [JsonIgnore] private List<Stand[]>? stands;

    public void AddLayout(Layout layout)
    {
        Layouts.Add(layout);
        if (Layouts.Count > LayoutsKept)
            Layouts.RemoveAt(0);
        (how, stands) = (null, null);
    }

    private static Stand[] Read(Layout layout) => layout.Who.Select((who, i) =>
    {
        var parts = who.Split('/', 3);
        return new Stand(layout.At[2 * i] / 2.0, layout.At[(2 * i) + 1] / 2.0, parts[0], parts.Length > 1 ? parts[1] : "", parts.Length > 2 ? parts[2] : "");
    }).ToArray();

    /// <summary>The kind of place someone has: what their mark or effect says, else their role.</summary>
    private static string Group(Stand s, By mode) => mode switch
    {
        By.Job => s.Job,
        By.Mark when s.Mark.Length > 0 => s.Mark,
        By.Effects when s.Effects.Length > 0 => s.Effects,
        _ => Jobs.RoleOf(s.Job) switch { Role.Tank => "tank", Role.Healer => "healer", _ => "dps" },
    };

    /// <summary>
    /// How far each of <paramref name="now"/> stands from their place in <paramref name="good"/>, with the whole layout
    /// turned or mirrored the way that suits most people best: when everyone but one went to the other side, the one is wrong.
    /// </summary>
    private static (double Cost, double[] Away) Compare(Stand[] now, Stand[] good, By mode)
    {
        var groups = now.Select(s => Group(s, mode)).ToArray();
        var goodGroups = good.Select(s => Group(s, mode)).ToArray();
        (double Cost, double[] Away) best = (double.MaxValue, []);
        var gx = new double[good.Length];
        var gy = new double[good.Length];
        for (var frame = 0; frame < 16; frame++)
        {
            var (sin, cos) = Math.SinCos(frame % 8 * Math.PI / 4);
            for (var g = 0; g < good.Length; g++)
            {
                var x = frame >= 8 ? -good[g].X : good[g].X;
                (gx[g], gy[g]) = ((x * cos) - (good[g].Y * sin), (x * sin) + (good[g].Y * cos));
            }

            double D(int n, int g) => Math.Sqrt(((now[n].X - gx[g]) * (now[n].X - gx[g])) + ((now[n].Y - gy[g]) * (now[n].Y - gy[g])));
            var place = Enumerable.Repeat(-1, now.Length).ToArray();
            var taken = new bool[good.Length];
            // First everyone within their own group, then whoever is left with any place that is left.
            for (var round = 0; round < 2; round++)
            {
                while (true)
                {
                    var (bn, bg, bd) = (-1, -1, double.MaxValue);
                    for (var n = 0; n < now.Length; n++)
                    {
                        if (place[n] >= 0)
                            continue;
                        for (var g = 0; g < good.Length; g++)
                            if (!taken[g] && (round == 1 || groups[n] == goodGroups[g]) && D(n, g) is var d && d < bd)
                                (bn, bg, bd) = (n, g, d);
                    }

                    if (bn < 0)
                        break;
                    (place[bn], taken[bg]) = (bg, true);
                }

                // Swap two people of the same group when that suits both better.
                for (var again = 0; again < 3; again++)
                    for (var a = 0; a < now.Length; a++)
                        for (var b = a + 1; b < now.Length; b++)
                            if (place[a] >= 0 && place[b] >= 0 && groups[a] == groups[b]
                                && Math.Min(Lost, D(a, place[b])) + Math.Min(Lost, D(b, place[a])) < Math.Min(Lost, D(a, place[a])) + Math.Min(Lost, D(b, place[b])) - 0.01)
                                (place[a], place[b]) = (place[b], place[a]);
            }

            var cost = frame == 0 ? 0.0 : 5.0;
            var away = new double[now.Length];
            for (var n = 0; n < now.Length; n++)
            {
                away[n] = place[n] >= 0 ? D(n, place[n]) : 0;
                cost += Math.Min(Lost, away[n]);
            }

            if (cost < best.Cost)
                best = (cost, away);
        }

        return best;
    }

    /// <summary>
    /// How far each person was from their place, going by the good pulls it looks most like. Two of those with somebody
    /// in the same spot are enough: some people (often healers) are free to stand in more than one.
    /// </summary>
    private static double[] Nearest(Stand[] now, IEnumerable<Stand[]> good, By mode)
    {
        var near = good.Select(g => Compare(now, g, mode)).OrderBy(c => c.Cost).Take(6).ToList();
        return now.Select((_, i) => near.Select(c => c.Away[i]).OrderBy(d => d).ElementAt(Math.Min(1, near.Count - 1))).ToArray();
    }

    /// <summary>
    /// For everyone whose place is known: how many yalms they were away from it, beyond the usual differences between good
    /// pulls. Empty when people stand anywhere for this attack, or it was not seen often enough.
    /// </summary>
    public Dictionary<string, double> OutOfPlace(IReadOnlyList<(string Key, string Kind, Spot At)> people)
    {
        if (Layouts.Count < Enough || people.Count < 5)
            return new();
        stands ??= Layouts.Select(Read).ToList();
        if (how == null)
        {
            // What decides where to stand here: the role, the job, the mark or the effect? Whatever makes the good pulls most
            // alike. The job is preferred when every job has its own spot, as in a fixed group: it tells people apart.
            how = (By.Role, 99);
            foreach (var mode in new[] { By.Role, By.Job, By.Mark, By.Effects })
            {
                if (mode is By.Mark or By.Effects && stands.Count(l => l.Count(s => (mode == By.Mark ? s.Mark : s.Effects).Length > 0) >= 2) < stands.Count * 0.7)
                    continue;
                var all = stands.SelectMany((l, i) => Nearest(l, stands.Where((_, j) => j != i), mode)).OrderBy(d => d).ToList();
                var usual = all[(int)(all.Count * 0.85)];
                if (mode == By.Job ? usual <= (how.Value.Usual * 1.1) + 0.3 : usual < how.Value.Usual * 0.92)
                    how = (mode, usual);
            }
        }

        var (by, normal) = how.Value;
        if (normal > 7)
            return new();
        var now = Read(new Layout { At = people.SelectMany(p => new[] { (int)Math.Round(2 * p.At.X), (int)Math.Round(2 * p.At.Y) }).ToList(), Who = people.Select(p => p.Kind).ToList() });
        var away = Nearest(now, stands, by);
        Raw = people.Select((p, i) => (p.Key, Off: away[i])).ToDictionary(p => p.Key, p => p.Off);
        return people.Select((p, i) => (p.Key, Off: Math.Max(0, away[i] - Math.Max(1.5, normal)))).ToDictionary(p => p.Key, p => p.Off);
    }

    /// <summary>The last answer of <see cref="OutOfPlace"/> without taking the usual differences off.</summary>
    [JsonIgnore] public Dictionary<string, double>? Raw { get; private set; }

    /// <summary>What decides where to stand, and the usual difference in yalms (for the replay tool).</summary>
    [JsonIgnore] public string How => how is { } h ? $"{h.Mode} {h.Usual:0.0}" : "-";

    /// <summary>The kind of person this attack is for ("" when it can be anyone), when it is for one person.</summary>
    public string For()
    {
        if (Clean < Enough)
            return "";
        var best = "";
        var bestThere = double.MaxValue;
        foreach (var (kind, hits) in Hit)
        {
            var there = There.GetValueOrDefault(kind);
            // Hit nearly every time, and the more particular the kind the better.
            if (hits >= Clean * 0.85 && there < bestThere && there <= Clean * 2.2)
                (best, bestThere) = (kind, there);
        }

        return best;
    }

    /// <summary>
    /// How often it hits people like this one, 0 to 1, going by whatever tells most about them; null when that is not known.
    /// </summary>
    public (double Often, string Kind)? HitsKind(IEnumerable<string> kinds)
    {
        (double Often, string Kind)? best = null;
        foreach (var kind in kinds)
        {
            var there = There.GetValueOrDefault(kind);
            if (there < 6)
                continue;
            var often = (Hit.GetValueOrDefault(kind) + 0.5) / (there + 1);
            if (best == null || Math.Abs(often - 0.5) > Math.Abs(best.Value.Often - 0.5))
                best = (often, kind);
        }

        return best;
    }

    /// <summary>What people of that job press for it in most good pulls.</summary>
    public IEnumerable<(string Action, double Often)> PressedBy(string job)
    {
        var n = JobsThere.GetValueOrDefault(job);
        if (n < 4)
            yield break;
        foreach (var (key, times) in Pressed)
        {
            if (key.StartsWith(job + ":", StringComparison.Ordinal) && times >= n * 0.65)
                yield return (key[(job.Length + 1)..], (double)times / n);
        }
    }
}

/// <summary>What someone was at one moment of a pull.</summary>
public static class Kinds
{
    private const double MarkLasts = 45;

    // Left over from deaths and hits; they say nothing about where to stand.
    private static readonly string[] Leftovers =
        ["Weakness", "Brink of Death", "Damage Down", "Vulnerability Up", "Resistance Down", "Transcendent", "Heavy", "Bind", "Slow", "Stun", "Sleep", "Bleeding", "Down for the Count"];

    public static IEnumerable<string> Of(PullLog pull, Fighter who, double at)
    {
        if (pull.Party.Count(p => p.Job == who.Job) == 1)
            yield return "j:" + who.Job;
        if (pull.MarkOn(who.Key, at, MarkLasts) is { } mark)
            yield return $"m:{mark:X}";
        else if (pull.Party.Any(p => p != who && pull.MarkOn(p.Key, at, MarkLasts) != null))
            yield return "m:-";
        // Just before: what a hit clears is gone in the same instant.
        foreach (var name in pull.DebuffsOn(who.Key, at - 0.7))
            if (!Leftovers.Any(l => name.Contains(l, StringComparison.OrdinalIgnoreCase)))
                yield return "e:" + name;
    }

    /// <summary>Everyone alive at that moment and where they stood, from the middle of the arena.</summary>
    public static List<(string Key, string Kind, Spot At)> Standing(PullLog pull, double at)
    {
        var centre = pull.Centre();
        var list = new List<(string, string, Spot)>();
        foreach (var p in pull.Alive(at))
        {
            if (pull.Where(p.Key, at) is not { } s)
                continue;
            var kinds = Of(pull, p, at).ToList();
            var mark = kinds.FirstOrDefault(k => k[0] == 'm' && k != "m:-")?[2..] ?? "";
            var effects = string.Join("+", kinds.Where(k => k[0] == 'e').Select(k => k[2..]).OrderBy(k => k, StringComparer.Ordinal));
            list.Add((p.Key, effects.Length > 0 ? $"{p.Job}/{mark}/{effects}" : mark.Length > 0 ? $"{p.Job}/{mark}" : p.Job, new Spot(s.X - centre.X, s.Y - centre.Y)));
        }

        return list;
    }

    public static IEnumerable<string> WithRole(PullLog pull, Fighter who, double at) => Of(pull, who, at).Append("r:" + who.Role);

    /// <summary>In words.</summary>
    public static string Say(string kind) => kind.Length < 3 ? "" : kind[0] switch
    {
        'm' => kind == "m:-" ? "no marker" : "their marker",
        'e' => kind[2..],
        'r' => kind[2..].ToLowerInvariant() + "s",
        _ => kind[2..],
    };
}
