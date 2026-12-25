using System;
using System.Collections.Generic;
using System.Linq;

namespace WipeTally;

/// <summary>
/// The part that settles whose job something was where the fight itself says so: who carried it, who is tied to whom, who had
/// skipped a round, who took something from the one it belonged to.
/// </summary>
public sealed partial class FaultFinder
{
    private readonly Dictionary<(Wave, string), Incident?> tied = new();

    private double Out(string who, double at) => pull.Where(who, at) is { } s ? s.To(pull.Centre()) : 0;

    /// <summary>Two people tied to each other were too close together, or too far apart, when it was checked.</summary>
    private Incident? BadPair(TiedPair rule, Wave wave, string victim)
    {
        var effects = pull.Effects.Where(e => e.Name.Equals(rule.Effect, StringComparison.OrdinalIgnoreCase) && e.At <= wave.At).Select(e => e.Who).Distinct()
            .Where(k => pull.DebuffsOn(k, wave.At - 1.2).Contains(rule.Effect)).ToList();
        if (!effects.Contains(victim))
            return null;
        // The two of them alone, or the one a line was drawn to when they got it.
        var other = effects.Count == 2 ? effects.First(k => k != victim)
            : pull.Tethers.Where(t => t.At <= wave.At && t.At > wave.At - 40 && (t.Who == victim || t.Other == victim) && t.Other.Length > 0).OrderBy(t => t.At)
                .Select(t => t.Who == victim ? t.Other : t.Who).LastOrDefault(effects.Contains) ?? "";
        if (other.Length == 0 || pull.Where(victim, wave.At) is not { } a || pull.Where(other, wave.At) is not { } b)
            return null;
        var key = (wave, string.CompareOrdinal(victim, other) < 0 ? victim + "|" + other : other + "|" + victim);
        if (tied.TryGetValue(key, out var told))
            return told;
        var gap = a.To(b);
        var close = rule.Min > 0 && gap < rule.Min;
        if (!close && !(rule.Max > 0 && gap > rule.Max))
            return tied[key] = null;
        double Wrong(string who)
        {
            var far = Out(who, wave.At);
            if (!close)
                return rule.Min > 0 ? PlacesAround(wave).GetValueOrDefault(who) : far;
            // One of them has somebody to stand beside, the other a place of their own.
            if (rule.Like.Length > 0 && rule.Spot > 0 && pull.Where(who, wave.At) is { } mine)
            {
                var beside = pull.Alive(wave.At - 0.1).Where(p => pull.DebuffsOn(p.Key, wave.At - 1.2).Contains(rule.Like)).Select(p => pull.Where(p.Key, wave.At)).OfType<Spot>().ToList();
                if (beside.Count > 0)
                    return Math.Max(0, (beside.Min(s => s.To(mine)) < 9 ? beside.Average(s => s.To(pull.Centre())) : rule.Spot) - far);
            }

            return 20 - far;
        }

        var (one, two) = (Wrong(victim), Wrong(other));
        var incident = new Incident { At = wave.At, Cause = Cause.FailedMechanic, Attack = wave.Id,
            Text = $"{Name(victim)} and {Name(other)} had {rule.Effect} and stood {gap:0.0} yalms apart ({(close ? $"at least {rule.Min:0}" : $"at most {rule.Max:0}")})" };
        if (Math.Abs(one - two) < 0.7)
            return tied[key] = incident.Give(victim, 0.43).Give(other, 0.43).Give("", 0.14);
        var wrong = one > two ? victim : other;
        incident.Text += $"; {Name(wrong)} was the one further {(close ? "in" : "out")}";
        return tied[key] = incident.Give(wrong, 0.62).Give(wrong == victim ? other : victim, 0.24).Give("", 0.14);
    }

    /// <summary>People chained in a ring have to stand away from both neighbours: whoever stood with both of theirs is wrong.</summary>
    private Incident? WrongEnd(ChainedRing rule, Wave wave)
    {
        var held = pull.Effects.Where(e => e.Name.Equals(rule.Effect, StringComparison.OrdinalIgnoreCase) && e.At <= wave.At && e.At > wave.At - rule.Lasts).Select(e => e.Who).Distinct().ToList();
        if (held.Count != 4 || held.Any(k => pull.Where(k, wave.At) == null))
            return null;
        var links = pull.Tethers.Where(t => t.At <= wave.At && t.At > wave.At - rule.Lasts - 1 && held.Contains(t.Who) && held.Contains(t.Other)).Select(t => (t.Who, t.Other)).ToList();
        List<string> Next(string k) => links.Where(l => l.Who == k).Select(l => l.Other).Concat(links.Where(l => l.Other == k).Select(l => l.Who)).Distinct().ToList();
        if (held.Any(k => Next(k).Count != 2))
            return null;
        var near = held.ToDictionary(k => k, k => Next(k).Count(o => pull.Where(o, wave.At)!.Value.To(pull.Where(k, wave.At)!.Value) < rule.Far));
        if (near.Count(n => n.Value == 2) != 1)
            return null;
        var wrong = near.First(n => n.Value == 2).Key;
        return new Incident { At = wave.At, Cause = Cause.FailedMechanic, Attack = wave.Id,
                Text = $"{Name(wrong)} stood with {Names(Next(wrong))}, the two people they were chained to" }
            .Give(wrong, 0.7).Give(held.Where(k => k != wrong).Select(k => pull.Find(k)!), 0.18).Give("", 0.12);
    }

    /// <summary>People locked in a row where each sets off the next one: the one out of reach of the others.</summary>
    private Incident? OutOfRow(LinkedRow rule, double at)
    {
        var got = pull.Effects.Where(e => e.Name.Equals(rule.Effect, StringComparison.OrdinalIgnoreCase) && e.At <= at && e.At > at - rule.After).GroupBy(e => Math.Round(e.At / 3)).LastOrDefault();
        var row = got?.Select(e => e.Who).Distinct().ToList();
        if (row is not { Count: 3 })
            return null;
        var when = got!.Max(e => e.At) + 1;
        // Somebody who was picked for it died before it closed: it took a stand-in, who could not know.
        if (pull.Deaths.Any(d => d.At > when - 8 && d.At <= when))
            return null;
        var spots = row.Where(k => pull.Where(k, when) != null).ToDictionary(k => k, k => pull.Where(k, when)!.Value);
        if (spots.Count != 3)
            return null;
        var apart = spots.ToDictionary(s => s.Key, s => spots.Where(o => o.Key != s.Key).Min(o => o.Value.To(s.Value)));
        var worst = apart.MaxBy(a => a.Value);
        if (worst.Value <= rule.Within || apart.Count(a => a.Value > rule.Within) != 1)
            return null;
        // The other two on one spot: the place between was left empty by one of them, not by the one who could not be reached.
        var two = row.Where(k => k != worst.Key).ToList();
        if (spots[two[0]].To(spots[two[1]]) < rule.Within * 0.4)
            return new Incident { At = when - 1, Cause = Cause.FailedMechanic, Big = true,
                Text = $"{Names(two)} stood on the same spot with {rule.Effect}, so {Name(worst.Key)} was {worst.Value:0.0} yalms away and out of reach" }.Give(two.Select(k => pull.Find(k)!), 0.76).Give(worst.Key, 0.09).Give("", 0.15);
        return new Incident { At = when - 1, Cause = Cause.FailedMechanic, Big = true,
            Text = $"{Name(worst.Key)} was {worst.Value:0.0} yalms from the next one with {rule.Effect}: out of reach" }.Give(worst.Key, 0.75).Give(row.Where(k => k != worst.Key).Select(k => pull.Find(k)!), 0.1).Give("", 0.15);
    }

    /// <summary>
    /// Everybody takes one in turn and the nearest get it: somebody had theirs for the second time because the one or two people
    /// who had had none were not near enough.
    /// </summary>
    private Incident? Skipped(Wave wave, EnemyAction action)
    {
        var who = action.Aimed;
        if (known.Duty(pull.Territory, wave.Id)?.Nearest != true || pull.Find(who) == null || wave.Actions.Count < 3 || !wave.Hits.Any(t => t.Who == who && t.Debuffs.Any(e => IsVulnerability(e.Name)))
            || waves.LastOrDefault(w => w.Id == wave.Id && w.At < wave.At - 1 && w.At > wave.At - 12) is not { } round || !round.Actions.Any(a => a.Aimed == who))
            return null;
        var free = pull.Alive(wave.At - 0.1).Where(p => !wave.People.ContainsKey(p.Key) && !round.People.ContainsKey(p.Key) && !pull.IsDead(p.Key, round.At)).ToList();
        if (free.Count is 0 or > 2)
            return null;
        var caught = action.Targets.Where(t => t.Damage >= 0 && t.Who != who).Select(t => pull.Find(t.Who)).OfType<Fighter>().ToList();
        // Those done with their round walk out. Where they were just before it came: no further out than most of those whose turn
        // it was means they had not left, further out than all of them that they had. In between it can be either of them.
        var then = wave.At - 0.5;
        var turn = action.From is { } from ? wave.Actions.Where(a => a != action && a.Aimed != who).Select(a => pull.Where(a.Aimed, then)).OfType<Spot>().Select(s => s.To(from)).OrderBy(d => d).ToList() : [];
        var gone = action.From is { } middle && pull.Where(who, then) is { } mine ? mine.To(middle) : double.MaxValue;
        var none = $"{Names(free.Select(p => p.Key))} had none and {(free.Count == 1 ? "was" : "were")} not near enough";
        var (stayed, late, why) = turn.Count == 0 || gone >= turn[^1] + 0.3 ? (0.18, 0.62, "; " + none)
            : gone < turn[turn.Count / 2] ? (0.55, 0.25, ": still close in after their own round")
            : (0.38, 0.42, $": not far enough out after their own round, or {none}");
        var incident = new Incident { Cause = Cause.FailedMechanic, Attack = wave.Id, Text = $"{Name(who)} drew {wave.Name} twice in a row{why}" }
            .Give(free, late).Give(who, stayed).Give("", 0.1);
        return caught.Count > 0 ? incident.Give(caught, 0.1) : incident.Give("", 0.1);
    }
}
