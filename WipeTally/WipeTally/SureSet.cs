using System;
using System.Collections.Generic;
using System.Linq;

namespace WipeTally;

/// <summary>
/// "It is one of these", with a rate it keeps. Naming one person can never be sure; naming the smallest group that has held the right
/// one 9 times out of 10 can (split conformal prediction). The bars come from 474 judged wipes (tools/ranking/sureset.py); with enough
/// picks of your own they come from those, so that it holds for your group.
/// </summary>
public static class SureSet
{
    /// <summary>From this many confirmed wipes on, your own picks set the bar; the newest ones count.</summary>
    public const int OwnEnough = 40;
    private const int OwnLooked = 200;

    /// <summary>More names than this say nothing.</summary>
    public const int TooMany = 4;

    public readonly record struct Bar(int Of10, double Down, bool Own);

    /// <summary>In fights the group has pulled a good number of times, and in others, where the record tells less.</summary>
    private static readonly Bar Familiar = new(9, 0.780, false), Unknown = new(8, 0.783, false);

    /// <summary>How far down the shown shares the right person was: the shares of everyone named before them; 2 when they were not named.</summary>
    public static double Down(Verdict verdict, ICollection<string> right)
    {
        var people = verdict.Suspects.Where(s => s.Who.Length > 0).ToList();
        var total = Math.Max(1, people.Sum(s => s.Percent));
        var before = 0;
        foreach (var s in people)
        {
            if (right.Contains(s.Who))
                return (double)before / total;
            before += s.Percent;
        }

        return 2;
    }

    public static Bar For(bool familiar, IEnumerable<WipeRecord> records)
    {
        var bar = familiar ? Familiar : Unknown;
        var own = records.Where(r => r is { NoWipe: false, Blamed.Count: > 0, Guess: { } g } && g.Familiar == familiar).TakeLast(OwnLooked).Select(r => Down(r.Guess!, r.Blamed)).OrderBy(d => d).ToList();
        if (own.Count < OwnEnough)
            return bar;
        // The rate that can be kept with these: 9 in 10, else 8, else 7.
        for (var of10 = 9; of10 >= 7; of10--)
        {
            var at = (int)Math.Ceiling((own.Count + 1) * of10 / 10.0) - 1;
            if (at < own.Count && own[at] <= 1)
                return new Bar(of10, own[at], true);
        }

        return bar;
    }

    /// <summary>The people it is one of, most likely first; empty when it would take too many of them.</summary>
    public static List<string> Names(Verdict verdict, Bar bar)
    {
        var people = verdict.Suspects.Where(s => s.Who.Length > 0).ToList();
        var total = Math.Max(1, people.Sum(s => s.Percent));
        var (before, names) = (0, new List<string>());
        foreach (var s in people)
        {
            // One name alone was right 82 times in 100, not 90: the promise of 9 in 10 takes two.
            if (names.Count >= (bar.Of10 >= 9 ? 2 : 1) && (double)before / total > bar.Down + 1e-9)
                break;
            names.Add(s.Who);
            before += s.Percent;
        }

        return names.Count > TooMany ? [] : names;
    }

    /// <summary>In how many of your confirmed wipes the right person was among those named.</summary>
    public static (int Held, int Of) Kept(IReadOnlyList<WipeRecord> records)
    {
        var (held, of) = (0, 0);
        foreach (var r in records.Where(r => r is { NoWipe: false, Blamed.Count: > 0, Guess: not null }))
        {
            var names = Names(r.Guess!, For(r.Guess!.Familiar, []));
            if (names.Count == 0)
                continue;
            of++;
            held += names.Any(r.Blamed.Contains) ? 1 : 0;
        }

        return (held, of);
    }
}
