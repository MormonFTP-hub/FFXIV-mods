using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SongSubtitles;

/// <summary>
/// "audit" mode: runs every named song of the game through the plugin's own lyrics search and says what each
/// would get, so misses can be found without playing through the game. Never prints the words themselves.
/// Arguments: songs_en.csv, versions.json, a folder to keep the site's answers in, then any of:
/// --only "text" (songs whose name holds it), --lengths file (every song's length and loop points, from the
/// "lengths" mode: without it a song with one file has no known length here, as on a first hearing),
/// --picks file (what every song gets, as JSON), --entries file (the plugin's Data/entries.json),
/// --silent file (the plugin's Data/silent.json: files measured to hold no singing).
/// </summary>
public static class Audit
{
    public static async Task Run(string[] args)
    {
        var rows = Csv.Parse(File.ReadAllText(args[0])).Where(r => r.Count > 1 && uint.TryParse(r[0], out _)).ToList();
        var versions = new SongVersions(File.ReadAllText(args[1]));
        var cacheDir = args[2];
        Directory.CreateDirectory(cacheDir);
        string? Option(string name)
        {
            var at = Array.IndexOf(args, name, 3);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        }

        var only = Option("--only");
        // --picks <file>: also write, as JSON, what every song would get (numbers and names, no words): the list
        // the timing tool starts from.
        var picksFile = Option("--picks");
        var entriesFile = Option("--entries");

        // --silent <file>: the plugin's Data/silent.json, game files measured to hold no singing.
        var silent = new HashSet<uint>();
        if (Option("--silent") is { } silentFile && File.Exists(silentFile))
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(silentFile));
            foreach (var item in doc.RootElement.EnumerateArray())
                silent.Add(item.GetUInt32());
        }

        var picks = new List<object>();
        var entries = new SortedDictionary<uint, object>();

        // id, seconds, loop start, loop end (tab separated), as the "lengths" and "export" modes write them.
        var shapes = new Dictionary<uint, (double Length, double LoopStart, double LoopEnd)>();
        if (Option("--lengths") is { } lengthsFile)
        {
            foreach (var line in File.ReadLines(lengthsFile))
            {
                var f = line.Split('\t');
                if (f.Length >= 4 && uint.TryParse(f[0], out var songId))
                    shapes[songId] = (Num(f[1]), Num(f[2]), Num(f[3]));
            }
        }

        static double Num(string text) => double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SongSubtitles/0.1.0");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("(FFXIV Dalamud plugin)");
        var requests = 0;

        async Task<List<Candidate>> Query(IReadOnlyList<(string Key, string Value)> parameters)
        {
            var name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(string.Join("&", parameters.Select(p => p.Key + "=" + p.Value))))) + ".json";
            var path = Path.Combine(cacheDir, name);
            if (!File.Exists(path))
            {
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        var json = await http.GetStringAsync(LyricsSearch.Url(parameters));
                        await File.WriteAllTextAsync(path, json);
                        Interlocked.Increment(ref requests);
                        break;
                    }
                    catch when (attempt < 6)
                    {
                        await Task.Delay(4000 * (attempt + 1));
                    }
                }
            }

            return LyricsMatch.ParseSearch(await File.ReadAllTextAsync(path));
        }

        var titleOf = rows.ToDictionary(r => uint.Parse(r[0]), r => r[1]);
        var byTitle = rows.Where(r => r[1].Length > 0 && r[1] != "?" && !r[1].StartsWith("???"))
            .Where(r => only == null || r[1].Contains(only, StringComparison.OrdinalIgnoreCase))
            .GroupBy(r => r[1]).ToList();
        Console.Error.WriteLine($"{byTitle.Count} song names");

        // The plugin's own final rule for one song (LyricsService.Decide): the same call, with the same inputs.
        (LyricsMatch.Verdict Verdict, Candidate? Entry) Decide(uint id, string title, IReadOnlyList<Candidate> found)
        {
            var baseTitle = LyricsMatch.Normalize(LyricsMatch.BaseTitle(title));
            var isCut = baseTitle == LyricsMatch.Normalize(title)
                        || versions.Siblings(id).Any(v => LyricsMatch.Normalize(titleOf.GetValueOrDefault(v.Id) ?? "") == baseTitle);
            var version = versions.Get(id);
            var known = shapes.TryGetValue(id, out var shape);
            var seconds = version?.Length ?? (known ? shape.Length : 0);

            double LengthError(double album) =>
                version != null ? versions.Siblings(id).Min(v => v.AlbumError(album))
                : known && shape.Length > 0 ? SongVersion.AlbumError(shape.Length, shape.LoopStart, shape.LoopEnd, album)
                : -1;

            return LyricsMatch.Choose(found, title, isCut, seconds, album => versions.AlbumFits(id, album), LengthError);
        }

        var results = new ConcurrentDictionary<string, List<Candidate>>();
        using var gate = new SemaphoreSlim(2);
        var done = 0;
        await Task.WhenAll(byTitle.Select(async g =>
        {
            if (g.All(r => LyricsMatch.LooksInstrumental(r[1], r.Count > 5 ? r[5] : "")))
                return;
            await gate.WaitAsync();
            try
            {
                // Songs of one name share one saved answer in the plugin; the search goes on until every one of
                // them that has singing is served.
                var sung = g.Where(r => !LyricsMatch.LooksInstrumental(r[1], r.Count > 5 ? r[5] : "")).Select(r => uint.Parse(r[0])).ToList();
                results[g.Key] = await LyricsSearch.FindAsync(Query, g.Key,
                    list => sung.All(id => Decide(id, g.Key, list) is { Verdict: LyricsMatch.Verdict.Use, Entry.HasSynced: true }));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"{g.Key}: {e.Message}");
            }
            finally
            {
                gate.Release();
                var n = Interlocked.Increment(ref done);
                if (n % 100 == 0)
                    Console.Error.WriteLine($"{n} names, {requests} requests");
            }
        }));

        var counts = new SortedDictionary<string, int>();
        foreach (var g in byTitle.OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var title = g.Key;
            foreach (var row in g)
            {
                var id = uint.Parse(row[0]);
                var comment = row.Count > 5 ? row[5] : "";
                string status;
                Candidate? use = null;
                var found = results.GetValueOrDefault(title) ?? [];
                if (LyricsMatch.LooksInstrumental(title, comment) || silent.Contains(id))
                {
                    status = "NOSINGING";
                }
                else
                {
                    (var verdict, use) = Decide(id, title, found);
                    status = verdict switch
                    {
                        LyricsMatch.Verdict.NoWords => "SITE-SAYS-NO-WORDS",
                        LyricsMatch.Verdict.Nothing => found.Any(c => c.Related && (c.HasSynced || c.HasPlain)) ? "RELATED-NOT-USED" : "NONE",
                        LyricsMatch.Verdict.OtherVersion => "OTHER-LENGTH",
                        _ => use!.HasSynced ? "TIMED" : "UNTIMED",
                    };
                    if (status == "TIMED")
                        entries[id] = new { lrclib = use!.Id, seconds = use.Duration };
                }

                counts[status] = counts.GetValueOrDefault(status) + 1;
                picks.Add(new
                {
                    id, title, comment, status,
                    lrclib = use?.Id ?? 0,
                    seconds = use?.Duration ?? 0,
                    timed = use?.HasSynced ?? false,
                    timeline = versions.TimelineKey(id),
                    length = versions.Get(id)?.Length ?? 0,
                });
                var where = row.Count > 4 ? row[4] : "";
                Console.WriteLine($"{status,-17} #{id,-5} {title}{(comment.Length > 0 ? $" [{comment}]" : "")}  ({(where.Length > 50 ? where[..50] : where)})" +
                                  (use == null ? "" : $"\n      -> #{use.Id} {use.Track} | {use.Artist} | {use.Album} | {use.Duration:F0}s" +
                                                      (use.HasSynced ? "" : $" | {Lines(use.Plain)} lines of words")));
                if (status is "RELATED-NOT-USED" or "OTHER-LENGTH" or "UNTIMED")
                {
                    foreach (var c in found.Where(c => c.Related && (c.HasSynced || c.HasPlain)).Take(8))
                        Console.WriteLine($"         ? #{c.Id} {c.Track} | {c.Artist} | {c.Album} | {c.Duration:F0}s | {(c.HasSynced ? "timed" : "untimed")}");
                }
            }
        }

        static int Lines(string? plain) => (plain ?? "").Split('\n').Count(l => l.Trim().Length > 0);

        if (entriesFile != null)
            await File.WriteAllTextAsync(entriesFile, System.Text.Json.JsonSerializer.Serialize(entries.ToDictionary(e => e.Key.ToString(), e => e.Value)).Replace("},", "},\n") + "\n");

        if (picksFile != null)
            await File.WriteAllTextAsync(picksFile, System.Text.Json.JsonSerializer.Serialize(picks, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine(string.Join(", ", counts.Select(c => $"{c.Key}: {c.Value}")) + $"; {requests} new requests");
    }
}
