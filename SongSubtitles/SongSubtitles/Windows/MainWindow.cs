using System;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace SongSubtitles.Windows;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Dim = ImGuiColors.DalamudGrey;
    private static readonly Vector4 Good = ImGuiColors.HealerGreen;
    private static readonly Vector4 Warn = ImGuiColors.DalamudOrange;
    private static readonly Vector4 Now = ImGuiColors.DalamudYellow;

    private readonly Plugin plugin;
    private int lastScrolledTo = -2;
    private uint lastSong;
    private bool follow = true;
    private string notice = "";
    private long noticeUntil;

    public MainWindow(Plugin plugin)
        : base("Song Subtitles###SongSubtitlesMain")
    {
        this.plugin = plugin;
        Size = new Vector2(520, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(420, 300), MaximumSize = new Vector2(2000, 2000) };
    }

    private Configuration Config => plugin.Configuration;
    private BgmWatcher Watcher => plugin.Watcher;

    public override void Draw()
    {
        using var tabs = ImRaii.TabBar("##tabs");
        if (!tabs)
            return;

        using (var tab = ImRaii.TabItem("Now playing"))
        {
            if (tab)
                DrawNowPlaying();
        }

        using (var tab = ImRaii.TabItem("Settings"))
        {
            if (tab)
                DrawSettings();
        }

        using (var tab = ImRaii.TabItem("How it works"))
        {
            if (tab)
                DrawHelp();
        }
    }

    // ---------------------------------------------------------------- Now playing

    private void DrawNowPlaying()
    {
        var songId = Watcher.SongId;
        if (songId == 0)
        {
            ImGui.TextColored(Dim, "No music is playing.");
            return;
        }

        var state = plugin.Lyrics.State;
        var title = plugin.Names.Title(songId) ?? "Song without a name";
        ImGui.TextUnformatted(title);
        ImGui.SameLine();
        ImGui.TextColored(Dim, $"#{songId}");

        var scd = Watcher.Scd;
        var clock = Clock(Watcher.Position);
        if (scd is { Duration: > 0 })
        {
            clock += " / " + Clock(scd.Duration);
            if (scd.Loops)
                clock += scd.LoopStart < 1 ? "  (loops)" : $"  (loops back to {Clock(scd.LoopStart)})";
        }

        ImGui.TextColored(Dim, clock);
        if (Watcher.WaitingToStart)
        {
            ImGui.SameLine();
            ImGui.TextColored(Dim, " about to start");
        }
        else if (Watcher.Resumed)
        {
            ImGui.SameLine();
            ImGui.TextColored(Dim, " carried on from where the game paused it");
        }
        else if (!Watcher.SeenFromStart)
        {
            ImGui.SameLine();
            ImGui.TextColored(Dim, " was already playing: timing is a guess until it starts again");
        }

        DrawWhereAndVersion(state, songId);
        DrawStatus(state);
        ImGui.Separator();

        if (state.SongId == songId && state.Status == LyricsStatus.Synced)
            DrawTiming(songId);

        DrawWords(state, songId);
        DrawSource(state, songId);
    }

    /// <summary>Where you are, and which version of the song this exact file is.</summary>
    private void DrawWhereAndVersion(LyricsState state, uint songId)
    {
        var duty = Plugin.DutyName();
        var where = duty.Length > 0 ? duty : Plugin.ZoneName();
        if (where.Length > 0)
            ImGui.TextColored(Dim, (duty.Length > 0 ? "Duty: " : "Zone: ") + where);
        if (plugin.SongsHere.Length > 0)
        {
            ImGui.PushTextWrapPos(0f);
            ImGui.TextColored(Dim, "Songs with words here: " + plugin.SongsHere);
            ImGui.PopTextWrapPos();
        }

        var comment = plugin.Names.Comment(songId);
        var version = plugin.Versions.Get(songId);
        var siblings = plugin.Versions.AllVersions(songId).Count;
        if (comment.Length > 0)
            ImGui.TextColored(Dim, "Version: " + comment);

        var battle = plugin.BattleLayerOn();
        if (battle.HasValue)
        {
            ImGui.TextColored(battle.Value ? Good : Dim, battle.Value
                ? "Layered song: the battle layer is playing (with the singing)."
                : "Layered song: the calm layer is playing. The singing, and the words, come in when the fight starts.");
        }

        if (version != null && siblings > 1)
        {
            var text = $"One of {siblings} versions of this song.";
            if (state.SongId == songId && state.Status == LyricsStatus.Synced)
            {
                var shift = plugin.VersionOffset(state);
                text += Math.Abs(shift) < 0.05
                    ? " The words are timed to this one."
                    : shift > 0
                        ? $" This one starts {Clock(shift)} into the full song; the words follow."
                        : $" This one starts {Clock(-shift)} before the timed recording does; the words follow.";
            }

            ImGui.TextColored(Dim, text);
            var plays = plugin.Names.Locations(songId);
            if (plays.Length > 0 && ImGui.IsItemHovered())
                ImGui.SetTooltip("This version plays in: " + plays);
        }

        if (state.SongId == songId && state.Status == LyricsStatus.Synced && state.Shift is { } measured)
        {
            var last = measured.Steps.Count > 0 ? measured.Steps[^1].Shift : measured.Shift;
            var text = measured.Steps.Count > 0
                ? $"The site's times drift on the game's file (by {Math.Abs(last):0.0} s in the end); corrected along the song."
                : Math.Abs(measured.Shift) >= 0.05
                    ? $"The site's times run {Math.Abs(measured.Shift):0.0} s {(measured.Shift > 0 ? "late" : "early")} on the game's file; corrected."
                    : "The site's times were checked against the game's file: they fit.";
            ImGui.TextColored(Dim, text);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Measured by lining the words up against the game's own audio.");
        }
    }

    private void DrawStatus(LyricsState state)
    {
        switch (state.Status)
        {
            case LyricsStatus.Synced:
                ImGui.TextColored(Good, "Words found.");
                ImGui.SameLine();
                ImGui.TextColored(Dim, state.Source);
                if (plugin.WhyNothingShows() is { } why)
                {
                    ImGui.PushTextWrapPos(0f);
                    ImGui.TextColored(Warn, why);
                    ImGui.PopTextWrapPos();
                }

                break;
            case LyricsStatus.PlainOnly:
                ImGui.TextColored(Warn, "Words found, but without times, so they can't run as subtitles.");
                ImGui.TextColored(Dim, state.Source);
                break;
            case LyricsStatus.Waiting:
            case LyricsStatus.Searching:
                ImGui.TextColored(Dim, "Looking for the words...");
                break;
            case LyricsStatus.NotFound:
                ImGui.TextColored(Dim, state.Candidates.Count > 0
                    ? "No words found that are clearly this song's. You can pick one below."
                    : "No words found. Most of the game's music has none.");
                break;
            case LyricsStatus.OtherVersion:
                ImGui.TextColored(Dim, "The words found are timed to another arrangement of this song.");
                ImGui.TextColored(Dim, "Pick an entry below to use them anyway, then click a line to line them up.");
                break;
            case LyricsStatus.Instrumental:
                ImGui.TextColored(Dim, state.Candidates.Count > 0
                    ? "The lyrics site lists this song as having no words."
                    : "This is the version without singing.");
                break;
            case LyricsStatus.TurnedOff:
                ImGui.TextColored(Dim, "You turned the words off for this song.");
                break;
            case LyricsStatus.Unnamed:
                ImGui.TextColored(Dim, "This song has no known name, so it can't be looked up.");
                break;
            case LyricsStatus.Offline:
                ImGui.TextColored(Dim, "Looking words up is turned off (Settings).");
                break;
            case LyricsStatus.Error:
                ImGui.TextColored(Warn, "The lyrics site could not be reached.");
                if (state.Error.Length > 0)
                    ImGui.TextColored(Dim, state.Error);
                break;
        }
    }

    private void DrawTiming(uint songId)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var own = plugin.UserOffset(songId);
        var all = Config.TimeAllVersions;

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Words for this song:");
        ImGui.SameLine();
        if (ImGui.Button("Later##l5"))
            plugin.SetSongOffset(songId, own - 0.5f, all);
        Tip("Half a second later.");
        ImGui.SameLine();
        if (ImGui.Button("-0.1"))
            plugin.SetSongOffset(songId, own - 0.1f, all);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90 * scale);
        var edit = own;
        if (ImGui.DragFloat("##offset", ref edit, 0.05f, -900f, 900f, "%+.1f s"))
            plugin.SetSongOffset(songId, edit, all);
        Tip("How far this song's words are moved. Drag, or double-click to type.");
        ImGui.SameLine();
        if (ImGui.Button("+0.1"))
            plugin.SetSongOffset(songId, own + 0.1f, all);
        ImGui.SameLine();
        if (ImGui.Button("Sooner##s5"))
            plugin.SetSongOffset(songId, own + 0.5f, all);
        Tip("Half a second sooner.");
        if (MathF.Abs(own) > 0.005f)
        {
            ImGui.SameLine();
            if (ImGui.Button("Reset"))
                plugin.ResetSongOffset(songId);
        }

        if (plugin.Versions.Siblings(songId).Count > 1)
        {
            if (ImGui.Checkbox("Apply to every version of this song", ref all))
            {
                Config.TimeAllVersions = all;
                Config.Save();
            }

            Tip("On: one fix covers the full song and every cut of it (each fight phase, cutscene excerpt).\n" +
                "Off: only the version playing now is moved. Use that when just this one is wrong.");
        }

        ImGui.TextColored(Dim, "Easiest: click a line below the moment it is sung.");
        ImGui.SameLine();
        ImGui.Checkbox("Follow", ref follow);
        Tip("Keep the line being sung in view.");
    }

    private void DrawWords(LyricsState state, uint songId)
    {
        var footer = (ImGui.GetFrameHeightWithSpacing() * 2) + ImGui.GetStyle().ItemSpacing.Y;
        using var child = ImRaii.Child("##words", new Vector2(0, -footer), true);
        if (!child)
            return;

        if (state.SongId != songId)
            return;

        if (state.Status == LyricsStatus.PlainOnly)
        {
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted(state.Plain);
            ImGui.PopTextWrapPos();
            return;
        }

        if (state.Status != LyricsStatus.Synced)
            return;

        var lines = state.Lines;
        var current = Lrc.IndexAt(lines, plugin.LyricPosition);
        if (lastSong != songId)
        {
            lastSong = songId;
            lastScrolledTo = -2;
        }

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var isNow = i == current;
            using var color = ImRaii.PushColor(ImGuiCol.Text, Now, isNow);
            var text = line.Text.Length == 0 ? "..." : line.Text;
            if (ImGui.Selectable($"{Clock(line.Time)}   {text}###line{i}", isNow))
            {
                // This line is being sung right now: move this song's words so that is true.
                plugin.LineIsSungNow(songId, line.Time);
            }

            if (isNow && follow && lastScrolledTo != i)
            {
                ImGui.SetScrollHereY(0.4f);
                lastScrolledTo = i;
            }
        }
    }

    private void DrawSource(LyricsState state, uint songId)
    {
        if (state.SongId != songId)
            return;

        var scale = ImGuiHelpers.GlobalScale;
        var lyrics = plugin.Lyrics;

        if (!state.FromFile && state.Status is not (LyricsStatus.Waiting or LyricsStatus.Searching or LyricsStatus.Unnamed))
        {
            var preview = state.Status == LyricsStatus.TurnedOff ? "No words for this song"
                : state.ChosenId > 0 ? "Picked by you"
                : "Pick for me";
            ImGui.SetNextItemWidth(MathF.Max(160 * scale, ImGui.GetContentRegionAvail().X - (110 * scale)));
            using (var combo = ImRaii.Combo("##pick", preview, ImGuiComboFlags.HeightLarge))
            {
                if (combo)
                {
                    if (ImGui.Selectable("Pick for me", state.ChosenId == 0 && state.Status != LyricsStatus.TurnedOff))
                        lyrics.Choose(0);
                    if (ImGui.Selectable("No words for this song", state.Status == LyricsStatus.TurnedOff))
                        lyrics.Choose(-1);
                    foreach (var c in state.Candidates)
                    {
                        if (!c.HasSynced && !c.HasPlain)
                            continue;
                        var label = $"{c.Track}  |  {c.Artist}{(c.Album.Length > 0 ? "  |  " + c.Album : "")}  |  {Clock(c.Duration)}{(c.HasSynced ? "" : "  (no times)")}###c{c.Id}";
                        if (ImGui.Selectable(label, state.ChosenId == c.Id))
                            lyrics.Choose(c.Id);
                    }
                }
            }

            Tip("Which words to use for this song. \"Pick for me\" takes the Final Fantasy XIV entry.");
            ImGui.SameLine();
            if (ImGui.Button("Search again"))
                lyrics.SearchAgain();
        }
        else
        {
            ImGui.Dummy(new Vector2(0, ImGui.GetFrameHeight()));
        }

        if (ImGui.Button("My lyrics folder"))
            OpenFolder(lyrics.LyricsFolder);
        Tip($"Put your own timed words here as {songId}.lrc (or the song's name .lrc). They win over anything looked up.");
        ImGui.SameLine();
        if (ImGui.Button("Reload"))
            lyrics.Reload();
        Tip("Read the folder again after adding or changing a file.");
        if (state.Status == LyricsStatus.Synced && !state.FromFile)
        {
            ImGui.SameLine();
            if (ImGui.Button("Save as my own file"))
            {
                var path = plugin.SaveWordsAsFile();
                Notice(path != null ? "Saved " + System.IO.Path.GetFileName(path) : "Nothing to save.");
                if (path != null)
                    lyrics.Reload();
            }

            Tip("Writes these words to your lyrics folder, timed to the version playing now, so you can fix lines or times yourself.");
        }

        ImGui.SameLine();
        if (ImGui.Button("Copy details"))
        {
            ImGui.SetClipboardText(Details(state, songId));
            Notice("Copied.");
        }

        Tip("Copies what the plugin knows about this song and the last songs it heard: paste it when something is off.");

        if (notice.Length > 0 && Stopwatch.GetTimestamp() < noticeUntil)
        {
            ImGui.SameLine();
            ImGui.TextColored(Good, notice);
        }
    }

    private string Details(LyricsState state, uint songId)
    {
        var sb = new System.Text.StringBuilder();
        var duty = Plugin.DutyName();
        sb.AppendLine($"Song Subtitles {typeof(Plugin).Assembly.GetName().Version}");
        sb.AppendLine($"Where: {(duty.Length > 0 ? "duty " + duty : "zone " + Plugin.ZoneName())} (zone {Plugin.ClientState.TerritoryType}), in duty: {Plugin.InDuty()}");
        sb.AppendLine($"Song: #{songId} \"{plugin.Names.Title(songId) ?? "?"}\"  file {SongNames.FilePath(songId) ?? "?"}");
        sb.AppendLine($"Version note: {plugin.Names.Comment(songId)}");
        sb.AppendLine($"Plays in: {plugin.Names.Locations(songId)}");
        var scd = Watcher.Scd;
        sb.AppendLine(scd == null
            ? "File: length not read"
            : $"File: {scd.Duration:F1}s, loop {(scd.Loops ? $"{scd.LoopStart:F2}-{scd.LoopEnd:F2}" : "none")}");
        sb.AppendLine($"Layers: kind {Watcher.LayerKind}, game value {Watcher.Layer?.ToString() ?? "not read"}, battle layer {plugin.BattleLayerOn()?.ToString() ?? "n/a"}, in combat {Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]}");
        sb.AppendLine($"Clock: {Watcher.Elapsed:F1}s played, at {Watcher.Position:F1}s{(Watcher.Resumed ? " (carried on)" : "")}{(Watcher.SeenFromStart ? "" : " (joined mid-song)")}");
        sb.AppendLine($"Players: {Watcher.Describe()}");
        var version = plugin.Versions.Get(songId);
        if (version != null)
        {
            sb.AppendLine($"Timeline: #{version.Anchor}, this version at {version.Offset:F2}s, match {version.Score:F2}");
            foreach (var v in plugin.Versions.Siblings(songId))
                sb.AppendLine($"  #{v.Id} at {v.Offset:F2}s, {v.Length:F0}s long, match {v.Score:F2}  {plugin.Names.Comment(v.Id)}");
        }
        else
        {
            sb.AppendLine("Timeline: only version");
        }

        sb.AppendLine($"Words: {state.Status}, {state.Lines.Count} lines, {state.Source}, album length {state.AlbumSeconds:F0}s, picked {state.ChosenId}");
        if (state.SongId == songId)
        {
            sb.AppendLine($"Correction: {(state.Shift is { } shift ? $"{shift.Shift:+0.00;-0.00}s{(shift.Steps.Count > 0 ? $" and {shift.Steps.Count} steps" : "")} measured on #{shift.File}" : "none")}; words {state.WordsKey}");
            sb.AppendLine($"Offsets: version {plugin.VersionOffset(state):F2}s, yours {plugin.UserOffset(songId):F2}s, every song {Config.GlobalOffset:F2}s; words at {plugin.LyricPosition:F1}s");
        }

        sb.AppendLine("Last songs:");
        foreach (var line in plugin.History)
            sb.AppendLine("  " + line);
        return sb.ToString();
    }

    // ---------------------------------------------------------------- Settings

    private void DrawSettings()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;

        var enabled = Config.Enabled;
        if (ImGui.Checkbox("Show subtitles", ref enabled))
        {
            Config.Enabled = enabled;
            changed = true;
        }

        var online = Config.OnlineLookup;
        if (ImGui.Checkbox("Look words and song names up online", ref online))
        {
            Config.OnlineLookup = online;
            changed = true;
        }

        Tip("On, the plugin reads three public sites and sends nothing about you:\n" +
            "LRCLIB (lrclib.net) for the words: the song's name, or an entry's number, is sent.\n" +
            "The Final Fantasy Wiki, for the words of a few songs LRCLIB has none for.\n" +
            "A public Google sheet with the name of every song in the game (the Orchestrion plugin's list).\n" +
            "Off: none of them. Only your own files and what was fetched before.");

        var announce = Config.AnnounceInChat;
        if (ImGui.Checkbox("Say in chat when a song with words starts (only you see it; once per song in a duty)", ref announce))
        {
            Config.AnnounceInChat = announce;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.TextColored(Dim, "Look");

        ImGui.SetNextItemWidth(220 * scale);
        var size = Config.FontSize;
        if (ImGui.SliderFloat("Text size", ref size, 14f, 72f, "%.0f"))
        {
            Config.FontSize = size;
            changed = true;
            plugin.ShowTest(4);
        }

        var text = Config.TextColor;
        if (ImGui.ColorEdit4("Text colour", ref text, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar))
        {
            Config.TextColor = text;
            changed = true;
            plugin.ShowTest(4);
        }

        ImGui.SameLine();
        var outline = Config.OutlineColor;
        if (ImGui.ColorEdit4("Outline colour", ref outline, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar))
        {
            Config.OutlineColor = outline;
            changed = true;
            plugin.ShowTest(4);
        }

        var nextLine = Config.ShowNextLine;
        if (ImGui.Checkbox("Show the next line too, dimmed", ref nextLine))
        {
            Config.ShowNextLine = nextLine;
            changed = true;
        }

        ImGui.SetNextItemWidth(220 * scale);
        var max = Config.MaxLineSeconds;
        if (ImGui.SliderFloat("Longest a line stays up", ref max, 4f, 30f, "%.0f s"))
        {
            Config.MaxLineSeconds = max;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.TextColored(Dim, "Place");

        var unlocked = !Config.Locked;
        if (ImGui.Checkbox("Let me drag the subtitles", ref unlocked))
        {
            Config.Locked = !unlocked;
            changed = true;
        }

        Tip("Shows the subtitle box so you can drag it. Untick when it sits where you want it.\nIn a fight the box never takes clicks, ticked or not.");
        ImGui.SameLine();
        if (ImGui.Button("Show a test line"))
            plugin.ShowTest(6);

        ImGui.SetNextItemWidth(220 * scale);
        var x = Config.CenterX * 100f;
        if (ImGui.SliderFloat("Left to right", ref x, 0f, 100f, "%.0f %%"))
        {
            Config.CenterX = x / 100f;
            changed = true;
            plugin.ShowTest(4);
        }

        ImGui.SetNextItemWidth(220 * scale);
        var y = Config.CenterY * 100f;
        if (ImGui.SliderFloat("Top to bottom", ref y, 0f, 100f, "%.0f %%"))
        {
            Config.CenterY = y / 100f;
            changed = true;
            plugin.ShowTest(4);
        }

        ImGui.SetNextItemWidth(220 * scale);
        var width = Config.WidthFraction * 100f;
        if (ImGui.SliderFloat("Width before a line wraps", ref width, 20f, 100f, "%.0f %%"))
        {
            Config.WidthFraction = width / 100f;
            changed = true;
            plugin.ShowTest(4);
        }

        ImGui.Spacing();
        ImGui.TextColored(Dim, "When");

        var onlyDuties = Config.OnlyInDuties;
        if (ImGui.Checkbox("Only inside duties (raids, trials, dungeons)", ref onlyDuties))
        {
            Config.OnlyInDuties = onlyDuties;
            changed = true;
        }

        Tip("Off: songs with words also get subtitles in cutscenes, towns and the field.");

        var cutscenes = Config.ShowInCutscenes;
        if (ImGui.Checkbox("Show in cutscenes and group pose", ref cutscenes))
        {
            Config.ShowInCutscenes = cutscenes;
            changed = true;
            plugin.ApplyUiHideRules();
        }

        var hidden = Config.ShowWhenUiHidden;
        if (ImGui.Checkbox("Show while the game's interface is hidden", ref hidden))
        {
            Config.ShowWhenUiHidden = hidden;
            changed = true;
            plugin.ApplyUiHideRules();
        }

        var muted = Config.HideWhenMuted;
        if (ImGui.Checkbox("Hide while the music is muted or at zero", ref muted))
        {
            Config.HideWhenMuted = muted;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.TextColored(Dim, "Timing");

        ImGui.SetNextItemWidth(220 * scale);
        var global = Config.GlobalOffset;
        if (ImGui.SliderFloat("Every song's words", ref global, -3f, 3f, "%+.1f s"))
        {
            Config.GlobalOffset = global;
            changed = true;
        }

        Tip("Use this if the words are always a bit early or late on your setup (wireless headphones, say). Plus = sooner.");

        if (changed && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
            Config.Save();
        else if (changed)
            saveLater = true;
        if (saveLater && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            saveLater = false;
            Config.Save();
        }
    }

    private bool saveLater;

    // ---------------------------------------------------------------- Help

    private void DrawHelp()
    {
        ImGui.TextWrapped(
            "The plugin sees which song the game is playing and looks its words up on LRCLIB (lrclib.net), a free " +
            "lyrics site. Only the song's name, or the number of an entry, is sent. For a few songs the words come " +
            "from the Final Fantasy Wiki instead, and the names of the songs come from a public sheet the Orchestrion " +
            "plugin's community keeps. What comes back is kept, so each song is asked for once. Most of the game's " +
            "music has no words; then nothing shows.");
        ImGui.Spacing();
        ImGui.TextWrapped(
            "The game does not tell plugins how far into a song it is. So the plugin keeps a clock that follows the " +
            "game's music player: it starts when the song's sound starts, follows the song's loop, stands still " +
            "while the game has the song paused, and carries on when the game does. After a wipe the game often " +
            "carries a song on from where it stopped instead of starting it again (it keeps a stopped song for 80 " +
            "seconds); the clock follows that. The words on the site are timed to the soundtrack album, which often " +
            "runs a second or two behind the game's own file; for the songs where that was measured, the plugin " +
            "corrects it by itself. If the words still run early or late: open \"Now playing\" and click the line " +
            "being sung, the moment it is sung. The plugin remembers that for the song and those words.");
        ImGui.Spacing();
        ImGui.TextWrapped(
            "Many songs come as several files: the full song, the cut each phase of a fight plays, a cutscene " +
            "excerpt. The game tells the plugin exactly which file is on, so it always knows the version, and the " +
            "plugin carries a table (worked out from the game's own audio) of where each cut sits inside the full " +
            "song. A phase that starts the song at its second verse gets the second verse's words. \"Now playing\" " +
            "shows the duty, the version and where it starts.");
        ImGui.Spacing();
        ImGui.TextWrapped(
            "A few songs are one file with two layers: calm outside a fight, and a battle layer (with the singing, " +
            "for \"Metal\" in Alexander) once a fight starts. The plugin reads which layer the game has on and " +
            "only shows the words while the singing plays.");
        ImGui.Spacing();
        ImGui.TextWrapped(
            "Wrong words, or none? Pick another entry in the list under the words, or choose \"No words for this " +
            "song\". You can also put your own .lrc file in your lyrics folder; it wins over anything looked up.");
        ImGui.Spacing();
        ImGui.TextColored(Dim, "Commands");
        ImGui.TextUnformatted("/songsubs               this window");
        ImGui.TextUnformatted("/songsubs on | off      subtitles on or off (or: toggle)");
        ImGui.TextUnformatted("/songsubs move | lock   drag the subtitles, then fix them in place");
        ImGui.TextUnformatted("/songsubs test          show a test line");
        ImGui.TextUnformatted("/songsubs offset 1.5    this song's words 1.5 s sooner (-1.5 = later)");
        ImGui.TextUnformatted("/songsubs search        look the current song up again");
    }

    // ---------------------------------------------------------------- Bits

    private void Notice(string text)
    {
        notice = text;
        noticeUntil = Stopwatch.GetTimestamp() + (4 * Stopwatch.Frequency);
    }

    private static void Tip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(text);
    }

    private static string Clock(double seconds)
    {
        if (seconds < 0)
            seconds = 0;
        var total = (int)seconds;
        return $"{total / 60}:{total % 60:00}";
    }

    private static void OpenFolder(string path)
    {
        try
        {
            System.IO.Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not open the lyrics folder");
        }
    }
}
