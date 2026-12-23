using System;
using System.Collections.Generic;
using System.Text.Json;

namespace SongSubtitles;

/// <summary>The entry of the lyrics site a song's words are read from, and that album track's length.</summary>
public sealed record SongEntry(long Lrclib, double Seconds);

/// <summary>
/// A measured correction for one entry of the lyrics site: its times were compared, line by line, with where the
/// lines are heard in the game file <see cref="File"/>. <see cref="Shift"/> is what to add to that file's own
/// clock to get the entry's time (positive = the entry's words come sooner than its own times say).
/// <see cref="Steps"/>: on a few songs the game's cut has some bars more or less than the album's along the way;
/// from each step's time (in the entry's own times) on, its shift holds instead.
/// </summary>
public sealed record LyricShift(long Lrclib, double Seconds, uint File, double Shift, IReadOnlyList<(double From, double Shift)> Steps)
{
    /// <summary>The shift for a line the entry times at <paramref name="entryTime"/>.</summary>
    public double At(double entryTime)
    {
        var shift = Shift;
        foreach (var step in Steps)
        {
            if (entryTime < step.From)
                break;
            shift = step.Shift;
        }

        return shift;
    }

    /// <summary>
    /// The entry's lines with their times moved onto <see cref="File"/>'s own clock (a line sung before that
    /// file begins is left out).
    /// </summary>
    public List<LyricLine> OnFile(IEnumerable<LyricLine> lines)
    {
        var moved = new List<LyricLine>();
        foreach (var line in lines)
        {
            var time = line.Time - At(line.Time);
            if (time >= -0.3)
                moved.Add(line with { Time = Math.Max(0, time) });
        }

        // Steps move whole stretches, and never past each other; a stable sort all the same.
        var order = 0;
        var keyed = moved.ConvertAll(l => (Line: l, Order: order++));
        keyed.Sort((a, b) => a.Line.Time != b.Line.Time ? a.Line.Time.CompareTo(b.Line.Time) : a.Order.CompareTo(b.Order));
        return keyed.ConvertAll(k => k.Line);
    }
}

/// <summary>
/// Three small tables that ship with the plugin, numbers only:
/// Data/entries.json, made by tools/scdtest "audit": per song, the entry the plugin's own search ends up with, so
/// a song heard for the first time costs one request instead of a search.
/// Data/shifts.json, made by tools/timing "calib": per timeline, how far an entry's times are off from the game's
/// own audio. The soundtrack album is mastered with a little silence in front, or cut differently, so times made
/// on the album run a steady second or two late on many songs.
/// Data/silent.json, made by tools/timing "voices": game files measured to hold no singing. The album version of
/// such a song is sung and has words on the lyrics site, but the file the game plays is the tune alone.
/// No Dalamud types here, so the tools project can test it.
/// </summary>
public sealed class SongEntries
{
    private readonly Dictionary<uint, SongEntry> entries = new();
    private readonly Dictionary<uint, List<LyricShift>> shifts = new();
    private readonly HashSet<uint> silent = [];

    public SongEntries(string entriesJson, string shiftsJson, string silentJson = "[]")
    {
        using (var doc = JsonDocument.Parse(silentJson))
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var id in doc.RootElement.EnumerateArray())
                {
                    if (id.TryGetUInt32(out var song))
                        silent.Add(song);
                }
            }
        }

        using (var doc = JsonDocument.Parse(entriesJson))
        {
            foreach (var e in doc.RootElement.EnumerateObject())
            {
                if (uint.TryParse(e.Name, out var id) && e.Value.TryGetProperty("lrclib", out var entry) && entry.TryGetInt64(out var lrclib))
                    entries[id] = new SongEntry(lrclib, e.Value.TryGetProperty("seconds", out var s) ? s.GetDouble() : 0);
            }
        }

        using (var doc = JsonDocument.Parse(shiftsJson))
        {
            foreach (var e in doc.RootElement.EnumerateObject())
            {
                if (!uint.TryParse(e.Name, out var timeline) || e.Value.ValueKind != JsonValueKind.Array)
                    continue;
                var list = new List<LyricShift>();
                foreach (var item in e.Value.EnumerateArray())
                {
                    var steps = new List<(double From, double Shift)>();
                    if (item.TryGetProperty("steps", out var stepList) && stepList.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var step in stepList.EnumerateArray())
                            steps.Add((step[0].GetDouble(), step[1].GetDouble()));
                        steps.Sort((a, b) => a.From.CompareTo(b.From));
                    }

                    list.Add(new LyricShift(
                        item.GetProperty("lrclib").GetInt64(),
                        item.GetProperty("seconds").GetDouble(),
                        item.GetProperty("file").GetUInt32(),
                        item.GetProperty("shift").GetDouble(),
                        steps));
                }

                shifts[timeline] = list;
            }
        }
    }

    public int Count => entries.Count;

    public int ShiftCount => shifts.Count;

    public int SilentCount => silent.Count;

    /// <summary>True when this very file was measured to hold no singing.</summary>
    public bool Silent(uint songId) => silent.Contains(songId);

    /// <summary>The entry the search ends up with for this song, if the table knows it.</summary>
    public SongEntry? Entry(uint songId) => entries.GetValueOrDefault(songId);

    /// <summary>
    /// The correction for an entry on a timeline. The very entry that was measured, or another upload of the same
    /// album track (same length to the second: those carry the same times far more often than not). Of several
    /// measured entries that close, the one nearest in length.
    /// </summary>
    public LyricShift? Shift(uint timeline, long lrclib, double seconds)
    {
        if (!shifts.TryGetValue(timeline, out var list))
            return null;
        LyricShift? close = null;
        var nearest = 1.0;
        foreach (var s in list)
        {
            if (s.Lrclib == lrclib)
                return s;
            var apart = Math.Abs(s.Seconds - seconds);
            if (seconds > 0 && (apart < nearest || (close == null && apart <= nearest)))
            {
                close = s;
                nearest = apart;
            }
        }

        return close;
    }
}
