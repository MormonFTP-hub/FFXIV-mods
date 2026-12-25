using System;
using System.Collections.Generic;
using System.Linq;

namespace WipeTally;

/// <summary>
/// The part that goes by the usual strategies and mitigation plans (strategies.json): what a wipe by some attack says about
/// the mechanic before it, whose job that was, and what should have been pressed. Where your own group does something else
/// in pulls that go well, that counts more than the guide.
/// </summary>
public sealed partial class FaultFinder
{
    private Strategy? Plan => known.StrategyFor(pull.Territory);

    private static bool Is(Fighter p, string group) => group switch
    {
        "tank" => p.Role == Role.Tank,
        "healer" => p.Role == Role.Healer,
        "support" => p.Role is Role.Tank or Role.Healer,
        "dps" => p.Role is Role.Melee or Role.Ranged or Role.Caster,
        "melee" => p.Role == Role.Melee,
        "ranged" => p.Role is Role.Ranged or Role.Caster,
        _ => false,
    };

    /// <summary>Hand out shares given to "tank", "near", "aimed" and so on to the people that are meant.</summary>
    private Incident GiveGroups(Incident incident, Dictionary<string, double> blame, Wave wave, double? when = null)
    {
        var at = when ?? wave.At;
        var alive = pull.Alive(at - 0.05);
        foreach (var (group, share) in blame)
        {
            var people = group switch
            {
                "hit" => alive.Where(p => wave.People.ContainsKey(p.Key)).ToList(),
                "missing" => alive.Where(p => !wave.People.ContainsKey(p.Key)).ToList(),
                "aimed" => alive.Where(p => wave.Actions.Any(a => (a.Tethered.Length > 0 ? a.Tethered : a.Aimed) == p.Key)).ToList(),
                "nobody" => [],
                "near" => [],
                _ => alive.Where(p => Is(p, group)).ToList(),
            };
            if (group.StartsWith("mark:", StringComparison.Ordinal))
            {
                // Whoever last had that mark.
                var holder = pull.Markers.Where(m => m.At <= at && m.At > at - 40 && m.Id.ToString("X") == group[5..]).Select(m => pull.Find(m.Who)).OfType<Fighter>().LastOrDefault();
                incident.Give(holder?.Key ?? "", share);
            }
            else if (group == "near" && Surplus(wave, known.Duty(pull.Territory, wave.Id)?.Share ?? 0) is { Count: > 0 } spare)
            {
                // Nearest to the copy that was short.
                var shorts = wave.Actions.Where(a => a.Targets.Count(t => t.Damage >= 0) < known.Duty(pull.Territory, wave.Id)!.Share).Select(a => a.From).OfType<Spot>().ToList();
                var much = spare.ToDictionary(w => w, w => pull.Where(w, at) is { } s && shorts.Count > 0 ? (RoleOf(w) == Role.Healer ? 0.4 : 1) / (1 + (shorts.Min(o => o.To(s)) / 4)) : 0.5);
                foreach (var (who, m) in much)
                    incident.Give(who, share * m / much.Values.Sum());
            }
            else if (group == "near" && Free(wave, wave.Actions.Select(a => a.From).OfType<Spot>().ToList(), known.Duty(pull.Territory, wave.Id)?.Without ?? "") is { Count: > 0 } near)
            {
                foreach (var (who, _, much) in near)
                    incident.Give(who, share * much);
            }
            else if (people.Count == 0)
            {
                // They were all dead already: back to that.
                if (incident.From == null && incident.Because == null
                    && pull.Deaths.Where(d => d.At < at && pull.IsDead(d.Who, at) && pull.Find(d.Who) is { } gone && Is(gone, group)).OrderBy(d => d.At).LastOrDefault() is { } earlier)
                    Back(incident, earlier, share);
                else
                    incident.Give("", share);
            }
            else if (group == "tank" && people.Count == 2 && HadIt(wave).Length == 0 && wave.Actions.Select(a => a.From).OfType<Spot>().Where(s => s.To(pull.Centre()) > 3).ToList() is { Count: > 0 } spots
                     && people.All(p => pull.Where(p.Key, at) != null))
            {
                // Something on the floor, not the boss they hold: the tank nearer to it.
                var near1 = people.ToDictionary(p => p.Key, p => 1 / (1 + (spots.Min(s => s.To(pull.Where(p.Key, at)!.Value)) / 3)));
                foreach (var (who, much) in near1)
                    incident.Give(who, share * much / near1.Values.Sum());
            }
            else if (group == "tank" && people.Count == 2 && HeldBy(wave) is { Length: > 0 } holder && people.Any(p => p.Key == holder))
            {
                // The tank who had that enemy somewhat more than the other.
                foreach (var p in people)
                    incident.Give(p.Key, share * (p.Key == holder ? 0.55 : 0.45));
            }
            else
            {
                incident.Give(people, share);
            }
        }

        return incident;
    }

    /// <summary>The tank this very enemy was hitting a moment before.</summary>
    private string HadIt(Wave wave) =>
        pull.Actions.LastOrDefault(a => a.Name.Length == 0 && a.At <= wave.At && a.At > wave.At - 5 && a.SourceId == wave.Actions[0].SourceId && RoleOf(a.Aimed) == Role.Tank && !pull.IsDead(a.Aimed, wave.At))?.Aimed ?? "";

    /// <summary>The hit that gave someone this effect, when that hit was meant for somebody else.</summary>
    private (Wave Wave, EnemyAction Action)? NotTheirs(string who, uint effect, double before)
    {
        var gained = pull.Effects.LastOrDefault(e => e.Who == who && e.Id == effect && e.At <= before - 0.3);
        if (gained == null || waves.LastOrDefault(w => w.At <= gained.At + 0.3 && w.At >= gained.At - 1.5 && w.Name.Length > 0 && w.People.ContainsKey(who)) is not { } wave)
            return null;
        return MeantFor(wave) is { Count: 1 } meant && meant[0].Key != who && wave.Actions.FirstOrDefault(a => a.Targets.Any(t => t.Who == who && t.Damage >= 0)) is { } action
               && action.Targets.Count(t => t.Damage >= 0) > 0 && action.Targets.Any(t => t.Who != who) ? (wave, action) : null;
    }

    /// <summary>
    /// They carry "takes more damage" from a hit that was meant for somebody else: that one was the mistake, and this only
    /// followed from it. When that hit normally goes to the tanks, it was theirs to take.
    /// </summary>
    private Incident? Chain(TargetSeen target, string attack, string me, double at, Func<Cause, string, Incident> make)
    {
        var who = target.Who;
        foreach (var effect in target.Debuffs.Where(e => IsVulnerability(e.Name)))
        {
            if (NotTheirs(who, effect.Id, at) is not { } gave)
                continue;
            var first = Same(gave.Wave, gave.Action, () => ByPlace(Overlap(gave.Action, gave.Action.Targets.First(t => t.Who == who), gave.Wave, me, gave.Wave.Name,
                (c, t) => new Incident { Cause = c, Text = t, Attack = gave.Wave.Id }), gave.Wave, 0.2));
            if (!incidents.Contains(first))
            {
                (first.At, first.Victim) = (gave.Wave.At, who);
                incidents.Add(first);
            }

            var chain = make(Cause.KnockOn, $"{me} took {attack} while still carrying {effect.Name} from {gave.Wave.Name}, which was meant for somebody else").Give(who, 0.25).Give("", 0.05);
            (chain.From, chain.FromShare) = (first, 0.7);
            return chain;
        }

        return null;
    }

    /// <summary>The tank this enemy was hitting.</summary>
    private string HeldBy(Wave wave) =>
        pull.Actions.LastOrDefault(a => a.Name.Length == 0 && a.At <= wave.At && a.Source == wave.Actions[0].Source && RoleOf(a.Aimed) == Role.Tank)?.Aimed ?? "";

    /// <summary>Some of these also come when all is well, only weaker: then somebody dying to one means nothing special.</summary>
    private bool WentWrong(Wave wave, AttackDuty duty)
    {
        if (duty.Carrier.Length > 0 || wave.KillsParty(pull.Alive(wave.At).Count))
            return true;
        if (known.Facts(pull.Territory, wave.Id) is not { Clean: >= 2, Damage.Count: >= 3 } facts)
            return duty.Blame.ContainsKey("near") || duty.Blame.ContainsKey("aimed") || known.KindOf(pull.Territory, wave.Id) == "fail"
                || wave.Hits.Count(t => t.MaxHp > 0 && t.Damage >= t.MaxHp * 0.9) >= 3
                || wave.Hits.Where(t => t.MaxHp > 0).Select(t => 100.0 * t.Damage / t.MaxHp).OrderBy(d => d).ToList() is { Count: > 0 } hurt && hurt[hurt.Count / 2] >= 45;
        var usual = facts.Damage.OrderBy(d => d).ElementAt(facts.Damage.Count / 2);
        var now = wave.Hits.Where(t => t.MaxHp > 0).Select(t => 100.0 * t.Damage / t.MaxHp).OrderBy(d => d).ToList();
        return now.Count > 0 && now[now.Count / 2] > Math.Max(usual * 1.8, 40);
    }

    /// <summary>What it means that this attack went off or killed, by the strategies; null when they do not say.</summary>
    /// <param name="wiped">Everyone fell to it: no need to look whether it was worse than usual.</param>
    private Incident? Meaning(Wave wave, string attack, bool wiped = false)
    {
        if (known.Duty(pull.Territory, wave.Id) is not { Means.Length: > 0 } duty || (!wiped && !WentWrong(wave, duty)))
            return null;
        if (Misplaced(wave.At, wave.Id) is { } known1)
            return known1;
        var incident = new Incident { At = wave.At, Cause = Cause.FailedMechanic, Attack = wave.Id, Text = $"{duty.Means} ({attack})" };
        if (duty.Carrier.Length > 0)
        {
            var carrier = pull.Deaths.Where(d => d.At < wave.At + 0.5 && d.At > wave.At - 32 && d.Debuffs.Any(e => e.Name.StartsWith(duty.Carrier, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(d => d.At).LastOrDefault();
            if (carrier != null)
            {
                incident.Text = $"{Name(carrier.Who)} died with {duty.Carrier}, which set off {attack}";
                incident.Cause = Cause.KnockOn;
                return Back(incident, carrier, 0.95).Give("", 0.05);
            }
        }

        if (Plan!.Match.FirstOrDefault(m => m.At == wave.Id.ToString("X")) is { } match && Unmatched(match, wave.At) is { Count: > 0 } wrong)
        {
            incident.Text = $"{Names(wrong.Keys.Take(3))} {match.Means} ({attack})";
            foreach (var (who, much) in wrong)
                incident.Give(who, 0.8 * much);
            return ByPlace(incident.Give("", 0.2), wave, 0.6);
        }

        // Whose turn it was, by the effect they carried; first whoever of them was not in one.
        if (duty is { Turn.Count: > 0 })
        {
            var sets = waves.Where(w => w.Id.ToString("X") == duty.After && w.At <= wave.At + 0.3).ToList();
            var set = sets.Count > 0 ? sets.Max(w => w.Nth) : 1;
            var due = set <= duty.Turn.Count ? pull.Party.Where(p => pull.Effects.Any(e => e.Who == p.Key && e.Name.Equals(duty.Turn[set - 1], StringComparison.OrdinalIgnoreCase) && e.At <= wave.At)).ToList() : [];
            var last = sets.LastOrDefault(w => w.At > wave.At - 5);
            var absent = due.Where(p => last == null || !last.People.ContainsKey(p.Key)).ToList();
            if (absent.Count is > 0 and <= 2)
            {
                incident.At = last?.At ?? wave.At;
                incident.Text = $"{Names(absent.Select(p => p.Key))} had {duty.Turn[set - 1]} and was not there: {duty.Means}";
                return incident.Give(absent, 0.8).Give("", 0.2);
            }
        }

        // It failed when the tower went off without them, a moment before.
        if (duty.Blame.ContainsKey("near") && wave.Actions.Select(a => a.From).OfType<Spot>().ToList() is { Count: > 0 } spots
            && waves.LastOrDefault(w => w.At < wave.At && w.At > wave.At - 5 && w.Name.Length > 0 && w.Actions.Any(a => a.From is { } f && spots.Any(s => s.To(f) < 1.5))) is { } tower)
            incident.At = tower.At;
        return ByPlace(GiveGroups(incident, duty.Blame, wave), wave, 0.6);
    }

    /// <summary>People without the effect that goes with the one they carry, and those who still had it to give; shares adding up to 1.</summary>
    private Dictionary<string, double> Unmatched(MustMatch match, double at)
    {
        string Letter(HashSet<string> names, string effect) =>
            names.FirstOrDefault(n => n.StartsWith(effect + " ", StringComparison.OrdinalIgnoreCase))?[(effect.Length + 1)..] ?? "";
        var all = pull.Alive(at - 0.1).Select(p => (Who: p, Debuffs: pull.DebuffsOn(p.Key, at - 0.1)))
            .Select(p => (p.Who, Carried: Letter(p.Debuffs, match.Carried), Has: Letter(p.Debuffs, match.Needs))).Where(p => p.Carried.Length > 0).ToList();
        var wrong = all.Where(p => p.Has != p.Carried).ToList();
        if (wrong.Count == 0 || wrong.Count > 4)
            return new();
        // Whoever walks for it is more likely the one.
        var much = wrong.ToDictionary(p => p.Who.Key, p => Is(p.Who, match.Moves) ? 1.0 : 0.5);
        var sum = much.Values.Sum();
        return much.ToDictionary(m => m.Key, m => m.Value / sum);
    }

    /// <summary>
    /// An enemy that suddenly hits several times harder than before got stronger because something was not done.
    /// </summary>
    private Incident? Enraged(EnemyAction action, Wave wave)
    {
        if (action.Source.Length == 0)
            return null;
        var rule = Plan?.Enraged.FirstOrDefault(e => e.Source.Equals(action.Source, StringComparison.OrdinalIgnoreCase));
        double Share(EnemyAction a) => a.Targets.Where(t => t.Damage > 0 && t.MaxHp > 0 && RoleOf(t.Who) == Role.Tank && !t.Debuffs.Any(e => IsVulnerability(e.Name)))
            .Select(t => (double)t.Damage / t.MaxHp).DefaultIfEmpty(0).Max();
        var autos = pull.Actions.Where(a => a.Name.Length == 0 && a.Source == action.Source && a.At <= action.At + 0.1).ToList();
        var before = autos.Where(a => a.At < action.At - 8).Select(Share).Where(s => s > 0).OrderBy(s => s).ToList();
        var now = autos.Where(a => a.At > action.At - 8).Select(Share).DefaultIfEmpty(0).Max();
        var harder = before.Count >= 5 && now > before[before.Count / 2] * 3.5 && now > 0.6;
        // The strategies know this one, and an attack that never kills just took everyone.
        var known1 = rule != null && action.Name.Length > 0 && wave.KillsParty(pull.Alive(wave.At).Count) && known.Facts(pull.Territory, action.Id) is { Clean: >= 3 };
        if (!harder && !known1)
            return null;
        if (enraged.TryGetValue(action.Source, out var told))
            return told;
        // From the first hit that was too hard, when everyone it may have been was still up.
        var start = harder ? autos.First(a => a.At > action.At - 8 && Share(a) > before[before.Count / 2] * 3.5).At : action.At;
        if (known1 && !harder)
            start = Math.Min(start, pull.Deaths.Where(d => d.At > action.At - 8).Select(d => d.At - 0.1).DefaultIfEmpty(start).Min());
        var incident = new Incident
        {
            At = start, Cause = Cause.FailedMechanic, Attack = action.Id,
            Text = rule != null ? rule.Means : $"{action.Source} suddenly hit {now / before[before.Count / 2]:0} times harder: something before it was not done",
        };
        GiveGroups(incident, rule?.Blame ?? new() { ["nobody"] = 0.7, ["tank"] = 0.3 }, wave, start);
        if (rule is { Front.Count: > 0 })
            NotInFront(incident, action.Source, rule.Front, start);
        return enraged[action.Source] = incident;
    }

    /// <summary>Among those who had to stand in front of an enemy, blame the ones who stood too far round the side.</summary>
    private void NotInFront(Incident incident, string source, List<string> groups, double at)
    {
        var looks = pull.Actions.Where(a => a.Source == source && a.From != null && a.At > at - 5 && a.At <= at + 0.1).ToList();
        if (looks.Count == 0)
            return;
        var off = new Dictionary<string, double>();
        foreach (var p in pull.Alive(at - 1).Where(p => groups.Any(g => Is(p, g))))
        {
            var angles = looks.Where(a => pull.Where(p.Key, a.At) != null).Select(a =>
            {
                var (from, to) = (a.From!.Value, pull.Where(p.Key, a.At)!.Value);
                var turn = Math.Abs(Math.Atan2(to.X - from.X, to.Y - from.Y) - a.Facing) % (2 * Math.PI);
                return Math.Min(turn, (2 * Math.PI) - turn) * 180 / Math.PI;
            }).ToList();
            if (angles.Count > 0 && angles.Average() > 34)
                off[p.Key] = angles.Average();
        }

        if (off.Count is 0 or > 2)
            return;
        var moved = 0.0;
        foreach (var who in incident.Blame.Keys.ToList())
        {
            moved += incident.Blame[who] * 0.5;
            incident.Blame[who] *= 0.5;
        }

        incident.Give(off.Keys.Select(k => pull.Find(k)!), moved);
        incident.Text += $"; {Names(off.Keys)} stood {off.Values.Max():0} degrees off its front";
    }

    /// <summary>Two tied people were too close or too far apart: far apart means both at the edge, so the one further in is wrong.</summary>
    private Incident ByPair(Incident incident, Wave wave)
    {
        // With limits it has been looked at already (BadPair).
        foreach (var rule in Plan?.Pairs.Where(p => p.Attack == wave.Id.ToString("X") && p is { Want: "far", Min: 0, Max: 0 }) ?? [])
        {
            var tied = wave.People.Keys.Where(k => pull.DebuffsOn(k, wave.At - 1.5).Contains(rule.Effect) && pull.Where(k, wave.At) != null).ToList();
            if (tied.Count != 2 || !tied.All(k => wave.Hits.Any(t => t.Who == k && t.MaxHp > 0 && t.Damage > t.MaxHp * 0.5)))
                continue;
            var inside = tied.ToDictionary(k => k, k => pull.Where(k, wave.At)!.Value.To(pull.Centre()));
            var gap = inside[tied[0]] - inside[tied[1]];
            if (Math.Abs(gap) < 3)
                continue;
            var wrong = gap < 0 ? tied[0] : tied[1];
            foreach (var who in incident.Blame.Keys.ToList())
                incident.Blame[who] *= 0.5;
            incident.Text += $"; {Name(wrong)} stood {Math.Abs(gap):0} yalms further in";
            return incident.Give(wrong, 0.5);
        }

        return incident;
    }

    /// <summary>Two hits of an attack that kills whoever takes both, and whoever stands next to them.</summary>
    private Incident? TookTwo(double at)
    {
        var twice = waves.Where(w => w.At <= at + 0.1 && w.At > at - 1.6 && known.Duty(pull.Territory, w.Id) is { Twice: true }).LastOrDefault();
        if (twice == null)
            return null;
        // One right after the other counts as well: the effect of the first lasts five seconds.
        var hits = waves.Where(w => w.Id == twice.Id && w.At > twice.At - 5 && w.At <= twice.At + 0.1).SelectMany(w => w.Actions).ToList();
        var both = pull.Party.Where(p => hits.Count(a => a.Targets.Any(t => t.Who == p.Key && t.Damage >= 0)) >= 2).ToList();
        if (both.Count is 0 or > 4)
            return null;
        var holders = hits.Where(a => a.Tethered.Length > 0 && a.Targets.Any(t => both.Any(b => b.Key == t.Who)) && both.All(b => b.Key != a.Tethered)).Select(a => pull.Find(a.Tethered)).OfType<Fighter>().Distinct().ToList();
        var incident = new Incident { At = twice.At, Cause = Cause.FailedMechanic, Attack = twice.Id, Text = $"{Names(both.Select(b => b.Key))} stood in two {twice.Name}" }.Give(both, holders.Count > 0 ? 0.65 : 0.85);
        // One of them went off in the middle of the group: whoever brought it there.
        if (hits.Where(a => a.Tethered.Length > 0).MaxBy(a => a.Targets.Count(t => t.Damage >= 0)) is { } crowded && crowded.Targets.Count(t => t.Damage >= 0) >= 5 && pull.Find(crowded.Tethered) is { } dragged)
        {
            incident.Blame.Clear();
            incident.Text = $"{twice.Name}, tied to {dragged.Short}, went off on {crowded.Targets.Count(t => t.Damage >= 0)} people; {incident.Text}";
            return incident.Give(dragged.Key, 0.6).Give(both, 0.25).Give("", 0.15);
        }

        return (holders.Count > 0 ? incident.Give(holders, 0.25) : incident).Give("", holders.Count > 0 ? 0.1 : 0.15);
    }

    /// <summary>Half the party to each side, by who got an effect first, second, third and fourth: who was on the wrong one.</summary>
    private Incident BySides(Incident incident, Wave wave)
    {
        if (Plan?.Sides.FirstOrDefault(s => s.Attacks.Contains(wave.Id.ToString("X"))) is not { } rule)
            return incident;
        var order = pull.Effects.Where(e => e.Name.Equals(rule.Effect, StringComparison.OrdinalIgnoreCase) && e.At <= wave.At + 0.2 && e.At > wave.At - 26)
            .GroupBy(e => e.Who).Select(g => g.OrderBy(e => e.At).First()).OrderBy(e => e.At).ToList();
        if (order.Count < 3 || order.Count > 4 || pull.Where(order[0].Who, wave.At) is not { } one || pull.Where(order[1].Who, wave.At) is not { } two || one.To(two) < 7)
            return incident;
        var wrong = new List<string>();
        for (var i = 2; i < order.Count; i++)
        {
            if (pull.IsDead(order[i].Who, wave.At) || wave.At - order[i].At < 3 || pull.Where(order[i].Who, wave.At) is not { } spot)
                continue;
            var withFirst = spot.To(one) < spot.To(two);
            if (withFirst != (i % 2 == 0))
                wrong.Add(order[i].Who);
        }

        if (wrong.Count == 0)
        {
            // The four with it stand right; is one side too full of the others?
            var rest = pull.Alive(wave.At).Where(p => order.All(o => o.Who != p.Key) && pull.Where(p.Key, wave.At) != null).ToList();
            var left = rest.Where(p => pull.Where(p.Key, wave.At)!.Value is var s && s.To(one) < s.To(two)).ToList();
            var crowd = left.Count >= 3 ? left : rest.Count - left.Count >= 3 ? rest.Except(left).ToList() : [];
            if (crowd.Count != 3)
                return incident;
            foreach (var who in incident.Blame.Keys.ToList())
                incident.Blame[who] *= 0.45;
            incident.Text += $"; five people on one side: {Names(crowd.Select(p => p.Key))} and two with {rule.Effect}";
            return incident.Give(crowd, 0.55);
        }

        if (wrong.Count != 1)
            return incident;
        foreach (var who in incident.Blame.Keys.ToList())
            incident.Blame[who] *= 0.3;
        incident.Text += $"; {Name(wrong[0])} had the {(order.FindIndex(o => o.Who == wrong[0]) == 2 ? "third" : "fourth")} {rule.Effect} and stood on the wrong side";
        return incident.Give(wrong[0], 0.7);
    }

    private readonly Dictionary<string, Incident> enraged = new();
    private readonly Dictionary<Wave, Incident?> misplaced = new();
    private readonly Dictionary<LinkedRow, Incident?> rows = new();

    /// <summary>What a strategy says about where the stack or cone just before this should have been; null when it was fine.</summary>
    /// <param name="at">When somebody died, or was hit.</param>
    /// <param name="attack">What hit them; 0 when nothing was seen.</param>
    private Incident? Misplaced(double at, uint attack, string victim = "")
    {
        var hit = attack.ToString("X");
        if (OutOfTurn(at, attack == 0 ? "" : hit) is { } turn)
            return turn;
        if (victim.Length > 0)
            foreach (var rule in Plan?.Pairs.Where(p => p.Attack == hit && (p.Min > 0 || p.Max > 0)) ?? [])
                if (waves.LastOrDefault(w => w.Id == attack && Math.Abs(w.At - at) < 1.2 && w.People.ContainsKey(victim)) is { } check && BadPair(rule, check, victim) is { } pair)
                    return pair;
        foreach (var rule in Plan?.Teams ?? [])
        {
            if (hit != rule.Failed || waves.LastOrDefault(w => w.Id == attack && Math.Abs(w.At - at) < 1) is not { } failed)
                continue;
            if (!misplaced.TryGetValue(failed, out var told))
                misplaced[failed] = told = NotTheirTeam(rule, failed);
            if (told != null)
                return told;
        }

        foreach (var rule in Plan?.Trails ?? [])
        {
            if (hit != rule.Failed || waves.LastOrDefault(w => w.Id == attack && Math.Abs(w.At - at) < 1) is not { } failed)
                continue;
            if (!misplaced.TryGetValue(failed, out var told))
                misplaced[failed] = told = TooClose(rule, failed);
            if (told != null)
                return told;
        }

        foreach (var rule in Plan?.Rings ?? [])
        {
            if (hit != rule.Attack || waves.LastOrDefault(w => w.Id == attack && Math.Abs(w.At - at) < 1.2) is not { } broke)
                continue;
            if (!misplaced.TryGetValue(broke, out var told))
                misplaced[broke] = told = WrongEnd(rule, broke);
            if (told != null)
                return told;
        }

        foreach (var rule in Plan?.Rows ?? [])
        {
            if (hit != "0" && !rule.Attacks.Contains(hit))
                continue;
            if (rows.TryGetValue(rule, out var before) && before != null && at - before.At < rule.After)
                return before;
            if (OutOfRow(rule, at) is { } row)
                return rows[rule] = row;
        }

        foreach (var rule in Plan?.Carried ?? [])
        {
            if (attack != 0 && hit != rule.Attack)
                continue;
            if (waves.LastOrDefault(w => w.Id.ToString("X") == rule.Attack && w.At <= at + 0.3 && w.At > at - (attack == 0 ? rule.After : 1.5)) is not { } wave)
                continue;
            if (!misplaced.TryGetValue(wave, out var told))
                misplaced[wave] = told = CarriedAway(rule, wave);
            if (told != null)
                return told;
        }

        foreach (var rule in Plan?.Cones ?? [])
        {
            if (attack != 0 && hit != rule.Attack && !rule.Others.Contains(hit))
                continue;
            if (waves.LastOrDefault(w => w.Id.ToString("X") == rule.Attack && Math.Abs(w.At - at) < 1.2) is not { } wave)
                continue;
            if (!misplaced.TryGetValue(wave, out var told))
                misplaced[wave] = told = NotDrawn(rule, wave);
            if (told != null)
                return told;
        }

        return null;
    }

    /// <summary>
    /// Somebody was due (a tower, a tether, a missile) and did not do it. An empty tower comes before a tether nobody took, and
    /// that before one that was taken to the wrong spot: each explains the next.
    /// </summary>
    private Incident? OutOfTurn(double at, string hit)
    {
        Incident? found = null;
        var rank = 9;
        foreach (var rule in Plan?.InTurn ?? [])
        {
            if (hit.Length > 0 && hit != rule.Attack && !rule.Also.Contains(hit))
                continue;
            // Without a hit: what it left on them ran out a few seconds later.
            if (waves.LastOrDefault(w => w.Id.ToString("X") == rule.Attack && w.At <= at + 0.4 && w.At > at - (hit.Length > 0 ? 1.8 : 4)) is not { } wave)
                continue;
            if (!misplaced.TryGetValue(wave, out var told))
                misplaced[wave] = told = NotTheirTurn(rule, wave);
            if (told != null && told.Rank < rank)
                (found, rank) = (told, told.Rank);
        }

        return found;
    }

    private Incident? NotTheirTurn(InTurn rule, Wave wave)
    {
        if (wave.Nth > rule.Order.Count)
            return null;
        var effect = rule.Order[wave.Nth - 1];
        var due = pull.Party.Where(p => !pull.IsDead(p.Key, wave.At - 0.1)
            && pull.Effects.LastOrDefault(e => e.Who == p.Key && rule.Order.Contains(e.Name, StringComparer.OrdinalIgnoreCase) && e.At <= wave.At) is { } own
            && own.Name.Equals(effect, StringComparison.OrdinalIgnoreCase)).ToList();
        static string Holder(EnemyAction a) => a.Tethered.Length > 0 ? a.Tethered : a.Aimed;
        var had = (rule.Hold ? wave.Actions.Select(Holder) : wave.People.Keys).Where(k => pull.Find(k) != null).ToHashSet();
        var missing = due.Where(p => !had.Contains(p.Key)).ToList();
        var incident = new Incident { At = wave.At, Cause = Cause.FailedMechanic, Attack = wave.Id };
        if (missing.Count is 1 or 2 && due.Count <= 2)
        {
            var wrong = had.Where(k => due.All(p => p.Key != k)).ToList();
            incident.Rank = rule.Hold ? 2 : 1;
            // They had it, and somebody else took it off them just before.
            if (rule.Hold && missing.Count == 1 && wrong.Count == 1
                && pull.Tethers.LastOrDefault(t => t.Who == missing[0].Key && t.At <= wave.At && t.At > wave.At - 8) is { } mine
                && pull.Tethers.LastOrDefault(t => t.Who == wrong[0] && t.At <= wave.At && t.At > wave.At - 8) is { } theirs && theirs.At > mine.At + 0.2)
            {
                incident.Text = $"{Name(wrong[0])} took the {rule.What} off {Name(missing[0].Key)}, whose turn it was ({effect})";
                return incident.Give(wrong[0], 0.65).Give(missing, 0.2).Give("", 0.15);
            }

            incident.Text = $"{Names(missing.Select(p => p.Key))} had {effect} and did not {(rule.Hold ? "take" : "stand in")} their {rule.What}" + (rule.Hold && wrong.Count is 1 or 2 ? $"; {Names(wrong)} had it" : "");
            incident.Give(missing, 0.8);
            return rule.Hold && wrong.Count is 1 or 2 ? incident.Give(wrong.Select(k => pull.Find(k)!), 0.1).Give("", 0.1) : incident.Give("", 0.2);
        }

        if (!rule.Alone)
            return null;
        // Everyone due had theirs, but one of them reached others: whoever stood further in than the holders do.
        var caught = wave.Actions.Select(a => (Holder: Holder(a), Others: a.Targets.Where(t => t.Damage >= 0 && t.Who != Holder(a)).Select(t => t.Who).Distinct().ToList()))
            .Where(a => a.Others.Count > 0 && pull.Find(a.Holder) != null).ToList();
        if (caught.Count == 0)
            return null;
        incident.Rank = 3;
        var centre = pull.Centre();
        foreach (var (holder, others) in caught)
        {
            var far = pull.Where(holder, wave.At)?.To(centre) ?? 0;
            // Out where it belongs: then the others came too close.
            var fine = rule.Out > 0 && far >= rule.Out && !others.Any(o => had.Contains(o));
            var closer = rule.Out > 0 && others.Where(had.Contains).Any(o => pull.Where(o, wave.At)?.To(centre) < far - 1);
            incident.Give(holder, (fine ? 0.2 : closer ? 0.3 : 0.7) / caught.Count);
            incident.Give(others.Select(k => pull.Find(k)).OfType<Fighter>(), (fine ? 0.65 : closer ? 0.55 : 0.15) / caught.Count);
        }

        incident.Text = $"{Name(caught[0].Holder)}'s {rule.What} also hit {Names(caught[0].Others)}";
        incident.Give("", 0.15);
        // Two of them into each other: whoever was further from where they usually stand.
        return caught.Count > 1 && caught.Any(c => c.Others.Any(o => caught.Any(d => d.Holder == o))) ? ByPlace(incident, wave, 0) : incident;
    }

    /// <summary>People hit by somebody else's spread: whoever stood in the wrong ring for their role.</summary>
    private Incident ByRing(Incident incident, Wave wave)
    {
        if (known.Duty(pull.Territory, wave.Id) is not { Outer.Count: > 0 } duty)
            return incident;
        var centre = pull.Centre();
        var reached = wave.Actions.Where(a => a.Targets.Count(t => t.Damage >= 0) > 1).SelectMany(a => a.Targets.Where(t => t.Damage >= 0).Select(t => t.Who)).Distinct().Select(k => pull.Find(k)).OfType<Fighter>();
        var wrong = reached.Where(p => pull.Where(p.Key, wave.At) is { } s && duty.Outer.Any(g => Is(p, g)) != s.To(centre) > duty.Ring).ToList();
        if (wrong.Count is 0 or > 2)
            return incident;
        foreach (var who in incident.Blame.Keys.ToList())
            incident.Blame[who] *= 0.3;
        incident.Text += $"; {Names(wrong.Select(p => p.Key))} stood too far {(duty.Outer.Any(g => Is(wrong[0], g)) ? "in" : "out")} for a {(wrong[0].Role == Role.Healer ? "healer" : wrong[0].Role == Role.Tank ? "tank" : wrong[0].Role == Role.Melee ? "melee" : "ranged")}";
        return incident.Give(wrong, 0.7);
    }

    /// <summary>Two of the things runners leave behind lay too close together: whoever left them.</summary>
    private Incident? TooClose(Trail rule, Wave failed)
    {
        var left = new List<(string Who, Spot At, double When)>();
        foreach (var action in waves.Where(w => w.Id.ToString("X") == rule.Attack && w.At <= failed.At + 0.2 && w.At > failed.At - 12).SelectMany(w => w.Actions))
            if (action.From is { } spot && pull.Alive(action.At - 0.1).Where(p => pull.Where(p.Key, action.At) != null).MinBy(p => pull.Where(p.Key, action.At)!.Value.To(spot)) is { } by)
                left.Add((by.Key, spot, action.At));
        for (var i = 1; i < left.Count; i++)
        {
            var near = left.Take(i).Where(l => l.At.To(left[i].At) < rule.Gap).Select(l => l.Who).ToList();
            if (near.Count == 0)
                continue;
            // Their own one before, or the other runner's.
            var people = near.Contains(left[i].Who) ? [left[i].Who] : near.Append(left[i].Who).Distinct().ToList();
            var gap = left.Take(i).Min(l => l.At.To(left[i].At));
            return new Incident
            {
                At = left[i].When, Cause = Cause.FailedMechanic, Attack = failed.Id,
                Text = $"{Names(people)} left two {waveOf.Values.FirstOrDefault(w => w.Id.ToString("X") == rule.Attack)?.Name} only {gap:0} yalms apart",
            }.Give(people.Select(k => pull.Find(k)!), 0.85).Give("", 0.15);
        }

        return null;
    }

    /// <summary>A tower had too few people in it: who of the four due was in none, or one too many in the other.</summary>
    private Incident? NotTheirTeam(TwoTeams rule, Wave failed)
    {
        var sets = waves.Where(w => w.Id.ToString("X") == rule.Attack && w.At <= failed.At + 0.2).ToList();
        if (sets.Count == 0 || sets[^1].At < failed.At - 4 || sets[^1].Nth > rule.Order.Length)
            return null;
        var set = sets[^1];
        var incident = new Incident { At = set.At, Cause = Cause.FailedMechanic, Attack = failed.Id };
        var a = sets[0].People.Keys.ToHashSet();
        if (set.Nth > 1 && a.Count == 2 * rule.Each)
        {
            var due = pull.Party.Where(p => a.Contains(p.Key) == (rule.Order[set.Nth - 1] == rule.Order[0])).ToList();
            var missing = due.Where(p => !set.People.ContainsKey(p.Key)).ToList();
            var up = missing.Where(p => !pull.IsDead(p.Key, set.At - 0.1)).ToList();
            if (up.Count is 1 or 2)
            {
                incident.Text = $"{Names(up.Select(p => p.Key))} had to be in a {rule.What} in set {set.Nth} and was not";
                return incident.Give(up, 0.85).Give("", 0.15);
            }

            // Somebody due was down: back to that.
            if (up.Count == 0 && missing.Count > 0 && pull.Deaths.Where(d => d.At < set.At && missing.Any(p => p.Key == d.Who)).OrderBy(d => d.At).LastOrDefault() is { } gone)
            {
                incident.Cause = Cause.KnockOn;
                incident.Text = $"{Name(gone.Who)} was dead and had to be in a {rule.What} in set {set.Nth}";
                return Back(incident, gone, 0.85).Give("", 0.15);
            }
        }

        // All four were in one, but not two and two: the one of the crowded tower who was nearest to the other.
        var crowded = set.Actions.FirstOrDefault(x => x.Targets.Count(t => t.Damage >= 0) > rule.Each);
        var other = set.Actions.Where(x => x != crowded && x.From != null).Select(x => x.From!.Value).ToList();
        if (crowded == null || other.Count == 0 && failed.Actions.All(x => x.From == null))
            return null;
        if (other.Count == 0)
            other = failed.Actions.Where(x => x.From != null).Select(x => x.From!.Value).ToList();
        var near = crowded.Targets.Where(t => t.Damage >= 0 && pull.Where(t.Who, set.At + 0.4) != null)
            .Select(t => (t.Who, Far: other.Min(o => o.To(pull.Where(t.Who, set.At + 0.4)!.Value)))).OrderBy(t => t.Far).ToList();
        if (near.Count < 2)
            return null;
        incident.Text = $"{near.Count} people were in one {rule.What} and too few in the other; {Name(near[0].Who)} was nearest to it";
        incident.Give(near[0].Who, 0.55);
        foreach (var (who, _) in near.Skip(1))
            incident.Give(who, 0.25 / (near.Count - 1));
        return incident.Give("", 0.2);
    }

    /// <summary>The carrier of a stack stood far from their own half of the party.</summary>
    private Incident? CarriedAway(CarriedStack rule, Wave wave)
    {
        var off = new Dictionary<string, double>();
        foreach (var effect in pull.Effects.Where(e => e.Id.ToString("X") == rule.Effect && Math.Abs(e.At + e.Seconds - wave.At) < 1.8))
        {
            if (pull.Find(effect.Who) is not { } carrier || pull.IsDead(carrier.Key, wave.At - 0.2) || pull.Where(carrier.Key, wave.At) is not { } mine)
                continue;
            var half = pull.Alive(wave.At - 0.2).Where(p => p.Key != carrier.Key && Is(p, "support") == Is(carrier, "support"))
                .Select(p => pull.Where(p.Key, wave.At)).OfType<Spot>().ToList();
            if (half.Count < 2)
                continue;
            // The middle one of them, so that one more who is lost does not move it.
            var middle = new Spot(half.Select(s => s.X).OrderBy(x => x).ElementAt(half.Count / 2), half.Select(s => s.Y).OrderBy(y => y).ElementAt(half.Count / 2));
            if (mine.To(middle) > rule.Far)
                off[carrier.Key] = mine.To(middle);
        }

        if (off.Count == 0)
            return null;
        var worst = off.MaxBy(o => o.Value);
        var incident = new Incident
        {
            At = wave.At, Cause = Cause.FailedMechanic, Attack = wave.Id,
            Text = $"{Name(worst.Key)} carried {wave.Name} and stood {worst.Value:0} yalms from the rest of their half",
        };
        // Further off counts more: up to four yalms is normal.
        var sum = off.Values.Sum(v => v - 4);
        foreach (var (who, far) in off)
            incident.Give(who, 0.8 * (far - 4) / sum);
        return incident.Give("", 0.2);
    }

    /// <summary>A cone that one person without a tower should have drawn hit somebody in a tower.</summary>
    private Incident? NotDrawn(BaitedCone rule, Wave wave)
    {
        if (waves.LastOrDefault(w => w.Id.ToString("X") == rule.Tower && w.At < wave.At && w.At > wave.At - 2.5) is not { } tower
            || !wave.Hits.Any(t => tower.People.ContainsKey(t.Who)))
            return null;
        var others = waves.Where(w => rule.Others.Contains(w.Id.ToString("X")) && Math.Abs(w.At - wave.At) < 1).SelectMany(w => w.Actions).Select(a => a.Aimed).ToHashSet();
        var holders = tower.People.Keys.Where(k => !others.Contains(k)).Select(k => pull.Find(k)).OfType<Fighter>().ToList();
        var odd = tower.Nth % 2 == 1;
        var incident = new Incident { At = wave.At, Cause = Cause.FailedMechanic, Attack = wave.Id };

        var spots = tower.Actions.Select(a => a.From).OfType<Spot>().ToList();
        if (odd && rule.Odd.Length > 0 && holders.Count == 1 && spots.Count == 2 && pull.Where(holders[0].Key, tower.At) is { } stood)
        {
            var mine = spots.MinBy(s => s.To(stood));
            var centre = pull.Centre();
            var (outX, outY) = (((spots[0].X + spots[1].X) / 2) - centre.X, ((spots[0].Y + spots[1].Y) / 2) - centre.Y);
            var (sideX, sideY) = (mine.X - centre.X - outX, mine.Y - centre.Y - outY);
            // Left when looking at the middle; y grows to the south.
            var left = (sideX * -outY) + (sideY * outX);
            if (Math.Abs(left) > 1 && left > 0 != (rule.Odd == "left"))
            {
                incident.Text = $"{Name(holders[0].Key)} had {wave.Name} in the {(left > 0 ? "left" : "right")} tower; it goes to the {rule.Odd} one in this set";
                return incident.Give(holders[0].Key, 0.8).Give("", 0.2);
            }
        }

        // Whoever drew one alone did their part.
        var done = wave.Actions.Where(a => a.Targets.Count(t => t.Damage >= 0) == 1).SelectMany(a => a.Targets).Select(t => t.Who).ToHashSet();
        var due = pull.Alive(wave.At - 0.3).Where(p => !tower.People.ContainsKey(p.Key) && !done.Contains(p.Key) && (odd ? rule.BaitOdd : rule.BaitEven).Any(g => Is(p, g))).ToList();
        if (due.Count == 0)
            return null;
        incident.Text = $"{wave.Name} hit {Names(wave.Hits.Select(t => t.Who).Where(tower.People.ContainsKey).Distinct())} in a tower: {Names(due.Select(p => p.Key))} should have been nearest to draw it";
        return incident.Give(due, 0.7).Give(holders, 0.15).Give("", 0.15);
    }

    /// <summary>How much of the damage each party mitigation takes off, roughly.</summary>
    private static double TakesOff(string action) => action switch
    {
        "Troubadour" or "Tactician" or "Shield Samba" => 0.15,
        "Shake It Off" or "Divine Veil" or "Panhaima" or "Neutral Sect" => 0.12,
        "Feint" or "Addle" or "Dark Missionary" => 0.08,
        "Passage of Arms" => 0.15,
        _ => 0.1,
    };

    private static readonly Dictionary<string, string[]> PressGroups = new()
    {
        ["Reprisal"] = ["Reprisal"], ["Feint"] = ["Feint"], ["Addle"] = ["Addle"],
        ["Tank party"] = ["Divine Veil", "Shake It Off", "Dark Missionary", "Heart of Light", "Passage of Arms"],
        ["Ranged party"] = ["Troubadour", "Tactician", "Shield Samba"],
        ["Healer"] = ["Sacred Soil", "Kerachole", "Collective Unconscious", "Temperance", "Neutral Sect", "Expedient", "Holos", "Panhaima", "Fey Illumination"],
    };

    /// <summary>
    /// Who did not press what they press for this hit: going by your own good pulls where there are enough, else by the
    /// published plan. Only what they had ready.
    /// </summary>
    private List<(string Who, string Action, string Why)> NotPressed(Wave wave)
    {
        var found = new List<(string, string, string)>();
        var at = wave.At;
        var alive = pull.Alive(at);
        bool Up(string who, string action) => pull.Mitigation.Any(m => m.Who == who && m.Action.Equals(action, StringComparison.OrdinalIgnoreCase) && m.At <= at && m.At >= at - Jobs.Lasts(action) - 1);
        bool Ready1(string who, string action)
        {
            var info = Jobs.PartyMitigation.FirstOrDefault(m => m.Action == action);
            return info.Action != null && !pull.Mitigation.Any(m => m.Who == who && m.Action == action && m.At <= at && m.At > at - info.Cooldown);
        }

        var moment = known.Moment(pull.Territory, wave);
        var learned = moment is { Clean: >= 5 };
        if (learned)
        {
            foreach (var p in alive)
                foreach (var (action, _) in moment!.PressedBy(p.Job))
                    if (Jobs.IsPartyMitigation(action) && !Up(p.Key, action))
                        found.Add((p.Key, action, "usually pressed here"));
        }

        if (found.Count > 0)
            return found;
        foreach (var (group, count) in PlannedFor(wave)?.Press ?? new())
        {
            if (!PressGroups.TryGetValue(group, out var actions))
                continue;
            var have = alive.Sum(p => actions.Count(a => Up(p.Key, a)));
            if (have >= count)
                continue;
            // Your group manages without it.
            if (learned && moment!.Pressed.Where(x => actions.Contains(x.Key[(x.Key.IndexOf(':') + 1)..])).Sum(x => x.Value) < moment.Clean * 0.3)
                continue;
            foreach (var p in alive)
            {
                var own = Jobs.PartyMitigation.Where(m => actions.Contains(m.Action) && m.Jobs.Contains(p.Job) && p.Level >= m.Level).Select(m => m.Action).ToList();
                if (own.Count > 0 && !own.Any(a => Up(p.Key, a)) && own.FirstOrDefault(a => Ready1(p.Key, a)) is { } ready)
                    found.Add((p.Key, ready, "in the usual mitigation plan"));
            }
        }

        return found;
    }

    /// <summary>Whether a tank normally survives this one with an invulnerability: by your own good pulls, else by the plan.</summary>
    private bool WantsInvulnerability(Wave wave, string who)
    {
        if (known.Moment(pull.Territory, wave) is { Clean: >= 5 } moment)
            return moment.PressedBy(pull.Find(who)?.Job ?? "").Any(p => Jobs.IsInvulnerability(p.Action) && p.Often >= 0.8);
        return PlannedFor(wave)?.Press.ContainsKey("Tank invulnerability") == true;
    }

    private PlannedHit? PlannedFor(Wave wave) =>
        Plan?.Plan.FirstOrDefault(h => h.Ids.Contains(wave.Id.ToString("X")) && (h.Nth == 0 || h.Nth == wave.Nth));

    /// <summary>Blame whoever did not press what was due, when that would have kept the victim alive (or there is no telling).</summary>
    private Incident? MissedMitigation(Wave wave, TargetSeen target, string attack, string me, Func<Cause, string, Incident> make)
    {
        var missing = NotPressed(wave);
        if (missing.Count == 0)
            return null;
        // One of each: two tanks both have Reprisal, one was due.
        var left = missing.Select(m => m.Action).Distinct().Aggregate((double)target.Damage, (d, a) => d * (1 - TakesOff(a)));
        var saved = left < target.Hp;
        if (!saved && target.Damage > target.Hp * 1.6)
            return null;
        var people = missing.Select(m => m.Who).Distinct().ToList();
        var incident = make(Cause.LowMitigation, $"{attack} hit without {string.Join(", ", missing.Select(m => $"{Name(m.Who)}'s {m.Action}").Distinct().Take(3))} ({missing[0].Why})" +
                                                 (saved ? $"; {me} would have lived with it" : ""));
        foreach (var who in people)
            incident.Give(who, (saved ? 0.75 : 0.5) / people.Count);
        return Healers(incident, wave.At, saved ? 0.1 : 0.2).Give("", saved ? 0.15 : 0.3);
    }

    /// <summary>People this attack goes to by their mark, as the strategies say; null when they do not.</summary>
    private List<Fighter>? ByMark(Wave wave)
    {
        if (known.Duty(pull.Territory, wave.Id) is not { Marked.Count: > 0 } duty)
            return null;
        if (duty.Marked[0] is "none" or "own")
        {
            var marked = pull.Alive(wave.At).Where(p => pull.MarkOn(p.Key, wave.At, 25) != null).ToList();
            return marked.Count == 0 ? null : duty.Marked[0] == "own" ? marked : pull.Alive(wave.At).Except(marked).ToList();
        }

        return wave.Nth > duty.Marked.Count ? null
            : pull.Party.Where(p => pull.MarkOn(p.Key, wave.At, 60) is { } m && m.ToString("X") == duty.Marked[wave.Nth - 1]).ToList();
    }

    /// <summary>What people should do for the attack behind the wipe, in a few words.</summary>
    private string HintFor(uint attack) => known.Duty(pull.Territory, attack)?.Say ?? "";
}
