using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace SongSubtitles;

/// <summary>
/// Line times for one song whose words exist without times: where the words are read from, the game file the
/// times were made on, and per line a start time (seconds into that file; -1 = this line is not heard) and a
/// check number (see <see cref="WordsSource.LineHash"/>).
/// </summary>
public sealed record SongTiming(string Source, uint File, IReadOnlyList<double> Times, IReadOnlyList<int> Hashes);

/// <summary>
/// The table of ready-made timings that ships with the plugin (Data/timings.json). It is made by a tool
/// (tools/timing) that lines the words up against the game's own audio; it holds no words, only numbers.
/// Keyed by the song's timeline (see <see cref="SongVersions.TimelineKey"/>), so one entry serves every cut.
/// No Dalamud types here, so the tools project can test it.
/// </summary>
public sealed class SongTimings
{
    private readonly Dictionary<uint, SongTiming> byTimeline = new();

    public SongTimings(string json)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var entry in doc.RootElement.EnumerateObject())
        {
            if (!uint.TryParse(entry.Name, out var id))
                continue;
            var e = entry.Value;
            byTimeline[id] = new SongTiming(
                e.GetProperty("source").GetString() ?? "",
                e.GetProperty("file").GetUInt32(),
                e.GetProperty("times").EnumerateArray().Select(t => t.GetDouble()).ToList(),
                e.GetProperty("hashes").EnumerateArray().Select(h => h.GetInt32()).ToList());
        }
    }

    public int Count => byTimeline.Count;

    public SongTiming? Get(uint timelineKey) => byTimeline.GetValueOrDefault(timelineKey);
}
