using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace WipeTally;

/// <summary>What the usual strategies say about one attack.</summary>
public sealed class AttackDuty
{
    /// <summary>The attack's English name, for whoever reads the file.</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    /// <summary>Whose it is to take: "tank", "healer", "support", "dps", "melee", "ranged"; "" when anyone's.</summary>
    [JsonPropertyName("for")] public string For { get; set; } = "";

    /// <summary>How many people should share one of them (0: not a matter of sharing).</summary>
    [JsonPropertyName("share")] public int Share { get; set; }

    /// <summary>Who moves and who stands still when two people have to meet for it: "dps" or "support" move.</summary>
    [JsonPropertyName("moves")] public string Moves { get; set; } = "";

    /// <summary>What it says when this attack goes off or kills: which mechanic was not done, and who normally sees to it.</summary>
    [JsonPropertyName("means")] public string Means { get; set; } = "";
    [JsonPropertyName("blame")] public Dictionary<string, double> Blame { get; set; } = new();

    /// <summary>
    /// Whose it is by the mark over their head: for the first, second... time it comes, in hex ("4F"); "none" for people
    /// without a mark, "own" for people with one.
    /// </summary>
    [JsonPropertyName("marked")] public List<string> Marked { get; set; } = new();

    /// <summary>What it really is, where the lists have it wrong: "avoid", "single", "stack", "tank", "raid" or "none".</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";

    /// <summary>
    /// Whose turn it was, for something that went undone: the effect that says so ("First in Line"), for the first, second...
    /// time the attack <see cref="After"/> came.
    /// </summary>
    [JsonPropertyName("turn")] public List<string> Turn { get; set; } = new();
    [JsonPropertyName("after")] public string After { get; set; } = "";

    /// <summary>
    /// A spread with an inner and an outer ring: these roles stand further from the middle than <see cref="Ring"/> yalms, the
    /// others nearer. When two overlap, the one in the wrong ring is it.
    /// </summary>
    [JsonPropertyName("outer")] public List<string> Outer { get; set; } = new();
    [JsonPropertyName("ring")] public double Ring { get; set; }

    /// <summary>The person it is for decides which way it goes.</summary>
    [JsonPropertyName("turns")] public bool Turns { get; set; }

    /// <summary>Being hit by two of these within a few seconds kills, without a hit that shows it.</summary>
    [JsonPropertyName("twice")] public bool Twice { get; set; }

    /// <summary>A role that stays out of it, and the effect whose carrier must have been dead for it to come.</summary>
    [JsonPropertyName("without")] public string Without { get; set; } = "";
    [JsonPropertyName("carrier")] public string Carrier { get; set; } = "";

    /// <summary>It goes to the nearest people, in rounds: those who had one walk out, the others walk in.</summary>
    [JsonPropertyName("nearest")] public bool Nearest { get; set; }

    /// <summary>An add may do this once it is below this much HP (in percent); that is how the fight goes.</summary>
    [JsonPropertyName("below")] public double Below { get; set; }

    /// <summary>What people should have done, in a few words, shown with the prediction.</summary>
    [JsonPropertyName("say")] public string Say { get; set; } = "";
}

/// <summary>Who should have pressed what for one hit.</summary>
public sealed class PlannedHit
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    /// <summary>The attack numbers it can be, in hex, and which time in the pull (0: every time).</summary>
    [JsonPropertyName("ids")] public List<string> Ids { get; set; } = new();
    [JsonPropertyName("nth")] public int Nth { get; set; }

    /// <summary>By action, English names: "Reprisal": 1 (how many of them), "Addle": 1.</summary>
    [JsonPropertyName("press")] public Dictionary<string, int> Press { get; set; } = new();
}

/// <summary>Everybody must have one of these to match what they carry when the attack comes (Gavel in The Epic of Alexander).</summary>
public sealed class MustMatch
{
    /// <summary>The attack in hex, or the effect that is running out.</summary>
    [JsonPropertyName("at")] public string At { get; set; } = "";
    [JsonPropertyName("carried")] public string Carried { get; set; } = "";
    [JsonPropertyName("needs")] public string Needs { get; set; } = "";
    [JsonPropertyName("moves")] public string Moves { get; set; } = "";
    [JsonPropertyName("means")] public string Means { get; set; } = "";
}

/// <summary>People carrying different ones of an effect who die when they meet.</summary>
public sealed class MustNotTouch
{
    [JsonPropertyName("effect")] public string Effect { get; set; } = "";
    [JsonPropertyName("moves")] public string Moves { get; set; } = "";
    [JsonPropertyName("means")] public string Means { get; set; } = "";
}

/// <summary>An enemy that hits far harder when something was not done.</summary>
public sealed class EnragedEnemy
{
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("means")] public string Means { get; set; } = "";
    [JsonPropertyName("blame")] public Dictionary<string, double> Blame { get; set; } = new();

    /// <summary>People of these groups have to stand in front of it to get it done.</summary>
    [JsonPropertyName("front")] public List<string> Front { get; set; } = new();
}

/// <summary>
/// People get an effect one after the other; the first and third go to one side with half the party, the second and fourth to
/// the other (Fall of Faith).
/// </summary>
public sealed class TwoSides
{
    [JsonPropertyName("attacks")] public List<string> Attacks { get; set; } = new();
    [JsonPropertyName("effect")] public string Effect { get; set; } = "";
    [JsonPropertyName("say")] public string Say { get; set; } = "";
}

/// <summary>Two people tied by this effect have to be far apart (or close together) when the attack comes.</summary>
public sealed class TiedPair
{
    [JsonPropertyName("attack")] public string Attack { get; set; } = "";
    [JsonPropertyName("effect")] public string Effect { get; set; } = "";
    [JsonPropertyName("want")] public string Want { get; set; } = "far";

    /// <summary>At least and at most this many yalms apart (0: no such limit).</summary>
    [JsonPropertyName("min")] public double Min { get; set; }
    [JsonPropertyName("max")] public double Max { get; set; }

    /// <summary>One of the two stands beside people with this effect, the other this far from the middle.</summary>
    [JsonPropertyName("like")] public string Like { get; set; } = "";
    [JsonPropertyName("spot")] public double Spot { get; set; }
}

/// <summary>Four people chained in a ring by an effect: nobody may stand within <see cref="Far"/> yalms of both neighbours.</summary>
public sealed class ChainedRing
{
    [JsonPropertyName("attack")] public string Attack { get; set; } = "";
    [JsonPropertyName("effect")] public string Effect { get; set; } = "";
    [JsonPropertyName("far")] public double Far { get; set; } = 9;
    [JsonPropertyName("lasts")] public double Lasts { get; set; } = 12;
}

/// <summary>Three people locked by an effect who set each other off in a row: nobody may be further than <see cref="Within"/> from the next.</summary>
public sealed class LinkedRow
{
    [JsonPropertyName("effect")] public string Effect { get; set; } = "";
    [JsonPropertyName("within")] public double Within { get; set; }
    [JsonPropertyName("attacks")] public List<string> Attacks { get; set; } = new();
    [JsonPropertyName("after")] public double After { get; set; } = 14;
}

/// <summary>
/// A stack that goes off on whoever carries an effect when it runs out, taken with their own half of the party (Double-trouble
/// Trap): a carrier who stands far from that half brings it to the wrong people.
/// </summary>
public sealed class CarriedStack
{
    [JsonPropertyName("attack")] public string Attack { get; set; } = "";

    /// <summary>The effect's number in hex.</summary>
    [JsonPropertyName("effect")] public string Effect { get; set; } = "";

    /// <summary>How many yalms from the others is too far, and for how many seconds after it deaths may come from it.</summary>
    [JsonPropertyName("far")] public double Far { get; set; } = 5.5;
    [JsonPropertyName("after")] public double After { get; set; } = 14;
}

/// <summary>
/// Something people do in turn, by an effect that gives each of them a number ("First in Line"): towers, tethers, missiles. Who
/// was due and did not do it is the mistake, also when somebody else died for it.
/// </summary>
public sealed class InTurn
{
    [JsonPropertyName("attack")] public string Attack { get; set; } = "";

    /// <summary>The effects of the people due, for the first, second... time it comes.</summary>
    [JsonPropertyName("order")] public List<string> Order { get; set; } = new();

    /// <summary>They have it on them (a tether, a missile) instead of standing in it.</summary>
    [JsonPropertyName("hold")] public bool Hold { get; set; }

    /// <summary>It has to hit its holder only; <see cref="Out"/>: at least this far from the middle of the arena.</summary>
    [JsonPropertyName("alone")] public bool Alone { get; set; }
    [JsonPropertyName("out")] public double Out { get; set; }

    /// <summary>In a few words what it is, "tower" or "tether", for the text.</summary>
    [JsonPropertyName("what")] public string What { get; set; } = "";

    /// <summary>Other attacks people die to when this went wrong.</summary>
    [JsonPropertyName("also")] public List<string> Also { get; set; } = new();
}

/// <summary>
/// Towers two halves of the party take by a fixed order (Forsaken, "AAABBBBA"): whoever stood in the first ones is A, and with
/// that it is known who is due in every later set.
/// </summary>
public sealed class TwoTeams
{
    [JsonPropertyName("attack")] public string Attack { get; set; } = "";
    [JsonPropertyName("order")] public string Order { get; set; } = "";
    [JsonPropertyName("each")] public int Each { get; set; } = 2;

    /// <summary>What comes when one of them had too few people in it.</summary>
    [JsonPropertyName("failed")] public string Failed { get; set; } = "";
    [JsonPropertyName("what")] public string What { get; set; } = "";
}

/// <summary>
/// Things a runner leaves behind one after the other (Holy Comet): two of them closer together than <see cref="Gap"/> yalms set
/// off <see cref="Failed"/>.
/// </summary>
public sealed class Trail
{
    [JsonPropertyName("attack")] public string Attack { get; set; } = "";
    [JsonPropertyName("failed")] public string Failed { get; set; } = "";
    [JsonPropertyName("gap")] public double Gap { get; set; } = 5.5;
}

/// <summary>
/// A cone from somebody in a tower at whoever is nearest, who should be one person without a tower (Spellwave): when it hits
/// someone in a tower, the one who should have drawn it was not there, or the cone was in the wrong tower.
/// </summary>
public sealed class BaitedCone
{
    [JsonPropertyName("attack")] public string Attack { get; set; } = "";
    [JsonPropertyName("tower")] public string Tower { get; set; } = "";

    /// <summary>What the other people in the towers have: whoever has none of these has the cone.</summary>
    [JsonPropertyName("others")] public List<string> Others { get; set; } = new();

    /// <summary>Which tower it goes to in the first, third... set, looking at the middle of the arena: "left", "right" or "".</summary>
    [JsonPropertyName("odd")] public string Odd { get; set; } = "";

    /// <summary>Who draws it in the odd sets, and in the even ones.</summary>
    [JsonPropertyName("baitOdd")] public List<string> BaitOdd { get; set; } = new();
    [JsonPropertyName("baitEven")] public List<string> BaitEven { get; set; } = new();
}

/// <summary>One fight. Made by hand and by tools/strategies from public guides; see NOTICE.txt.</summary>
public sealed class Strategy
{
    [JsonPropertyName("fight")] public string Fight { get; set; } = "";

    /// <summary>How many people it is for.</summary>
    [JsonPropertyName("party")] public int Party { get; set; } = 8;

    /// <summary>By attack number in hex.</summary>
    [JsonPropertyName("attacks")] public Dictionary<string, AttackDuty> Attacks { get; set; } = new();
    [JsonPropertyName("plan")] public List<PlannedHit> Plan { get; set; } = new();
    /// <summary>Attacks that kill everyone because the story says so, in hex.</summary>
    [JsonPropertyName("scripted")] public List<string> Scripted { get; set; } = new();
    [JsonPropertyName("enraged")] public List<EnragedEnemy> Enraged { get; set; } = new();
    [JsonPropertyName("pairs")] public List<TiedPair> Pairs { get; set; } = new();
    [JsonPropertyName("rings")] public List<ChainedRing> Rings { get; set; } = new();
    [JsonPropertyName("rows")] public List<LinkedRow> Rows { get; set; } = new();
    [JsonPropertyName("sides")] public List<TwoSides> Sides { get; set; } = new();
    [JsonPropertyName("carried")] public List<CarriedStack> Carried { get; set; } = new();
    [JsonPropertyName("inTurn")] public List<InTurn> InTurn { get; set; } = new();
    [JsonPropertyName("teams")] public List<TwoTeams> Teams { get; set; } = new();
    [JsonPropertyName("trails")] public List<Trail> Trails { get; set; } = new();
    [JsonPropertyName("cones")] public List<BaitedCone> Cones { get; set; } = new();
    [JsonPropertyName("touch")] public List<MustNotTouch> Touch { get; set; } = new();
    [JsonPropertyName("match")] public List<MustMatch> Match { get; set; } = new();
}
