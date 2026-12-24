using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace WipeTally;

public enum Cause
{
    Unknown,
    AvoidableHit,
    MarkerOverlap,
    StackShort,
    CarriedDebuff,
    TankBuster,
    TankSwap,
    LostAggro,
    LowHp,
    LowMitigation,
    DebuffRanOut,
    NotCleansed,
    FellOrWall,
    AddDied,
    AddLeftAlive,
    Enrage,
    MissedInterrupt,
    FailedMechanic,
    KnockOn,
    MistakeEffect,
    CalledOff,
    WrongPlace,
}

/// <summary>Someone who may have caused the wipe. An empty <see cref="Who"/> stands for "nobody in particular".</summary>
public sealed class Suspect
{
    public string Who { get; set; } = "";
    public int Percent { get; set; }
    public List<string> Reasons { get; set; } = new();
}

/// <summary>The prediction for one pull.</summary>
public sealed class Verdict
{
    public Cause Cause { get; set; }

    /// <summary>What set the wipe off, in one sentence.</summary>
    public string Text { get; set; } = "";
    public int AtSeconds { get; set; }

    /// <summary>
    /// The record itself shows who it was, and one person stands well ahead of the rest. In wipes that were not used for
    /// making the rules this was right nearly every time.
    /// </summary>
    public bool Certain { get; set; }

    /// <summary>
    /// The cause is something the fight itself fixes (whose tower, whose tether) and the record shows it was not done: a fact, though
    /// not always the reason for the wipe.
    /// </summary>
    public bool OnRecord { get; set; }

    /// <summary>A fight this group has pulled a good number of times: there the record tells more (see <see cref="SureSet"/>).</summary>
    public bool Familiar { get; set; }

    /// <summary>What people should do for that attack by the usual strategies ("" when not known).</summary>
    public string Hint { get; set; } = "";

    /// <summary>The attack behind it (0 when none).</summary>
    public uint Attack { get; set; }

    /// <summary>The first person it hit or killed ("" when it was everyone).</summary>
    public string Victim { get; set; } = "";

    /// <summary>Most likely first.</summary>
    public List<Suspect> Suspects { get; set; } = new();

    /// <summary>The numbers the order was made from (see FaultFinder.Facts.cs); not saved.</summary>
    [JsonIgnore] public Dictionary<string, double[]> Facts { get; set; } = new();

    /// <summary>What went wrong, in order.</summary>
    public List<string> Story { get; set; } = new();
}

/// <summary>
/// Works out who most likely caused a wipe. Plain logic: reads a <see cref="PullLog"/>, knows nothing about the game.
///
/// 1. Everything that went wrong becomes an incident: each death, and each mistake that did not kill.
/// 2. Each incident gets a cause, and shares of the blame. A death that only followed from an earlier one (no healer
///    left, a stack one short because someone was dead, Weakness) points back to that one.
/// 3. The incidents that set off the final collapse count most; what came after it, or was recovered from, little.
/// </summary>
public sealed partial class FaultFinder
{
    // Set by replaying real pulls (tools/replay); see the README.
    public static double HalvesIn = 1.0;
    public static double SlipWeight = 0.45;
    private const double HitWindow = 4.0;
    private const double MistakeWindow = 14.0;
    private const double RecoveredAfter = 8.0;

    private sealed class Incident
    {
        public double At;
        public Cause Cause;
        public string Text = "";
        public string Victim = "";
        public uint Attack;
        public bool IsDeath;
        public Dictionary<string, double> Blame = new();
        public Incident? From;

        /// <summary>Goes back to this death, whose own cause is not worked out yet.</summary>
        public DeathSeen? Because;
        public double FromShare;
        public double Weight;

        /// <summary>A failed mechanic that hurt nearly everyone but killed nobody by itself.</summary>
        public bool Big;

        /// <summary>Among things that went wrong at the same moment: the lower one explains the others.</summary>
        public int Rank;

        /// <summary>Someone out of place, not known to have caused anything.</summary>
        public bool Aside;

        public Incident Give(string who, double share)
        {
            Blame[who] = Blame.GetValueOrDefault(who) + share;
            return this;
        }

        public Incident Give(IEnumerable<Fighter> people, double share)
        {
            var list = people.ToList();
            foreach (var p in list)
                Give(p.Key, share / list.Count);
            return this;
        }
    }

    // Effects that say "this happened after an earlier death", or that everyone carries; not what killed.
    private static readonly HashSet<string> NotKillers = new(StringComparer.OrdinalIgnoreCase)
        { "Weakness", "Brink of Death", "Damage Down", "Transcendent", "Heavy", "Bind", "Slow", "Stun", "Sleep" };

    private static readonly string[] OverTime =
        ["Bleeding", "Burn", "Poison", "Dropsy", "Frostbite", "Windburn", "Electrocution", "Sludge", "Venom", "Necrosis"];

    private readonly FightKnowledge known;
    private readonly PullLog pull;
    private readonly List<Wave> waves;
    private readonly Dictionary<EnemyAction, Wave> waveOf = new();
    private readonly List<Incident> incidents = new();
    private readonly Dictionary<DeathSeen, Incident> byDeath = new();
    private readonly Dictionary<EnemyAction, Incident> shared = new();
    private readonly HashSet<DeathSeen> onPurpose = new();
    private readonly Dictionary<DeathSeen, Incident> touching = new();
    private double allAtOnce = -1;

    private FaultFinder(PullLog pull, FightKnowledge known)
    {
        this.pull = pull;
        this.known = known;
        known.GiveNames(pull);
        waves = Wave.Of(pull);
        foreach (var wave in waves)
            foreach (var action in wave.Actions)
                waveOf[action] = wave;
    }

    public static Verdict? Judge(PullLog pull, FightKnowledge known) =>
        Scripted(ref pull, known) || pull.Party.Count == 0 || (pull.Deaths.Count == 0 && pull.Actions.Count == 0) ? null : new FaultFinder(pull, known).Run();

    /// <summary>Leave out deaths that are part of the fight (Teraflare in The Unending Coil of Bahamut). True when no other is left.</summary>
    private static bool Scripted(ref PullLog pull, FightKnowledge known)
    {
        if (known.StrategyFor(pull.Territory)?.Scripted is not { Count: > 0 } scripted)
            return false;
        var times = pull.Actions.Where(a => scripted.Contains(a.Id.ToString("X"))).Select(a => a.At).Distinct().ToList();
        if (times.Count == 0)
            return false;
        pull = pull.Copy();
        pull.Deaths.RemoveAll(d => times.Any(t => d.At >= t - 0.2 && d.At <= t + 3));
        return pull.Deaths.Count == 0;
    }

    private string Name(string key) => pull.Find(key)?.Short ?? key.Split('@')[0];

    private string Names(IEnumerable<string> keys)
    {
        var list = keys.Distinct().Select(Name).ToList();
        return list.Count switch
        {
            0 => "nobody",
            1 => list[0],
            _ => string.Join(", ", list.Take(list.Count - 1)) + " and " + list[^1],
        };
    }

    private Role RoleOf(string key) => pull.Find(key)?.Role ?? Role.Melee;

    private List<Fighter> Living(double at, Role role) => pull.Alive(at).Where(p => p.Role == role).ToList();

    private static string Clock(double at) => $"{(int)at / 60}:{(int)at % 60:00}";

    private static bool IsVulnerability(string name) =>
        name.Contains("Vulnerability Up", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Resistance Down", StringComparison.OrdinalIgnoreCase);

    private Verdict Run()
    {
        var partyKiller = waves.LastOrDefault(w => w.KillsParty(pull.Alive(w.At).Count));
        var killerIncident = partyKiller != null ? JudgePartyKiller(partyKiller) : null;
        FindCalledOff();
        if (killerIncident == null && allAtOnce >= 0)
        {
            var by = pull.Actions.LastOrDefault(a => a.At <= allAtOnce && a.At > allAtOnce - 8 && a.Name.Length > 0 && !IsAdd(a));
            killerIncident = new Incident
            {
                At = allAtOnce, Cause = Cause.FailedMechanic, Attack = by?.Id ?? 0,
                Text = $"everyone died at once{(by != null ? $" after {by.Name}" : "")}: a mechanic before it failed",
            }.Give("", 0.4);
            var fading = pull.Deaths.Where(d => Math.Abs(d.At - allAtOnce) <= 0.4).ToList();
            var sick = fading.Select(d => Ended(d).FirstOrDefault(e => e.Cleansable)).Where(e => e != null).ToList();
            if (sick.Count >= Math.Max(2, fading.Count * 0.4))
            {
                killerIncident = NotCleansed(sick[0]!.Name, allAtOnce, $"{sick[0]!.Name} ran out on {sick.Count} people; it was not cleansed (Esuna)");
            }
            else if (TookTwo(allAtOnce) is { } two)
            {
                killerIncident = two;
            }
            else if (by != null && Meaning(waveOf[by], by.Name, true) is { } means)
            {
                killerIncident = means;
            }
            else if (Dragged(allAtOnce) is { } drag)
            {
                killerIncident.Blame.Clear();
                killerIncident.Attack = drag.Wave.Id;
                killerIncident.Text = $"{drag.Wave.Name}, tied to {Name(drag.Who)}, went off on {drag.Hit} people at once";
                killerIncident.Give(drag.Who, 0.8).Give("", 0.2);
            }

            foreach (var death in pull.Deaths.Where(d => Math.Abs(d.At - allAtOnce) <= 0.4))
            {
                byDeath[death] = killerIncident;
                onPurpose.Remove(death);
            }
        }


        foreach (var death in pull.Deaths.OrderBy(d => d.At))
        {
            if (killerIncident != null && partyKiller != null && death.At >= partyKiller.At - 0.3 && partyKiller.People.ContainsKey(death.Who))
            {
                byDeath[death] = killerIncident;
                continue;
            }

            if (byDeath.ContainsKey(death))
                continue;
            if (onPurpose.Contains(death))
            {
                byDeath[death] = new Incident { At = death.At, Cause = Cause.CalledOff };
                continue;
            }

            if (touching.TryGetValue(death, out var both))
            {
                byDeath[death] = both;
                continue;
            }

            var last = KillingHit(death);
            var incident = Misplaced(last?.Action.At ?? death.At, last?.Action.Id ?? 0) ?? JudgeDeath(death);
            // One bad hit that killed three people is one mistake, not three.
            if (incident.IsDeath)
            {
                byDeath[death] = incident;
                if (!incidents.Contains(incident))
                    incidents.Add(incident);
                continue;
            }

            incident.IsDeath = true;
            // What failed may lie a little before the first death from it.
            if (incident.At > 0 && incident.At < death.At - 0.7)
                incident.Big = true;
            else
                incident.At = death.At;
            incident.Victim = death.Who;
            byDeath[death] = incident;
            incidents.Add(incident);
        }

        if (killerIncident != null)
            incidents.Add(killerIncident);
        FindMistakes();
        foreach (var later in incidents.Where(i => i is { Because: not null, From: null }))
        {
            if (byDeath.GetValueOrDefault(later.Because!) is { } because && because != later)
                later.From = because;
            else
                later.Give(later.Because!.Who, later.FromShare);
        }

        incidents.Sort((a, b) => a.At.CompareTo(b.At));
        Weigh(killerIncident);
        return Conclude();
    }

    /// <summary>Three or more people dying one after the other without a hit is a group running into the wall to start over.</summary>
    private void FindCalledOff()
    {
        var unhit = pull.Deaths.Where(d => KillingHit(d) == null && !d.Debuffs.Any(e => e.Seconds is > 0 and <= 1.5 && !NotKillers.Contains(e.Name)))
            .OrderBy(d => d.At).ToList();
        // Two at the very same moment, with everyone else fine until then, is something else (see JudgeUnseen).
        if (unhit.Count >= 2 && unhit[1].At - unhit[0].At <= 0.15 && (unhit.Count == 2 || unhit[2].At - unhit[0].At > 0.6))
            unhit.RemoveRange(0, 2);
        foreach (var death in unhit)
        {
            var together = unhit.Where(d => Math.Abs(d.At - death.At) <= 6).ToList();
            if (together.Count < Math.Max(3, pull.Alive(together.Min(t => t.At) - 0.1).Count * 0.5) || together.Max(d => d.At) - together.Min(d => d.At) <= 0.6)
                continue;
            // Attacks killed as many others in that time: that is a wipe, not a decision.
            var all = pull.Deaths.Count(d => d.At >= together.Min(t => t.At) - 0.1 && d.At <= together.Max(t => t.At) + 0.1);
            if (together.Count < all * 0.7)
                continue;
            // The first of them, a moment before the others: that is what the others gave up over.
            var order = together.OrderBy(d => d.At).ToList();
            var gap = Enumerable.Range(1, Math.Min(2, order.Count - 1)).FirstOrDefault(i => order[i].At - order[i - 1].At >= 1.6);
            onPurpose.UnionWith(order.Skip(gap));
        }

        // All at the very same moment is the fight's doing.
        foreach (var death in pull.Deaths)
        {
            var same = pull.Deaths.Where(d => Math.Abs(d.At - death.At) <= 0.35).ToList();
            if (allAtOnce < 0 && same.Count >= Math.Max(3, pull.Alive(death.At - 0.5).Count * 0.75) && same.Count(d => KillingHit(d) == null) >= same.Count * 0.6)
                allAtOnce = same.Min(d => d.At);
        }
    }

    // ---- one death ---------------------------------------------------------------------------------------------

    private (EnemyAction Action, TargetSeen Target)? KillingHit(DeathSeen death)
    {
        (EnemyAction, TargetSeen)? lethal = null, damaging = null;
        foreach (var action in pull.Actions)
        {
            if (action.At < death.At - HitWindow || action.At > death.At + 0.3)
                continue;
            foreach (var target in action.Targets)
            {
                if (target.Who != death.Who || target.Damage <= 0)
                    continue;
                damaging = (action, target);
                if (target.Damage >= target.Hp)
                    lethal = (action, target);
            }
        }

        // Several that landed together: the biggest of them.
        if (lethal == null && damaging is { } final)
        {
            var together = pull.Actions.Where(a => a.At > final.Item1.At - 1.2 && a.At <= final.Item1.At + 0.01)
                .SelectMany(a => a.Targets.Where(t => t.Who == death.Who && t.Damage > 0).Select(t => (Action: a, Target: t))).ToList();
            if (together.Count > 1 && together.Sum(t => t.Target.Damage) >= together.Max(t => t.Target.Hp) * 0.95)
                return together.MaxBy(t => t.Target.Damage);
        }

        // A hit that did not empty them, long before they fell, is not what killed them.
        if (lethal == null && damaging is { } last && death.At - last.Item1.At > 1.8 && last.Item2.Damage < death.Hp)
            return null;
        // They were nowhere near empty after it.
        if (lethal == null && damaging is { } small && small.Item2.Damage < death.Hp * 0.5 && death.Hp > death.MaxHp * 0.4)
            return null;
        // Something ran out on them just now, and the hit was a while ago.
        if ((lethal ?? damaging) is { } old && death.At - old.Item1.At > 1.5 && Ended(death).Count > 0)
            return null;
        return lethal ?? damaging;
    }

    private static List<EffectSeen> Ended(DeathSeen death) =>
        death.Debuffs.Where(e => e.Seconds is > 0 and <= 1.2 && !NotKillers.Contains(e.Name) && !IsVulnerability(e.Name)).ToList();

    private Incident JudgeDeath(DeathSeen death)
    {
        var who = death.Who;
        var me = Name(who);
        if (KillingHit(death) is not { } hit)
            return JudgeUnseen(death);

        var (action, target) = hit;
        var wave = waveOf[action];
        var at = action.At;
        var attack = action.Name.Length > 0 ? action.Name : target.Damage > target.MaxHp ? "an unnamed hit" : "an auto-attack";
        var alive = pull.Alive(at);
        var facts = known.Facts(pull.Territory, action.Id);
        var kind = action.Name.Length > 0 ? known.KindOf(pull.Territory, action.Id) : "";
        var isTank = RoleOf(who) == Role.Tank;
        var struck = action.Targets.Count(t => t.Damage >= 0);
        var reach = wave.People.Count;
        var hpShare = target.MaxHp > 0 ? (double)target.Hp / target.MaxHp : 1;
        var wide = reach >= Math.Max(3, alive.Count * 0.6);
        Incident Is(Cause cause, string text) => new() { Cause = cause, Text = text, Attack = action.Id };

        // Most of the party in it: more likely part of the fight than a slip by each of them, unless the lists are sure.
        if (wide && kind is "avoid" or "maybe" or "gaze" && known.ListedAs(pull.Territory, action.Id).Length == 0)
            kind = "";

        if (action.Name.Length == 0 && isTank && Enraged(action, wave) is { } stronger)
            return stronger;

        // Auto-attacks belong on tanks.
        if (action.Name.Length == 0 && !isTank)
        {
            var tanks = Living(at, Role.Tank);
            if (tanks.Count == 0 && LastDeath(at, Role.Tank) is { } tankDeath)
                return Back(Is(Cause.KnockOn, $"{me} was hit by auto-attacks because no tank was left"), tankDeath, 0.9).Give(who, 0.1);
            if (tanks.Count > 0 && target.Damage > target.MaxHp * 0.35)
                return Is(Cause.LostAggro, $"{action.Source} was hitting {me} instead of a tank").Give(tanks, 0.6).Give(who, 0.25).Give("", 0.15);
        }

        if (kind == "avoid" && action.Tethered.Length > 0 && action.Tethered != who && action.Targets.Any(t => t.Who == action.Tethered && t.Damage >= 0))
            return Is(Cause.AvoidableHit, $"{me} was caught by {attack}, which was on {Name(action.Tethered)}").Give(action.Tethered, 0.6).Give(who, 0.35).Give("", 0.05);
        if (kind == "avoid")
            return Is(Cause.AvoidableHit, $"{me} was hit by {attack}, which should be avoided").Give(who, 0.95).Give("", 0.05);
        if (kind == "gaze")
            return Is(Cause.AvoidableHit, $"{me} did not look away from {attack}").Give(who, 0.9).Give("", 0.1);
        if (kind == "maybe")
            return Is(Cause.AvoidableHit, $"{me} was hit by {attack}, which looks avoidable").Give(who, 0.8).Give("", 0.2);

        // Only happens when something before it was not done.
        var duty = known.Duty(pull.Territory, action.Id);
        if (duty is { Means.Length: > 0 } && (struck >= Math.Max(3, alive.Count * 0.6) || duty.Carrier.Length > 0 || (facts is not { Clean: >= 2 } && !duty.Blame.ContainsKey("hit"))) && WentWrong(wave, duty))
            return Same(wave, wave.Actions[0], () => Meaning(wave, attack)!);
        if (kind == "fail" && struck >= Math.Max(3, alive.Count * 0.6))
            return Same(wave, wave.Actions[0], () => NotDone(wave, attack, Is));

        // A tank's, but somebody else had it: then the blame is not with the ones it hit.
        if (shared.TryGetValue(wave.Actions[0], out var told) && told.Cause is Cause.TankSwap or Cause.LostAggro)
            return told!;
        if (action.Name.Length > 0 && !isTank && action.Tethered.Length == 0 && (duty?.For == "tank" || kind == "tank" || facts is { TankShare: >= 0.85, Hits: >= 12 })
            && HadIt(wave) is { Length: > 0 } tanking && pull.Where(who, at) is { } mine && action.From is { } boss && mine.To(boss) < 12)
            return struck >= 4
                ? Same(wave, action, () => Is(Cause.AvoidableHit, $"{attack} hit {struck} people; {Name(tanking)} had {action.Source}").Give(tanking, 0.6).Give(action.Targets.Where(t => t.Damage >= 0 && t.Who != tanking).Select(t => pull.Find(t.Who)).OfType<Fighter>(), 0.3).Give("", 0.1))
                : Is(Cause.AvoidableHit, $"{me} stood in {attack}, which was for {Name(tanking)}").Give(who, 0.75).Give(tanking, 0.15).Give("", 0.1);
        if (action.Name.Length > 0 && TankMissed(wave, attack, facts, Is) is { } missed)
            return shared[wave.Actions[0]] = missed;

        // For a number nobody has: whoever would have had it was dead when the numbers were given out.
        if (duty is { Marked.Count: > 0 } && ByMark(wave) is { Count: 0 }
            && pull.Deaths.Where(d => d.At < at && d.At > at - 60 && d.Who != who && pull.IsDead(d.Who, d.At + 0.5)).OrderBy(d => d.At).ToList() is { Count: > 0 } before
            && before.LastOrDefault(d => pull.Markers.Any(m => m.At > d.At && m.At < at) && !pull.Markers.Any(m => m.Who == d.Who && m.At > d.At - 1 && m.At < at)) is { } unmarked)
            return Same(wave, action, () => Back(Is(Cause.KnockOn, $"{attack} went into the group because nobody had that number: {Name(unmarked.Who)} was dead when they were given out"), unmarked, 0.9).Give("", 0.1));

        // They only died to it because an earlier hit that was not theirs had weakened them.
        if (target.Damage > target.MaxHp && Chain(target, attack, me, at, Is) is { } weakened)
            return weakened;

        // For one person, but it caught several, or one person took several of them.
        var singles = kind == "single" || duty is { Marked.Count: > 0, Share: 0 } || (facts is { UsualPerHit: 1 } && facts.PerHit[1] >= facts.PerHit.Sum() * 0.8 && facts.Clean >= 4);
        if (singles && struck > 1)
            return Same(wave, action, () => BySides(ByRing(ByPlace(ByHabit(Overlap(action, target, wave, me, attack, Is), wave), wave), wave), wave));
        if (wave.People.GetValueOrDefault(who) > 1 && struck < 3 && (facts == null || facts.Twice <= facts.Clean * 0.2))
            return Same(wave, action, () => BySides(ByRing(ByPlace(ByHabit(Overlap(action, target, wave, me, attack, Is), wave), wave), wave), wave));

        // To be shared by more people than it was.
        var needed = duty is { Share: > 0 } && pull.Party.Count >= (Plan?.Party ?? 8) && kind != "tank" && duty.For != "tank" ? duty.Share : facts is { UsualPerHit: >= 3 } ? facts.UsualPerHit
            : facts is { UsualPerHit: 2 } && kind == "tower" ? 2
            : kind == "stack" ? Math.Max(2, Math.Min(known.SharedBy(action.Id), pull.Party.Count))
            : kind == "tankshare" ? 2 : 0;
        if (needed == 0 && struck is (2 or 3) && target.MaxHp > 0 && target.Damage > target.MaxHp * 20)
            needed = struck + 1;
        if (needed > 0 && struck < needed && (!wide || duty is { Share: > 0 } || (needed >= 4 && alive.Count == pull.Party.Count && wave.Actions.Count == 1)))
            return Same(wave, action, () => BySides(Short(action, wave, needed, struck, attack, at, Is), wave));

        // Meant for a tank, but it hit someone else.
        if (!isTank && !wide && (facts is { TankShare: >= 0.8, Hits: >= 5 } || kind == "tank"))
        {
            if (action.Targets.Any(t => t.Damage >= 0 && RoleOf(t.Who) == Role.Tank))
                return Is(Cause.AvoidableHit, $"{me} stood in {attack}, a tank's hit").Give(who, 0.8).Give("", 0.2);
            if (Living(at, Role.Tank).Count < 2 && LastDeath(at, Role.Tank) is { } tankDeath)
                return Back(Is(Cause.KnockOn, $"{me} took {attack}, a tank's hit, because a tank was down"), tankDeath, 0.8).Give(who, 0.2);
            return Is(Cause.LostAggro, $"{me} took {attack}, which normally hits a tank").Give(Living(at, Role.Tank), 0.45).Give(who, 0.5).Give("", 0.05);
        }

        // Two tank hits at once count before anything they left on the tank.
        if (isTank && !wide && action.Name.Length > 0 && waves.Any(w => w.Id != wave.Id && w.Name.Length > 0 && Math.Abs(w.At - wave.At) < 1.3 && w.People.Count <= 2 && w.People.ContainsKey(who))
            && !target.Mitigation.Any(e => Jobs.IsInvulnerability(e.Name)) && duty is not { For: not "tank" })
            return Buster(action, target, wave, attack, me, hpShare, at, Is);

        // Still carrying "takes more damage" that made the hit bigger than it was for others.
        var carried = target.Damage > target.MaxHp * 0.5 ? target.Debuffs.FirstOrDefault(e => IsVulnerability(e.Name) && MadeItWorse(wave, target, e, facts)) : null;
        if (carried != null && Chain(target, attack, me, at, Is) is { } chain)
            return chain;

        if (carried != null)
        {
            var from = GaveEffect(who, carried.Id, at);
            var text = $"{me} took {attack} while still carrying {carried.Name}" + (from.Length > 0 ? $" from {from}" : "");
            var other = isTank && !wide ? Living(at, Role.Tank).FirstOrDefault(p => p.Key != who) : null;
            // Baited in rounds, one hit each: somebody had two because somebody else had none.
            if (other == null && wave.Actions.Count(a => a.Targets.Count(t => t.Damage >= 0) == 1) >= 3
                && waves.LastOrDefault(w => w.Name == wave.Name && w.At < wave.At - 1 && w.At > wave.At - 20 && w.People.ContainsKey(who)) is { } round
                && alive.Where(p => !wave.People.ContainsKey(p.Key) && !round.People.ContainsKey(p.Key) && !pull.IsDead(p.Key, round.At)).ToList() is { Count: 1 or 2 } skipped)
                return Is(Cause.FailedMechanic, $"{text}; {Names(skipped.Select(p => p.Key))} took neither round").Give(skipped, 0.6).Give(who, 0.25).Give("", 0.15);
            return other != null
                ? Is(Cause.TankSwap, text).Give(other.Key, 0.45).Give(who, 0.45).Give("", 0.1)
                : Is(Cause.CarriedDebuff, text).Give(who, 0.8).Give("", 0.2);
        }

        if (wide && IsAdd(action) && action.Name.Length > 0
            && (facts is not { Clean: >= 3, Damage.Count: >= 3 } || 100.0 * target.Damage / Math.Max(1, target.MaxHp) > facts.Damage.OrderBy(d => d).ElementAt(facts.Damage.Count / 2) * 1.6))
            return shared.TryGetValue(wave.Actions[0], out var add) ? add : shared[wave.Actions[0]] = FromAdd(wave, Is(Cause.AddLeftAlive, ""), attack);

        // Where the strategies know the attack and it is not a tank's, a tank in it is like anyone else.
        if (isTank && !wide && duty is not { For: not "tank" })
            return Buster(action, target, wave, attack, me, hpShare, at, Is);
        if (wide || kind is "raid" or "near")
            return RaidWide(death, action, target, wave, facts, attack, me, hpShare, at, Is);

        if (kind == "tower" && target.Damage >= target.MaxHp * 0.95)
            return Is(Cause.FailedMechanic, $"{me} died taking {attack}, a tower (too few in it, or the wrong person)").Give(who, 0.4).Give("", 0.6);

        // A hit on a few people that is in no list and has no history.
        if (target.MaxHp > 0 && target.Damage >= target.MaxHp * 0.95)
        {
            if (struck is 2 or 3 && action.Targets.Count(t => t.Damage >= t.MaxHp * 0.95 && t.MaxHp > 0) > 1)
            {
                // One mistake for both: more likely whoever had it on them.
                var on = action.Tethered.Length > 0 ? action.Tethered : action.Aimed;
                var both = action.Targets.Where(t => t.Damage >= 0).Select(t => t.Who).Distinct().ToList();
                return Same(wave, action, () => BySides(ByPair(ByPlace(Is(Cause.FailedMechanic, $"{Names(both)} were hit by {attack} for more than a full HP bar{(both.Contains(on) ? $"; it was on {Name(on)}" : "")}")
                    .Give(both.Contains(on) ? on : "", 0.25).Give(both.Select(k => pull.Find(k)!), 0.5).Give("", 0.25), wave), wave), wave));
            }

            if (struck > 1 && Plan?.Sides.Any(x => x.Attacks.Contains(action.Id.ToString("X"))) == true)
                return Same(wave, action, () => BySides(Is(Cause.FailedMechanic, $"{attack} hit {struck} people for more than a full HP bar").Give(action.Targets.Where(t => t.Damage >= 0).Select(t => pull.Find(t.Who)).OfType<Fighter>(), 0.6).Give("", 0.4), wave));
            return ByPlace(Is(Cause.FailedMechanic, $"{me} was hit by {attack} for more than a full HP bar").Give(who, 0.75).Give("", 0.25), wave, struck == 1 ? 0 : 0.5);
        }

        // Would not have died to it at full HP, or with what is normally up.
        if (hpShare < 0.92 && MissedMitigation(wave, target, attack, me, Is) is { } unpressed)
        {
            // Not healed up either: half of it is that.
            if (hpShare < 0.85)
            {
                foreach (var k in unpressed.Blame.Keys.ToList())
                    unpressed.Blame[k] *= 0.5;
                Healers(unpressed, at, 0.5, who);
            }

            return ByPlace(unpressed, wave, 0.3);
        }

        if (hpShare < 0.8 && target.Damage < target.MaxHp * 0.95 && struck >= 2)
            return ByPlace(Healers(Is(Cause.LowHp, $"{me} was at {hpShare:P0} HP when {attack} hit"), at, 0.55, who).Give(who, 0.25).Give("", 0.2), wave, 0.3);
        if (hpShare < 0.6)
            return Healers(Is(Cause.LowHp, $"{me} was at {hpShare:P0} HP when {attack} hit"), at, 0.5).Give(who, 0.35).Give("", 0.15);
        return ByPlace(Healers(Is(Cause.FailedMechanic, $"{me} was killed by {attack}"), at, 0.2).Give(who, 0.6).Give("", 0.2), wave);
    }

    /// <summary>Did this effect make the hit bigger? Compared with people in the same attack who did not have it, or with earlier pulls.</summary>
    private bool MadeItWorse(Wave wave, TargetSeen target, EffectSeen effect, AttackFacts? facts)
    {
        var tank = RoleOf(target.Who) == Role.Tank;
        var without = wave.Hits.Where(t => t.Who != target.Who && t.Damage > 0 && t.Debuffs.All(e => e.Id != effect.Id)
            && (RoleOf(t.Who) == Role.Tank) == tank).Select(t => t.Damage).OrderBy(d => d).ToList();
        if (without.Count > 0)
            return target.Damage > without[without.Count / 2] * 1.7;
        if (facts is { Damage.Count: >= 4 })
            return 100.0 * target.Damage / target.MaxHp > facts.Damage.OrderBy(d => d).ElementAt(facts.Damage.Count / 2) * 1.7;
        return target.Damage > target.MaxHp;
    }

    /// <summary>Small next to the bosses acting around that time, and not an invisible helper that shares a boss's name.</summary>
    private bool IsAdd(EnemyAction action)
    {
        if (action.SourceMaxHp <= 1000)
            return false;
        var around = pull.Actions.Where(a => Math.Abs(a.At - action.At) <= 30).ToList();
        if (around.All(a => a.SourceMaxHp <= action.SourceMaxHp))
            around = pull.Actions;
        var big = around.Max(a => a.SourceMaxHp) * 0.2;
        return action.SourceMaxHp < big && !around.Any(a => a.SourceMaxHp >= big && a.Source == action.Source);
    }

    /// <summary>An add went off: whoever killed it, or whoever it was tied to or aimed at.</summary>
    private Incident FromAdd(Wave wave, Incident incident, string name)
    {
        // Several can go off together; the one that hit hardest is the one that went wrong.
        var action = wave.Actions.MaxBy(a => a.Targets.Select(t => t.MaxHp > 0 ? (double)t.Damage / t.MaxHp : 0).DefaultIfEmpty(0).Max())!;
        var held = action.Tethered.Length > 0 ? action.Tethered : pull.Find(action.SourceHitBy) != null ? action.SourceHitBy : pull.Find(action.Aimed) != null ? action.Aimed : "";
        // It had no HP left when it went off: whoever hit it last killed it.
        if (action.SourceHpPercent is >= 0 and < 0.5 && action.SourceHitBy.Length > 0 && pull.Find(action.SourceHitBy) != null)
        {
            incident.Cause = Cause.AddDied;
            incident.Text = $"{action.Source} was killed (last hit: {Name(action.SourceHitBy)}) and set off {name}";
            incident.Give(action.SourceHitBy, 0.7);
            if (held.Length > 0)
                incident.Give(held, 0.2);
            return incident.Give("", 0.1);
        }

        var down = pull.Downs.LastOrDefault(d => wave.Actions.Any(a => a.SourceId == d.Id) && d.At <= wave.At + 0.5 && d.At >= wave.At - 6);
        if (down is { By.Length: > 0 })
        {
            incident.Cause = Cause.AddDied;
            incident.Text = $"{down.Name} died (last hit: {Name(down.By)}) and set off {name}";
            incident.Give(down.By, 0.7);
            if (held.Length > 0)
                incident.Give(held, 0.2);
            return incident.Give("", 0.1);
        }

        incident.Cause = Cause.AddLeftAlive;
        incident.Text = $"{action.Source} was not dealt with and set off {name}" + (held.Length > 0 ? $" ({Name(held)} had it)" : "");
        if (held.Length > 0)
            incident.Give(held, held != action.Aimed || action.Tethered.Length > 0 ? 0.75 : 0.55);
        return incident.Give("", held.Length > 0 && (held != action.Aimed || action.Tethered.Length > 0) ? 0.25 : 0.45);
    }

    /// <summary>Nothing hit them: an effect ran out, a fall, a wall, or damage over time.</summary>
    private Incident JudgeUnseen(DeathSeen death)
    {
        var who = death.Who;
        var me = Name(who);
        var at = death.At;
        var ending = death.Debuffs.Where(e => e.Seconds is > 0 and <= 3 && !NotKillers.Contains(e.Name) && !IsVulnerability(e.Name)).ToList();
        if (ending.FirstOrDefault(e => e.Cleansable) is { } cleanse)
            return NotCleansed(cleanse.Name, at, $"{cleanse.Name} ran out on {me}; it was not cleansed (Esuna)", RoleOf(who) == Role.Healer ? who : "");

        if (death.Fell > 3)
            return new Incident { Cause = Cause.FellOrWall, Text = $"{me} fell off the arena" }.Give(who, 0.95).Give("", 0.05);

        if (ending.Count > 0)
            return new Incident { Cause = Cause.DebuffRanOut, Text = $"{ending[0].Name} ran out on {me}" }.Give(who, 0.65).Give("", 0.35);

        var ticking = death.Debuffs.FirstOrDefault(e => OverTime.Any(o => e.Name.Contains(o, StringComparison.OrdinalIgnoreCase)));
        if (ticking != null && death.MaxHp > 0 && death.Hp < death.MaxHp * 0.5)
            return Healers(new Incident { Cause = Cause.LowHp, Text = $"{ticking.Name} finished {me} off" }, at, 0.45).Give(who, 0.4).Give("", 0.15);

        if (TookTwo(at) is { } doubled)
            return waves.FirstOrDefault(w => w.At == doubled.At && w.Id == doubled.Attack) is { } blast ? Same(blast, blast.Actions[0], () => doubled) : doubled;

        // Two people falling at the same moment without a hit touched each other with something that must not meet.
        var other = pull.Deaths.Where(d => d != death && !onPurpose.Contains(d) && Math.Abs(d.At - at) <= 0.25 && KillingHit(d) == null).ToList();
        if (other.Count == 1)
        {
            var into = pull.Tracks.Count > 0 ? WalkedInto(who, other[0].Who, Math.Min(at, other[0].At) - 0.3) : 0.5;
            var moved = into > 0.6 ? who : into < 0.4 ? other[0].Who : "";
            if (pull.Tracks.Count == 0)
                moved = death.StoodStill + 0.7 < other[0].StoodStill ? who : other[0].StoodStill + 0.7 < death.StoodStill ? other[0].Who : "";
            var rule = Plan?.Touch.FirstOrDefault(t => new[] { death, other[0] }.All(d => d.Debuffs.Any(e => e.Name.StartsWith(t.Effect, StringComparison.OrdinalIgnoreCase))));
            if (rule != null && pull.Find(who) is { } one && pull.Find(other[0].Who) is { } two && Is(one, rule.Moves) != Is(two, rule.Moves))
            {
                // The one whose job it is to walk, unless they clearly stood still.
                var lean = Is(one, rule.Moves) ? 0.58 : 0.42;
                into = (into + lean) / 2;
                moved = into > 0.55 ? who : into < 0.45 ? other[0].Who : "";
            }

            var touch = new Incident
            {
                Cause = Cause.FailedMechanic, IsDeath = true, At = Math.Min(at, other[0].At), Victim = who,
                Text = $"{me} and {Name(other[0].Who)} died at the same moment without a hit (what they carried touched)" + (moved.Length > 0 ? $"; {Name(moved)} walked into the other" : ""),
            }.Give(who, moved.Length == 0 ? 0.45 : moved == who ? 0.65 : 0.25).Give(other[0].Who, moved.Length == 0 ? 0.45 : moved == who ? 0.25 : 0.65).Give("", 0.1);
            touching[other[0]] = touch;
            // Lined up by what they carry: whoever was not in their place.
            var line = waves.Where(w => w.Name.Length > 0 && Math.Abs(w.At - at) < 4).OrderBy(w => Math.Abs(w.At - at)).Take(4).FirstOrDefault(w => Places(w).Count > 0);
            return line != null ? ByPlace(touch, line, 0) : touch;
        }

        // Hit by something just before that did not kill: knocked away.
        var shove = pull.Actions.LastOrDefault(a => a.At >= at - HitWindow && a.At <= at && a.Name.Length > 0
            && a.Targets.Any(t => t.Who == who && (t.Damage <= 0 || a.At > at - 1.6)));
        return new Incident
        {
            Cause = Cause.FellOrWall,
            Attack = shove?.Id ?? 0,
            Text = shove != null
                ? $"{me} died right after {shove.Name} with HP left (knocked into the wall, or an instant kill)"
                : $"{me} died without a hit (the wall, a fall, or an instant kill)",
        }.Give(who, 0.7).Give("", 0.3);
    }

    /// <summary>A healer's to cleanse: the one who cleansed less carries more of it.</summary>
    private Incident NotCleansed(string effect, double at, string text, string selfWho = "")
    {
        var incident = new Incident { At = at, Cause = Cause.NotCleansed, Text = text };
        var healers = pull.Alive(at - 0.5).Where(p => p.Role == Role.Healer).ToList();
        if (healers.Count == 0)
            return incident.Give("", 0.75).Give(selfWho, 0.25);
        var done = healers.ToDictionary(h => h.Key, h => pull.Mitigation.Count(m => m.Who == h.Key && m.Action == "Esuna" && m.At > at - 16 && m.At <= at));
        var sum = done.Values.Sum(n => 1.0 / (1 + n));
        foreach (var (who, n) in done)
            incident.Give(who, 0.75 / (1 + n) / sum);
        if (done.Values.Distinct().Count() > 1)
            incident.Text += $"; {string.Join(", ", done.Select(d => $"{Name(d.Key)} cleansed {d.Value}"))}";
        return incident.Give(selfWho, 0.25);
    }

    /// <summary>The same people caught by the same attack is one mistake, however many hits or deaths came of it.</summary>
    private Incident Same(Wave wave, EnemyAction action, Func<Incident> judge)
    {
        var first = wave.Actions.First(a => a.Targets.Where(t => t.Damage >= 0).Select(t => t.Who).ToHashSet()
            .SetEquals(action.Targets.Where(t => t.Damage >= 0).Select(t => t.Who)));
        return shared.TryGetValue(first, out var incident) ? incident : shared[first] = judge();
    }

    private Incident Overlap(EnemyAction action, TargetSeen target, Wave wave, string me, string attack, Func<Cause, string, Incident> make)
    {
        // Whose hits reached the victim: their own, and the one that should not have.
        var who = target.Who;
        var owners = wave.Actions.Where(a => a.Targets.Any(t => t.Who == who)).Select(a => a.Aimed)
            .Where(k => k.Length > 0 && pull.Find(k) != null).Distinct().ToList();
        var others = owners.Where(k => k != who).ToList();
        if (others.Count == 0)
            others = action.Targets.Where(t => t.Who != who && t.Damage >= 0).Select(t => t.Who).Distinct().ToList();
        if (others.Count == 0)
            return make(Cause.MarkerOverlap, $"{me} was hit by {attack} more than once").Give(who, 0.75).Give("", 0.25);

        // The attack was meant for someone in particular: they aimed it into the others, or the others stood in it.
        if (MeantFor(wave) is { Count: 1 } meant && (meant[0].Key != who || others.Count > 0) && wave.Actions.Count == 1)
        {
            var owner = meant[0].Key;
            var hit = action.Targets.Where(t => t.Damage >= 0).Select(t => t.Who).Distinct().ToList();
            var caught = hit.Where(k => k != owner).ToList();
            // Two or more people in it at once: rather the one who aims it.
            var turns = known.Duty(pull.Territory, wave.Id) is not { } d || d.Turns;
            var aims = caught.Count > 1 ? 0.6 : turns ? 0.47 : 0.32;
            return make(Cause.MarkerOverlap, $"{attack}, meant for {Name(owner)}, hit {Names(caught)}").Give(owner, aims)
                .Give(caught.Select(k => pull.Find(k)!), 0.9 - aims).Give("", 0.1);
        }

        if (owners.Count == 1 && action.Targets.Count(t => t.Damage >= 0) >= 4)
        {
            var caught = action.Targets.Where(t => t.Damage >= 0 && t.Who != owners[0]).Select(t => t.Who).Distinct().ToList();
            var cleave = make(Cause.MarkerOverlap, $"{attack}, aimed at {Name(owners[0])}, hit {caught.Count + 1} people").Give(owners[0], 0.5).Give("", 0.25);
            foreach (var k in caught)
                cleave.Give(k, 0.25 / caught.Count);
            return cleave;
        }

        // Already had their hit from this set, and got caught by another.
        var again = target.Debuffs.Any(e => IsVulnerability(e.Name)) && target.Damage > target.MaxHp;
        // Of two, the one who walked into the other.
        var into = others.Count == 1 && !again ? WalkedInto(who, others[0], action.At) : 0.5;
        if (others.Count == 1 && !again && RawPlaces(wave) is { } raw && raw.TryGetValue(who, out var mine) && raw.TryGetValue(others[0], out var theirs) && Math.Abs(mine - theirs) > 0.7)
            into = Math.Clamp(into + ((mine - theirs) * 0.1), 0.15, 0.85);
        var incident = make(Cause.MarkerOverlap, $"{Names(others.Prepend(who))} were hit by the same {attack}, which is for one person")
            .Give(who, again ? 0.6 : 0.15 + (0.6 * into)).Give("", 0.1);
        foreach (var other in others)
            incident.Give(other, (again ? 0.3 : 0.15 + (0.6 * (1 - into))) / others.Count);
        return incident;
    }

    private Incident Short(EnemyAction action, Wave wave, int needed, int struck, string attack, double at, Func<Cause, string, Incident> make)
    {
        var without = known.Duty(pull.Territory, action.Id)?.Without ?? "";
        var spare = Surplus(wave, needed);
        var missing = pull.Alive(at).Where(p => (!wave.People.ContainsKey(p.Key) || spare.Contains(p.Key)) && (without.Length == 0 || !Is(p, without))).ToList();
        // Only for people with (or without) a mark: the others have something else to do.
        if (ByMark(wave) is { Count: > 0 } theirs && missing.Where(theirs.Contains).ToList() is { Count: > 0 } those)
            missing = those;
        var down = pull.Party.Count - pull.Alive(at).Count;
        var text = $"{attack} was shared by {struck}, too few";
        if (down >= needed - struck && down > 0 && LastDeath(at, null) is { } dead)
            return Back(make(Cause.KnockOn, text + " because people were already down"), dead, 0.9).Give("", 0.1);
        if (missing.Count == 0)
            return make(Cause.StackShort, text).Give(action.Targets.Select(t => pull.Find(t.Who)).OfType<Fighter>(), 0.4).Give("", 0.6);
        var shares = MissingFrom(wave, action, missing);
        var first = shares.OrderByDescending(x => x.Value).ToList();
        // Clear who it was: everyone else had something else to do.
        var clear = missing.Count == 1 || pull.Tracks.Count > 0;
        if (!clear && missing.Count > 4)
            return make(Cause.StackShort, text).Give(action.Targets.Select(t => pull.Find(t.Who)).OfType<Fighter>(), 0.4).Give("", 0.6);
        var incident = make(Cause.StackShort, pull.Tracks.Count > 0 && missing.Count > 1
            ? $"{text}; {Name(first[0].Key)} was the most likely one missing"
            : $"{text}; not in it: {Names(missing.Select(p => p.Key))}");
        // Those it was short of stood together somewhere else: then the one it was on was in the wrong place.
        if (spare.Count == 0 && pull.Find(action.Aimed) is { } owner && pull.Where(owner.Key, at) is { } there)
        {
            // Not the ones doing another one of these.
            var away = missing.Select(p => pull.Where(p.Key, at)).OfType<Spot>().Where(s => s.To(there) > 6 && !wave.Actions.Any(a => a != action && a.From is { } o && o.To(s) < 7)).ToList();
            var knot = away.Select(s => away.Count(o => o.To(s) < 7)).DefaultIfEmpty(0).Max();
            if (knot >= Math.Max(2, needed - 1) && !missing.Any(p => pull.Where(p.Key, at) is { } s && s.To(there) <= 6))
            {
                incident.Text = $"{text}; {knot} people stood together elsewhere, {owner.Short} had it in the wrong place";
                incident.Give(owner.Key, 0.6);
                foreach (var (k, v) in first)
                    incident.Give(k, 0.25 * v);
                return incident.Give("", 0.15);
            }
        }

        foreach (var (k, v) in first)
            incident.Give(k, 0.68 * v);
        // Or whoever had it stood where nobody could reach them.
        if (pull.Find(action.Aimed) != null)
            incident.Give(action.Aimed, 0.08);
        return ByPlace(incident.Give("", 0.24), wave, 0);
    }

    private Incident Buster(EnemyAction action, TargetSeen target, Wave wave, string attack, string me, double hpShare, double at, Func<Cause, string, Incident> make)
    {
        var own = target.Mitigation.Where(e => !Jobs.IsPartyMitigation(e.Name)).ToList();
        var survivable = target.MaxHp > 0 && target.Damage < target.MaxHp;
        // Two tank hits at once, alone, without an invulnerability.
        var also = waves.Where(w => w.Id != wave.Id && w.Name.Length > 0 && Math.Abs(w.At - wave.At) < 1.3 && w.People.Count <= 2 && w.People.ContainsKey(target.Who))
            .SelectMany(w => w.Hits.Where(t => t.Who == target.Who)).Sum(t => t.Damage);
        if (also > target.MaxHp * 0.25 && action.Name.Length > 0 && !target.Mitigation.Any(e => Jobs.IsInvulnerability(e.Name)))
            return Healers(make(Cause.TankBuster, $"{me} took {attack} and another tank hit at once without an invulnerability"), at, 0.12, target.Who).Give(target.Who, 0.8).Give("", 0.08);
        // Taken with an invulnerability in your own good pulls or in the plan, and there was none.
        if (!target.Mitigation.Any(e => Jobs.IsInvulnerability(e.Name)) && WantsInvulnerability(wave, target.Who))
            return make(Cause.TankBuster, $"{me} took {attack} without an invulnerability, which is usually used there").Give(target.Who, 0.8).Give("", 0.2);
        if (hpShare < 0.7 && survivable)
        {
            var pressed = pull.Mitigation.Any(m => (m.Who == target.Who && m.On.Length == 0 || m.On == target.Who) && m.At > at - 12 && m.At <= at && !Jobs.IsPartyMitigation(m.Action) && m.Action != "Esuna");
            return Healers(make(Cause.LowHp, $"{me} (tank) was at {hpShare:P0} HP when {attack} hit{(pressed ? "" : ", with nothing pressed")}"), at, pressed ? 0.66 : 0.58, target.Who)
                .Give(target.Who, pressed ? 0.24 : 0.34).Give("", pressed ? 0.1 : 0.08);
        }

        if (own.Count == 0)
            return Healers(make(Cause.TankBuster, $"{me} took {attack} with no mitigation of their own"), at, 0.15, target.Who).Give(target.Who, 0.75).Give("", 0.1);
        return Healers(make(Cause.TankBuster, $"{me} died to {attack} through {string.Join(", ", own.Take(3).Select(e => e.Name))}"), at, 0.35, target.Who)
            .Give(target.Who, 0.45).Give("", 0.2);
    }

    private Incident RaidWide(DeathSeen death, EnemyAction action, TargetSeen target, Wave wave, AttackFacts? facts, string attack,
        string me, double hpShare, double at, Func<Cause, string, Incident> make)
    {
        var who = target.Who;

        // Much more than the others took: too close, or in the wrong spot.
        var rest = wave.Hits.Where(t => t.Who != who && t.MaxHp > 0 && (RoleOf(t.Who) == Role.Tank) == (RoleOf(who) == Role.Tank))
            .Select(t => t.Damage).OrderBy(d => d).ToList();
        if (rest.Count >= 2 && target.Damage > rest[rest.Count / 2] * 1.7)
            return make(Cause.FailedMechanic, $"{me} took far more from {attack} than the others (too close, or in the wrong spot)").Give(who, 0.8).Give("", 0.2);

        // Someone fell a moment ago and is still down: what hits everybody next kills because of that.
        var justNow = pull.Deaths.Where(d => d.Who != who && d.At < at + 0.1 && d.At > at - 8 && pull.IsDead(d.Who, at + 0.2)).OrderBy(d => d.At).FirstOrDefault();
        if (justNow != null && byDeath.GetValueOrDefault(justNow) is { } first && !onPurpose.Contains(justNow) && !wave.People.ContainsKey(justNow.Who))
        {
            var after = Back(make(Cause.KnockOn, $"{me} died to {attack} right after {Name(justNow.Who)} went down"), justNow, 0.7);
            return hpShare < 0.8 ? Healers(after, at, 0.15).Give("", 0.15) : after.Give("", 0.3);
        }

        if (hpShare < 0.8 && target.Damage < target.MaxHp * 0.97)
        {
            var text = $"{me} was at {hpShare:P0} HP when {attack} hit everyone";
            if (Living(at, Role.Healer).Count < 2 && LastDeath(at, Role.Healer) is { } healer && healer.Who != who)
                return Healers(Back(make(Cause.KnockOn, text + ", with a healer already down"), healer, 0.7), at, 0.2).Give("", 0.1);
            return Healers(make(Cause.LowHp, text), at, 0.75, who).Give(who, 0.1).Give("", 0.15);
        }

        // Weak from an earlier death: that one is the reason.
        if (target.Debuffs.Any(e => e.Name is "Weakness" or "Brink of Death") && pull.Deaths.LastOrDefault(d => d.Who == who && d.At < at - 3) is { } before)
            return Back(make(Cause.KnockOn, $"{me} died to {attack} while weakened from dying at {Clock(before.At)}"), before, 0.7).Give("", 0.3);

        // Mitigation that was due, from your own pulls or the published plan.
        if (MissedMitigation(wave, target, attack, me, make) is { } unpressed)
            return unpressed;

        // Mitigation that is normally up for this attack.
        if (facts is { Clean: >= 3 })
        {
            var up = wave.PartyMitigation();
            var missing = facts.Mitigation.Where(m => m.Value >= facts.Clean * 0.6 && !up.Contains(m.Key)).Select(m => m.Key).ToList();
            var owners = Owners(missing, at);
            if (owners.Count > 0)
                return Assign(make(Cause.LowMitigation, $"{attack} hit without {string.Join(" and ", missing.Take(3))}, which is normally up"), owners, 0.8).Give("", 0.2);
        }

        var ready = Ready(at, wave.PartyMitigation());
        if (ready.Count > 0 && wave.PartyMitigation().Count <= 2)
            return Assign(make(Cause.LowMitigation, $"{attack} hit with little mitigation; ready and not used: {string.Join(", ", ready.Take(3).Select(r => r.Action))}"), ready, 0.55)
                .Give("", 0.45);
        return Healers(make(Cause.LowMitigation, $"{me} did not survive {attack}"), at, 0.4).Give("", 0.6);
    }

    /// <summary>People who have these party mitigations.</summary>
    private List<(string Who, string Action)> Owners(List<string> actions, double at)
    {
        var alive = pull.Alive(at);
        return (from m in Jobs.PartyMitigation
                where actions.Contains(m.Action, StringComparer.OrdinalIgnoreCase)
                from p in alive
                where m.Jobs.Contains(p.Job) && p.Level >= m.Level
                select (p.Key, m.Action)).ToList();
    }

    /// <summary>Party mitigation that was off cooldown and not up.</summary>
    private List<(string Who, string Action)> Ready(double at, HashSet<string> up)
    {
        var alive = pull.Alive(at);
        return (from m in Jobs.PartyMitigation
                where !up.Contains(m.Action)
                from p in alive
                where m.Jobs.Contains(p.Job) && p.Level >= m.Level
                      && !pull.Mitigation.Any(u => u.Who == p.Key && u.Action.Equals(m.Action, StringComparison.OrdinalIgnoreCase)
                                                   && u.At <= at && u.At > at - m.Cooldown)
                select (p.Key, m.Action)).ToList();
    }

    private static Incident Assign(Incident incident, List<(string Who, string Action)> owners, double share)
    {
        var people = owners.Select(o => o.Who).Distinct().ToList();
        foreach (var who in people)
            incident.Give(who, share / people.Count);
        return incident;
    }

    private Incident Healers(Incident incident, double at, double share, string patient = "")
    {
        var healers = Living(at, Role.Healer);
        if (healers.Count == 0)
            return incident.Give("", share);
        // The one who did less for them in the seconds before carries more of it.
        var max = pull.Actions.SelectMany(a => a.Targets).FirstOrDefault(t => t.Who == patient)?.MaxHp ?? 0;
        if (healers.Count == 1 || pull.Heals.Count == 0 || max == 0)
            return incident.Give(healers, share);
        var part = healers.ToDictionary(h => h.Key, h => 1 / (0.25 + ((double)pull.Heals.Where(x => x.Who == h.Key && x.At > at - 11 && x.At <= at).Sum(x => x.On == patient ? x.Amount : x.Amount / 5) / max)));
        foreach (var (who, much) in part)
            incident.Give(who, share * much / part.Values.Sum());
        return incident;
    }

    private DeathSeen? LastDeath(double before, Role? role) =>
        pull.Deaths.Where(d => d.At < before - 0.3 && (role == null || RoleOf(d.Who) == role) && pull.IsDead(d.Who, before))
            .OrderBy(d => d.At).FirstOrDefault();

    private Incident Back(Incident incident, DeathSeen earlier, double share)
    {
        incident.From = byDeath.GetValueOrDefault(earlier);
        incident.FromShare = share;
        if (incident.From == null)
            incident.Because = earlier;
        return incident;
    }

    private string GaveEffect(string who, uint effect, double before)
    {
        var gained = pull.Effects.LastOrDefault(e => e.Who == who && e.Id == effect && e.At <= before);
        if (gained == null)
            return "";
        var from = pull.Actions.LastOrDefault(a => a.At <= gained.At + 0.3 && a.At >= gained.At - 2 && a.Targets.Any(t => t.Who == who));
        return from is { Name.Length: > 0 } ? $"{from.Name} ({Clock(from.At)})" : "";
    }

    // ---- the hit that ends it for everyone ------------------------------------------------------------------------

    private Incident JudgePartyKiller(Wave wave)
    {
        var action = wave.Actions[0];
        var incident = new Incident { At = wave.At, Attack = wave.Id };
        var name = wave.Name.Length > 0 ? wave.Name : "An attack";

        if (action.Interruptible)
        {
            incident.Cause = Cause.MissedInterrupt;
            incident.Text = $"{name} was not interrupted";
            return incident.Give(Living(wave.At, Role.Tank), 0.6).Give(Living(wave.At, Role.Ranged), 0.2).Give("", 0.2);
        }

        if (Misplaced(wave.At, wave.Id) is { } elsewhere)
            return elsewhere;
        if (Enraged(action, wave) is { } stronger)
            return stronger;
        if (Meaning(wave, name, true) is { } means && !(known.Duty(pull.Territory, wave.Id)!.Blame.ContainsKey("aimed") && IsAdd(action)))
            return means;
        if (IsAdd(action))
            return FromAdd(wave, incident, name);

        var facts = known.Facts(pull.Territory, wave.Id);
        var kind = known.KindOf(pull.Territory, wave.Id);
        var listedAsFail = kind == "fail";
        var sameTime = facts?.WipedAt.Count(t => Math.Abs(t - wave.At) <= 6) ?? 0;
        if (!listedAsFail && (kind == "enrage" || (sameTime >= 3 && kind.Length == 0) || action.CastSeconds >= 9))
        {
            incident.Cause = Cause.Enrage;
            incident.Text = $"{name} is the time limit: not enough damage";
            return incident.Give("", 1);
        }

        incident.Cause = Cause.FailedMechanic;
        incident.Text = $"{name} killed everyone: a mechanic before it failed";
        return BySides(incident.Give("", 0.4), wave);
    }

    // ---- mistakes that did not kill ---------------------------------------------------------------------------------

    private void FindMistakes()
    {
        foreach (var wave in waves)
        {
            if (wave.Name.Length == 0)
                continue;
            var sure = known.ListedAs(pull.Territory, wave.Id).Length > 0;
            var kind = known.KindOf(pull.Territory, wave.Id);
            var facts = known.Facts(pull.Territory, wave.Id);

            // Something was not done and nearly everyone was hurt by it: that is often what the wipe comes from.
            if (wave.People.Count >= Math.Max(3, pull.Alive(wave.At).Count * 0.6)
                && wave.Hits.Count(t => t.MaxHp > 0 && t.Damage > t.MaxHp * 0.35) >= wave.People.Count * 0.5 && !incidents.Any(i => i.Attack == wave.Id && Math.Abs(i.At - wave.At) < 5)
                && (known.Duty(pull.Territory, wave.Id) is { Means.Length: > 0 } duty ? WentWrong(wave, duty) : kind == "fail" && sure))
            {
                var failed = Meaning(wave, wave.Name) ?? NotDone(wave, wave.Name, (cause, text) => new Incident { Cause = cause, Text = text, Attack = wave.Id });
                failed.At = Math.Min(failed.At > 0 ? failed.At : wave.At, wave.At);
                failed.Big = true;
                if (!incidents.Contains(failed))
                    incidents.Add(failed);
                continue;
            }

            var struck = wave.Actions.Select(a => a.Targets.Where(t => t.Damage >= 0).ToList()).ToList();

            if (kind is "avoid" or "maybe")
            {
                if (!sure && wave.People.Count >= Math.Max(3, pull.Alive(wave.At).Count * 0.6))
                    continue;
                foreach (var who in wave.People.Keys)
                    Mistake(wave, who, Cause.AvoidableHit, $"{Name(who)} was hit by {wave.Name}, which {(kind == "avoid" ? "should be avoided" : "looks avoidable")}",
                        (who, sure ? 0.95 : kind == "avoid" ? 0.7 : 0.4));
                continue;
            }

            if (kind == "fail" && wave.People.Count <= 2)
            {
                foreach (var who in wave.People.Keys)
                    Mistake(wave, who, Cause.FailedMechanic, $"{Name(who)} set off {wave.Name}", (who, 0.8));
                continue;
            }

            if (kind == "single")
            {
                foreach (var targets in struck.Where(t => t.Count > 1))
                {
                    var people = targets.Select(t => t.Who).Distinct().ToList();
                    if (people.Count is > 1 and <= 4)
                        Mistake(wave, people[0], Cause.MarkerOverlap, $"{Names(people)} were hit by the same {wave.Name}, which is for one person",
                            people.Select(p => (p, 0.9 / people.Count)).ToArray());
                }

                continue;
            }

            // Fewer people in it than usual, with everyone up.
            if (facts is { UsualPerHit: >= 3, Clean: >= 4 } && pull.Alive(wave.At).Count == pull.Party.Count)
            {
                foreach (var action in wave.Actions)
                {
                    var n = action.Targets.Count(t => t.Damage >= 0);
                    var missing = pull.Party.Where(p => !wave.People.ContainsKey(p.Key)).ToList();
                    if (n > 0 && n < facts.UsualPerHit && missing.Count is > 0 and <= 3 && wave.Actions.Count == 1)
                        Mistake(wave, missing[0].Key, Cause.StackShort,
                            $"{wave.Name} was shared by {n} instead of {facts.UsualPerHit}; not in it: {Names(missing.Select(p => p.Key))}",
                            missing.Select(p => (p.Key, 0.8 / missing.Count)).ToArray());
                }
            }
        }

        foreach (var group in pull.Effects.GroupBy(e => (e.Id, (int)(e.At / 2))))
        {
            var first = group.First();
            var people = group.Select(e => e.Who).Distinct().ToList();
            var listed = known.IsMistakeEffect(pull.Territory, first.Id);
            var telling = first.Name.Equals("Damage Down", StringComparison.OrdinalIgnoreCase)
                          || first.Name.Equals("Vulnerability Up", StringComparison.OrdinalIgnoreCase);
            if (!listed && (!telling || people.Count > pull.Party.Count / 2))
                continue;
            foreach (var who in people)
            {
                if (incidents.Any(i => i.Blame.ContainsKey(who) && Math.Abs(i.At - first.At) < 2.5))
                    continue;
                var from = GaveEffect(who, first.Id, first.At + 0.1);
                incidents.Add(new Incident
                {
                    At = first.At, Victim = who, Cause = Cause.MistakeEffect,
                    Text = $"{Name(who)} got {first.Name}" + (from.Length > 0 ? $" from {from}" : ""),
                }.Give(who, 0.8));
            }
        }
    }

    private void Mistake(Wave wave, string victim, Cause cause, string text, params (string Who, double Share)[] blame)
    {
        // Already told by a death.
        if (incidents.Any(i => i.IsDeath && i.Attack == wave.Id && i.Victim == victim && i.At >= wave.At - 0.3 && i.At <= wave.End + 4))
            return;
        var incident = new Incident { At = wave.At, Victim = victim, Attack = wave.Id, Cause = cause, Text = text };
        foreach (var (who, share) in blame)
            incident.Give(who, share);
        incidents.Add(incident);
    }

    // ---- which of it mattered -----------------------------------------------------------------------------------------

    private void Weigh(Incident? killer)
    {
        // The collapse starts at the first death after everyone was last up for a while.
        var ordered = pull.Deaths.Where(d => !onPurpose.Contains(d)).OrderBy(d => d.At).ToList();
        var start = 0;
        for (var i = 1; i < ordered.Count; i++)
        {
            // Got over the earlier deaths: everybody was up again for a while.
            var allUp = pull.Raises.Select(r => r.At).Where(t => t < ordered[i].At).DefaultIfEmpty(0).Max();
            var quiet = ordered[i].At - Math.Max(allUp, ordered[i - 1].At);
            var up = pull.Alive(ordered[i].At - 0.05).Count;
            if (up == pull.Party.Count && quiet >= RecoveredAfter)
                start = i;
        }

        var trigger = ordered.Count > 0 ? ordered[start].At : onPurpose.Count > 0 ? onPurpose.Min(d => d.At) : pull.Length;
        if (killer != null)
            trigger = Math.Min(trigger, killer.At);

        // A mechanic that failed for everyone shortly before counts as the start, unless the group got over it.
        var big = incidents.Where(i => i.Big && i.At <= trigger + 0.5 && i.At > trigger - 25 && i.At > ordered.Take(start).Select(d => d.At).DefaultIfEmpty(-99).Max())
            .OrderBy(i => i.At).FirstOrDefault();
        if (big != null)
            trigger = Math.Min(trigger, big.At);

        FindAstray(trigger);
        // What set it off is clear: then somebody standing oddly elsewhere matters less.
        var explained = incidents.Any(i => !i.Aside && i.At <= trigger + 1.5 && i.At >= trigger - 0.1 && i.Blame.Where(b => b.Key.Length > 0).Sum(b => b.Value) >= 0.6);
        // Most of the party was up and fell to something that has nothing to do with the deaths before it.
        var apart = killer is { Cause: Cause.NotCleansed } && pull.Alive(killer.At - 0.5).Count >= pull.Party.Count * 0.6;
        foreach (var incident in incidents)
        {
            if (apart && incident != killer && incident.At < killer!.At - 3)
            {
                incident.Weight = 0.12;
                continue;
            }

            if (incident.IsDeath || incident.Big || incident == killer)
            {
                if (incident.At < trigger - 0.01)
                {
                    // Got over it, but it cost something.
                    incident.Weight = 0.12;
                    continue;
                }

                incident.Weight = Math.Pow(0.5, (incident.At - trigger) / HalvesIn);
                // The first deaths after it may still be mistakes of their own.
                if (big != null && incident != big && incident.At - trigger is > 1 and < 12)
                    incident.Weight = Math.Max(incident.Weight, 0.35 * Math.Pow(0.5, (incident.At - ordered[start].At) / HalvesIn));
                if (pull.Alive(incident.At - 0.05).Count <= 2)
                    incident.Weight *= 0.2;
                if (incident == killer)
                    incident.Weight = Math.Max(incident.Weight, apart ? 1 : killer.Cause == Cause.Enrage && pull.Alive(killer.At - 0.5).Count < pull.Party.Count * 0.6 ? 0.05 : 0.3);
            }
            else if (incident.At <= trigger + 0.5 && incident.At >= trigger - MistakeWindow)
            {
                // A slip shortly before: weightier the closer it was, and when the wipe has no other explanation.
                var near = 1 - ((trigger - incident.At) / MistakeWindow * 0.6);
                incident.Weight = (incident.Aside && explained ? 0.4 : 1) * (killer is { Cause: Cause.FailedMechanic } && Math.Abs(killer.At - trigger) < 0.5 ? 0.9 : SlipWeight) * near;
            }
            else
            {
                incident.Weight = incident.At > trigger ? 0.08 : 0.04;
            }
        }

        Untangle();
    }

    /// <summary>
    /// Several things went wrong at the same moment: what one mistake did to others is not a mistake of those others.
    /// </summary>
    private void Untangle()
    {
        string Top(Incident i) => i.Blame.Where(b => b.Key.Length > 0).OrderByDescending(b => b.Value).Select(b => b.Key).FirstOrDefault() ?? "";
        double Named(Incident i) => i.Blame.Where(b => b.Key.Length > 0).Select(b => b.Value).DefaultIfEmpty(0).Max();
        var counting = incidents.Where(i => i.Weight > 0.15).ToList();

        // Looked at the gaze, walked off without control and died: that is their own, whatever hit them in the end.
        foreach (var i in counting.Where(i => i.IsDeath && i.Victim.Length > 0 && i.Cause != Cause.CalledOff && i.Blame.GetValueOrDefault(i.Victim) < OutOfControl))
        {
            var died = pull.Deaths.Where(d => d.Who == i.Victim && Math.Abs(d.At - i.At) < 3).Select(d => d.At).DefaultIfEmpty(i.At).First();
            if (pull.Effects.FirstOrDefault(e => e.Who == i.Victim && LosesControl(e.Name) && e.At <= died - 0.4 && e.At >= died - 8) is not { } lost
                || pull.Effects.Where(e => e.Id == lost.Id && Math.Abs(e.At - lost.At) < 1.5).Select(e => e.Who).Distinct().Count() > pull.Party.Count / 2)
                continue;
            var rest = i.Blame.Where(b => b.Key != i.Victim).Sum(b => b.Value);
            foreach (var who in i.Blame.Keys.Where(w => w != i.Victim).ToList())
                i.Blame[who] *= (1 - OutOfControl) / Math.Max(1e-6, rest);
            i.Blame[i.Victim] = OutOfControl;
            (i.From, i.FromShare) = (null, 0);
            i.Text = $"{Name(i.Victim)} got {lost.Name}, lost control and died to it. " + i.Text;
        }

        // Thrown into the wall by an attack that somebody else brought there.
        foreach (var i in counting.Where(i => i is { Cause: Cause.FellOrWall, IsDeath: true, From: null } && i.Attack != 0))
        {
            var by = incidents.Where(j => j != i && j.Attack == i.Attack && Math.Abs(j.At - i.At) < 1.6 && j.Cause != Cause.FellOrWall && Named(j) > 0.3 && Top(j) != i.Victim)
                .OrderByDescending(j => j.Weight).FirstOrDefault();
            if (by == null)
                continue;
            foreach (var who in i.Blame.Keys.ToList())
                i.Blame[who] *= 0.3;
            (i.From, i.FromShare) = (by, 0.7);
        }

        // One attack, several stories about it: the one that explains more of its deaths counts.
        int Reach(Incident i) => byDeath.Count(b => b.Value == i);
        foreach (var same in counting.Where(i => i.Attack != 0 && !i.Aside).GroupBy(i => i.Attack))
            foreach (var i in same.Where(i => same.Any(j => j != i && Math.Abs(j.At - i.At) < 1 && Reach(j) >= Reach(i) + 2)).ToList())
                i.Weight *= 0.4;

        // Died of a debuff or in the wall while somebody else dropped something on people or was missing from a stack.
        foreach (var i in counting.Where(i => i.Cause is Cause.FellOrWall or Cause.CarriedDebuff))
            if (counting.Any(j => Math.Abs(j.At - i.At) < 1.1 && j.Cause is Cause.MarkerOverlap or Cause.StackShort && Top(j) != i.Victim))
                i.Weight *= 0.5;
    }

    private const double OutOfControl = 0.8;

    /// <summary>Effects that make somebody run off on their own, by their English names.</summary>
    private static bool LosesControl(string effect) => effect is "Hysteria" or "Terror" or "Seduced" or "Fear";

    /// <summary>
    /// Causes where the record shows who did it. Not: somebody low on HP, a wall, missing mitigation, a cleanse; there the
    /// record shows what happened, but not whose job it was.
    /// </summary>
    private static bool Proves(Cause cause) => cause is Cause.MarkerOverlap or Cause.AvoidableHit or Cause.StackShort or Cause.TankSwap or Cause.LostAggro
        or Cause.TankBuster or Cause.AddDied or Cause.CarriedDebuff or Cause.FailedMechanic or Cause.KnockOn;

    private bool IsCertain(Dictionary<string, double> shares, Incident? root)
    {
        if (root == null || shares.Count == 0 || !Proves(root.Cause))
            return false;
        if (root.Cause == Cause.FailedMechanic && known.Duty(pull.Territory, root.Attack) is not { Means.Length: > 0 } and not { Twice: true })
            return false;
        // The pull has to have ended with it: half the party gone within seconds. An early death the group played on after
        // is somebody's mistake, but not surely what ended it.
        var up = pull.Alive(root.At - 0.3).Count;
        var fell = pull.Deaths.Where(d => d.At >= root.At - 0.3 && d.At <= root.At + 9).Select(d => d.Who).Distinct().Count();
        if (up < pull.Party.Count * 0.75 || fell < Math.Max(3, up * 0.5))
            return false;
        var order = shares.OrderByDescending(s => s.Value).ToList();
        return order[0].Key.Length > 0 && order[0].Value >= 0.58 && order[0].Value - (order.Count > 1 ? order[1].Value : 0) >= 0.3;
    }

    private Verdict Conclude()
    {
        var score = new Dictionary<string, double>();
        var reasons = new Dictionary<string, List<(double Weight, string Text)>>();
        void Add(string who, double amount, string text)
        {
            if (amount <= 0)
                return;
            score[who] = score.GetValueOrDefault(who) + amount;
            if (!reasons.TryGetValue(who, out var list))
                reasons[who] = list = new();
            list.Add((amount, text));
        }

        void Spread(Incident incident, double weight, string text, int depth)
        {
            foreach (var (who, share) in incident.Blame)
                Add(who, share * weight, text);
            if (incident.From != null && depth < 6)
                Spread(incident.From, incident.FromShare * weight, incident.From.Text, depth + 1);
        }

        foreach (var incident in incidents)
            Spread(incident, incident.Weight, $"{Clock(incident.At)} {incident.Text}", 0);

        foreach (var death in pull.Deaths)
        {
            if (death is { DidNothing: >= 12, StoodStill: >= 12 } && byDeath.GetValueOrDefault(death) is { Weight: > 0.3 })
                Add(death.Who, 0.4, $"{Name(death.Who)} had not moved or used anything for {death.DidNothing:0} s");
        }

        if (onPurpose.Count == 0 && pull.Length < 20 && pull.PulledBy.Length > 0 && RoleOf(pull.PulledBy) != Role.Tank && pull.Deaths.Count > 0)
            Add(pull.PulledBy, 0.15, $"{Name(pull.PulledBy)} started the pull");

        var root = incidents.OrderByDescending(i => i.Weight).ThenBy(i => i.At).FirstOrDefault();
        while (root?.From != null && root.FromShare >= 0.5)
            root = root.From;

        if (onPurpose.Count > 0)
            Add("", 0.1, $"{Clock(onPurpose.Min(d => d.At))} the group ran into the wall to start over");

        var total = Math.Max(score.Values.Sum(), 0.0001);
        var shares = score.ToDictionary(s => s.Key, s => s.Value / total);
        var facts = Describe(shares, root);
        var certain = IsCertain(shares, root);
        if (known.Ranking != null)
        {
            foreach (var (who, chance) in known.Ranking.Chances(facts))
            {
                score[who] = chance;
                if (!reasons.ContainsKey(who))
                    reasons[who] = [(0, Aside(facts[who]))];
            }

            total = 1;
            certain &= score.MaxBy(x => x.Value).Key == shares.MaxBy(x => x.Value).Key && score.Values.Max() >= known.Ranking.Sure;
        }

        return new Verdict
        {
            Cause = root?.Cause ?? Cause.Unknown,
            Text = root?.Text ?? "",
            AtSeconds = (int)(root?.At ?? 0),
            Attack = root?.Attack ?? 0,
            Facts = facts,
            Certain = certain,
            OnRecord = root != null && misplaced.ContainsValue(root),
            Hint = HintFor(root?.Attack ?? 0),
            Victim = root?.Victim ?? "",
            Suspects = score.OrderByDescending(s => s.Value).Select(s => new Suspect
            {
                Who = s.Key,
                Percent = (int)Math.Round(100 * s.Value / total),
                Reasons = reasons[s.Key].OrderByDescending(r => r.Weight).Select(r => r.Text).Distinct().Take(3).ToList(),
            }).Where(s => s.Percent >= 3).ToList(),
            Story = incidents.Where(i => i.Weight >= 0.1).OrderBy(i => i.At).Select(i => $"{Clock(i.At)} {i.Text}").Distinct().Take(8).ToList(),
        };
    }
}
