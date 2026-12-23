using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;
using WipeTally;

/// <summary>
/// "statuses" mode: sorts the status effects of the installed game the way the death report does and prints the
/// result, so the rules can be read against the real list. Arguments: "all" lists everything called mitigation;
/// any other words are names to look up.
/// </summary>
public static class StatusCheck
{
    // Effects that must come out as mitigation: one or more per job, and the party ones.
    private static readonly string[] MustBeMitigation =
    [
        "Rampart", "Vengeance", "Damnation", "Sentinel", "Guardian", "Shadow Wall", "Shadowed Vigil", "Nebula",
        "Great Nebula", "Thrill of Battle", "Bloodwhetting", "Holy Sheltron", "Hallowed Ground", "Holmgang",
        "Living Dead", "Superbolide", "Dark Mind", "Dark Missionary", "Blackest Night", "Oblation",
        "Heart of Corundum", "Camouflage", "Heart of Light", "Divine Veil", "Passage of Arms", "Shake It Off",
        "Sacred Soil", "Kerachole", "Taurochole", "Holos", "Panhaima", "Collective Unconscious", "Temperance",
        "Aquaveil", "Divine Benison", "Desperate Measures", "Fey Illumination", "Galvanize", "Eukrasian Prognosis",
        "Eukrasian Diagnosis", "Troubadour", "Tactician", "Shield Samba", "Magick Barrier", "Riddle of Earth",
        "Third Eye", "Shade Shift", "Manaward", "Radiant Aegis", "Tempera Coat", "Exaltation", "Intersection",
    ];

    private static readonly string[] MustBeDebuff =
        ["Vulnerability Up", "Damage Down", "Weakness", "Brink of Death", "Magic Vulnerability Up", "Doom", "Bleeding"];

    private static readonly string[] MustBeOther =
        ["Well Fed", "Medicated", "Battle Litany", "Regen", "Swiftcast", "Sprint", "Surecast"];

    private static readonly string[] MustWeakenEnemy = ["Reprisal", "Addle", "Feint", "Dismantled"];

    public static void Run(string[] args)
    {
        var sqpack = @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack";
        var game = new GameData(sqpack, new LuminaOptions { DefaultExcelLanguage = Language.English });
        var rows = game.GetExcelSheet<Status>()!
            .Select(r => (r.RowId, Name: r.Name.ExtractText(), Help: r.Description.ExtractText(), r.StatusCategory))
            .Where(r => r.Name.Length > 0)
            .ToList();

        var wrong = 0;
        void Expect(string[] names, Func<(uint RowId, string Name, string Help, byte StatusCategory), bool> ok, string want)
        {
            foreach (var name in names)
            {
                var found = rows.Where(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (found.Count == 0)
                {
                    Console.WriteLine($"  not in the game: {name}");
                    continue;
                }

                var bad = found.Where(r => !ok(r)).ToList();
                if (bad.Count == 0)
                    continue;
                wrong += bad.Count;
                foreach (var r in bad)
                    Console.WriteLine($"  WRONG, want {want}: #{r.RowId} {r.Name} (category {r.StatusCategory}) \"{r.Help}\"");
            }
        }

        Expect(MustBeMitigation, r => DeathLogic.Classify(r.StatusCategory, r.Name, r.Help) == StatusKind.Mitigation, "mitigation");
        Expect(MustBeDebuff, r => DeathLogic.Classify(r.StatusCategory, r.Name, r.Help) == StatusKind.Debuff, "debuff");
        Expect(MustBeOther, r => DeathLogic.Classify(r.StatusCategory, r.Name, r.Help) == StatusKind.Other, "other");
        Expect(MustWeakenEnemy, r => DeathLogic.WeakensEnemy(r.Name, r.Help), "weakens the enemy");

        var kinds = rows.GroupBy(r => DeathLogic.Classify(r.StatusCategory, r.Name, r.Help)).ToDictionary(g => g.Key, g => g.Count());
        Console.WriteLine($"{rows.Count} named status effects: " + string.Join(", ", kinds.Select(k => $"{k.Value} {k.Key}")));
        Console.WriteLine($"{rows.Count(r => DeathLogic.WeakensEnemy(r.Name, r.Help))} weaken an enemy");
        Console.WriteLine(wrong == 0 ? "Every effect on the lists is sorted as expected." : $"{wrong} sorted wrong.");

        if (args.Contains("all"))
        {
            foreach (var g in rows.Where(r => DeathLogic.Classify(r.StatusCategory, r.Name, r.Help) == StatusKind.Mitigation)
                         .GroupBy(r => r.Name).OrderBy(g => g.Key))
                Console.WriteLine($"  {g.Key} ({g.Count()}): {g.First().Help}");
        }

        foreach (var name in args.Where(a => a != "all"))
        {
            foreach (var r in rows.Where(r => r.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).Take(12))
                Console.WriteLine($"  #{r.RowId} {r.Name}: {DeathLogic.Classify(r.StatusCategory, r.Name, r.Help)}, category {r.StatusCategory}, \"{r.Help}\"");
        }
    }
}
