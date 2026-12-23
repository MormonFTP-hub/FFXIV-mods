using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Lumina;
using Lumina.Excel.Sheets;
using SongSubtitles;

/// <summary>
/// "special" mode: lists the songs the game marks as layered (BGM sheet column SpecialMode), with the layout of
/// their files: how many audio entries and channels each has. Arguments: [sqpack] [songs_en.csv]
/// </summary>
public static class SheetDump
{
    public static void Run(string[] args)
    {
        var sqpack = args.Length > 0 ? args[0] : @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack";
        var names = new Dictionary<uint, List<string>>();
        if (args.Length > 1)
        {
            foreach (var row in Csv.Parse(File.ReadAllText(args[1])))
            {
                if (row.Count > 5 && uint.TryParse(row[0], out var id))
                    names[id] = row;
            }
        }

        var game = new GameData(sqpack);
        var counts = new SortedDictionary<int, int>();
        foreach (var row in game.GetExcelSheet<BGM>()!)
        {
            var path = row.File.ExtractText();
            if (string.IsNullOrEmpty(path))
                continue;
            counts[row.SpecialMode] = counts.GetValueOrDefault(row.SpecialMode) + 1;
            if (row.SpecialMode == 0)
                continue;

            var file = game.GetFile(path);
            var info = file == null ? null : ScdInfo.Parse(file.Data);
            var n = names.GetValueOrDefault(row.RowId);
            Console.WriteLine(
                $"{row.RowId,5} mode {row.SpecialMode}  {(info == null ? "unreadable" : $"{info.Channels} ch, {info.Duration,5:F0}s")}  " +
                $"{(n == null ? "?" : n[1])}{(n != null && n[3].Length > 0 ? $"  <special: {n[3]}>" : "")}" +
                $"{(n != null && n[5].Length > 0 ? $"  [{n[5]}]" : "")}{(n != null && n[4].Length > 0 ? $"  ({(n[4].Length > 50 ? n[4][..50] : n[4])})" : "")}");
        }

        Console.WriteLine(string.Join(", ", counts.Select(c => $"mode {c.Key}: {c.Value} songs")));
    }
}

/// <summary>
/// "sheets" mode: prints the game's music timing sheets (standby time, fades between scenes, scene flags), the
/// numbers the game's music players go by when a song is replaced and comes back. Argument: [sqpack]
/// </summary>
public static class TimingSheets
{
    public static void Run(string[] args)
    {
        var sqpack = args.Length > 0 ? args[0] : @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack";
        var game = new GameData(sqpack);
        Dump(game.GetExcelSheet<BGMSystemDefine>()!);
        Dump(game.GetExcelSheet<BGMScene>()!);
        Dump(game.GetExcelSheet<BGMFadeType>()!);
        Dump(game.GetExcelSheet<BGMFade>()!);
    }

    private static void Dump<T>(Lumina.Excel.ExcelSheet<T> sheet) where T : struct, Lumina.Excel.IExcelRow<T>
    {
        Console.WriteLine($"== {typeof(T).Name}");
        var props = typeof(T).GetProperties().Where(p => p.Name is not ("RowId" or "ExcelPage" or "RowOffset")).ToArray();
        foreach (var row in sheet)
        {
            var parts = props.Select(p =>
            {
                object? v;
                try { v = p.GetValue(row); } catch { v = "?"; }
                var rowId = v?.GetType().GetProperty("RowId")?.GetValue(v);
                return $"{p.Name}={rowId ?? v}";
            });
            Console.WriteLine($"{row.RowId,4}  {string.Join("  ", parts)}");
        }
    }
}
