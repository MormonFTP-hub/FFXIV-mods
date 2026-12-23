using System;
using System.Collections.Generic;
using System.Linq;

namespace WipeTally;

/// <summary>
/// What speaks for and against each person, as numbers, so that the last step (who comes first) can be learned from wipes
/// where the answer is known instead of being guessed. See <see cref="Ranking"/>.
/// </summary>
public sealed partial class FaultFinder
{
    /// <summary>Names of the numbers, in the order <see cref="Describe"/> gives them.</summary>
    public static readonly string[] FactNames =
    [
        "share", "logshare", "victim", "firstdeath", "died", "deadbefore", "off", "offbefore", "meant", "caught", "avoided", "sloppy", "damagedown",
        "moved", "idle", "tank", "healer", "lesshealing", "nobody", "nobody_enrage", "nobody_failed", "nobody_share",
        "victim_avoid", "victim_overlap", "victim_stack", "victim_lowhp", "victim_carried", "victim_wall", "victim_failed", "victim_buster",
        "healer_lowhp", "tank_lowhp", "tank_buster", "holder",
    ];

    /// <summary>In words, for somebody nothing else points to.</summary>
    private static string Aside(double[] facts)
    {
        double Fact(string name) => facts[Array.IndexOf(FactNames, name)];
        return Fact("nobody") > 0 ? "Nothing points to anyone in particular"
            : Fact("off") >= 0.5 || Fact("offbefore") >= 0.5 ? "Was away from the usual place at that time"
            : Fact("lesshealing") > 0.15 ? "Healed less than the other healer just before"
            : Fact("damagedown") > 0 ? "Got Damage Down around that time"
            : "Compared with wipes where the answer is known";
    }

    /// <summary>One line of numbers for each person of the party and one for "nobody" (""), once judged.</summary>
    private Dictionary<string, double[]> Describe(Dictionary<string, double> shares, Incident? root)
    {
        var deaths = pull.Deaths.Where(d => !onPurpose.Contains(d)).OrderBy(d => d.At).ToList();
        var at = root?.At ?? deaths.FirstOrDefault()?.At ?? pull.Length;
        var after = deaths.Where(d => d.At >= at - 0.5).ToList();
        var rootWave = waves.Where(w => w.Name.Length > 0 && (root?.Attack ?? 0) == w.Id && Math.Abs(w.At - at) < 6).OrderBy(w => Math.Abs(w.At - at)).FirstOrDefault();
        var meant = rootWave != null ? MeantFor(rootWave) : [];
        var holder = rootWave != null ? HeldBy(rootWave) : "";
        double Off(string who, double from, double to) => waves.Where(w => w.Name.Length > 0 && w.At >= from && w.At <= to).Select(w => Places(w).GetValueOrDefault(who)).DefaultIfEmpty(0).Max();
        double Moved(string who) => pull.Where(who, at - 2.5) is { } a && pull.Where(who, at) is { } b ? a.To(b) : 0;
        var typicalMove = pull.Alive(at - 0.6).Select(p => Moved(p.Key)).OrderBy(m => m).ToList() is { Count: > 0 } moves ? moves[moves.Count / 2] : 0;
        var healing = pull.Party.Where(p => p.Role == Role.Healer).ToDictionary(p => p.Key, p => (double)pull.Heals.Where(h => h.Who == p.Key && h.At > at - 12 && h.At <= at).Sum(h => h.Amount));
        var allHealing = healing.Values.Sum();
        var cause = root?.Cause ?? Cause.Unknown;
        var victim = root?.Victim ?? "";

        var list = new Dictionary<string, double[]>();
        foreach (var who in pull.Party.Select(p => p.Key).Append(""))
        {
            var p = pull.Find(who);
            var share = shares.GetValueOrDefault(who);
            var f = new Dictionary<string, double>
            {
                ["share"] = share,
                ["logshare"] = Math.Log(share + 0.02) + 4,
            };
            if (p == null)
            {
                f["nobody"] = 1;
                f["nobody_enrage"] = cause == Cause.Enrage ? 1 : 0;
                f["nobody_failed"] = cause is Cause.FailedMechanic or Cause.LowMitigation or Cause.LowHp ? 1 : 0;
                f["nobody_share"] = share;
            }
            else
            {
                var own = after.FindIndex(d => d.Who == who);
                var isVictim = who == victim ? 1.0 : 0;
                f["victim"] = isVictim;
                f["firstdeath"] = own == 0 ? 1 : 0;
                f["died"] = own >= 0 ? 1.0 / (1 + own) : 0;
                f["deadbefore"] = pull.IsDead(who, at - 0.6) ? 1 : 0;
                f["off"] = Math.Min(2, Off(who, at - 1.2, at + 0.6) / 6);
                f["offbefore"] = Math.Min(2, Off(who, at - 8, at - 1.2) / 6);
                f["meant"] = meant.Count is > 0 and <= 2 && meant.Contains(p) ? 1 : 0;
                f["caught"] = rootWave != null && meant.Count is > 0 and <= 2 && !meant.Contains(p) && rootWave.People.ContainsKey(who) ? 1 : 0;
                bool Slip(Wave w) => w.People.ContainsKey(who) && w.People.Count <= 3 && known.KindOf(pull.Territory, w.Id) is "avoid" or "fail" or "gaze";
                f["avoided"] = Math.Min(2, waves.Count(w => w.At > at - 12 && w.At <= at + 0.5 && Slip(w)));
                f["sloppy"] = Math.Min(3, waves.Count(w => w.At <= at - 12 && Slip(w))) / 3.0;
                f["damagedown"] = pull.Effects.Any(e => e.Who == who && e.Name == "Damage Down" && e.At > at - 8 && e.At < at + 1.5) ? 1 : 0;
                f["moved"] = Math.Clamp((Moved(who) - typicalMove) / 6, -1, 1.5);
                f["idle"] = after.FirstOrDefault(d => d.Who == who) is { DidNothing: >= 6 } ? 1 : 0;
                f["tank"] = p.Role == Role.Tank ? 1 : 0;
                f["healer"] = p.Role == Role.Healer ? 1 : 0;
                f["lesshealing"] = p.Role == Role.Healer && allHealing > 0 && healing.Count > 1 ? 0.5 - (healing[who] / allHealing) : 0;
                f["victim_avoid"] = cause == Cause.AvoidableHit ? isVictim : 0;
                f["victim_overlap"] = cause == Cause.MarkerOverlap ? isVictim : 0;
                f["victim_stack"] = cause == Cause.StackShort ? isVictim : 0;
                f["victim_lowhp"] = cause is Cause.LowHp or Cause.LowMitigation ? isVictim : 0;
                f["victim_carried"] = cause is Cause.CarriedDebuff or Cause.TankSwap ? isVictim : 0;
                f["victim_wall"] = cause == Cause.FellOrWall ? isVictim : 0;
                f["victim_failed"] = cause == Cause.FailedMechanic ? isVictim : 0;
                f["victim_buster"] = cause == Cause.TankBuster ? isVictim : 0;
                f["healer_lowhp"] = p.Role == Role.Healer && cause is Cause.LowHp or Cause.LowMitigation or Cause.NotCleansed ? 1 : 0;
                f["tank_lowhp"] = p.Role == Role.Tank && cause == Cause.LowHp ? 1 : 0;
                f["tank_buster"] = p.Role == Role.Tank && cause is Cause.TankBuster or Cause.TankSwap or Cause.LostAggro ? 1 : 0;
                f["holder"] = who == holder ? 1 : 0;
            }

            list[who] = FactNames.Select(n => f.GetValueOrDefault(n)).ToArray();
        }

        return list;
    }
}
