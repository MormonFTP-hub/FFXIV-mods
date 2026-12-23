using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Configuration;

namespace SongSubtitles;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;

    public bool Enabled { get; set; } = true;

    /// <summary>Look words up on lrclib.net. Off = only your own .lrc files and what was already fetched.</summary>
    public bool OnlineLookup { get; set; } = true;

    /// <summary>Say in chat (only you see it) when a song with words starts: once per song for each duty or zone.</summary>
    public bool AnnounceInChat { get; set; } = true;

    // Look
    public float FontSize { get; set; } = 30f;
    public Vector4 TextColor { get; set; } = new(1f, 1f, 1f, 1f);
    public Vector4 OutlineColor { get; set; } = new(0f, 0f, 0f, 0.95f);
    public bool ShowNextLine { get; set; } = false;

    /// <summary>Longest a line stays up when nothing follows it soon (seconds).</summary>
    public float MaxLineSeconds { get; set; } = 12f;

    // Place: the middle of the subtitle box as a share of the game window, and its width as a share of the width.
    public bool Locked { get; set; } = true;
    public float CenterX { get; set; } = 0.5f;
    public float CenterY { get; set; } = 0.80f;
    public float WidthFraction { get; set; } = 0.6f;

    // When to show
    public bool HideWhenMuted { get; set; } = true;
    public bool ShowInCutscenes { get; set; } = true;
    public bool ShowWhenUiHidden { get; set; } = false;

    /// <summary>Only show subtitles inside duties (raids, trials, dungeons), not in towns, the field or cutscenes.</summary>
    public bool OnlyInDuties { get; set; } = false;

    /// <summary>Seconds added to every song's clock (positive = words come sooner).</summary>
    public float GlobalOffset { get; set; } = 0f;

    /// <summary>
    /// Per song: seconds added to its clock. The key is the song's timeline (see SongVersions.TimelineKey), so one
    /// entry covers every version of the song that is a cut of the same recording.
    /// </summary>
    public Dictionary<uint, float> SongOffsets { get; set; } = new();

    /// <summary>Per version (BGM id): seconds added on top, for the one version that needs its own.</summary>
    public Dictionary<uint, float> VersionOffsets { get; set; } = new();

    /// <summary>
    /// Which words each offset above was set on (see LyricsState.WordsKey), by the same keys. An offset only
    /// applies to those words: pick another entry, or add your own file, and it starts from nothing. An offset
    /// without an entry here (set by an older version) applies to whatever words are in use.
    /// </summary>
    public Dictionary<uint, string> SongOffsetWords { get; set; } = new();

    public Dictionary<uint, string> VersionOffsetWords { get; set; } = new();

    /// <summary>The timing buttons and "click a line" apply to every version of the song (off: only the one playing).</summary>
    public bool TimeAllVersions { get; set; } = true;

    /// <summary>
    /// Per song: the LRCLIB entry picked by hand, or -1 for "no words for this song". The key is the song's
    /// timeline, so a pick made in one phase of a fight holds in the others (older versions stored the BGM id;
    /// those are still read).
    /// </summary>
    public Dictionary<uint, long> SongChoices { get; set; } = new();

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
