using System;
using System.Collections.Generic;
using System.Linq;
using Lumina;
using Lumina.Excel.Sheets;
using SongSubtitles;

if (args.Length > 0 && args[0] == "selftest")
{
    Environment.ExitCode = await SelfTest.Run();
    return;
}

if (args.Length > 0 && args[0] == "match")
{
    await MatchTest.Run(args.Skip(1).ToArray());
    return;
}

if (args.Length > 0 && args[0] == "disasm")
{
    Disasm.Run(args.Skip(1).ToArray());
    return;
}

if (args.Length > 0 && args[0] == "audit")
{
    await Audit.Run(args.Skip(1).ToArray());
    return;
}

if (args.Length > 0 && args[0] == "sheets")
{
    TimingSheets.Run(args.Skip(1).ToArray());
    return;
}

if (args.Length > 0 && args[0] == "special")
{
    SheetDump.Run(args.Skip(1).ToArray());
    return;
}

if (args.Length > 0 && args[0] == "versions")
{
    await MatchTest.Versions(args.Skip(1).ToArray());
    return;
}

if (args.Length > 0 && args[0] == "survey")
{
    await SurveyTool.Run(args.Skip(1).ToArray());
    return;
}

if (args.Length > 0 && args[0] == "words")
{
    await WordsTool.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "export")
{
    ExportTool.Run(args.Skip(1).ToArray());
    return;
}

if (args.Length > 0 && args[0] == "align")
{
    await AlignTool.Run(args.Skip(1).ToArray());
    return;
}

// duty <songs_en.csv> "<duty or zone name>" [...]: the songs the plugin would get ready on entering it.
if (args.Length > 2 && args[0] == "duty")
{
    var list = SongSubtitles.Csv.Parse(System.IO.File.ReadAllText(args[1])).Where(r => r.Count > 4 && uint.TryParse(r[0], out _)).ToList();
    foreach (var place in args.Skip(2))
    {
        var hits = list.Where(r => SongSubtitles.LyricsMatch.PlaysIn(r[4], place)).ToList();
        Console.WriteLine($"{place}: {hits.Count} songs");
        foreach (var r in hits)
            Console.WriteLine($"  {r[0],6}  {r[1]}  [{r[4]}]");
    }

    return;
}

// "lengths <sqpack> <out.tsv>": every song's length and loop points (id, seconds, loop start, loop end), for "audit".
if (args.Length > 2 && args[0] == "lengths")
{
    var data = new GameData(args[1]);
    using var writer = new System.IO.StreamWriter(args[2]);
    var count = 0;
    foreach (var row in data.GetExcelSheet<BGM>()!)
    {
        var path = row.File.ExtractText();
        var file = string.IsNullOrEmpty(path) ? null : data.GetFile(path);
        var info = file == null ? null : ScdInfo.Parse(file.Data);
        if (info is not { Duration: > 0 })
            continue;
        writer.WriteLine(FormattableString.Invariant($"{row.RowId}\t{info.Duration:F3}\t{(info.Loops ? info.LoopStart : 0):F3}\t{(info.Loops ? info.LoopEnd : 0):F3}"));
        count++;
    }

    Console.WriteLine($"{count} songs");
    return;
}

var sqpack = args.Length > 0 ? args[0] : @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack";
var only = args.Skip(1).Select(uint.Parse).ToHashSet();

var game = new GameData(sqpack);
var sheet = game.GetExcelSheet<BGM>()!;

int total = 0, missing = 0, unread = 0, noPages = 0, looping = 0, offPage = 0;
var versions = new SortedDictionary<string, int>();
foreach (var row in sheet)
{
    var path = row.File.ExtractText();
    if (string.IsNullOrEmpty(path) || (only.Count > 0 && !only.Contains(row.RowId)))
        continue;
    total++;
    var file = game.GetFile(path);
    if (file == null)
    {
        missing++;
        continue;
    }

    var info = ScdInfo.Parse(file.Data);
    if (info == null)
    {
        unread++;
        Console.WriteLine($"{row.RowId,5}  UNREAD  {path}");
        continue;
    }

    var key = $"codec {info.Codec} ogg v{info.OggVersion}";
    versions[key] = versions.GetValueOrDefault(key) + 1;
    if (info.Duration <= 0)
        noPages++;
    if (info.Loops)
        looping++;
    if (info.RawLoopEnd > 0 && !info.LoopOnPage)
        offPage++;

    if (only.Count > 0 || info.Duration <= 0 || (info.RawLoopEnd > 0 && !info.LoopOnPage))
    {
        Console.WriteLine($"{row.RowId,5}  {info.Duration,7:F1}s  loop {(info.Loops ? $"{info.LoopStart:F2}-{info.LoopEnd:F2}" : "no"),-16} " +
                          $"raw {info.RawLoopStart}-{info.RawLoopEnd} onPage={info.LoopOnPage} {key} restart={!row.DisableRestart}  {path}");
    }
}

Console.WriteLine($"{total} songs, {missing} not installed, {unread} unreadable, {noPages} without a length, {looping} loop, {offPage} loop points off a page");
foreach (var (k, v) in versions)
    Console.WriteLine($"  {k}: {v}");
