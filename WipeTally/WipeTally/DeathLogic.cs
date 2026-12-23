using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace WipeTally;

public enum StatusKind
{
    /// <summary>Lowers the damage its holder takes, or soaks it up: Rampart, Sacred Soil, a shield.</summary>
    Mitigation,

    /// <summary>Harmful, or put there by the fight.</summary>
    Debuff,

    /// <summary>Everything else: food, raid buffs, regens.</summary>
    Other,
}

/// <summary>A hit someone took, as the death report needs it.</summary>
public sealed record HitSeen(long At, string Action, string Source, uint Damage);

/// <summary>The parts of the death report that are plain logic: knows nothing about the game.</summary>
public static partial class DeathLogic
{
    /// <summary>Hits this long before a death can have caused it.</summary>
    public const long HitWindowMs = 4_000;

    // The game's own English help text says what an effect does; these wordings cover the ones that lower or
    // soak up damage ("Damage taken is reduced.", "A magicked barrier is nullifying damage.", ...).
    [GeneratedRegex(
        @"damage taken (is|are) (being )?reduced|reduc\w* (\w+ ){0,4}damage taken|taking less damage|" +
        @"barrier|nullifying damage|absorbing damage|preventing damage|blocking incoming attacks|impervious to|" +
        @"cannot reduce your hp|invulnerable to (all|most|ranged|physical|magic)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MitigationText();

    // On an enemy: it deals less damage (Reprisal, Addle, Feint, Dismantled).
    [GeneratedRegex(@"damage dealt (is|are) (being )?reduced|reduc\w* (\w+ ){0,4}damage dealt|deal\w* less damage",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WeakensEnemyText();

    // By name, for effects whose help text is worded another way.
    private static readonly HashSet<string> MitigationNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Rampart", "Vengeance", "Damnation", "Sentinel", "Guardian", "Shadow Wall", "Shadowed Vigil", "Nebula",
        "Great Nebula", "Thrill of Battle", "Bloodwhetting", "Raw Intuition", "Nascent Glint", "Stem the Flow",
        "Sheltron", "Holy Sheltron", "Knight's Resolve", "Intervention", "Bulwark", "Hallowed Ground", "Holmgang",
        "Living Dead", "Walking Dead", "Superbolide", "Dark Mind", "Dark Missionary", "Blackest Night", "Oblation",
        "Heart of Stone", "Heart of Corundum", "Clarity of Corundum", "Camouflage", "Heart of Light", "Divine Veil",
        "Passage of Arms", "Arms Up", "Shake It Off", "Sacred Soil", "Kerachole", "Taurochole", "Holos", "Panhaima",
        "Haima", "Collective Unconscious", "Temperance", "Aquaveil", "Divine Benison", "Desperate Measures",
        "Fey Illumination", "Seraphic Illumination", "Galvanize", "Catalyze", "Eukrasian Prognosis",
        "Eukrasian Diagnosis", "Differential Diagnosis", "Troubadour", "Tactician", "Shield Samba", "Improvised Finish",
        "Magick Barrier", "Riddle of Earth", "Third Eye", "Tengentsu", "Shade Shift", "Crest of Time Borrowed",
        "Manaward", "Radiant Aegis", "Tempera Coat", "Tempera Grassa", "Exaltation", "Intersection", "Neutral Sect",
        "Sun Sign", "Guardian's Will", "Seraph's Veil", "Consolation", "Stoneskin",
    };

    private static readonly HashSet<string> WeakensEnemyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Reprisal", "Addle", "Feint", "Dismantled",
    };

    /// <summary>
    /// Sorts a status effect. <paramref name="category"/> is the game's own mark (1 helpful, 2 harmful);
    /// the name and help text are the English ones.
    /// </summary>
    public static StatusKind Classify(byte category, string englishName, string englishHelp)
    {
        // By name first: the game marks a few of these as harmful (Holmgang also binds you).
        if (MitigationNames.Contains(englishName))
            return StatusKind.Mitigation;
        if (category == 2)
            return StatusKind.Debuff;
        if (MitigationText().IsMatch(englishHelp))
            return StatusKind.Mitigation;
        return category == 1 ? StatusKind.Other : StatusKind.Debuff;
    }

    /// <summary>True for an effect on an enemy that makes it deal less damage.</summary>
    public static bool WeakensEnemy(string englishName, string englishHelp) =>
        WeakensEnemyNames.Contains(englishName) || WeakensEnemyText().IsMatch(englishHelp);

    /// <summary>
    /// The damage in what one action did to one target: eight entries of eight bytes, as the game sends them.
    /// Entry kinds 3, 5 and 6 are damage (plain, blocked, parried). Returns -1 when no entry is damage.
    /// </summary>
    public static long Damage(ReadOnlySpan<byte> effects)
    {
        long total = -1;
        for (var at = 0; at + 8 <= effects.Length && at < 64; at += 8)
        {
            var kind = effects[at];
            if (kind is not (3 or 5 or 6))
                continue;
            long value = effects[at + 6] | (effects[at + 7] << 8);
            if ((effects[at + 5] & 0x40) != 0)
                value += effects[at + 4] << 16;
            total = Math.Max(total, 0) + value;
        }

        return total;
    }

    /// <summary>The healing in what one action did to one target, read the same way; 0 when there is none.</summary>
    public static long Healing(ReadOnlySpan<byte> effects)
    {
        long total = 0;
        for (var at = 0; at + 8 <= effects.Length && at < 64; at += 8)
        {
            if (effects[at] != 4)
                continue;
            total += effects[at + 6] | (effects[at + 7] << 8);
            if ((effects[at + 5] & 0x40) != 0)
                total += effects[at + 4] << 16;
        }

        return total;
    }

    /// <summary>
    /// Which of the hits before a death killed: the latest one big enough to take the HP that was left, else the
    /// latest that did damage, else the latest at all. <paramref name="hits"/> is oldest first; null when none is
    /// recent enough.
    /// </summary>
    public static HitSeen? Killer(IReadOnlyList<HitSeen> hits, long now, uint hpLeft)
    {
        HitSeen? lethal = null, damaging = null, any = null;
        foreach (var hit in hits)
        {
            if (now - hit.At > HitWindowMs || hit.At > now)
                continue;
            any = hit;
            if (hit.Damage > 0)
                damaging = hit;
            if (hit.Damage >= hpLeft && hit.Damage > 0)
                lethal = hit;
        }

        return lethal ?? damaging ?? any;
    }
}
