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
                ? known.WithoutHabits(pull, wave, moment.OutOfPlace(Kinds.Standing(pull, wave.At)))
                : new();
        return off;
    }

    /// <summary>The bare distances, for choosing between two people.</summary>
    private Dictionary<string, double>? RawPlaces(Wave wave) =>
        pull.Tracks.Count > 0 && known.Moment(pull.Territory, wave) is { } moment && moment.OutOfPlace(Kinds.Standing(pull, wave.At)).Count > 0 ? moment.Raw : null;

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
        // Not the ones who have no business in it.
        if (known.Duty(pull.Territory, wave.Id)?.Without is { Length: > 0 } without)
            off = off.Where(o => pull.Find(o.Key) is { } p && !Is(p, without)).ToDictionary(o => o.Key, o => o.Value);
        // Someone the attack reached need not be far off to be the one; someone else does.
        var astray = off.Where(o => named.ContainsKey(o.Key) ? o.Value > 1.5 : others > 0 && o.Value > Astray)
            .ToDictionary(o => o.Key, o => named.ContainsKey(o.Key) ? Math.Min(1.2, (o.Value - 0.5) / 6) : others * Math.Min(1.2, (o.Value - Astray + 1) / 6));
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
        if (ByMark(wave) is { } marked)
            return marked;
        var kind = known.Moment(pull.Territory, wave)?.For() ?? "";
        return kind.Length < 3 || kind[0] == 'j' ? [] : pull.Alive(wave.At).Where(p => Kinds.WithRole(pull, p, wave.At).Contains(kind)).ToList();
    }

    /// <summary>
    /// It was a tank's to take (a tether, a swap), and somebody else had it: the tank who did not take it, not the one it
    /// killed. Null when that is not what happened.
    /// </summary>
    private Incident? TankMissed(Wave wave, string attack, AttackFacts? facts, Func<Cause, string, Incident> make)
    {
        // The strategies decide where they know the attack; a few good pulls can hit tanks by chance.
        if (known.Duty(pull.Territory, wave.Id) is { } duty ? duty.For != "tank"
            : facts is not { TankShare: >= 0.85, Hits: >= 12 } && !(known.Moment(pull.Territory, wave) is { Clean: >= 10 } moment && moment.For() == "r:Tank"))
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

    /// <summary>
    /// Shift the blame towards people the attack does not normally hit (they had the wrong mark, effect or role for it), and
    /// those it should have hit but did not: "missed the swap".
    /// </summary>
    private Incident ByHabit(Incident incident, Wave wave, EnemyAction? hit = null)
    {
        // Among a whole group caught in one that was on somebody it belongs to: that says nothing about them. One alone walked in.
        bool OnlyCaught(string who) => hit != null && wave.Actions.Where(a => a.Targets.Any(t => t.Who == who && t.Damage >= 0)).ToList() is { Count: > 0 } those
            && those.All(a => a.Aimed != who && a.Targets.Count(t => t.Damage >= 0 && t.Who != a.Aimed) >= 3 && pull.Find(a.Aimed) is { } owner && (ByMark(wave) is { Count: > 0 } m ? m.Contains(owner)
                : known.Moment(pull.Territory, wave) is { } mo && mo.HitsKind(Kinds.WithRole(pull, owner, wave.At)) is not { Often: < 0.12 }));
        // One hit that caught others besides the person it was for says nothing about who it goes to.
        if (ByMark(wave) is { Count: > 1 } meantFor)
        {
            // By the strategies: people with the wrong mark in it, people with the right one not in it.
            var not = pull.Alive(wave.At).Where(p => wave.People.ContainsKey(p.Key) && !meantFor.Contains(p) && !OnlyCaught(p.Key)).ToList();
            var gone = meantFor.Where(p => !wave.People.ContainsKey(p.Key) && !pull.IsDead(p.Key, wave.At)).ToList();
            if (not.Count is > 0 and <= 4)
            {
                var all = incident.Blame.Values.Sum();
                foreach (var who in incident.Blame.Keys.ToList())
                    incident.Blame[who] *= 0.4;
                incident.Text += $"; {Names(not.Select(p => p.Key))} took {wave.Name}, which goes to people {(known.Duty(pull.Territory, wave.Id)!.Marked[0] == "own" ? "with" : "without")} a marker";
                incident.Give(not, all * (gone.Count > 0 ? 0.5 : 0.6));
                if (gone.Count > 0)
                    incident.Give(gone, all * 0.1);
                return incident;
            }
        }

        if (known.Moment(pull.Territory, wave) is not { Clean: >= 5 } moment || wave.People.Count >= pull.Alive(wave.At).Count - 1
            || (wave.Actions.Count == 1 && MeantFor(wave) is { Count: 1 } owner && wave.People.ContainsKey(owner[0].Key)))
            return incident;
        var wrong = new Dictionary<string, (double Much, string Why)>();
        foreach (var p in pull.Alive(wave.At))
        {
            if (moment.HitsKind(Kinds.WithRole(pull, p, wave.At)) is not { } usual)
                continue;
            if (wave.People.ContainsKey(p.Key) && usual.Often < 0.12 && !OnlyCaught(p.Key))
                wrong[p.Key] = (1, $"{Name(p.Key)} took {wave.Name}, which does not normally go to {Kinds.Say(usual.Kind)}");
            else if (!wave.People.ContainsKey(p.Key) && usual.Often > 0.88)
                wrong[p.Key] = (0.6, $"{Name(p.Key)} did not take {wave.Name}, which normally goes to {Kinds.Say(usual.Kind)}");
        }

        if (wrong.Count is 0 or > 4)
            return incident;
        const double sure = 0.6;
        var total = incident.Blame.Values.Sum();
        foreach (var who in incident.Blame.Keys.ToList())
            incident.Blame[who] *= 1 - sure;
        foreach (var (who, (much, _)) in wrong)
            incident.Give(who, total * sure * much / wrong.Values.Sum(w => w.Much));
        incident.Text += "; " + wrong.OrderByDescending(w => w.Value.Much).First().Value.Why;
        return incident;
    }

    /// <summary>
    /// Something only happens because a mechanic was not done (a tower nobody stood in): whoever was free and nearest to
    /// where it came from, or away from their place.
    /// </summary>
    private Incident NotDone(Wave wave, string attack, Func<Cause, string, Incident> make)
    {
        // The very enemy a tank was holding: it was pointed at them.
        if (wave.Actions.Count == 1 && pull.Actions.LastOrDefault(a => a.Name.Length == 0 && a.SourceId == wave.Actions[0].SourceId && a.At < wave.At && a.At > wave.At - 15) is { } auto
            && RoleOf(auto.Aimed) == Role.Tank && !pull.IsDead(auto.Aimed, wave.At))
            return ByPlace(make(Cause.AvoidableHit, $"{attack} hit {wave.People.Count} people; {Name(auto.Aimed)} had {wave.Actions[0].Source}").Give(auto.Aimed, 0.55)
                .Give(wave.People.Keys.Where(k => k != auto.Aimed).Select(k => pull.Find(k)).OfType<Fighter>(), 0.25).Give("", 0.2), wave, 0);

        var incident = make(Cause.FailedMechanic, $"{attack} went off because a mechanic before it was not done");
        // The boss itself or the middle of the arena says nothing about where.
        var spots = wave.Actions.Select(a => a.From).OfType<Spot>().Where(s => s.To(pull.Centre()) > 3).ToList();
        if (spots.Count is 0 or > 2)
            return ByPlace(incident.Give("", 0.9), wave, 1);
        var free = Free(wave, spots, "");
        if (free.Count == 0)
            return ByPlace(incident.Give("", 0.9), wave, 1);
        incident.Text = $"{attack} went off: one too few in it; {Name(free[0].Key)} was the nearest one free, {free[0].Far:0} yalms away";
        foreach (var (who, _, share) in free)
            incident.Give(who, 0.75 * share);
        return ByPlace(incident.Give("", 0.25), wave, 0.7);
    }

    /// <summary>
    /// Who had nothing to do when something at these places was left undone, nearest first, with shares adding up to 1:
    /// not the people who were in one of them, or in another of the same kind (known by the attacks that came from there).
    /// </summary>
    private List<(string Key, double Far, double Share)> Free(Wave wave, List<Spot> spots, string without)
    {
        if (spots.Count == 0)
            return [];
        var earlier = waves.Where(w => w.At <= wave.At && w.At > wave.At - 5 && w != wave && w.Name.Length > 0 && w.Actions.Any(a => a.From is { } f && spots.Any(s => s.To(f) < 1.5))).ToList();
        var names = earlier.Select(w => w.Name).ToHashSet();
        var did = waves.Where(w => w.At <= wave.At && w.At > wave.At - 5 && names.Contains(w.Name)).SelectMany(w => w.People.Keys).ToHashSet();
        var when = earlier.Count > 0 ? earlier.Max(w => w.At) : wave.At;
        // One of the others had more people in it than it needs: the extra one belonged here.
        var extra = waves.Where(w => w.At <= wave.At && w.At > wave.At - 5 && names.Contains(w.Name)).SelectMany(w => w.Actions.Select(a => (Need: known.Duty(pull.Territory, w.Id)?.Share ?? 0, In: a.Targets.Where(t => t.Damage >= 0).Select(t => t.Who).Distinct().ToList())))
            .Where(t => t.Need > 0 && t.In.Count > t.Need).SelectMany(t => t.In).Distinct().Where(w => pull.Where(w, when) != null).ToList();
        if (extra.Count > 0)
        {
            var near = extra.Select(w => (Key: w, Far: spots.Min(s => s.To(pull.Where(w, when)!.Value)))).OrderBy(e => e.Far).ToList();
            var all = near.Sum(e => 1 / (1 + (e.Far / 6)));
            return near.Select(e => (e.Key, e.Far, 1 / (1 + (e.Far / 6)) / all)).ToList();
        }

        var free = pull.Alive(when).Where(p => !did.Contains(p.Key) && (without.Length == 0 || !Is(p, without)) && pull.Where(p.Key, when) != null)
            .Select(p => (p.Key, Far: spots.Min(s => s.To(pull.Where(p.Key, when)!.Value)))).OrderBy(p => p.Far).ToList();
        var sum = free.Sum(f => 1 / (1 + (f.Far * f.Far / 16)));
        return free.Select(f => (f.Key, f.Far, 1 / (1 + (f.Far * f.Far / 16)) / sum)).ToList();
    }

    /// <summary>An add tied to someone went off on more people than it usually does: whoever dragged it there.</summary>
    private (string Who, Wave Wave, int Hit)? Dragged(double at)
    {
        (string Who, Wave Wave, int Hit)? worst = null;
        foreach (var wave in waves.Where(w => w.At <= at + 0.1 && w.At > at - 1.6 && w.Name.Length > 0))
        {
            var counts = known.Facts(pull.Territory, wave.Id)?.PerHit;
            foreach (var action in wave.Actions.Where(a => a.Tethered.Length > 0))
            {
                var hit = action.Targets.Count(t => t.Damage >= 0);
                var often = counts != null && counts.Sum() >= 8 ? (double)counts.Skip(hit).Sum() / counts.Sum() : hit >= 4 ? 0.05 : 1;
                if (hit >= 3 && often < 0.1 && hit > (worst?.Hit ?? 0))
                    worst = (action.Tethered, wave, hit);
            }
        }

        return worst;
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
            // One too many in another one of these: that is where the missing one was.
            if (Surplus(wave, known.Duty(pull.Territory, action.Id)?.Share ?? 0).Contains(p.Key))
            {
                share[p.Key] = much + 1;
                continue;
            }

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

    /// <summary>People in a copy of this attack that had more in it than it needed, while another had too few; not the ones it was on.</summary>
    private HashSet<string> Surplus(Wave wave, int needed)
    {
        var found = new HashSet<string>();
        if (needed < 2 || wave.Actions.Count < 2)
            return found;
        var counts = wave.Actions.Select(a => a.Targets.Where(t => t.Damage >= 0).Select(t => t.Who).Distinct().ToList()).ToList();
        if (!counts.Any(c => c.Count > 0 && c.Count < needed))
            return found;
        for (var i = 0; i < counts.Count; i++)
            if (counts[i].Count > needed)
                found.UnionWith(counts[i].Where(w => w != wave.Actions[i].Aimed));
        return found;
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
                Aside = true,
                Text = $"{Name(who)} was {w.Off:0} yalms from the usual place at {w.Wave.Name}",
            }.Give(who, AstrayShare * Math.Min(1, w.Off / 12)));
        }
    }

    /// <summary>Set by replaying real pulls, like the other two.</summary>
    public static double AstrayShare = 0.8;
}
