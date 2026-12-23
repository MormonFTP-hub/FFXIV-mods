using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace SongSubtitles;

/// <summary>
/// Watches which song the game is playing and how far into it the music is.
///
/// The game has two music players. When a song is replaced (a wipe, a cutscene, mounting up) its player fades it
/// out, then PAUSES it and keeps it for 80 seconds (BGMSystemDefine row 3); if the same song is asked for again in
/// that time it carries on from where it was paused, otherwise it starts from the beginning. A new song also only
/// starts after the old one's fade (BGMFadeType.FadeInStartTime, 0 to 4 seconds). A clock that starts when the
/// song id changes is therefore wrong after every wipe. So the clock here follows the players themselves: it runs
/// while a player's sound is playing and stands still while it is paused.
///
/// The player layout was read from the 7.x program (tools/scdtest "disasm", the functions around the one the
/// Orchestrion plugin hooks): two 0x50-byte players at BGMSystem+0x18, states 0 idle, 1 about to carry on,
/// 2-4 loading, 5 playing, 6-7 fading out, 8 paused and kept. If the layout doesn't look right after a patch, the
/// clock falls back to a plain timer that starts when the song changes.
/// </summary>
public sealed unsafe class BgmWatcher : IDisposable
{
    private const int PlayersOffset = 0x18;
    private const int PlayerSize = 0x50;
    private const int CurrentPlayerOffset = 0x10;

    [StructLayout(LayoutKind.Explicit, Size = PlayerSize)]
    private struct GamePlayer
    {
        [FieldOffset(0x00)] public float KeepSeconds;
        [FieldOffset(0x04)] public uint State;
        [FieldOffset(0x08)] public ushort BgmId;
        [FieldOffset(0x10)] public uint Scene;
        [FieldOffset(0x18)] public nint Sound;
        [FieldOffset(0x20)] public uint Layer;
        [FieldOffset(0x26)] public byte Paused;
        [FieldOffset(0x40)] public float KeptFor;
    }

    /// <summary>What this plugin knows about one of the game's two players.</summary>
    private sealed class Slot
    {
        public ushort BgmId;
        public nint Sound;
        public uint State = uint.MaxValue;
        public uint Layer;
        public bool Started;
        public bool FromStart;
        public bool Running;
        public double Played;
        public long PausedStamp;
        public int Resumes;
    }

    /// <summary>What is handed to the next load of the plugin, so a reload in the middle of a song keeps its clock.</summary>
    private sealed class SavedClock
    {
        public int Process { get; set; }
        public long Stamp { get; set; }
        public List<SavedSlot> Slots { get; set; } = [];
    }

    private sealed class SavedSlot
    {
        public ushort BgmId { get; set; }
        public long Sound { get; set; }
        public double Played { get; set; }
        public bool Running { get; set; }
        public bool FromStart { get; set; }
    }

    private readonly ConcurrentDictionary<uint, Task<ScdInfo?>> scdCache = new();
    private readonly Slot[] slots = [new Slot(), new Slot()];
    private readonly string? clockFile;
    private readonly SavedClock? handedOver;

    private long startStamp;
    private long lastFrame;
    private bool seenPlayers;
    private bool warned;

    // The current song's player let go of it (it played to its end, or the game dropped it): where it was then.
    private bool stopped;
    private double stoppedAt;

    // The song the players never showed although it has been "playing" for a while: its clock is the plain timer.
    private uint lostSong;
    private long loadingSeen;

    // Rows of the game's song list that are silence ("BGM_Null.scd"): no song at all as far as this plugin goes.
    private readonly Dictionary<uint, bool> silence = new();

    public BgmWatcher(string? clockFile = null)
    {
        this.clockFile = clockFile;
        handedOver = ReadClock();
        Plugin.Framework.Update += OnUpdate;
    }

    /// <summary>The song you hear right now (a row of the game's BGM sheet), or 0 for none.</summary>
    public uint SongId { get; private set; }

    /// <summary>
    /// How the game layers this song (BGM sheet "SpecialMode"): 0 not layered, 1 a calm and a battle layer in one
    /// file, 2 a mount song, 3 a one-off.
    /// </summary>
    public byte LayerKind { get; private set; }

    /// <summary>Called on the game's thread when the song changes.</summary>
    public event Action<uint>? SongChanged;

    /// <summary>Called on the game's thread when a song starts, is paused, carries on or stops (a line for the log).</summary>
    public event Action<string>? PlayerNote;

    /// <summary>True when the game's music players can be read (false: plain timer).</summary>
    public bool PlayersReadable { get; private set; }

    /// <summary>Length and loop points of the current song, once its file has been read.</summary>
    public ScdInfo? Scd => ScdFor(SongId);

    /// <summary>The same for any song whose file has been read in this session.</summary>
    public ScdInfo? ScdFor(uint id) =>
        id != 0 && scdCache.TryGetValue(id, out var t) && t.IsCompletedSuccessfully ? t.Result : null;

    /// <summary>Finishes when the song's file has been read (null: not readable, or the song was never asked for).</summary>
    public Task<ScdInfo?> ScdAsync(uint id) =>
        scdCache.TryGetValue(id, out var t) ? t : Task.FromResult<ScdInfo?>(null);

    /// <summary>Seconds of the current song that have played, loops included.</summary>
    public double Elapsed
    {
        get
        {
            if (SongId == 0)
                return 0;
            if (!FollowingPlayers)
                return Stopwatch.GetElapsedTime(startStamp).TotalSeconds;
            var slot = SlotFor(SongId);
            if (slot != null)
                return slot.Started ? slot.Played : 0;
            // No player holds it: it has not started yet (0), or its player let go of it (where it was then).
            return stopped ? stoppedAt : 0;
        }
    }

    /// <summary>True while the clock follows the game's players; false while it is the plain timer.</summary>
    private bool FollowingPlayers => PlayersReadable && lostSong != SongId;

    /// <summary>Where in the song the music is (seconds from the song's start).</summary>
    public double Position => Scd?.PositionAt(Elapsed) ?? Elapsed;

    /// <summary>True when the song played to its end and doesn't loop.</summary>
    public bool Ended => (FollowingPlayers && stopped && SlotFor(SongId) == null) || (Scd?.EndedAt(Elapsed) ?? false);

    /// <summary>True when the game paused this song earlier and carried on from that spot.</summary>
    public bool Resumed => SlotFor(SongId) is { Resumes: > 0 };

    /// <summary>True when the game has picked the song but its sound has not started yet (the old one is fading).</summary>
    public bool WaitingToStart => SongId != 0 && FollowingPlayers && (SlotFor(SongId) is { } slot ? !slot.Started : !stopped);

    /// <summary>
    /// False when the song was already playing when the plugin loaded: how far in it is can't be known until it
    /// starts again.
    /// </summary>
    public bool SeenFromStart => SlotFor(SongId) is not { Started: true, FromStart: false };

    /// <summary>
    /// The layer the game has on for the current song: 1 calm, 2 battle (3 and 4 on mounts), 0 for a song without
    /// layers. Null when the players can't be read.
    /// </summary>
    public uint? Layer => SlotFor(SongId)?.Layer;

    /// <summary>The players as this plugin sees them, for "Copy details".</summary>
    public string Describe()
    {
        if (!PlayersReadable)
            return "players not readable, plain timer";
        var sb = new StringBuilder();
        for (var i = 0; i < slots.Length; i++)
        {
            var s = slots[i];
            sb.Append($"[{i}] #{s.BgmId} state {s.State}, played {s.Played:F1}s, {(s.Running ? "running" : "still")}" +
                      $"{(s.Started && !s.FromStart ? ", joined mid-song" : "")}{(s.Resumes > 0 ? $", carried on {s.Resumes}x" : "")}  ");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Says how far into the current song the music is, for a song that was already playing when the plugin
    /// loaded (the player clicked the line being sung). Returns false when there is no clock to set.
    /// </summary>
    public bool SetElapsed(double seconds)
    {
        if (SlotFor(SongId) is not { Started: true } slot)
            return false;
        slot.Played = Math.Max(0, seconds);
        slot.FromStart = true;
        Note($"#{SongId} clock set to {slot.Played:F1}s by hand");
        return true;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        WriteClock();
    }

    private SavedClock? ReadClock()
    {
        try
        {
            if (clockFile == null || !File.Exists(clockFile))
                return null;
            var saved = JsonSerializer.Deserialize<SavedClock>(File.ReadAllText(clockFile));
            File.Delete(clockFile);
            // Only from this very run of the game, and only for a short while: a reload, not a restart.
            if (saved == null || saved.Process != Environment.ProcessId)
                return null;
            var age = Stopwatch.GetElapsedTime(saved.Stamp).TotalSeconds;
            return age is >= 0 and < 300 ? saved : null;
        }
        catch (Exception e)
        {
            Plugin.Log.Debug(e, "No clock to carry over");
            return null;
        }
    }

    private void WriteClock()
    {
        try
        {
            if (clockFile == null || !PlayersReadable)
                return;
            var saved = new SavedClock { Process = Environment.ProcessId, Stamp = Stopwatch.GetTimestamp() };
            foreach (var s in slots)
            {
                if (s.Started && s.BgmId != 0)
                    saved.Slots.Add(new SavedSlot { BgmId = s.BgmId, Sound = s.Sound, Played = s.Played, Running = s.Running, FromStart = s.FromStart });
            }

            if (saved.Slots.Count > 0)
                File.WriteAllText(clockFile, JsonSerializer.Serialize(saved));
        }
        catch (Exception e)
        {
            Plugin.Log.Debug(e, "Could not keep the clock for the next load");
        }
    }

    private Slot? SlotFor(uint songId)
    {
        if (!PlayersReadable || songId == 0)
            return null;
        Slot? found = null;
        foreach (var s in slots)
        {
            if (s.BgmId != songId || s.State == 0)
                continue;
            // If both players hold the song, the one that is playing is the one you hear.
            if (found == null || (s.Running && !found.Running))
                found = s;
        }

        return found;
    }

    private void OnUpdate(IFramework framework)
    {
        var now = Stopwatch.GetTimestamp();
        var dt = lastFrame == 0 ? 0 : Stopwatch.GetElapsedTime(lastFrame, now).TotalSeconds;
        lastFrame = now;

        try
        {
            TrackPlayers(now, dt);
        }
        catch (Exception e)
        {
            PlayersReadable = false;
            if (!warned)
            {
                warned = true;
                Plugin.Log.Warning(e, "Reading the music players failed; using a plain timer");
            }
        }

        // A song picked during a loading screen only starts when the zone is there.
        if (Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51])
            loadingSeen = now;

        var id = ReadAudibleSong();
        if (id != 0 && IsSilence(id))
            id = 0;
        if (id == SongId)
        {
            // It shows up after all: back to the exact clock.
            if (lostSong != 0 && lostSong == id && SlotFor(id) is { Started: true })
            {
                lostSong = 0;
                Note($"#{id} is on a music player now; following that");
            }

            // The players can be read but never showed this song: after a game patch a field may have moved.
            // Rather a plain timer for this song than a clock that never starts.
            if (id != 0 && PlayersReadable && lostSong != id && !stopped && SlotFor(id) == null
                && Stopwatch.GetElapsedTime(Math.Max(startStamp, loadingSeen), now).TotalSeconds > 10)
            {
                lostSong = id;
                Note($"#{id} is playing but neither music player shows it; using a plain timer for it");
            }

            return;
        }

        SongId = id;
        startStamp = now;
        LayerKind = 0;
        stopped = false;
        stoppedAt = 0;
        lostSong = 0;

        if (id != 0)
        {
            var row = Plugin.DataManager.GetExcelSheet<BGM>().GetRowOrDefault(id);
            LayerKind = row?.SpecialMode ?? 0;
            LoadScd(id, row?.File.ExtractText());
        }

        try
        {
            SongChanged?.Invoke(id);
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Song change handler failed");
        }
    }

    /// <summary>
    /// True for the game's silent tracks ("BGM_Null.scd", one per expansion): it plays one to have no music, on a
    /// loading screen or between two phases.
    /// </summary>
    private bool IsSilence(uint id)
    {
        if (!silence.TryGetValue(id, out var silent))
            silence[id] = silent = SongNames.FilePath(id)?.EndsWith("_Null.scd", StringComparison.OrdinalIgnoreCase) ?? false;
        return silent;
    }

    /// <summary>
    /// Reads a song's file before it plays (game thread; the reading itself is not), so that its length is known
    /// when its words are chosen.
    /// </summary>
    public void ReadAhead(uint id) => LoadScd(id, SongNames.FilePath(id));

    /// <summary>Follows the game's two music players: which song each holds and whether its sound is running.</summary>
    private void TrackPlayers(long now, double dt)
    {
        var system = BGMSystem.Instance();
        if (system == null)
        {
            PlayersReadable = false;
            return;
        }

        var players = (GamePlayer*)((byte*)system + PlayersOffset);

        // Both players carry the same "keep a paused song this long" time and a state from 0 to 8. Anything else
        // means a game patch moved things.
        var keep = players[0].KeepSeconds;
        if (keep != players[1].KeepSeconds || !(keep >= 1 && keep <= 3600) || players[0].State > 8 || players[1].State > 8)
        {
            PlayersReadable = false;
            if (!warned)
            {
                warned = true;
                Plugin.Log.Warning($"The music players don't look as expected (keep {keep} / {players[1].KeepSeconds}, " +
                                   $"states {players[0].State} / {players[1].State}); using a plain timer");
            }

            return;
        }

        PlayersReadable = true;
        for (var i = 0; i < slots.Length; i++)
        {
            ref readonly var g = ref players[i];
            var s = slots[i];

            // Another song, a new sound, or a player that is idle or still loading: whatever was here is over.
            if (g.BgmId != s.BgmId || g.State is 0 or 2 or 3 or 4 || (s.Started && g.Sound != s.Sound))
            {
                if (s.Started && s.BgmId != 0)
                {
                    Note($"#{s.BgmId} stopped at {s.Played:F1}s");
                    // Only looked at while no player holds the song (see Elapsed).
                    if (s.BgmId == SongId)
                    {
                        stopped = true;
                        stoppedAt = s.Played;
                    }
                }
                s.Started = false;
                s.FromStart = false;
                s.Running = false;
                s.Played = 0;
                s.PausedStamp = 0;
                s.Resumes = 0;
            }

            s.BgmId = g.BgmId;
            s.Sound = g.Sound;
            s.Layer = g.Layer;

            if (!s.Started && g.BgmId != 0 && g.State is 1 or 5 or 6 or 7 or 8)
            {
                s.Started = true;
                if (g.BgmId == SongId)
                    stopped = false;
                // Seen loading just before: this is its first note. Otherwise it was already on when the plugin loaded.
                s.FromStart = seenPlayers;
                ushort heldSong = g.BgmId;
                long heldSound = g.Sound;
                var before = seenPlayers ? null : handedOver?.Slots.Find(o => o.BgmId == heldSong && o.Sound == heldSound);
                if (before != null)
                {
                    // The plugin was reloaded in the middle of this song: carry its clock over.
                    var away = Stopwatch.GetElapsedTime(handedOver!.Stamp, now).TotalSeconds;
                    s.Played = before.Played + (before.Running ? away : 0);
                    s.FromStart = before.FromStart;
                    Note($"#{g.BgmId} was already playing; clock carried over the reload at {s.Played:F1}s");
                }
                else
                {
                    Note(s.FromStart ? $"#{g.BgmId} started" : $"#{g.BgmId} was already playing (how far in is not known)");
                }
            }

            var running = s.Started && g.Sound != 0 && g.Paused == 0 && g.State is 1 or 5 or 6 or 7;
            if (running && s.Running)
                s.Played += dt;

            if (s.Running && !running && s.Started && g.State == 8)
            {
                s.PausedStamp = now;
                Note($"#{g.BgmId} paused at {s.Played:F1}s (the game keeps it {keep:F0}s)");
            }
            else if (!s.Running && running && s.PausedStamp != 0)
            {
                s.Resumes++;
                Note($"#{g.BgmId} carried on from {s.Played:F1}s after {Stopwatch.GetElapsedTime(s.PausedStamp, now).TotalSeconds:F0}s");
                s.PausedStamp = 0;
            }

            s.Running = running;
            s.State = g.State;
        }

        seenPlayers = true;
    }

    private void Note(string line)
    {
        try
        {
            PlayerNote?.Invoke(line);
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Player note handler failed");
        }
    }

    /// <summary>
    /// The game keeps one song slot per kind of scene (event, battle, mount, zone...), most important first.
    /// What you hear is the first slot that has a song.
    /// </summary>
    private static uint ReadAudibleSong()
    {
        var system = BGMSystem.Instance();
        if (system == null)
            return 0;

        foreach (ref readonly var scene in system->Scenes.AsSpan())
        {
            if (scene.BgmId == 0)
                continue;
            var playing = scene.PlayingBgmId;
            if (playing != 0 && playing != 9999)
                return playing;
        }

        return 0;
    }

    private void LoadScd(uint id, string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        // Music files are several megabytes; read them off the game's thread.
        scdCache.GetOrAdd(id, _ => Task.Run(() =>
        {
            try
            {
                var file = Plugin.DataManager.GetFile(path);
                var info = file == null ? null : ScdInfo.Parse(file.Data);
                if (info == null)
                    Plugin.Log.Debug($"Song {id} ({path}): length and loop points not readable");
                else
                    Plugin.Log.Debug($"Song {id} ({path}): {info.Duration:F1}s, loop {(info.Loops ? $"{info.LoopStart:F2}-{info.LoopEnd:F2}" : "none")}");
                return info;
            }
            catch (Exception e)
            {
                Plugin.Log.Warning(e, $"Could not read {path}");
                return null;
            }
        }));
    }
}
