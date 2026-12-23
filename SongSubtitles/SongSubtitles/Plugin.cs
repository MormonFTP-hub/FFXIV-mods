using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Game.Config;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SongSubtitles.Windows;

namespace SongSubtitles;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;

    private const string CommandName = "/songsubs";
    private const string AltCommand = "/lyrics";

    public Configuration Configuration { get; }
    public SongNames Names { get; }
    public SongVersions Versions { get; }
    public SongTimings Timings { get; }
    public SongEntries Entries { get; }

    /// <summary>The last songs heard and where, newest last (for "Copy details").</summary>
    public IReadOnlyCollection<string> History => history;

    private readonly Queue<string> history = new();
    public BgmWatcher Watcher { get; }
    public LyricsService Lyrics { get; }

    private readonly WindowSystem windowSystem = new("SongSubtitles");
    private readonly MainWindow mainWindow;
    private readonly SubtitleOverlay overlay;
    private int namesRevision;
    private bool? lastBattleLayer;
    private uint lastLayerSong;
    private (uint, LyricsStatus, string) lastLyricsNote;
    private readonly string logFile;
    private readonly HashSet<uint> announced = new();
    private uint announcedIn;
    private (uint Zone, bool Enabled, bool Online, bool OnlyInDuties, int Names) preparedFor;

    /// <summary>The names of the songs the plugin has words for in this duty or zone, for the window ("" for none).</summary>
    public string SongsHere { get; private set; } = "";
    private long saveDue;

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        var configDir = PluginInterface.GetPluginConfigDirectory();

        Versions = LoadVersions();
        Timings = LoadTimings();
        Entries = LoadEntries();
        Names = new SongNames(configDir, Configuration.OnlineLookup);
        namesRevision = Names.Revision;
        Lyrics = new LyricsService(this, configDir);
        Watcher = new BgmWatcher(Path.Combine(configDir, "clock.json"));
        logFile = Path.Combine(configDir, "song.log");
        TrimLog();
        Note($"{DateTime.Now:HH:mm:ss}  Song Subtitles {typeof(Plugin).Assembly.GetName().Version} loaded: " +
             $"{Versions.Count} versions, {Entries.Count} known entries, {Entries.ShiftCount} time corrections, {Timings.Count} songs timed by the plugin, {Entries.SilentCount} files known to have no singing");
        Watcher.PlayerNote += OnPlayerNote;
        Watcher.SongChanged += OnSongChanged;
        Watcher.SongChanged += Lyrics.OnSongChanged;

        mainWindow = new MainWindow(this);
        windowSystem.AddWindow(mainWindow);
        overlay = new SubtitleOverlay(this);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Song Subtitles. \"/songsubs on\", \"off\", \"move\" (drag the subtitles), \"lock\", " +
                          "\"toggle\", \"test\", \"offset 1.5\" (this song's words 1.5 s sooner), \"search\" (look the song up again).",
        });
        CommandManager.AddHandler(AltCommand, new CommandInfo(OnCommand) { HelpMessage = "Same as /songsubs." });

        ApplyUiHideRules();
        Framework.Update += OnUpdate;
        PluginInterface.UiBuilder.Draw += Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleMainUi;
    }

    public void Dispose()
    {
        Framework.Update -= OnUpdate;
        PluginInterface.UiBuilder.Draw -= Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleMainUi;
        CommandManager.RemoveHandler(CommandName);
        CommandManager.RemoveHandler(AltCommand);

        windowSystem.RemoveAllWindows();
        Watcher.SongChanged -= Lyrics.OnSongChanged;
        Watcher.SongChanged -= OnSongChanged;
        Watcher.PlayerNote -= OnPlayerNote;
        Watcher.Dispose();
        Lyrics.Dispose();
        overlay.Dispose();
        if (saveDue != 0)
            Configuration.Save();
    }

    /// <summary>Saves the settings in a moment, once: a slider being dragged changes them on every frame.</summary>
    public void SaveSoon() => saveDue = Environment.TickCount64 + 800;

    public void ToggleMainUi() => mainWindow.Toggle();

    /// <summary>Show a sample subtitle for a few seconds.</summary>
    public void ShowTest(double seconds) => overlay.ShowTestLine(seconds);

    /// <summary>Songs come with cutscenes, so by default the subtitles stay up when the game hides plugin windows.</summary>
    public void ApplyUiHideRules()
    {
        PluginInterface.UiBuilder.DisableCutsceneUiHide = Configuration.ShowInCutscenes;
        PluginInterface.UiBuilder.DisableGposeUiHide = Configuration.ShowInCutscenes;
        PluginInterface.UiBuilder.DisableUserUiHide = Configuration.ShowWhenUiHidden;
        PluginInterface.UiBuilder.DisableAutomaticUiHide = Configuration.ShowWhenUiHidden;
    }

    /// <summary>
    /// Seconds between this version's own clock and the lyrics: where the version starts inside the recording the
    /// words were timed to. 0 for a song with one version.
    /// </summary>
    public double VersionOffset(LyricsState state)
    {
        if (state.ForThisVersion)
            return 0;
        // The lines are on one game file's clock (the plugin's own timings, or the site's with a measured correction).
        if (state.TimedToFile != 0)
            return Versions.OffsetTo(state.SongId, state.TimedToFile);

        // The site's times as they are: taken to be made on the file whose length fits the album track best.
        return Versions.LyricOffset(state.SongId, state.AlbumSeconds);
    }

    /// <summary>Seconds you added for this song: for every version of it, plus for this version alone.</summary>
    public float UserOffset(uint songId)
    {
        var words = WordsKey(songId);
        return OffsetFor(Configuration.SongOffsets, Configuration.SongOffsetWords, Versions.TimelineKey(songId), words)
               + OffsetFor(Configuration.VersionOffsets, Configuration.VersionOffsetWords, songId, words);
    }

    /// <summary>The words in use for a song, if it is the one whose words are loaded (see LyricsState.WordsKey).</summary>
    private string WordsKey(uint songId) => Lyrics.State is { } s && s.SongId == songId ? s.WordsKey : "";

    /// <summary>An offset counts only for the words it was set on.</summary>
    private static float OffsetFor(Dictionary<uint, float> offsets, Dictionary<uint, string> setOn, uint key, string words) =>
        offsets.TryGetValue(key, out var value) && (words.Length == 0 || !setOn.TryGetValue(key, out var on) || on == words) ? value : 0f;

    /// <summary>The song's clock before your own per-song offset (used when a line is clicked to line the words up).</summary>
    public double RawLyricPosition => Watcher.Position + VersionOffset(Lyrics.State) + Configuration.GlobalOffset;

    /// <summary>Where the words are: the song's clock, the version's place in the song, and the offsets.</summary>
    public double LyricPosition => RawLyricPosition + UserOffset(Watcher.SongId);

    /// <summary>Sets your offset for the song: for all its versions, or (allVersions false) only the one given.</summary>
    public void SetSongOffset(uint songId, float seconds, bool allVersions)
    {
        if (songId == 0)
            return;
        var key = Versions.TimelineKey(songId);
        var words = WordsKey(songId);
        if (allVersions)
        {
            // What this version keeps for itself stays; the shared part makes up the rest.
            var own = OffsetFor(Configuration.VersionOffsets, Configuration.VersionOffsetWords, songId, words);
            Store(Configuration.SongOffsets, Configuration.SongOffsetWords, key, seconds - own);
        }
        else
        {
            var all = OffsetFor(Configuration.SongOffsets, Configuration.SongOffsetWords, key, words);
            Store(Configuration.VersionOffsets, Configuration.VersionOffsetWords, songId, seconds - all);
        }

        SaveSoon();

        void Store(Dictionary<uint, float> into, Dictionary<uint, string> setOn, uint at, float value)
        {
            if (MathF.Abs(value) < 0.005f)
            {
                into.Remove(at);
                setOn.Remove(at);
                return;
            }

            into[at] = value;
            if (words.Length > 0)
                setOn[at] = words;
            else
                setOn.Remove(at);
        }
    }

    /// <summary>Takes every offset you set for the song away.</summary>
    public void ResetSongOffset(uint songId)
    {
        var key = Versions.TimelineKey(songId);
        Configuration.SongOffsets.Remove(key);
        Configuration.SongOffsetWords.Remove(key);
        Configuration.VersionOffsets.Remove(songId);
        Configuration.VersionOffsetWords.Remove(songId);
        SaveSoon();
    }

    /// <summary>
    /// "This line is being sung right now" (a line was clicked in the window). Normally that moves the song's
    /// words for good. For a song that was already playing when the plugin loaded it only sets this play's clock:
    /// the words were not off, the plugin just could not know how far in the song was.
    /// </summary>
    public void LineIsSungNow(uint songId, double lineTime)
    {
        if (!Watcher.SeenFromStart)
        {
            var onThisFile = lineTime - (LyricPosition - Watcher.Position);
            if (onThisFile >= 0)
                Watcher.SetElapsed(onThisFile);
            return;
        }

        SetSongOffset(songId, (float)(lineTime - RawLyricPosition), Configuration.TimeAllVersions);
    }

    /// <summary>Writes the words in use to the Lyrics folder, timed to the version playing now.</summary>
    public string? SaveWordsAsFile() => Lyrics.SaveAsFile(VersionOffset(Lyrics.State));

    /// <summary>Why a song with words shows no subtitles right now, in plain words; null when nothing holds them back.</summary>
    public string? WhyNothingShows()
    {
        var state = Lyrics.State;
        if (state.Status != LyricsStatus.Synced || state.SongId != Watcher.SongId)
            return null;
        if (!Configuration.Enabled)
            return "Subtitles are turned off (Settings, or /songsubs on).";
        if (Configuration.HideWhenMuted && MusicMuted())
            return "The game's music is muted or at zero, so the subtitles are hidden (Settings).";
        if (Configuration.OnlyInDuties && !InDuty())
            return "Subtitles are set to show only inside duties (Settings).";
        if (!Watcher.SeenFromStart)
            return "This song was already playing when the plugin loaded, so how far in it is can't be known. " +
                   "Click the line being sung, or wait until the song starts again.";
        return null;
    }

    /// <summary>
    /// For a song with a calm and a battle layer (the singing is on the battle layer): true while the battle
    /// layer plays, false while the calm one does. Null for every other song.
    /// </summary>
    public bool? BattleLayerOn()
    {
        if (Watcher.LayerKind != 1)
            return null;
        var layer = Watcher.Layer;
        // What the game says; if it can't be read (after a patch), go by whether you are fighting.
        return layer.HasValue ? layer.Value == 2 : Condition[ConditionFlag.InCombat];
    }

    /// <summary>
    /// On entering a duty (or a zone, unless subtitles are for duties only): the songs the song list says play
    /// there. Those the plugin's tables have words for go first; of the rest only songs of the newest patch are
    /// worth asking the lyrics site about.
    /// </summary>
    private void PrepareWords()
    {
        SongsHere = "";
        if (!Configuration.Enabled || ClientState.TerritoryType == 0)
            return;
        var duty = DutyName();
        var where = duty.Length > 0 ? duty : Configuration.OnlyInDuties ? "" : ZoneName();
        if (where.Length == 0)
            return;

        var known = new List<uint>();
        var recent = new List<uint>();
        foreach (var id in Names.SongsAt(where))
        {
            if (Entries.Silent(id))
                continue;
            if (Entries.Entry(id) != null || Timings.Get(Versions.TimelineKey(id)) != null)
                known.Add(id);
            else if (id + 200 >= Names.NewestId)
                recent.Add(id);
        }

        SongsHere = string.Join(", ", known.Select(id => Names.Title(id) ?? "").Where(t => t.Length > 0).Distinct());
        known.AddRange(recent);
        if (known.Count > 12)
            known.RemoveRange(12, known.Count - 12);
        if (known.Count > 0)
            Lyrics.Prepare(known, where);
    }

    /// <summary>The duty you are in ("The Final Coil of Bahamut - Turn 4"), or empty outside one.</summary>
    public static string DutyName()
    {
        var territory = DataManager.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(ClientState.TerritoryType);
        var name = territory?.ContentFinderCondition.ValueNullable?.Name.ExtractText() ?? "";
        return name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : "";
    }

    /// <summary>The zone you are in.</summary>
    public static string ZoneName()
    {
        var territory = DataManager.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(ClientState.TerritoryType);
        return territory?.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
    }

    public static bool InDuty() =>
        Condition[ConditionFlag.BoundByDuty] || Condition[ConditionFlag.BoundByDuty56] || Condition[ConditionFlag.BoundByDuty95];

    /// <summary>One of the tables built into the plugin (Data/*.json), or "{}" when it can't be read.</summary>
    private static string Table(string name)
    {
        try
        {
            using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("SongSubtitles." + name);
            if (stream != null)
            {
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
        }
        catch (Exception e)
        {
            Log.Warning(e, $"Could not read the table {name}");
        }

        return "{}";
    }

    private static SongTimings LoadTimings()
    {
        try
        {
            return new SongTimings(Table("timings.json"));
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not read the table of line times");
            return new SongTimings("{}");
        }
    }

    private static SongVersions LoadVersions()
    {
        try
        {
            return new SongVersions(Table("versions.json"));
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not read the table of song versions");
            return new SongVersions("{}");
        }
    }

    private static SongEntries LoadEntries()
    {
        try
        {
            return new SongEntries(Table("entries.json"), Table("shifts.json"), Table("silent.json").Replace("{}", "[]"));
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not read the tables of known entries and time corrections");
            return new SongEntries("{}", "{}");
        }
    }

    /// <summary>Notes each song change with where you are: the log shows which version every duty and phase plays.</summary>
    private void OnSongChanged(uint songId)
    {
        if (songId == 0)
            return;
        var duty = DutyName();
        var where = duty.Length > 0 ? duty : ZoneName();
        var version = Versions.Get(songId);
        var comment = Names.Comment(songId);
        var line = $"{DateTime.Now:HH:mm:ss}  #{songId} \"{Names.Title(songId) ?? "?"}\"" +
                   (comment.Length > 0 ? $" [{comment}]" : "") +
                   (version != null && version.Anchor != songId ? $" (cut of #{version.Anchor} at {version.Offset:F1}s)" : "") +
                   $" in {(where.Length > 0 ? where : "?")} (zone {ClientState.TerritoryType})";
        Note(line);
    }

    private void OnPlayerNote(string what) => Note($"{DateTime.Now:HH:mm:ss}  {what}");

    /// <summary>
    /// Keeps a line about the music: in Dalamud's log, in "Copy details", and in song.log in the plugin's own
    /// folder (Dalamud's log stops taking lines once it is 100 MB, which a long session with chatty plugins reaches).
    /// </summary>
    private void Note(string line)
    {
        Log.Information("Song: " + line);
        history.Enqueue(line);
        while (history.Count > 60)
            history.Dequeue();
        try
        {
            File.AppendAllText(logFile, $"{DateTime.Now:yyyy-MM-dd} {line}{Environment.NewLine}");
        }
        catch
        {
            // The log is a convenience; never let it get in the way.
        }
    }

    /// <summary>Keeps song.log small: past 1 MB, only the newer half stays.</summary>
    private void TrimLog()
    {
        try
        {
            var info = new FileInfo(logFile);
            if (!info.Exists || info.Length < 1024 * 1024)
                return;
            var lines = File.ReadAllLines(logFile);
            File.WriteAllLines(logFile, lines[(lines.Length / 2)..]);
        }
        catch
        {
            // Same as above.
        }
    }

    /// <summary>The line to show right now, if any.</summary>
    public bool TryGetSubtitle(out string line, out string? next, out float alpha)
    {
        line = "";
        next = null;
        alpha = 0;

        var state = Lyrics.State;
        if (!Configuration.Enabled || state.Status != LyricsStatus.Synced || state.SongId != Watcher.SongId || Watcher.Ended)
            return false;

        // Picked, but its sound has not started (the old song is still fading out): nothing is sung yet.
        // Already playing when the plugin loaded: how far in it is can't be known, so rather nothing than wrong lines.
        if (Watcher.WaitingToStart || !Watcher.SeenFromStart)
            return false;
        if (Configuration.HideWhenMuted && MusicMuted())
            return false;
        if (Configuration.OnlyInDuties && !InDuty())
            return false;
        if (BattleLayerOn() == false)
            return false;

        var lines = state.Lines;
        var position = LyricPosition;

        // The words' time at this file's first note: a cut that starts at the second verse must not open with the
        // last line of the first.
        var fileStart = position - Watcher.Position;
        var index = Lrc.IndexAt(lines, position);
        var shown = false;
        if (index >= 0 && lines[index].Text.Length > 0 && lines[index].Time >= fileStart - 0.3)
        {
            var age = position - lines[index].Time;
            var max = HoldSeconds(lines[index].Text);
            if (age <= max)
            {
                line = lines[index].Text;
                alpha = (float)Math.Clamp(Math.Min(age / 0.15, (max - age) / 0.4), 0, 1);
                shown = true;
            }
        }

        if (Configuration.ShowNextLine)
        {
            // Beside a line: what comes next. On its own, before the first line and across a break: only just
            // before it is sung.
            var scd = Watcher.Scd;
            var loops = scd is { Loops: true };
            next = Lrc.NextText(lines, index, position, shown ? 15 : 4,
                loops ? fileStart + scd!.LoopStart : 0, loops ? fileStart + scd!.LoopEnd : 0,
                scd is { Duration: > 0 } ? fileStart + scd.Duration : 0);
        }

        if (!shown && next == null)
            return false;
        if (!shown)
            alpha = 1f;
        return true;
    }

    /// <summary>
    /// How long a line stays up when nothing follows it: long enough to be sung, by its length, and never past the
    /// setting. A two-word line must not sit there through a whole instrumental break.
    /// </summary>
    private float HoldSeconds(string text)
    {
        var seconds = 2.5f;
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c))
                seconds += c < 0x2E80 ? 0.3f : 0.7f;
        }

        var longest = Math.Max(2f, Configuration.MaxLineSeconds);
        return Math.Clamp(seconds, Math.Min(4f, longest), longest);
    }

    public static bool MusicMuted()
    {
        if (GameConfig.TryGet(SystemConfigOption.IsSndMaster, out bool masterMuted) && masterMuted)
            return true;
        if (GameConfig.TryGet(SystemConfigOption.IsSndBgm, out bool bgmMuted) && bgmMuted)
            return true;
        if (GameConfig.TryGet(SystemConfigOption.SoundMaster, out uint master) && master == 0)
            return true;
        return GameConfig.TryGet(SystemConfigOption.SoundBgm, out uint bgm) && bgm == 0;
    }

    private void Draw()
    {
        overlay.Draw();
        windowSystem.Draw();
    }

    private void OnUpdate(IFramework framework)
    {
        if (saveDue != 0 && Environment.TickCount64 >= saveDue)
        {
            saveDue = 0;
            Configuration.Save();
        }

        // A new duty or zone: get the words of its songs ready before they play. The same when a setting or a newer
        // song list changes the answer.
        var situation = (ClientState.TerritoryType, Configuration.Enabled, Configuration.OnlineLookup, Configuration.OnlyInDuties, Names.Revision);
        if (situation != preparedFor)
        {
            // Looking up was just turned on: the song playing now gets its turn too.
            if (Configuration.OnlineLookup && !preparedFor.Online)
            {
                Names.RefreshIfOlderThan(TimeSpan.FromDays(7));
                if (Lyrics.State.Status == LyricsStatus.Offline)
                    Lyrics.Reload();
            }

            preparedFor = situation;
            PrepareWords();
        }

        if (Lyrics.PreparedNote is { } prepared)
        {
            Lyrics.PreparedNote = null;
            Note($"{DateTime.Now:HH:mm:ss}  {prepared}");
        }

        // A newer song list arrived: a song that had no name may have one now.
        if (namesRevision != Names.Revision)
        {
            namesRevision = Names.Revision;
            if (Lyrics.State.Status == LyricsStatus.Unnamed)
                Lyrics.Reload();
        }

        // Note in the log when a layered song changes layer: it shows what each duty really does.
        var battle = BattleLayerOn();
        if (battle != lastBattleLayer || Watcher.SongId != lastLayerSong)
        {
            if (battle.HasValue && Watcher.SongId != 0)
            {
                var line = $"{DateTime.Now:HH:mm:ss}  #{Watcher.SongId} {(battle.Value ? "battle layer on (singing)" : "calm layer on (no singing)")}" +
                           $", game layer value {Watcher.Layer?.ToString() ?? "not read"}";
                Note(line);
            }

            lastBattleLayer = battle;
            lastLayerSong = Watcher.SongId;
        }

        // Note what the lookup found for each song, once it has an answer.
        var lyricsNow = Lyrics.State;
        if (lyricsNow.SongId == Watcher.SongId && lyricsNow.SongId != 0
            && lyricsNow.Status is not (LyricsStatus.Waiting or LyricsStatus.Searching or LyricsStatus.NoSong)
            && (lyricsNow.SongId, lyricsNow.Status, lyricsNow.Source) != lastLyricsNote)
        {
            lastLyricsNote = (lyricsNow.SongId, lyricsNow.Status, lyricsNow.Source);
            var what = lyricsNow.Status switch
            {
                LyricsStatus.Synced => $"timed words, {lyricsNow.Lines.Count} lines ({lyricsNow.Source})",
                LyricsStatus.PlainOnly => $"words without times ({lyricsNow.Source})",
                LyricsStatus.NotFound => lyricsNow.Candidates.Count > 0 ? $"no entry that is clearly this song ({lyricsNow.Candidates.Count} to pick from)" : "nothing on the lyrics site",
                LyricsStatus.OtherVersion => "the words found are timed to another arrangement",
                LyricsStatus.Instrumental => lyricsNow.Candidates.Count > 0 ? "the lyrics site lists it as having no words" : "a version without singing",
                _ => lyricsNow.Status.ToString(),
            };
            Note($"{DateTime.Now:HH:mm:ss}  #{lyricsNow.SongId} words: {what}");
        }

        var announce = Lyrics.ToAnnounce;
        if (announce != null)
        {
            Lyrics.ToAnnounce = null;
            // Once per song for each duty or zone: a fight changes song every phase, and again after every wipe.
            if (announcedIn != ClientState.TerritoryType)
            {
                announcedIn = ClientState.TerritoryType;
                announced.Clear();
            }

            if (Configuration.Enabled && Configuration.AnnounceInChat && announce.SongId == Watcher.SongId
                && (!Configuration.OnlyInDuties || InDuty()) && !(Configuration.HideWhenMuted && MusicMuted())
                && announced.Add(Versions.TimelineKey(announce.SongId)))
                ChatGui.Print($"Showing the words for \"{(announce.Title.Length > 0 ? announce.Title : $"song {announce.SongId}")}\".", "Song Subtitles");
        }
    }

    private void OnCommand(string command, string args)
    {
        var parts = args.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var verb = parts.Length > 0 ? parts[0].ToLowerInvariant() : "";
        switch (verb)
        {
            case "on":
                Configuration.Enabled = true;
                Configuration.Save();
                ChatGui.Print("Subtitles on.", "Song Subtitles");
                break;
            case "off":
                Configuration.Enabled = false;
                Configuration.Save();
                ChatGui.Print("Subtitles off.", "Song Subtitles");
                break;
            case "toggle":
                Configuration.Enabled = !Configuration.Enabled;
                Configuration.Save();
                ChatGui.Print(Configuration.Enabled ? "Subtitles on." : "Subtitles off.", "Song Subtitles");
                break;
            case "move":
            case "unlock":
                Configuration.Locked = false;
                Configuration.Save();
                ChatGui.Print("Drag the subtitle box where you want it, then type /songsubs lock.", "Song Subtitles");
                break;
            case "lock":
                Configuration.Locked = true;
                Configuration.Save();
                break;
            case "test":
                overlay.ShowTestLine(6);
                break;
            case "search":
                if (Watcher.SongId == 0)
                    ChatGui.Print("No music is playing.", "Song Subtitles");
                else
                    Lyrics.SearchAgain();
                break;
            case "offset":
                if (Watcher.SongId == 0)
                {
                    ChatGui.Print("No music is playing.", "Song Subtitles");
                }
                else if (parts.Length > 1 && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
                {
                    SetSongOffset(Watcher.SongId, seconds, Configuration.TimeAllVersions);
                    ChatGui.Print($"This song's words now come {MathF.Abs(seconds):0.0} s {(seconds >= 0 ? "sooner" : "later")}.", "Song Subtitles");
                }
                else
                {
                    ChatGui.Print("Use a number of seconds, for example /songsubs offset 1.5 (sooner) or /songsubs offset -1.5 (later).", "Song Subtitles");
                }

                break;
            default:
                ToggleMainUi();
                break;
        }
    }
}
