using System.Text.Json;

/// <summary>
/// Every pull in the logs. Reading them takes a while, so what comes out is kept (in the temp folder) and used again
/// until a log or the reader changes. Three logs are read at a time.
/// </summary>
public static class PullCache
{
    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true };

    public static List<ReplayedPull> Read(string folder)
    {
        var cache = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "wipetally-replay")).FullName;
        var readerMark = SourceMark();
        var files = Directory.GetFiles(folder, "*.log", SearchOption.AllDirectories);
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
        return all.SelectMany(p => p).OrderBy(p => p.Start).ToList();
    }

    /// <summary>Changes when the log reader does.</summary>
    private static string SourceMark()
    {
        var here = Path.Combine(AppContext.BaseDirectory, "..", "..", "..");
        var text = string.Concat(new[] { "ActLog.cs", "GameSheets.cs", "../../WipeTally/PullLog.cs", "../../WipeTally/DeathLogic.cs" }
            .Select(f => File.ReadAllText(Path.Combine(here, f))));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..10];
    }
}
