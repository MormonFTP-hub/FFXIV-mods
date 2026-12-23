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
                var much = spare.ToDictionary(w => w, w => pull.Where(w, at) is { } s && shorts.Count > 0 ? 1 / (1 + (shorts.Min(o => o.To(s)) / 4)) : 0.5);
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
                incident.Give("", share);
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
                || wave.Hits.Count(t => t.MaxHp > 0 && t.Damage >= t.MaxHp * 0.9) >= 3;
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
        return enraged[action.Source] = GiveGroups(incident, rule?.Blame ?? new() { ["nobody"] = 0.7, ["tank"] = 0.3 }, wave, start);
    }

    private readonly Dictionary<string, Incident> enraged = new();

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
