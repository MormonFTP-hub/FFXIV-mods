using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace WipeTally;

public enum Role
{
    Tank,
    Healer,
    Melee,
    Ranged,
    Caster,
}

/// <summary>Where someone was, seen from above, in yalms.</summary>
public readonly record struct Spot(float X, float Y)
{
    public double To(Spot other) => Math.Sqrt(((X - other.X) * (X - other.X)) + ((Y - other.Y) * (Y - other.Y)));
}

/// <summary>Where one person was during a pull: time, x and y, one after the other.</summary>
public sealed class Track
{
    public List<float> Data = new();

    [JsonIgnore] public int Count => Data.Count / 3;

    public void Add(double at, double x, double y)
    {
        var n = Data.Count;
        if (n >= 3 && at - Data[n - 3] < 0.05)
            Data.RemoveRange(n - 3, 3);
        else if (n >= 6 && Same(n - 3) && Same(n - 6))
            Data.RemoveRange(n - 3, 3);   // Standing still: the first and the last moment are enough.
        Data.Add((float)Math.Round(at, 2));
        Data.Add((float)Math.Round(x, 1));
        Data.Add((float)Math.Round(y, 1));
        return;

        bool Same(int i) => Math.Abs(Data[i + 1] - x) < 0.15 && Math.Abs(Data[i + 2] - y) < 0.15;
    }

    /// <summary>Where they were at that moment, or null when not seen around then.</summary>
    public Spot? At(double at)
    {
        int low = 0, high = Count;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (Data[mid * 3] <= at)
                low = mid + 1;
            else
                high = mid;
        }

        var (before, after) = ((low - 1) * 3, low * 3);
        if (low > 0 && low < Count && Data[after] - Data[before] is > 0 and <= 4)
        {
            var part = (float)((at - Data[before]) / (Data[after] - Data[before]));
            return new Spot(Data[before + 1] + (part * (Data[after + 1] - Data[before + 1])), Data[before + 2] + (part * (Data[after + 2] - Data[before + 2])));
        }

        if (low > 0 && (at - Data[before] <= 4 || (low < Count && Math.Abs(Data[after + 1] - Data[before + 1]) + Math.Abs(Data[after + 2] - Data[before + 2]) < 1)))
            return new Spot(Data[before + 1], Data[before + 2]);
        return low < Count && Data[after] - at <= 1 ? new Spot(Data[after + 1], Data[after + 2]) : null;
    }
}

/// <summary>Someone in the party during a pull.</summary>
public sealed class Fighter
{
    public string Key = "";
    public string Name = "";
    public string Job = "";
    public int Level = 100;

    public Role Role => Jobs.RoleOf(Job);
    public string Short => Job.Length > 0 ? $"{Job} {Name.Split(' ')[0]}" : Name.Split(' ')[0];
}

/// <summary>An effect that was on someone: <see cref="By"/> is the <see cref="Fighter.Key"/> of who put it there ("" when an enemy did).</summary>
public sealed record EffectSeen(uint Id, string Name, string By = "", double Seconds = 0, int Stacks = 0, bool Cleansable = false);

/// <summary>What one enemy action did to one person.</summary>
public sealed class TargetSeen
{
    public string Who = "";

    /// <summary>-1 when the action did no damage to them.</summary>
    public long Damage = -1;
    public uint Hp;
    public uint MaxHp;
    public int ShieldPercent;
    public List<EffectSeen> Debuffs = new();
    public List<EffectSeen> Mitigation = new();
}

/// <summary>One action of an enemy, with everyone in the party it reached.</summary>
public sealed class EnemyAction
{
    /// <summary>Seconds into the pull.</summary>
    public double At;
    public uint Id;

    /// <summary>Empty for auto-attacks and other actions the game has no name for.</summary>
    public string Name = "";
    public uint SourceId;
    public string Source = "";

    /// <summary>HP of the enemy at that moment, 0 to 100; -1 when not known.</summary>
    public double SourceHpPercent = -1;
    public uint SourceMaxHp;

    /// <summary>The person it was aimed at, and the one tied to the enemy by a tether, when there was one.</summary>
    public string Aimed = "";
    public string Tethered = "";
    public double CastSeconds;
    public bool Interruptible;

    /// <summary>The last of the party to hit that enemy.</summary>
    public string SourceHitBy = "";

    /// <summary>Where the enemy stood and which way it faced (0 = south, a quarter turn = east).</summary>
    public Spot? From;
    public double Facing;
    public List<TargetSeen> Targets = new();

    /// <summary>Damage-lowering effects on the enemy (Reprisal, Addle, Feint...).</summary>
    public List<EffectSeen> OnEnemy = new();
}

/// <summary>A harmful effect that came onto someone in the party.</summary>
public sealed record EffectGained(double At, string Who, uint Id, string Name, double Seconds, int Stacks);

/// <summary>A party member used an action that lowers damage (English name), on <see cref="On"/> ("" when not on one person).</summary>
public sealed record MitigationUsed(double At, string Who, string Action, string On = "");

/// <summary>Healing somebody got from somebody's action (not from effects that tick).</summary>
public sealed record HealSeen(double At, string Who, string On, long Amount);

/// <summary>A harmful effect went away before its time was up, or because it was.</summary>
public sealed record EffectLost(double At, string Who, uint Id);

/// <summary>A line between someone in the party and an enemy, or someone else in the party.</summary>
public sealed record TetherSeen(double At, string Who, uint Enemy, string Other);

/// <summary>A mark over someone's head.</summary>
public sealed record MarkerSeen(double At, string Who, uint Id);

/// <summary>An enemy ran out of HP. <see cref="By"/> hit it last; <see cref="Dots"/> had damage over time on it.</summary>
public sealed record EnemyDown(double At, uint Id, string Name, string By)
{
    public double SinceHit { get; init; }
    public List<string> Dots { get; init; } = new();
}

public sealed class DeathSeen
{
    public double At;
    public string Who = "";
    public uint Hp;
    public uint MaxHp;
    public int ShieldPercent;
    public List<EffectSeen> Debuffs = new();

    /// <summary>How far they had dropped below the rest of the party, in yalms.</summary>
    public double Fell;

    /// <summary>Seconds they had been standing still, and without using anything.</summary>
    public double StoodStill;
    public double DidNothing;

    /// <summary>Seconds their HP had been under 70% before the last hit.</summary>
    public double LowFor;
}

/// <summary>Everything noted during one pull. Plain data: made by the game recorder, or from a combat log for testing.</summary>
public sealed class PullLog
{
    public uint Territory;
    public double Length;
    public List<Fighter> Party = new();
    public List<EnemyAction> Actions = new();
    public List<EffectGained> Effects = new();
    public List<EffectLost> Lost = new();
    public List<TetherSeen> Tethers = new();
    public List<MarkerSeen> Markers = new();

    /// <summary>Where everyone was, by <see cref="Fighter.Key"/>.</summary>
    public Dictionary<string, Track> Tracks = new();
    public List<MitigationUsed> Mitigation = new();
    public List<EnemyDown> Downs = new();
    public List<HealSeen> Heals = new();
    public List<DeathSeen> Deaths = new();

    /// <summary>Someone got back up.</summary>
    public List<(double At, string Who)> Raises = new();

    /// <summary>Who hit first.</summary>
    public string PulledBy = "";

    /// <summary>A copy that no longer changes while the game goes on.</summary>
    public PullLog Copy() => new()
    {
        Territory = Territory, Length = Length, PulledBy = PulledBy, Party = [.. Party], Actions = [.. Actions], Effects = [.. Effects], Lost = [.. Lost],
        Tethers = [.. Tethers], Markers = [.. Markers], Mitigation = [.. Mitigation], Downs = [.. Downs], Heals = [.. Heals], Deaths = [.. Deaths], Raises = [.. Raises],
        Tracks = Tracks.ToDictionary(t => t.Key, t => new Track { Data = [.. t.Value.Data] }),
    };

    public Fighter? Find(string key) => Party.FirstOrDefault(p => p.Key == key);

    /// <summary>Where that person was at that moment, or null when not known.</summary>
    public Spot? Where(string who, double at) => Tracks.TryGetValue(who, out var track) ? track.At(at) : null;

    /// <summary>The middle of the arena: 100, 100 in nearly every fight, 0, 0 in some old ones.</summary>
    public Spot Centre()
    {
        if (centre is { } known)
            return known;
        var x = Tracks.Values.Where(t => t.Count > 0).Select(t => t.Data[1]).OrderBy(v => v).ToList();
        if (x.Count == 0)
            return new Spot(100, 100);
        centre = Math.Abs(x[x.Count / 2]) < 45 ? new Spot(0, 0) : new Spot(100, 100);
        return centre.Value;
    }

    private Spot? centre;

    /// <summary>The last mark over someone's head in the seconds before, or null.</summary>
    public uint? MarkOn(string who, double at, double within)
    {
        for (var i = Markers.Count - 1; i >= 0; i--)
        {
            var m = Markers[i];
            if (m.At <= at && m.Who == who)
                return m.At >= at - within ? m.Id : null;
        }

        return null;
    }

    /// <summary>Names of the harmful effects from enemies someone had at that moment.</summary>
    public HashSet<string> DebuffsOn(string who, double at)
    {
        var until = new Dictionary<uint, (string Name, double Until)>();
        foreach (var e in Effects)
        {
            if (e.At > at)
                break;
            if (e.Who == who)
                until[e.Id] = (e.Name, e.Seconds is > 0 and < 9000 ? e.At + e.Seconds : double.MaxValue);
        }

        if (until.Count == 0)
            return [];
        foreach (var l in Lost)
        {
            if (l.At > at)
                break;
            // Given again since: only what went away after the last time it came counts.
            if (l.Who == who && until.ContainsKey(l.Id) && !Effects.Any(e => e.Who == who && e.Id == l.Id && e.At > l.At - 0.05 && e.At <= at))
                until.Remove(l.Id);
        }

        return until.Values.Where(e => e.Until >= at).Select(e => e.Name).ToHashSet();
    }

    /// <summary>True when that person lay dead at that moment.</summary>
    public bool IsDead(string who, double at)
    {
        var died = double.NegativeInfinity;
        foreach (var d in Deaths)
            if (d.Who == who && d.At < at)
                died = Math.Max(died, d.At);
        return !double.IsNegativeInfinity(died) && !Raises.Any(r => r.Who == who && r.At > died && r.At <= at);
    }

    public List<Fighter> Alive(double at) => Party.Where(p => !IsDead(p.Key, at)).ToList();
}

public static class Jobs
{
    public static Role RoleOf(string job) => job switch
    {
        "GLA" or "MRD" or "PLD" or "WAR" or "DRK" or "GNB" => Role.Tank,
        "CNJ" or "WHM" or "SCH" or "AST" or "SGE" => Role.Healer,
        "PGL" or "LNC" or "ROG" or "MNK" or "DRG" or "NIN" or "SAM" or "RPR" or "VPR" => Role.Melee,
        "ARC" or "BRD" or "MCH" or "DNC" => Role.Ranged,
        _ => Role.Caster,
    };

    /// <summary>
    /// Actions that lower damage for the whole party: who has them, from which level, and the longest their cooldown
    /// gets (so "it was ready" is never said when it was not).
    /// </summary>
    public static readonly (string Action, string[] Jobs, int Level, int Cooldown)[] PartyMitigation =
    [
        ("Reprisal", ["PLD", "WAR", "DRK", "GNB"], 22, 60),
        ("Feint", ["MNK", "DRG", "NIN", "SAM", "RPR", "VPR"], 22, 90),
        ("Addle", ["BLM", "SMN", "RDM", "PCT"], 8, 90),
        ("Divine Veil", ["PLD"], 56, 90),
        ("Passage of Arms", ["PLD"], 70, 120),
        ("Shake It Off", ["WAR"], 68, 90),
        ("Dark Missionary", ["DRK"], 76, 90),
        ("Heart of Light", ["GNB"], 64, 90),
        ("Temperance", ["WHM"], 80, 120),
        ("Sacred Soil", ["SCH"], 50, 30),
        ("Fey Illumination", ["SCH"], 40, 120),
        ("Expedient", ["SCH"], 90, 120),
        ("Collective Unconscious", ["AST"], 58, 60),
        ("Neutral Sect", ["AST"], 80, 120),
        ("Kerachole", ["SGE"], 50, 30),
        ("Holos", ["SGE"], 76, 120),
        ("Panhaima", ["SGE"], 80, 120),
        ("Troubadour", ["BRD"], 62, 120),
        ("Tactician", ["MCH"], 56, 120),
        ("Dismantle", ["MCH"], 62, 120),
        ("Shield Samba", ["DNC"], 56, 120),
        ("Magick Barrier", ["RDM"], 86, 120),
        ("Tempera Grassa", ["PCT"], 88, 120),
    ];

    private static readonly HashSet<string> PartyMitigationNames =
        new(PartyMitigation.Select(m => m.Action), StringComparer.OrdinalIgnoreCase);

    public static bool IsPartyMitigation(string action) => PartyMitigationNames.Contains(action);

    /// <summary>What tanks press for themselves or the other tank, by the English name of the action.</summary>
    public static readonly (string Action, string[] Jobs, int Level, int Cooldown)[] TankMitigation =
    [
        ("Rampart", ["PLD", "WAR", "DRK", "GNB"], 8, 90),
        ("Sentinel", ["PLD"], 38, 120), ("Guardian", ["PLD"], 92, 120), ("Bulwark", ["PLD"], 52, 90),
        ("Sheltron", ["PLD"], 35, 5), ("Holy Sheltron", ["PLD"], 82, 5), ("Intervention", ["PLD"], 62, 10),
        ("Vengeance", ["WAR"], 38, 120), ("Damnation", ["WAR"], 92, 120), ("Thrill of Battle", ["WAR"], 30, 90),
        ("Raw Intuition", ["WAR"], 56, 25), ("Bloodwhetting", ["WAR"], 82, 25), ("Nascent Flash", ["WAR"], 76, 25),
        ("Shadow Wall", ["DRK"], 38, 120), ("Shadowed Vigil", ["DRK"], 92, 120), ("Dark Mind", ["DRK"], 45, 60),
        ("The Blackest Night", ["DRK"], 70, 15), ("Oblation", ["DRK"], 82, 60),
        ("Nebula", ["GNB"], 38, 120), ("Great Nebula", ["GNB"], 92, 120), ("Camouflage", ["GNB"], 6, 90),
        ("Heart of Stone", ["GNB"], 68, 25), ("Heart of Corundum", ["GNB"], 82, 25),
        ("Hallowed Ground", ["PLD"], 50, 420), ("Holmgang", ["WAR"], 42, 240), ("Living Dead", ["DRK"], 50, 300),
        ("Superbolide", ["GNB"], 50, 360),
    ];

    /// <summary>Makes a tank survive anything for a few seconds.</summary>
    public static bool IsInvulnerability(string name) =>
        name is "Hallowed Ground" or "Holmgang" or "Living Dead" or "Walking Dead" or "Undead Rebirth" or "Superbolide";

    private static readonly HashSet<string> AllMitigationNames =
        new(PartyMitigation.Select(m => m.Action).Concat(TankMitigation.Select(m => m.Action)), StringComparer.OrdinalIgnoreCase);

    /// <summary>Seconds a mitigation stays up, roughly.</summary>
    public static double Lasts(string action) => action switch
    {
        "Holy Sheltron" or "Sheltron" or "Intervention" or "Bloodwhetting" or "Raw Intuition" or "Nascent Flash" or "Heart of Corundum" or "Heart of Stone" or "The Blackest Night" => 7,
        "Rampart" or "Fey Illumination" or "Temperance" or "Neutral Sect" or "Holos" or "Expedient" => 20,
        "Hallowed Ground" or "Holmgang" or "Living Dead" or "Superbolide" or "Oblation" or "Dark Mind" or "Dismantle" or "Bulwark" or "Thrill of Battle" => 10,
        _ => 15,
    };

    public static bool IsMitigation(string action) => AllMitigationNames.Contains(action);
}
