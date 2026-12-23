using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;
using WipeTally;

/// <summary>The game's own lists: what an action or an effect is called, and what an effect does.</summary>
public sealed class GameSheets
{
    private const string Sqpack = @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack";

    private readonly Dictionary<uint, string> actions = new();
    private readonly Dictionary<uint, (StatusKind Kind, bool Weakens, bool Cleansable, string Name)> effects = new();
    private readonly Dictionary<uint, string> jobs = new();

    public GameSheets()
    {
        var game = new GameData(Sqpack, new LuminaOptions { DefaultExcelLanguage = Language.English });
        foreach (var a in game.GetExcelSheet<Lumina.Excel.Sheets.Action>()!)
        {
            var name = a.Name.ExtractText();
            if (name.Length > 0 && !name.Equals("attack", StringComparison.OrdinalIgnoreCase) && name != "攻撃")
                actions[a.RowId] = char.ToUpperInvariant(name[0]) + name[1..];
        }

        foreach (var s in game.GetExcelSheet<Status>()!)
        {
            var name = s.Name.ExtractText();
            if (name.Length > 0)
                effects[s.RowId] = (DeathLogic.Classify(s.StatusCategory, name, s.Description.ExtractText()),
                    DeathLogic.WeakensEnemy(name, s.Description.ExtractText()), s.CanDispel, name);
        }

        foreach (var j in game.GetExcelSheet<ClassJob>()!)
            jobs[j.RowId] = j.Abbreviation.ExtractText();
    }

    public string Action(uint id) => actions.GetValueOrDefault(id, "");
    public IReadOnlyDictionary<uint, string> Actions => actions;
    public string Job(uint id) => jobs.GetValueOrDefault(id, "");

    public bool Effect(uint id, out (StatusKind Kind, bool Weakens, bool Cleansable, string Name) info) => effects.TryGetValue(id, out info);
}
