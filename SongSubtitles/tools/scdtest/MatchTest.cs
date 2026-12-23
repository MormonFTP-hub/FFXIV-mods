using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using SongSubtitles;

/// <summary>
/// "match" mode: looks song names up on LRCLIB the way the plugin does and prints which entry it would use
/// (never the words themselves). Arguments: song names, each optionally followed by "=seconds" for the game's length.
/// </summary>
public static class MatchTest
{
    public static async Task Run(string[] titles)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SongSubtitles/0.1.0");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("(FFXIV Dalamud plugin)");

        foreach (var arg in titles)
        {
            var parts = arg.Split('=');
            var title = parts[0];
            var seconds = parts.Length > 1 ? double.Parse(parts[1]) : 0;

            var requests = 0;
            var keep = await LyricsSearch.FindAsync(async parameters =>
            {
                requests++;
                return LyricsMatch.ParseSearch(await http.GetStringAsync(LyricsSearch.Url(parameters)));
            }, title);
            var found = keep;
            var pick = LyricsMatch.Pick(keep, title, seconds);
            if (pick == null)
            {
                Console.WriteLine($"{title,-34} NO PICK  ({found.Count} found, {keep.Count} kept, {keep.Count(c => c.Related)} FFXIV, {requests} requests)");
                continue;
            }

            var lines = Lrc.Parse(pick.Synced);
            var sung = lines.Where(l => l.Text.Length > 0).ToList();
            Console.WriteLine(
                $"{title,-34} #{pick.Id} {pick.Artist} | {pick.Album} | {pick.Duration:F0}s | " +
                $"{(pick.HasSynced ? $"{sung.Count} timed lines, first at {(sung.Count > 0 ? sung[0].Time : 0):F1}s, last at {(sung.Count > 0 ? sung[^1].Time : 0):F1}s" : "no times")} " +
                $"({keep.Count} kept, {requests} requests)");
            await Task.Delay(300);
        }
    }

    /// <summary>
    /// "versions" mode: for each song name, the entry the plugin would pick and, for every version of the song, how
    /// far its clock is moved and when its first line then shows. Arguments: versions.json, songs_en.csv, song names.
    /// </summary>
    public static async Task Versions(string[] args)
    {
        var versions = new SongVersions(System.IO.File.ReadAllText(args[0]));
        var rows = Csv.Parse(System.IO.File.ReadAllText(args[1]));
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SongSubtitles/0.1.0");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("(FFXIV Dalamud plugin)");

        foreach (var title in args.Skip(2))
        {
            var found = await Query(http, "track_name", title);
            var pick = LyricsMatch.Pick(found, title, 0);
            if (pick == null)
            {
                Console.WriteLine($"{title}: no entry picked");
                continue;
            }

            var times = Lrc.Parse(pick.Synced).Where(l => l.Text.Length > 0).Select(l => l.Time).ToList();
            Console.WriteLine($"{title}: #{pick.Id} {pick.Album}, {pick.Duration:F0}s, {times.Count} timed lines from {times.FirstOrDefault():F1}s to {times.LastOrDefault():F1}s");
            foreach (var row in rows.Where(r => r.Count > 1 && uint.TryParse(r[0], out _) && LyricsMatch.Normalize(LyricsMatch.BaseTitle(r[1])) == LyricsMatch.Normalize(LyricsMatch.BaseTitle(title))))
            {
                var id = uint.Parse(row[0]);
                var comment = row.Count > 5 ? row[5] : "";
                var where = row.Count > 4 ? row[4] : "";
                var version = versions.Get(id);
                var baseTitle = LyricsMatch.Normalize(LyricsMatch.BaseTitle(row[1]));
                var isCut = baseTitle == LyricsMatch.Normalize(row[1])
                            || versions.Siblings(id).Any(v => rows.Any(r => r.Count > 1 && r[0] == v.Id.ToString() && LyricsMatch.Normalize(r[1]) == baseTitle));
                var own = LyricsMatch.Pick(found, row[1], 0, allowBaseTitle: isCut);
                var note = LyricsMatch.LooksInstrumental(row[1], comment) ? "no singing: no subtitles"
                    : own == null ? "own arrangement by name: no words picked"
                    : !versions.AlbumFits(id, own.Duration) ? "another arrangement by length: no words unless picked by hand"
                    : version == null ? "the song's only version: words from 0:00"
                    : Describe(versions, version, own.Duration, Lrc.Parse(own.Synced).Where(l => l.Text.Length > 0).Select(l => l.Time).ToList());
                Console.WriteLine($"  #{id,-5} {row[1]}{(comment.Length > 0 ? $" [{comment}]" : "")}  ({(where.Length > 60 ? where[..60] : where)})\n         {note}");
            }

            await Task.Delay(300);
        }
    }

    private static string Describe(SongVersions versions, SongVersion version, double albumSeconds, List<double> times)
    {
        var reference = versions.Reference(version.Id, albumSeconds)!;
        var shift = versions.LyricOffset(version.Id, albumSeconds);
        // The first line this version reaches: lines before its start never show (until the loop comes round).
        var first = times.Where(t => t >= shift).Select(t => (double?)t).FirstOrDefault();
        var lineNumber = first == null ? 0 : times.IndexOf(first.Value) + 1;
        return $"words timed to #{reference.Id}; this file starts {shift:F1}s into it ({version.Length:F0}s long, match {version.Score:F2}); " +
               (first == null ? "past the last line" : $"first line shown: line {lineNumber} of {times.Count}, {first.Value - shift:F1}s after the song starts");
    }

    private static async Task<List<Candidate>> Query(HttpClient http, string key, string value)
    {
        var json = await http.GetStringAsync($"https://lrclib.net/api/search?{key}={Uri.EscapeDataString(value)}");
        return LyricsMatch.ParseSearch(json);
    }
}
