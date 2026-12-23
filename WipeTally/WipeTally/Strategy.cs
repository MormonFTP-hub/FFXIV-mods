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

    /// <summary>The person it is for decides which way it goes.</summary>
    [JsonPropertyName("turns")] public bool Turns { get; set; }

    /// <summary>Being hit by two of these within a few seconds kills, without a hit that shows it.</summary>
    [JsonPropertyName("twice")] public bool Twice { get; set; }

    /// <summary>A role that stays out of it, and the effect whose carrier must have been dead for it to come.</summary>
    [JsonPropertyName("without")] public string Without { get; set; } = "";
    [JsonPropertyName("carrier")] public string Carrier { get; set; } = "";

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
    [JsonPropertyName("sides")] public List<TwoSides> Sides { get; set; } = new();
    [JsonPropertyName("touch")] public List<MustNotTouch> Touch { get; set; } = new();
    [JsonPropertyName("match")] public List<MustMatch> Match { get; set; } = new();
}
