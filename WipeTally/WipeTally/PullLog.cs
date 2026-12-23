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

/// <summary>Everything noted during one pull. Plain data: made by the game recorder, or from a combat log for testing.</summary