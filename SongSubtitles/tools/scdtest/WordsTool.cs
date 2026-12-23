using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SongSubtitles;

/// <summary>
/// "words" mode: reads each song's words from its source with the plugin's own reader and writes them to text
/// files for the timing tool (tools/timing). Arguments: a list (JSON: [{ "key": "...", "source": "wiki:..." }]) and
/// a folder. Prints counts only, never the words.
/// "words check timings.json folder" instead checks a finished table against the sources.
/// </summary>
public static class WordsTool
{
    public static async Task Run(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("words <list.json> <folder>");
            return;
        }

        var check = args[0] == "check" && args.Length >= 3;
        var folder = check ? args[2] : args[1];
        Directory.CreateDirectory(folder);
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SongSubtitles/0.3 (FFXIV Dalamud plugin)");

        async Task<List<string>> Read(string source)
        {
            var url = WordsSource.Url(source);
            if (url == null)
                return [];
            var saved = Path.Combine(folder, "src_" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url)))[..16] + ".json");
            if (!File.Exists(saved))
            {
                try
                {
                    await File.WriteAllTextAsync(saved, await http.GetStringAsync(url));
                }
                catch (HttpRequestException e)
                {
                    Console.WriteLine($"   could not read {source}: {e.StatusCode}");
                    return [];
                }

                await Task.Delay(400);
            }

            return WordsSource.Lines(source, await File.ReadAllTextAsync(saved));
        }

        if (check)
        {
            // The finished table, read the way the plugin reads it: how many lines each song would show.
            var table = new SongTimings(await File.ReadAllTextAsync(args[1]));
            using var raw = JsonDocument.Parse(await File.ReadAllTextAsync(args[1]));
            int good = 0, bad = 0;
            foreach (var entry in raw.RootElement.EnumerateObject())
            {
                var timing = table.Get(uint.Parse(entry.Name));
                if (timing == null)
                {
                    Console.WriteLine($"{entry.Name,-8} NOT READ by the plugin's table reader");
                    bad++;
                    continue;
                }

                var words = await Read(timing.Source);
                var shown = WordsSource.Apply(words, timing.Times, timing.Hashes);
                var inOrder = shown != null && shown.Zip(shown.Skip(1)).All(p => p.First.Time <= p.Second.Time);
                Console.WriteLine($"{entry.Name,-8} {(shown == null ? "NO LINES" : $"{shown.Count,3} of {words.Count,3} lines shown, {shown[0].Time,6:F1}s to {shown[^1].Time,6:F1}s{(inOrder ? "" : "  OUT OF ORDER")}")}  {WordsSource.Describe(timing.Source)}");
                if (shown == null || !inOrder)
                    bad++;
                else
                    good++;
            }

            Console.WriteLine($"{good} songs fine, {bad} not");
            return;
        }

        using var list = JsonDocument.Parse(await File.ReadAllTextAsync(args[0]));
        foreach (var item in list.RootElement.EnumerateArray())
        {
            var key = item.GetProperty("key").GetString()!;
            var source = item.GetProperty("source").GetString()!;
            var lines = await Read(source);
            await File.WriteAllTextAsync(Path.Combine(folder, key + ".txt"), string.Join("\n", lines), new UTF8Encoding(false));
            if (source.StartsWith(WordsSource.TimedEntry, StringComparison.Ordinal))
            {
                // The album's own time for each line and the album track's length: numbers for the timing tool.
                var saved = Path.Combine(folder, "src_" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(WordsSource.Url(source)!)))[..16] + ".json");
                var (timed, seconds) = File.Exists(saved) ? WordsSource.TimedLines(await File.ReadAllTextAsync(saved)) : ([], 0);
                await File.WriteAllTextAsync(Path.Combine(folder, key + ".times.json"),
                    JsonSerializer.Serialize(new { seconds, times = timed.Select(l => l.Time).ToArray() }));
            }

            var odd = lines.Count(l => l.IndexOfAny(['{', '}', '[', ']', '<', '>', '|', '=']) >= 0);
            var letters = lines.Sum(l => l.Count(char.IsLetter));
            var latin = lines.Sum(l => l.Count(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z'));
            Console.WriteLine($"{key,-8} {lines.Count,4} lines  {(letters == 0 ? 0 : 100 * latin / letters),3}% latin  {(odd > 0 ? odd + " with markup left  " : "")}{source}");
        }
    }
}
