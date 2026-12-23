using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Lumina;
using Lumina.Excel.Sheets;
using SongSubtitles;

/// <summary>
/// "survey" mode: looks every song of the game's list up on LRCLIB the way the plugin does and writes, per song,
/// what the plugin would show: timed words, words without times, another arrangement's words, or nothing.
/// Arguments: --songs songs_en.csv, --versions versions.json, --out folder (answers are kept in its cache folder,
/// so a second run asks the site nothing), --delay milliseconds between requests, --sqpack.
/// Prints counts, never the words.
/// </summary>
public static class SurveyTool
{
    public sealed record Row(
        uint Id, string Title, string Comment, string Where, double Seconds, string Status,
        long PickId, string PickArtist, string PickAlbum, double PickSeconds, int TimedLines, int Related, int Found);

    private sealed class CacheFile
    {
        public string Title { get; set; } = "";
        public DateTime FetchedUtc { get; set; }
        public List<Candidate> Candidates { get; set; } = [];
    }

    public static async Task Run(string[] args)
    {
        string Arg(string name, string fallback)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var sqpack = Arg("--sqpack", @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack");
        var songsPath = Arg("--songs", Path.Combine(appData, "XIVLauncher", "pluginConfigs", "SongSubtitles", "songs_en.csv"));
        var versionsPath = Arg("--versions", "versions.json");
        var outDir = Arg("--out", "survey");
        var delay = int.Parse(Arg("--delay", "350"));
        var cacheDir = Path.Combine(outDir, "cache");
        Directory.CreateDirectory(cacheDir);

        var versions = new SongVersions(File.ReadAllText(versionsPath));
        var game = new GameData(sqpack);
        var bgm = game.GetExcelSheet<BGM>()!;

        var songs = new List<(uint Id, string Title, string Comment, string Where, double Seconds)>();
        foreach (var row in Csv.Parse(File.ReadAllText(songsPath)))
        {
            if (row.Count < 2 || !uint.TryParse(row[0], out var id))
                continue;
            var title = row[1].Trim();
            if (title.Length == 0 || title.Equals("None", StringComparison.OrdinalIgnoreCase))
                continue;
            var path = bgm.GetRowOrDefault(id)?.File.ExtractText();
            if (string.IsNullOrEmpty(path))
                continue;
            var file = game.GetFile(path);
            var info = file == null ? null : ScdInfo.Parse(file.Data);
            if (info == null)
                continue;
            songs.Add((id, title, row.Count > 5 ? row[5] : "", row.Count > 4 ? row[4] : "", info.Duration));
        }

        var titleOf = songs.ToDictionary(s => s.Id, s => s.Title);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SongSubtitles/0.1.0");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("(FFXIV Dalamud plugin)");

        var rows = new List<Row>();
        var groups = songs.GroupBy(s => s.Title).OrderBy(g => g.Min(s => s.Id)).ToList();
        int asked = 0, done = 0;
        foreach (var group in groups)
        {
            var title = group.Key;
            done++;

            List<Candidate>? candidates = null;
            var needsSearch = group.Any(s => !LyricsMatch.LooksInstrumental(title, s.Comment));
            if (needsSearch)
            {
                var cachePath = Path.Combine(cacheDir, SafeName(title).ToLowerInvariant() + ".json");
                if (File.Exists(cachePath))
                {
                    candidates = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(cachePath))?.Candidates;
                }
                else
                {
                    try
                    {
                        candidates = await Search(http, title, delay, () => asked++);
                        File.WriteAllText(cachePath, JsonSerializer.Serialize(
                            new CacheFile { Title = title, FetchedUtc = DateTime.UtcNow, Candidates = candidates }));
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine($"  \"{title}\": {e.Message}");
                    }
                }
            }

            foreach (var s in group)
            {
                if (LyricsMatch.LooksInstrumental(title, s.Comment))
                {
                    rows.Add(new Row(s.Id, title, s.Comment, s.Where, s.Seconds, "NamedInstrumental", 0, "", "", 0, 0, 0, 0));
                    continue;
                }

                if (candidates == null)
                {
                    rows.Add(new Row(s.Id, title, s.Comment, s.Where, s.Seconds, "Error", 0, "", "", 0, 0, 0, 0));
                    continue;
                }

                var baseTitle = LyricsMatch.Normalize(LyricsMatch.BaseTitle(title));
                var isCut = baseTitle == LyricsMatch.Normalize(title)
                            || versions.Siblings(s.Id).Any(v => LyricsMatch.Normalize(titleOf.GetValueOrDefault(v.Id) ?? "") == baseTitle);
                var pick = LyricsMatch.Pick(candidates, title, s.Seconds, allowBaseTitle: isCut);
                var related = candidates.Count(c => c.Related);
                string status;
                var timed = 0;
                if (pick == null)
                {
                    status = "NotFound";
                }
                else if (!versions.AlbumFits(s.Id, pick.Duration))
                {
                    status = "OtherVersion";
                }
                else
                {
                    timed = Lrc.Parse(pick.Synced).Count(l => l.Text.Length > 0);
                    status = timed > 0 ? "Synced" : "PlainOnly";
                }

                rows.Add(new Row(s.Id, title, s.Comment, s.Where, s.Seconds, status, pick?.Id ?? 0, pick?.Artist ?? "",
                    pick?.Album ?? "", pick?.Duration ?? 0, timed, related, candidates.Count));
            }

            if (done % 50 == 0)
                Console.WriteLine($"{done} of {groups.Count} names, {asked} requests");
        }

        File.WriteAllText(Path.Combine(outDir, "survey.json"),
            JsonSerializer.Serialize(rows.OrderBy(r => r.Id), new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"{rows.Count} songs, {groups.Count} names, {asked} requests");
        foreach (var g in rows.GroupBy(r => r.Status).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  {g.Key}: {g.Count()} songs, {g.Select(r => r.Title).Distinct().Count()} names");
    }

    /// <summary>The same three questions the plugin asks, in the same order.</summary>
    private static async Task<List<Candidate>> Search(HttpClient http, string title, int delay, System.Action count)
    {
        var found = await Query(http, "track_name", title, delay, count);
        var baseTitle = LyricsMatch.BaseTitle(title);
        if (LyricsMatch.Pick(found, title, 0) == null && baseTitle.Length > 0 && baseTitle != title)
            found = LyricsMatch.Merge(found, await Query(http, "track_name", baseTitle, delay, count));
        if (LyricsMatch.Pick(found, title, 0) == null)
            found = LyricsMatch.Merge(found, await Query(http, "q", $"{baseTitle} final fantasy xiv", delay, count));
        return found.Where(c => c.Related || LyricsMatch.TitleMatches(c, title)).Take(25).ToList();
    }

    private static async Task<List<Candidate>> Query(HttpClient http, string key, string value, int delay, System.Action count)
    {
        for (var attempt = 1; ; attempt++)
        {
            await Task.Delay(delay * attempt);
            count();
            try
            {
                var json = await http.GetStringAsync($"https://lrclib.net/api/search?{key}={Uri.EscapeDataString(value)}");
                return LyricsMatch.ParseSearch(json);
            }
            catch (Exception) when (attempt < 4)
            {
                await Task.Delay(3000 * attempt);
            }
        }
    }

    private static string SafeName(string title)
    {
        var bad = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(title.Length);
        foreach (var c in title)
            sb.Append(Array.IndexOf(bad, c) >= 0 ? '_' : c);
        var name = sb.ToString().Trim().TrimEnd('.');
        return name.Length > 80 ? name[..80] : name;
    }
}
