using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WipeTally;

/// <summary>What is known about one enemy attack from pulls where it went right.</summary>
public sealed class AttackFacts
{
    public string Name { get; set; } = "";

    /// <summary>Times it was seen with the whole party up and nobody dying to it.</summary>
    public int Clean { get; set; }

    /// <summary>Of those: how many people one hit reached (index = people), and how many the whole attack reached.</summary>
    public int[] PerHit { get; set; } = new int[9];
    public int[] Reach { get; set; } = new int[9];

    /// <summary>Of those: how often somebody was hit by it more than once.</summary>
    public int Twice { get; set; }

    public int OnTanks { get; set; }
    public int Hits { get; set; }

    /// <summary>Damage as a percentage of the target's HP, latest last.</summary>
    public List<int> Damage { get; set; } = new();

    /// <summary>Party mitigation that was up, by English name.</summary>
    public Dictionary<string, int> Mitigation { get; set; } = new();

    /// <summary>Seconds into the pull at which it killed the whole party.</summary>
    public List<int> WipedAt { get; set; } = new();

    [JsonIgnore] public int UsualPerHit => Usual(PerHit);
    [JsonIgnore] public int UsualReach => Usual(Reach);
    [JsonIgnore] public double TankShare => Hits > 0 ? (double)OnTanks / Hits : 0;

    /// <summary>The most common count, when it is clearly the usual one; else 0.</summary>
    private int Usual(int[] counts)
    {
        var total = counts.Sum();
        if (total < 3)
            return 0;
        var best = Array.IndexOf(counts, counts.Max());
        return counts[best] >= total * 0.6 ? best : 0;
    }
}

/// <summary>What the lists and the earlier pulls say about the attacks of each fight. Holds no names of players.</summary>
public sealed class FightKnowledge
{
    private const int DamageKept = 24;
    private const int WipesKept = 12;

    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Territory, then attack number.</summary>
    public Dictionary<uint, Dictionary<uint, AttackFacts>> Fights { get; set; } = new();

    /// <summary>Territory, then attack number and which time it was in the pull ("4834#2").</summary>
    public Dictionary<uint, Dictionary<string, MomentFacts>> Moments { get; set; } = new();

    private readonly Dictionary<uint, Listed> listed = new();

    /// <summary>What an attack is for, by attack number, for any duty. Less certain than the lists.</summary>
    private Dictionary<uint, string> attacks = new();

    private sealed class Listed
    {
        [JsonPropertyName("actions")] public Dictionary<uint, string> Actions { get; set; } = new();
        [JsonPropertyName("effects")] public Dictionary<uint, string> Effects { get; set; } = new();
    }

    /// <summary>"avoid" (nobody should be hit), "fail" (only happens when something went wrong), "single" (for one person), "stack" (to be shared) or "".</summary>
    public string ListedAs(uint territory, uint action) =>
        listed.TryGetValue(territory, out var fight) && fight.Actions.TryGetValue(action, out var kind) ? kind : "";

    /// <summary>
    /// The same from the second source, where the lists say nothing and the earlier pulls do not disagree. Also knows
    /// "maybe" (looks avoidable), "tank", "tankshare", "raid", "near" (worse up close), "gaze", "tower" and "enrage".
    /// </summary>
    public string KindOf(uint territory, uint action)
    {
        var duty = Duty(territory, action);
        if (duty is { Kind.Length: > 0 })
            return duty.Kind == "none" ? "" : duty.Kind;
        if (ListedAs(territory, action) is { Length: > 0 } sure)
            return sure == "avoid" && HitsAnyway(territory, action) ? "" : sure;
        if (duty?.For == "nobody")
            return "avoid";
        var kind = attacks.GetValueOrDefault(action, "").TrimEnd('2', '3', '4', '5', '6', '7', '8');
        if (Facts(territory, action) is not { Clean: >= 4 } facts)
            return kind;
        if (kind is "avoid" or "maybe" && HitsAnyway(territory, action))
            return "";
        return kind switch
        {
            // It reaches people in pulls that go well, so being hit by it is part of the fight.
            "avoid" or "gaze" when facts.UsualReach >= 3 => "",
            "maybe" => "",
            "single" when facts.UsualPerHit >= 2 => "",
            "tank" when facts.TankShare < 0.6 => "",
            _ => kind,
        };
    }

    /// <summary>It is called a mistake, but it hits somebody in most of the pulls that go well: then it belongs there.</summary>
    private bool HitsAnyway(uint territory, uint action)
    {
        if (Facts(territory, action) is not { Clean: >= 8 } facts || !Moments.TryGetValue(territory, out var fight))
            return false;
        var came = 0;
        for (var nth = 1; fight.TryGetValue($"{action:X}#{nth}", out var moment); nth++)
            came += moment.Clean;
        return came >= 8 && facts.Clean >= came * 0.6;
    }

    /// <summary>How many people the second source says should share this attack (0 when it does not say).</summary>
    public int SharedBy(uint action) =>
        attacks.TryGetValue(action, out var kind) && kind.StartsWith("stack", StringComparison.Ordinal) && char.IsDigit(kind[^1]) ? kind[^1] - '0' : 0;

    /// <summary>What the usual strategies and mitigation plans say about the attacks of a fight (see strategies.json).</summary>
    private Dictionary<uint, Strategy> strategies = new();

    public void LoadStrategies(Stream json) => strategies = JsonSerializer.Deserialize<Dictionary<uint, Strategy>>(json) ?? new();

    public IEnumerable<uint> StrategyTerritories => strategies.Keys;

    /// <summary>How much each fact counts; null: by the rules alone.</summary>
    [JsonIgnore] public Ranking? Ranking { get; set; }

    public Strategy? StrategyFor(uint territory) => strategies.GetValueOrDefault(territory);

    /// <summary>Whose job an attack is by the usual strategies: "tank", "healer", "dps" or "".</summary>
    public string JobFor(uint territory, uint action) => Duty(territory, action)?.For ?? "";

    /// <summary>
    /// The newest fights hide the names of their attacks: the game's files hold a placeholder ("_rsv_47896_...") until the
    /// fight sends the real one. Put the name from the strategies there, or a plain word.
    /// </summary>
    public void GiveNames(PullLog pull)
    {
        foreach (var action in pull.Actions)
            if (action.Name.StartsWith("_rsv_", StringComparison.OrdinalIgnoreCase))
                action.Name = Duty(pull.Territory, action.Id)?.Name is { Length: > 0 } name ? name : $"an attack ({action.Id:X})";
    }

    public AttackDuty? Duty(uint territory, uint action) =>
        strategies.TryGetValue(territory, out var s) && s.Attacks.TryGetValue(action.ToString("X"), out var duty) ? duty : null;

    /// <summary>True for an effect that only comes from a mistake in this fight.</summary>
    public bool IsMistakeEffect(uint territory, uint effect) =>
        listed.TryGetValue(territory, out var fight) && fight.Effects.ContainsKey(effect);

    public MomentFacts? Moment(uint territory, Wave wave) =>
        Moments.TryGetValue(territory, out var fight) && fight.TryGetValue(wave.Key, out var facts) ? facts : null;

    public AttackFacts? Facts(uint territory, uint action) =>
        Fights.TryGetValue(territory, out var fight) && fight.TryGetValue(action, out var facts) ? facts : null;

    public void LoadLists(Stream json)
    {
        foreach (var (territory, fight) in JsonSerializer.Deserialize<Dictionary<uint, Listed>>(json) ?? new())
            listed[territory] = fight;
    }

    public void LoadAttacks(Stream json) => attacks = JsonSerializer.Deserialize<Dictionary<uint, string>>(json) ?? new();

    /// <summary>How often the best known attack of a fight was seen going right.</summary>
    public int Seen(uint territory) => Fights.TryGetValue(territory, out var fight) && fight.Count > 0 ? fight.Values.Max(f => f.Clean) : 0;

    /// <summary>Learn how each attack normally goes.</summary>
    public void Learn(PullLog pull)
    {
        GiveNames(pull);
        if (!Fights.TryGetValue(pull.Territory, out var fight))
            Fights[pull.Territory] = fight = new();

        foreach (var wave in Wave.Of(pull))
        {
            if (wave.Name.Length > 0)
                LearnMoment(pull, wave);
            if (wave.Name.Length == 0 || wave.People.Count == 0)
                continue;
            var alive = pull.Alive(wave.At);
            if (!fight.TryGetValue(wave.Id, out var facts))
                fight[wave.Id] = facts = new AttackFacts { Name = wave.Name };

            if (wave.KillsParty(alive.Count))
            {
                facts.WipedAt.Add((int)wave.At);
                Trim(facts.WipedAt, WipesKept);
                continue;
            }

            if (alive.Count < pull.Party.Count || pull.Deaths.Any(d => d.At >= wave.At - 0.5 && d.At <= wave.End + 3))
                continue;

            facts.Clean++;
            facts.Reach[Math.Min(8, wave.People.Count)]++;
            foreach (var action in wave.Actions)
            {
                var hit = action.Targets.Count(t => t.Damage >= 0);
                if (hit > 0)
                    facts.PerHit[Math.Min(8, hit)]++;
            }

            if (wave.People.Values.Any(n => n > 1))
                facts.Twice++;
            foreach (var target in wave.Hits)
            {
                facts.Hits++;
                if (pull.Find(target.Who)?.Role == Role.Tank)
                    facts.OnTanks++;
                if (target.MaxHp > 0)
                    facts.Damage.Add((int)Math.Min(999, 100 * target.Damage / target.MaxHp));
            }

            Trim(facts.Damage, DamageKept);
            foreach (var name in wave.PartyMitigation())
                facts.Mitigation[name] = facts.Mitigation.GetValueOrDefault(name) + 1;
        }
    }

    /// <summary>Where everyone stood for it, who it hit and what was pressed, when everybody was up and stayed up.</summary>
    private void LearnMoment(PullLog pull, Wave wave)
    {
        if (pull.Tracks.Count == 0 || pull.Alive(wave.At).Count < pull.Party.Count || pull.Deaths.Any(d => d.At >= wave.At - 0.5 && d.At <= wave.End + 3.5))
            return;
        // It caught more people than it should have: not how it goes.
        if (Facts(pull.Territory, wave.Id) is { Clean: >= 4, UsualPerHit: > 0 } facts && wave.Actions.Any(a => a.Targets.Count(t => t.Damage >= 0) is > 0 and var n && n != facts.UsualPerHit))
            return;
        if (!Moments.TryGetValue(pull.Territory, out var fight))
            Moments[pull.Territory] = fight = new();
        if (!fight.TryGetValue(wave.Key, out var moment))
            fight[wave.Key] = moment = new MomentFacts();

        moment.Clean++;
        var standing = Kinds.Standing(pull, wave.At);
        if (standing.Count >= 5)
            moment.AddLayout(new Layout
            {
                At = standing.SelectMany(p => new[] { (int)Math.Round(2 * p.At.X), (int)Math.Round(2 * p.At.Y) }).ToList(),
                Who = standing.Select(p => p.Kind).ToList(),
            });
        foreach (var p in pull.Party)
        {
            var kinds = Kinds.WithRole(pull, p, wave.At).ToList();
            if (pull.Where(p.Key, wave.At) is { } spot)
            {
                if (!habits.TryGetValue((pull.Territory, wave.Key, p.Key), out var own))
                    habits[(pull.Territory, wave.Key, p.Key)] = own = new();
                own.Add(spot);
                if (own.Count > 8)
                    own.RemoveAt(0);
            }

            foreach (var kind in kinds)
                moment.There[kind] = moment.There.GetValueOrDefault(kind) + 1;
            if (wave.People.ContainsKey(p.Key) && wave.People.Count <= pull.Party.Count - 2)
                foreach (var kind in kinds)
                    moment.Hit[kind] = moment.Hit.GetValueOrDefault(kind) + 1;
            moment.JobsThere[p.Job] = moment.JobsThere.GetValueOrDefault(p.Job) + 1;
        }

        foreach (var key in pull.Mitigation.Where(m => m.At <= wave.At && m.At >= wave.At - Jobs.Lasts(m.Action)).Select(m => $"{pull.Find(m.Who)?.Job}:{m.Action}").Distinct())
            moment.Pressed[key] = moment.Pressed.GetValueOrDefault(key) + 1;
    }

    // Where each person stood in their own last good pulls. Kept in memory only: it goes by name.
    private readonly Dictionary<(uint Territory, string Moment, string Who), List<Spot>> habits = new();

    /// <summary>Leave out people who stood where they themselves stood in earlier pulls that went well.</summary>
    public Dictionary<string, double> WithoutHabits(PullLog pull, Wave wave, Dictionary<string, double> off)
    {
        foreach (var who in off.Where(o => o.Value > 0).Select(o => o.Key).ToList())
            if (pull.Where(who, wave.At) is { } now && habits.TryGetValue((pull.Territory, wave.Key, who), out var own) && own.Min(s => s.To(now)) is var d && d < off[who])
                off[who] = d < 4 ? 0 : d - 2;
        return off;
    }

    private static void Trim(List<int> list, int keep)
    {
        if (list.Count > keep)
            list.RemoveRange(0, list.Count - keep);
    }

    public static FightKnowledge Load(Stream json) => JsonSerializer.Deserialize<FightKnowledge>(json, Options) ?? new();

    public void Save(Stream json) => JsonSerializer.Serialize(json, this, Options);

    /// <summary>Only these duties.</summary>
    public void Save(Stream json, ICollection<uint> territories) => new FightKnowledge
    {
        Fights = Fights.Where(f => territories.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value),
        Moments = Moments.Where(f => territories.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value),
    }.Save(json);
}

/// <summary>The hits of one attack that belong together: a set of spread markers is one wave of eight hits.</summary>
public sealed class Wave
{
    private const double GapSeconds = 0.9;

    public uint Id;
    public string Name = "";
    public double At;
    public double End;
    public List<EnemyAction> Actions = new();

    /// <summary>Which time in the pull this attack came, from 1.</summary>
    public int Nth = 1;

    public string Key => $"{Id:X}#{Nth}";

    /// <summary>Who was damaged, and how many times.</summary>
    public Dictionary<string, int> People = new();

    public IEnumerable<TargetSeen> Hits => Actions.SelectMany(a => a.Targets).Where(t => t.Damage >= 0);

    /// <summary>It took far more HP than anyone has from most of those alive: not something to heal or mitigate.</summary>
    public bool KillsParty(int alive)
    {
        var lethal = Hits.Where(t => t.MaxHp > 0 && t.Damage >= t.MaxHp * 2).Select(t => t.Who).Distinct().Count();
        return lethal >= Math.Max(3, alive * 0.6);
    }

    /// <summary>Names of the party-wide mitigation on the people hit and on the enemy.</summary>
    public HashSet<string> PartyMitigation()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in Actions)
        {
            foreach (var e in action.OnEnemy)
                names.Add(e.Name == "Dismantled" ? "Dismantle" : e.Name);
            foreach (var e in action.Targets.SelectMany(t => t.Mitigation))
                if (Jobs.IsPartyMitigation(e.Name))
                    names.Add(e.Name);
        }

        return names;
    }

    public static List<Wave> Of(PullLog pull)
    {
        var waves = new List<Wave>();
        var open = new Dictionary<uint, Wave>();
        var times = new Dictionary<uint, int>();
        foreach (var action in pull.Actions)
        {
            if (!open.TryGetValue(action.Id, out var wave) || action.At - wave.End > GapSeconds || action.Name.Length == 0)
            {
                times[action.Id] = times.GetValueOrDefault(action.Id) + 1;
                wave = new Wave { Id = action.Id, Name = action.Name, At = action.At, Nth = times[action.Id] };
                open[action.Id] = wave;
                waves.Add(wave);
            }

            wave.End = action.At;
            wave.Actions.Add(action);
            foreach (var t in action.Targets.Where(t => t.Damage >= 0))
                wave.People[t.Who] = wave.People.GetValueOrDefault(t.Who) + 1;
        }

        return waves;
    }
}
