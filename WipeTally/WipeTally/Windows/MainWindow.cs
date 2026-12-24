using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace WipeTally.Windows;

/// <summary>The full list: tallies, the history of every wipe, and the settings.</summary>
public sealed class MainWindow : ThemedWindow
{
    private const int HistoryRows = 500;

    private static readonly TallyScope[] Scopes = [TallyScope.Session, TallyScope.ThisDuty, TallyScope.AllTime];

    private readonly Plugin plugin;

    public MainWindow(Plugin plugin)
        : base("Wipe Tally###WipeTallyMain")
    {
        this.plugin = plugin;
        Size = new Vector2(520, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(420, 280), MaximumSize = new Vector2(2000, 2000) };
    }

    private Configuration Config => plugin.Configuration;

    // Changed between two frames: what was put on a window has to come off the same way.
    private Look? next;

    public override void PreDraw()
    {
        if (next is { } chosen)
        {
            Config.Look = chosen;
            Config.Save();
            Theme.Use(chosen);
            next = null;
        }

        base.PreDraw();
    }

    public override void Draw()
    {
        var session = plugin.TallyFor(TallyScope.Session);
        Theme.Band("Wipe Tally", $"{TallyBook.Plural(session.Wipes, "wipe")} this session", false);
        if (!ImGui.BeginTabBar("###tabs"))
            return;

        if (ImGui.BeginTabItem("Tallies"))
        {
            DrawTallies();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("History"))
        {
            DrawHistory();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Settings"))
        {
            DrawSettings();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawTallies()
    {
        var scale = ImGuiHelpers.GlobalScale;

        foreach (var scope in Scopes)
        {
            if (ImGui.RadioButton(Plugin.ScopeName(scope), Config.WindowScope == scope))
            {
                Config.WindowScope = scope;
                Config.Save();
            }

            ImGui.SameLine();
        }

        ImGui.NewLine();

        var tally = plugin.TallyFor(Config.WindowScope);
        ImGui.TextColored(Theme.Accent, TallyBook.Plural(tally.Wipes, "wipe"));
        if (tally.Mistakes > 0)
        {
            ImGui.SameLine();
            ImGui.TextUnformatted($"+ {TallyBook.Plural(tally.Mistakes, "mistake")} without a wipe");
        }

        if (tally.Nobody > 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled($"({tally.Nobody} with nobody picked)");
        }

        var tableHeight = Math.Max(60 * scale, ImGui.GetContentRegionAvail().Y - ImGui.GetFrameHeightWithSpacing() - 4 * scale);
        if (tally.Rows.Count == 0)
        {
            ImGui.BeginChild("###none", new Vector2(0, tableHeight));
            ImGui.Spacing();
            ImGui.TextDisabled(tally.Wipes == 0
                ? "No wipes here yet. After a wipe in a duty, a box asks who was at fault."
                : "Nobody has been picked for these wipes. Open History to pick someone.");
            ImGui.EndChild();
        }
        else if (ImGui.BeginTable("###tallies", 4,
                     ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH, new Vector2(0, tableHeight)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("Times", ImGuiTableColumnFlags.WidthFixed, 50 * scale);
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch, 3f);
            ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, 40 * scale);
            ImGui.TableSetupColumn("Share", ImGuiTableColumnFlags.WidthStretch, 2f);
            ImGui.TableHeadersRow();

            foreach (var row in tally.Rows)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Accent, row.Count.ToString());
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(row.Name);
                if (row.World.Length > 0 && ImGui.IsItemHovered())
                    ImGui.SetTooltip(row.World);
                ImGui.TableNextColumn();
                ImGui.TextDisabled(row.Job);
                ImGui.TableNextColumn();
                var all = tally.Wipes + tally.Mistakes;
                var share = all > 0 ? (float)row.Count / all : 0f;
                ImGui.ProgressBar(share, new Vector2(-1, ImGui.GetTextLineHeight()), $"{share * 100:0}%");
            }

            ImGui.EndTable();
        }

        if (ImGui.Button("Log a wipe now"))
            plugin.AddWipe(0, true);
        Tip("Adds a wipe with the party you are in and asks who. Same as /wipetally add.");

        ImGui.SameLine();
        if (ImGui.Button("New session"))
            plugin.StartSession();
        Tip("\"This session\" starts again from zero. Older wipes stay under \"All time\".\n" +
            $"This also happens by itself after {Config.SessionGapHours:0.#} hours without a wipe.");

        ImGui.SameLine();
        if (ImGui.Button("Copy"))
            ImGui.SetClipboardText(TallyBook.AsText(Plugin.ScopeName(Config.WindowScope), tally));
        Tip("Copies this list as text.");
    }

    private void DrawHistory()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var records = plugin.Book.Records;
        if (records.Count == 0)
        {
            ImGui.TextDisabled("No wipes logged yet.");
            return;
        }

        ImGui.TextDisabled("Newest first. \"Change\" opens the box again for that wipe. Hold Ctrl and click \"Remove\" to delete one.");

        WipeRecord? change = null, remove = null;
        if (ImGui.BeginTable("###history", 6,
                ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.Resizable,
                new Vector2(0, -1)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("When", ImGuiTableColumnFlags.WidthFixed, 92 * scale);
            ImGui.TableSetupColumn("Duty", ImGuiTableColumnFlags.WidthStretch, 2.2f);
            ImGui.TableSetupColumn("Pull", ImGuiTableColumnFlags.WidthFixed, 42 * scale);
            ImGui.TableSetupColumn("Who", ImGuiTableColumnFlags.WidthStretch, 2.2f);
            ImGui.TableSetupColumn("Note", ImGuiTableColumnFlags.WidthStretch, 2f);
            ImGui.TableSetupColumn("###do", ImGuiTableColumnFlags.WidthFixed, 130 * scale);
            ImGui.TableHeadersRow();

            var ctrl = ImGui.GetIO().KeyCtrl;
            var oldest = Math.Max(0, records.Count - HistoryRows);
            for (var i = records.Count - 1; i >= oldest; i--)
            {
                var record = records[i];
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(record.Time.ToString("MMM d HH:mm"));

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(record.Duty);
                if (record.NoWipe)
                {
                    ImGui.SameLine();
                    ImGui.TextDisabled("(no wipe)");
                }

                ImGui.TableNextColumn();
                ImGui.TextDisabled(TallyBook.PullLength(record.PullSeconds));

                ImGui.TableNextColumn();
                if (record.Blamed.Count == 0)
                {
                    ImGui.TextDisabled("nobody");
                }
                else
                {
                    var names = record.Blamed.Select(key =>
                        record.Party.FirstOrDefault(p => p.Key == key)?.Name ?? key.Split('@')[0]);
                    ImGui.TextUnformatted(string.Join(", ", names));
                }

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(record.Note);
                if (record.Note.Length > 0 && ImGui.IsItemHovered())
                    ImGui.SetTooltip(record.Note);

                ImGui.TableNextColumn();
                if (ImGui.SmallButton($"Change###c{record.Id}"))
                    change = record;
                ImGui.SameLine();
                if (ImGui.SmallButton($"Remove###r{record.Id}") && ctrl)
                    remove = record;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(ctrl ? "Delete this wipe." : "Hold Ctrl and click to delete this wipe.");
            }

            ImGui.EndTable();
        }

        if (change != null)
            plugin.Ask(change);
        if (remove != null)
            plugin.RemoveWipe(remove);
    }

    private void DrawSettings()
    {
        var scale = ImGuiHelpers.GlobalScale;

        ImGui.TextColored(Theme.Accent, "Look");
        foreach (var (look, name, tip) in Theme.Looks)
        {
            if (ImGui.RadioButton(name, Config.Look == look))
                next = look;
            Tip(tip);
            ImGui.SameLine();
            Theme.Swatch(look);
            ImGui.SameLine(0, 16 * scale);
        }

        ImGui.NewLine();
        ImGui.Spacing();
        ImGui.TextColored(Theme.Accent, "After a wipe");
        Check("Ask who was at fault", Config.AskOnWipe, v => Config.AskOnWipe = v,
            "Off: wipes are still counted, and you can pick someone later in History.");
        Check("One click: picking a name saves right away", Config.OneClick, v => Config.OneClick = v,
            "On: names are buttons, one person per wipe. Off: tick as many as you like, then Save.");
        Check("Put the box away when the next pull starts", Config.CloseOnPull, v => Config.CloseOnPull = v,
            "The wipe stays counted with nobody picked; History lets you fill it in later.");

        Check("List the deaths of the pull in the box", Config.ShowDeaths, v => Config.ShowDeaths = v,
            "For each death: what hit and for how much, the HP that was left, the debuffs on that person,\n" +
            "and the mitigation they had when the hit was decided. Hover a death for the rest.");
        ImGui.SetNextItemWidth(160 * scale);
        var deathsShown = Config.DeathsShown;
        if (ImGui.SliderInt("Deaths listed at first", ref deathsShown, 1, 24))
        {
            Config.DeathsShown = deathsShown;
            Config.Save();
        }

        Tip("The first deaths of a pull usually tell the story; the box has a button for the rest.");

        ImGui.Spacing();
        ImGui.TextColored(Theme.Accent, "Who was it?");
        Check("Show the likely cause and who", Config.ShowGuess, v => Config.ShowGuess = v,
            "The plugin follows the whole pull (hits, debuffs, mitigation, adds, deaths) and names the most likely people,\n" +
            "with the reasons. It is a guess: nobody is ever ticked for you. It learns how each attack normally goes, and from your picks.");
        Check("Tick whoever says \"my bad\" in party chat", Config.ListenForMyBad, v => Config.ListenForMyBad = v,
            "After a wipe the plugin looks out for \"mb\", \"that was me\" and the like in party chat and ticks that person.\n" +
            "You can change it. A plain \"sorry\" is only mentioned. Nothing that was written is kept.");
        var score = Lessons.Score(plugin.Book.Records);
        ImGui.TextDisabled(score.Wipes > 0
            ? $"Your picks so far: its first name matched in {score.First} of {TallyBook.Plural(score.Wipes, "wipe")}, one of its first two in {score.FirstTwo}."
            : "How often it matches your picks shows here once you have picked someone.");
        if (SureSet.Kept(plugin.Book.Records) is { Of: >= 5 } kept)
            ImGui.TextDisabled($"\"One of these\" held in {kept.Held} of {kept.Of}.");

        ImGui.Spacing();
        ImGui.TextColored(Theme.Accent, "During a pull");
        Check("Open the box when someone dies", Config.AskOnDeath, v => Config.AskOnDeath = v,
            "The box comes up for the running pull with the deaths so far. It does not take the keyboard.\n" +
            "Whoever you tick gets a mistake, also when the pull is no wipe. If the pull does end in a wipe,\n" +
            "the ticks go to that wipe.");
        Check("Right-click the small counter to open the box", Config.OverlayRightClick, v => Config.OverlayRightClick = v,
            "For the pull that is running or just ended, else for the last wipe. Works while the counter is locked.\n" +
            "Same as /wipetally who.");

        ImGui.Spacing();
        ImGui.TextColored(Theme.Accent, "What counts as a wipe");
        Check("Only inside duties", Config.OnlyInDuties, v => Config.OnlyInDuties = v,
            "Raids, trials, dungeons. Off: also in the open world.");
        Check("Also when everyone in my party is dead", Config.CountAllDead, v => Config.CountAllDead = v,
            "For duties that don't reset by themselves. Counts after everyone has been down for 5 seconds.\n" +
            "Not used in alliance raids, where your party lying dead is not a wipe.");

        ImGui.SetNextItemWidth(160 * scale);
        var gap = Config.SessionGapHours;
        if (ImGui.SliderFloat("New session after", ref gap, 1f, 24f, "%.0f hours without a wipe"))
        {
            Config.SessionGapHours = gap;
            Config.Save();
            plugin.Book.Touch();
        }

        ImGui.Spacing();
        ImGui.TextColored(Theme.Accent, "The small counter on screen");
        Check("Show it", Config.ShowOverlay, v => Config.ShowOverlay = v, null);
        Check("Lock it in place", Config.LockOverlay, v => Config.LockOverlay = v,
            "Unlocked: drag it where you want it. Locked: it can't be moved and clicks go through it.");

        ImGui.SetNextItemWidth(160 * scale);
        if (ImGui.BeginCombo("Counts", Plugin.ScopeName(Config.OverlayScope)))
        {
            foreach (var scope in Scopes)
            {
                if (ImGui.Selectable(Plugin.ScopeName(scope), Config.OverlayScope == scope))
                {
                    Config.OverlayScope = scope;
                    Config.Save();
                }
            }

            ImGui.EndCombo();
        }

        Check("Show who has how many", Config.OverlayNames, v => Config.OverlayNames = v,
            "Off: only the number of wipes.");
        Check("Full names", Config.OverlayFullNames, v => Config.OverlayFullNames = v,
            "Off: first names, to keep it small.");
        Check("Only inside duties", Config.OverlayOnlyInDuties, v => Config.OverlayOnlyInDuties = v, null, "overlayDuty");
        Check("Hide while there are no wipes", Config.OverlayHideWhenEmpty, v => Config.OverlayHideWhenEmpty = v, null);

        ImGui.SetNextItemWidth(160 * scale);
        var rows = Config.OverlayRows;
        if (ImGui.SliderInt("Names at most", ref rows, 1, 24))
        {
            Config.OverlayRows = rows;
            Config.Save();
        }

        ImGui.SetNextItemWidth(160 * scale);
        var size = Config.OverlayScale;
        if (ImGui.SliderFloat("Text size", ref size, 0.6f, 2.5f, "%.2f"))
        {
            Config.OverlayScale = size;
            Config.Save();
        }

        ImGui.SetNextItemWidth(160 * scale);
        var opacity = Config.OverlayOpacity;
        if (ImGui.SliderFloat("Background", ref opacity, 0f, 1f, "%.2f"))
        {
            Config.OverlayOpacity = opacity;
            Config.Save();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        var ctrl = ImGui.GetIO().KeyCtrl;
        if (ImGui.Button("Delete every wipe") && ctrl)
            plugin.ClearAll();
        Tip(ctrl ? "Deletes every wipe and tally. This can't be undone." : "Hold Ctrl and click. Deletes every wipe and tally.");
    }

    private void Check(string label, bool value, Action<bool> set, string? tip, string? id = null)
    {
        if (ImGui.Checkbox(id != null ? $"{label}###{id}" : label, ref value))
        {
            set(value);
            Config.Save();
        }

        if (tip != null)
            Tip(tip);
    }

    private static void Tip(string text)
    {
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(text);
    }
}
