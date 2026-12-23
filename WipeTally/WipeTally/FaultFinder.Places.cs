using System;
using System.Collections.Generic;
using System.Linq;

namespace WipeTally;

/// <summary>
/// The part that goes by where people stood: who was away from their usual place, who walked into whom, who was missing
/// from a stack, and whose job something was. The one who dies is often not the one who was wrong.
/// </summary>
public sealed partial class FaultFinder
{
    /// <summary>Yalms beyond the usual differences that start to mean something.</summary>
    private const double Astray = 2.5;

    private readonly Dictionary<Wave, Dictionary<string, double>> places = new();

    /// <summary>How far everyone was from their usual place when this attack came, where that is known.</summary>
    private Dictionary<string, double> Places(Wave wave)
    {
        if (!places.TryGetValue(wave, out var off))
            places[wave] = off = pull.Tracks.Count > 0 && known.Moment(pull.Territory, wave) is { } moment
                ? moment.OutOfPlace(Kinds.Standing(pull, wave.At))
                : new();
        return off;
    }

    /// <summary>The same for the attack itself, or when nothing is known about that one, for what came just before it.</summary>
    private Dictionary<string, double> PlacesAround(Wave wave)
    {
        var own = Places(wave);
        return own.Count > 0 ? own : waves.Where(w => w.Name.Length > 0 && w.At <= wave.At && w.At > wave.At - 2.5).Reverse().Take(4)
            .Select(Places).FirstOrDefault(p => p.Count > 0) ?? own;
    }

    /// <summary>
    /// Shift the blame for a mechanic that went wrong towards whoever was not where they should have been, also when it
    /// did not hit them.
    /// </summary>
    private Incident ByPlace(Incident incident, Wave wave, double others = 0.5)
    {
        var off = PlacesAround(wave);
        if (off.Count == 0)
            return incident;
        var named = incident.Blame.Where(b => b.Key.Length > 0).ToDictionary(b => b.Key, b => b.Value);
        var astray = off.Where(o => o.Value > Astray && (others > 0 || named.ContainsKey(o.Key)))
            .ToDictionary(o => o.Key, o => Math.Min(1.2, (o.Value - Astray + 1) / 6) * (named.ContainsKey(o.Key) ? 1 : others));
        if (astray.Count == 0)
            return incident;
        var sure = Math.Min(0.8, 0.3 + (0.5 * astray.Values.Max()));
        var nobody = incident.Blame.GetValueOrDefault("");
        var moved = (sure * named.Values.Sum()) + (sure * 0.7 * nobody);
        foreach (var who in named.Keys)
            incident.Blame[who] *= 1 - sure;
        if (nobody > 0)
            incident.Blame[""] = nobody * (1 - (sure * 0.7));
        foreach (var (who, much) in astray)
            incident.Give(who, moved * much / astray.Values.Sum());
        var worst = astray.OrderByDescending(a => a.Value).First().Key;
        incident.Text += $"; {Name(worst)} was {off[worst]:0} yalms from the usual place";
        return incident;
    }

    /// <summary>The people this attack is for, by mark, effect or role, as learned from pulls that went well.</summary>
    private List<Fighter> MeantFor(Wave wave)
    {
        var kind = known.Moment(pull.Territory, wave)?.For() ?? "";
        return kind.Length < 3 || kind[0] == 'j' ? [] : pull.Alive(wave.At).Where(p => Kinds.WithRole(pull, p, wave.At).Contains(kind)).ToList();
    }

    /// <summary>
    /// It was a tank's to take (a tether, a swap), and somebody else had it: the tank who did not take it, not the one it
    /// killed. Null when that is not what happened.
    /// </summary>
    private Incident? TankMissed(Wave wave, string attack, AttackFacts? facts, Func<Cause, string, Incident> make)
    {
        if (facts is not { TankShare: >= 0.85, Hits: >= 8 } && known.Moment(pull.Territory, wave)?.For() != "r:Tank" && known.JobFor(pull.Territory, wave.Id) != "tank")
            return null;
        // Whose it was: the tether, or whoever stood in the middle of it.
        var had = wave.Actions.Select(a => a.Tethered.Length > 0 ? a.Tethered : a.Aimed).Where(k => k.Length > 0 && pull.Find(k) != null).Distinct().ToList();
        var wrong = had.Where(k => RoleOf(k) != Role.Tank).ToList();
        var idle = Living(wave.At, Role.Tank).Where(t => !had.Contains(t.Key)).ToList();
        if (wrong.Count == 0 || idle.Count == 0 || (!wave.Actions.Any(a => a.Tethered.Length > 0) && had.Count > 2))
            return null;
        var tethered = wave.Actions.Any(a => a.Tethered == wrong[0]);
        return make(tethered ? Cause.TankSwap : Cause.LostAggro,
                $"{Name(wrong[0])} had {attack}{(tethered ? "'s tether" : "")}, which is a tank's; {Names(idle.Select(t => t.Key))} did not have one")
            .Give(idle, 0.75).Give(wrong[0], 0.15).Give("", 0.1);
    }

    /// <summary>Two people who must not touch did: the one who walked into the other.</summary>
    private double WalkedInto(string one, string other, double at)
    {
        // 0.5 when both closed the gap alike, 1 when it was all the first one.
        if (pull.Where(one, at - 2.5) is not { } a0 || pull.Where(one, at) is not { } a1 || pull.Where(other, at - 2.5) is not { } b0 || pull.Where(other, at) is not { } b1)
            return 0.5;
        var gap = a0.To(b0);
        var (byOne, byOther) = (Math.Max(0, gap - a1.To(b0)), Math.Max(0, gap - a0.To(b1)));
        return byOne + byOther < 1.5 ? 0.5 : (byOne + 0.75) / (byOne + byOther + 1.5);
    }

    /// <summary>
    /// Who should have been in a stack that was short: not the people busy with something else, first the one away from
    /// their usual place, else the nearest one with nothing to do.
    /// </summary>
    private Dictionary<string, double> MissingFrom(Wave wave, EnemyAction action, IReadOnlyList<Fighter> missing)
    {
        var at = action.At;
        var inside = action.Targets.Where(t => t.Damage >= 0).Select(t => pull.Where(t.Who, at)).OfType<Spot>().ToList();
        if (inside.Count == 0 || missing.Count == 0)
            return missing.ToDictionary(p => p.Key, _ => 1.0 / Math.Max(1, missing.Count));
        var middle = new Spot(inside.Average(s => s.X), inside.Average(s => s.Y));
        var off = PlacesAround(wave);
        var share = new Dictionary<string, double>();
        foreach (var p in missing)
        {
            var spot = pull.Where(p.Key, at);
            var much = spot is { } s ? 1 / (1 + (Math.Max(0, s.To(middle) - 4) / 4)) : 0.3;
            // In another one of the same kind, or hit by something else at that moment: busy.
            if (spot is { } here && wave.Actions.Any(a => a != action && a.From is { } o && o.To(here) < 4.5))
                much *= 0.1;
            if (waves.Any(w => w != wave && w.Name.Length > 0 && Math.Abs(w.At - at) < 0.8 && w.People.ContainsKey(p.Key) && w.People.Count <= 3))
                much *= 0.25;
            much += Math.Min(1.5, Math.Max(0, off.GetValueOrDefault(p.Key) - Astray) / 4);
            share[p.Key] = much;
        }

        var sum = share.Values.Sum();
        return share.ToDictionary(x => x.Key, x => x.Value / sum);
    }

    /// <summary>People who were far from their place shortly before it went wrong and are not in the story yet.</summary>
    private void FindAstray(double trigger)
    {
        var worst = new Dictionary<string, (double Off, Wave Wave, int Times)>();
        foreach (var wave in waves.Where(w => w.Name.Length > 0 && w.At > trigger - 8 && w.At <= trigger + 0.2))
        {
            foreach (var (who, off) in Places(wave).Where(p => p.Value >= 5))
            {
                var before = worst.GetValueOrDefault(who);
                worst[who] = (Math.Max(off, before.Off), off > before.Off ? wave : before.Wave, before.Times + 1);
            }
        }

        foreach (var (who, w) in worst)
        {
            if (w.Times < 2 && w.Off < 8)
                continue;
            incidents.Add(new Incident
            {
                At = w.Wave.At, Victim = who, Cause = Cause.WrongPlace, Attack = w.Wave.Id,
                Text = $"{Name(who)} was {w.Off:0} yalms from the usual place at {w.Wave.Name}",
            }.Give(who, AstrayShare * Math.Min(1, w.Off / 12)));
        }
    }

    /// <summary>Set by replaying real pulls, like the other two.</summary>
    public static double AstrayShare = 0.8;
}
