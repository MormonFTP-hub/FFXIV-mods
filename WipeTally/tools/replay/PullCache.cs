using System.Text.Json;

/// <summary>
/// Every pull in the logs. Reading them takes a while, so what comes out is kept (outside the repository: it holds the
/// names of players) and used again until a log or the reader changes. Three logs are read at a time. The log uploader
/// throws old logs away; what was read from those is kept and still used.
/// </summary>
public static class PullCache
{
    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true };

    private const string Home = @"E:\wipetally-logs";

    /// <summary>Only what is kept already: for comparing runs while a log is still being written.</summary>
    public static bool Frozen;

    public static List<ReplayedPull> Read(string folder)
    {
        // Other people's logs are kept apart from your own.
        var cache = Directory.CreateDirectory(Directory.Exists(Home) ? Path.Combine(Home, folder.EndsWith("FFXIVLogs", StringComparison.OrdinalIgnoreCase) ? "pulls" : "pulls_other") : Path.Combine(Path.GetTempPath(), "wipetally-replay")).FullName;
        var readerMark = SourceMark();
        var files = Directory.GetFiles(folder, "*.log", SearchOption.AllDirectories);
        if (folder.EndsWith("FFXIVLogs", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(Home, "raw")))
            files = [.. files, .. Directory.GetFiles(Path.Combine(Home, "raw"), "*.gz").Where(g => !files.Any(f => Night(f) == Night(g)))];
        if (!folder.EndsWith("FFXIVLogs", StringComparison.OrdinalIgnoreCase))
            files = [.. files, .. Directory.GetFiles(folder, "*.log.gz", SearchOption.AllDirectories)];
        if (Frozen)
        {
            var own = folder.EndsWith("FFXIVLogs", StringComparison.OrdinalIgnoreCase);
            var saved = own
                ? Directory.GetFiles(cache, "*Network_*.json").GroupBy(Night).Select(n => n.OrderByDescending(File.GetLastWriteTime).First())
                : files.SelectMany(f => Directory.GetFiles(cache, $"{Path.GetFileName(f)}.{new FileInfo(f).Length}.*.json").OrderByDescending(File.GetLastWriteTime).Take(1)).Distinct();
            return saved.SelectMany(path =>
            {
                using var o = File.OpenRead(path);
                return JsonSerializer.Deserialize<List<ReplayedPull>>(o, Options)!;
            }).OrderBy(p => p.Start).ToList();
        }

        var sheets = new Lazy<GameSheets>(() => new GameSheets());
        var all = new List<ReplayedPull>[files.Length];
        Parallel.For(0, files.Length, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            var info = new FileInfo(files[i]);
            var kept = Path.Combine(cache, $"{info.Name}.{info.Length}.{readerMark}.json");
            if (File.Exists(kept))
            {
                using var o = File.OpenRead(kept);
                all[i] = JsonSerializer.Deserialize<List<ReplayedPull>>(o, Options)!;
                return;
            }

            var log = new ActLog(sheets.Value);
            log.Read(files[i]);
            foreach (var old in Directory.GetFiles(cache, info.Name + ".*"))
                File.Delete(old);
            using (var o = File.Create(kept))
                JsonSerializer.Serialize(o, log.Pulls, Options);
            all[i] = log.Pulls;
        });

        // Your own logs that are gone since, and of which no copy was kept either: what was read from them.
        if (folder.EndsWith("FFXIVLogs", StringComparison.OrdinalIgnoreCase))
        {
            var there = files.Select(Night).ToHashSet();
            foreach (var night in Directory.GetFiles(cache, "*Network_*.json").GroupBy(Night).Where(n => !there.Contains(n.Key)))
            {
                using var o = File.OpenRead(night.OrderByDescending(File.GetLastWriteTime).First());
                all = [.. all, JsonSerializer.Deserialize<List<ReplayedPull>>(o, Options)!];
            }
        }

        return all.SelectMany(p => p).OrderBy(p => p.Start).ToList();
    }

    /// <summary>Which evening's log a file is or came from ("Network_30307_20261219"), whatever the uploader called it.</summary>
    private static string Night(string file) => System.Text.RegularExpressions.Regex.Match(Path.GetFileName(file), @"Network_\d+_\d+").Value;

    /// <summary>Changes when the log reader does.</summary>
    private static string SourceMark()
    {
        var here = Path.Combine(AppContext.BaseDirectory, "..", "..", "..");
        var text = string.Concat(new[] { "ActLog.cs", "GameSheets.cs", "../../WipeTally/PullLog.cs", "../../WipeTally/DeathLogic.cs" }
            .Select(f => File.ReadAllText(Path.Combine(here, f))));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..10];
    }
}
