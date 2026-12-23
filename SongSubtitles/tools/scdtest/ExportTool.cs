using System;
using System.IO;
using System.Linq;
using Lumina;
using Lumina.Excel.Sheets;
using SongSubtitles;

/// <summary>
/// "export" mode: writes songs of the installed game as .ogg files, named by song number, for listening tools.
/// Arguments: --out folder, then song numbers (or --all). --sqpack for another game folder.
/// </summary>
public static class ExportTool
{
    public static void Run(string[] args)
    {
        string Arg(string name, string fallback)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        var sqpack = Arg("--sqpack", @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack");
        var outDir = Arg("--out", "bgm");
        var all = args.Contains("--all");
        var only = args.Where(a => uint.TryParse(a, out _)).Select(uint.Parse).ToHashSet();
        Directory.CreateDirectory(outDir);

        var game = new GameData(sqpack);
        int written = 0, skipped = 0;
        foreach (var row in game.GetExcelSheet<BGM>()!)
        {
            if (!all && !only.Contains(row.RowId))
                continue;
            var path = row.File.ExtractText();
            if (string.IsNullOrEmpty(path))
                continue;
            var target = Path.Combine(outDir, $"{row.RowId}.ogg");
            if (File.Exists(target))
            {
                written++;
                continue;
            }

            var file = game.GetFile(path);
            var info = file == null ? null : ScdInfo.Parse(file.Data);
            var ogg = info?.ExtractOgg(file!.Data);
            if (ogg == null)
            {
                skipped++;
                continue;
            }

            File.WriteAllBytes(target, ogg);
            // Where the file loops, for tools that play it the way the game does.
            File.AppendAllText(Path.Combine(outDir, "loops.tsv"),
                FormattableString.Invariant($"{row.RowId}\t{info!.Duration:F3}\t{(info.Loops ? info.LoopStart : 0):F3}\t{(info.Loops ? info.LoopEnd : 0):F3}\t{info.Channels}\n"));
            written++;
        }

        Console.WriteLine($"{written} songs in {outDir}, {skipped} could not be read");
    }
}
