using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace SongSubtitles;

/// <summary>One file of a song that comes in several versions, and where it sits on the song's shared timeline.</summary>
public sealed record SongVersion(uint Id, uint Group, uint Anchor, double Offset, double Score, double Length, double LoopStart, double LoopEnd)
{
    /// <summary>How long a soundtrack album cut made from this file would be: once through, or once plus one more loop.</summary>
    public double AlbumError(double albumSeconds) => AlbumError(Length, LoopStart, LoopEnd, albumSeconds);

    /// <summary>The same for any file, given its length and loop points (no loop: both 0).</summary>
    public static double AlbumError(double length, double loopStart, double loopEnd, double albumSeconds)
    {
        var once = Math.Abs(albumSeconds - length);
        if (loopEnd <= loopStart)
            return once;
        // Album cuts usually play the loop twice and fade out over a few seconds.
        var twice = (loopEnd + (loopEnd - loopStart)) - albumSeconds;
        return Math.Min(once, twice is >= -3 and <= 20 ? 0 : Math.Min(Math.Abs(twice + 3), Math.Abs(twice - 20)));
    }
}

/// <summary>
/// Many songs exist as several files: the full song, the cut one phase of a fight plays, a cutscene excerpt. The
/// game says exactly which file is playing; this table (made by tools/scdtest "align" from the game's own audio)
/// says where each file sits inside the longest version of the same song, so the words can follow any version.
/// No Dalamud types here, so the tools project can test it.
/// </summary>
public sealed class SongVersions
{
    private readonly Dictionary<uint, SongVersion> byId = new();
    private readonly Dictionary<uint, List<SongVersion>> byAnchor = new();
    private readonly Dictionary<uint, List<SongVersion>> byGroup = new();

    public SongVersions(string json)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var entry in doc.RootElement.EnumerateObject())
        {
            if (!uint.TryParse(entry.Name, out var id))
                continue;
            var e = entry.Value;
            var version = new SongVersion(
                id,
                e.GetProperty("group").GetUInt32(),
                e.GetProperty("anchor").GetUInt32(),
                e.GetProperty("offset").GetDouble(),
                e.GetProperty("score").GetDouble(),
                e.GetProperty("length").GetDouble(),
                e.GetProperty("loopStart").GetDouble(),
                e.GetProperty("loopEnd").GetDouble());
            byId[id] = version;
            if (!byAnchor.TryGetValue(version.Anchor, out var list))
                byAnchor[version.Anchor] = list = new List<SongVersion>();
            list.Add(version);
            if (!byGroup.TryGetValue(version.Group, out var group))
                byGroup[version.Group] = group = new List<SongVersion>();
            group.Add(version);
        }
    }

    public int Count => byId.Count;

    public SongVersion? Get(uint id) => byId.GetValueOrDefault(id);

    /// <summary>Every file on the same timeline as <paramref name="id"/> (itself included), or none.</summary>
    public IReadOnlyList<SongVersion> Siblings(uint id) =>
        byId.TryGetValue(id, out var v) ? byAnchor[v.Anchor] : [];

    /// <summary>Every file of the same song, other arrangements included (itself too), or none.</summary>
    public IReadOnlyList<SongVersion> AllVersions(uint id) =>
        byId.TryGetValue(id, out var v) ? byGroup[v.Group] : [];

    /// <summary>
    /// False when the lyrics clearly belong to another arrangement of the song: a file on a different timeline fits
    /// the album track's length and this one does not come close (a piano version of a five-minute song, say).
    /// </summary>
    public bool AlbumFits(uint id, double albumSeconds)
    {
        if (albumSeconds <= 0 || !byId.TryGetValue(id, out var self))
            return true;
        var mine = byAnchor[self.Anchor].Min(v => v.AlbumError(albumSeconds));
        var best = byGroup[self.Group].Min(v => v.AlbumError(albumSeconds));
        return mine <= 30 || mine <= best + 30;
    }

    /// <summary>What a per-song setting is stored under: the timeline's id, so it covers every version on it.</summary>
    public uint TimelineKey(uint id) => byId.TryGetValue(id, out var v) ? v.Anchor : id;

    /// <summary>
    /// The version the lyrics were timed to: lyrics sites time the words to the soundtrack album, and the album cut
    /// is made from one of the game's files. It is the one whose length fits the album track best.
    /// <paramref name="albumSeconds"/> = 0 (not known) gives the longest version.
    /// </summary>
    public SongVersion? Reference(uint id, double albumSeconds)
    {
        if (!byId.TryGetValue(id, out var self))
            return null;
        var siblings = byAnchor[self.Anchor];
        if (albumSeconds <= 0)
            return siblings.FirstOrDefault(s => s.Id == self.Anchor) ?? self;
        return siblings.OrderBy(s => s.AlbumError(albumSeconds)).ThenBy(s => s.Offset).ThenBy(s => s.Id).First();
    }

    /// <summary>
    /// Seconds to add to this version's own clock to get the time in words that were timed on the game file
    /// <paramref name="file"/> itself. 0 when the two are the same file or do not share a timeline.
    /// </summary>
    public double OffsetTo(uint id, uint file)
    {
        if (id == file || !byId.TryGetValue(id, out var self) || !byId.TryGetValue(file, out var other) || self.Anchor != other.Anchor)
            return 0;
        return self.Offset - other.Offset;
    }

    /// <summary>
    /// Seconds to add to this version's own clock to get the time in the lyrics. 0 when the song has one version,
    /// or when this file is the one the lyrics were timed to.
    /// </summary>
    public double LyricOffset(uint id, double albumSeconds)
    {
        if (!byId.TryGetValue(id, out var self))
            return 0;
        var reference = Reference(id, albumSeconds);
        return reference == null ? 0 : self.Offset - reference.Offset;
    }
}
