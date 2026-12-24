using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace WipeTally.Windows;

/// <summary>
/// The box where you tick who was at fault. It comes up after a wipe, when someone dies (for the running pull), and
/// with a right-click on the small counter.
/// </summary>
public sealed class AskWindow : ThemedWindow
{
    private readonly Plugin plugin;

    private WipeRecord? record;
    private bool[] ticked = [];
    private string note = "";
    private bool cameFromWipe;
    private bool allDeaths;
    private (WipeRecord? Record, int Revision, int Number) wipeNumber;

    /// <summary>The record the box is open for.</summary>
    public WipeRecord? Showing => IsOpen ? record : null;

    /// <summary>The box came up by itself (a wipe, a death), not because you opened it.</summary>
    public bool OpenedByItself => cameFromWipe;

    public AskWindow(Plugin plugin)
        : base("Who was at fault?###WipeTallyAsk",
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollbar)
    {
        this.plugin = plugin;
        RespectCloseHotkey = false;
    }

    /// <summary>
    /// Ask about a wipe or a pull. <paramref name="fromWipe"/>: the box comes up by itself, for something that just
    /// happened (it goes away when the next pull starts).
    /// </summary>
    public void Show(WipeRecord wipe, bool fromWipe)
    {
        if (IsOpen && record == wipe)
        {
            // Already open for this one (a pull that just turned into a wipe, another death): keep what is ticked.
            cameFromWipe |= fromWipe;
            return;
        }

        record = wipe;
        cameFromWipe = fromWipe;
        allDeaths = false;
        ticked = wipe.Party.Select(p => wipe.Blamed.Contains(p.Key)).ToArray();
        note = wipe.Note;
        IsOpen = true;
    }

    private string Header(WipeRecord wipe)
    {
        if (wipe.NoWipe)
            return plugin.IsPullRecord(wipe) ? "This pull (no wipe)" : $"No wipe, {wipe.Time:MMM d, HH:mm}";

        if (wipeNumber.Record != wipe || wipeNumber.Revision != plugin.Book.Revision)
        {
            var session = plugin.Book
                .InScope(TallyScope.Session, DateTime.Now, Plugin.Territory, plugin.Configuration.SessionGapHours)
                .Where(r => !r.NoWipe)
                .ToList();
            wipeNumber = (wipe, plugin.Book.Revision, session.IndexOf(wipe) + 1);
        }

        return wipeNumber.Number > 0 ? $"Wipe {wipeNumber.Number} this session" : $"Wipe from {wipe.Time:MMM d, HH:mm}";
    }

    private static string Where(WipeRecord wipe)
    {
        var parts = new List<string>();
        if (wipe.Duty.Length > 0)
            parts.Add(wipe.Duty);
        if (wipe.PullSeconds > 0)
            parts.Add($"{TallyBook.PullLength(wipe.PullSeconds)} in");
        return string.Join("  ·  ", parts);
    }

    /// <summary>A wipe was removed: stop asking about it.</summary>
    public void Forget(WipeRecord wipe)
    {
        if (record != wipe)
            return;
        record = null;
        IsOpen = false;
    }

    /// <summary>
    /// The next pull started. A box that came up by itself for the last one goes away; what was ticked in it is kept.
    /// </summary>
    public void OnPullStarted()
    {
        if (!IsOpen || !cameFromWipe || record == null)
            return;

        if (ticked.Any(t => t))
        {
            record.Blamed = Ticked(record);
            Done(record);
        }
        else
        {
            IsOpen = false;
        }
    }

    /// <summary>Somebody said it was them: tick them, when the box is open for that wipe. False when it is not.</summary>
    public bool TickFor(WipeRecord wipe, string who)
    {
        if (!IsOpen || record != wipe)
            return false;
        if (ticked.Length != wipe.Party.Count)
            Array.Resize(ref ticked, wipe.Party.Count);
        for (var i = 0; i < wipe.Party.Count; i++)
            ticked[i] |= wipe.Party[i].Key == who;
        return true;
    }

    private List<string> Ticked(WipeRecord wipe) =>
        wipe.Party.Where((_, i) => i < ticked.Length && ticked[i]).Select(p => p.Key).Distinct().ToList();

    public override void PreDraw()
    {
        base.PreDraw();
        var viewport = ImGuiHelpers.MainViewport;
        var spot = viewport.Pos + new Vector2(viewport.Size.X * 0.5f, viewport.Size.Y * 0.32f);
        ImGui.SetNextWindowPos(spot, ImGuiCond.FirstUseEver, new Vector2(0.5f, 0.5f));
    }

    public override void Draw()
    {
        var wipe = record;
        if (wipe == null)
        {
            IsOpen = false;
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var oneClick = plugin.Configuration.OneClick;
        var counts = plugin.TallyFor(TallyScope.Session).Rows.ToDictionary(r => r.Key, r => r.Count);

        // Someone can join between a death and the wipe.
        if (ticked.Length != wipe.Party.Count)
            Array.Resize(ref ticked, wipe.Party.Count);

        Theme.Band(Header(wipe), Where(wipe), true);

        if (DrawOwnedUp(wipe))
        {
            wipe.Blamed = Ticked(wipe);
            Done(wipe);
            return;
        }

        if (plugin.Configuration.ShowGuess && wipe.Guess != null && DrawGuess(wipe, wipe.Guess, scale) is { } picked)
        {
            wipe.Blamed = [picked];
            Done(wipe);
            return;
        }

        if (plugin.Configuration.ShowDeaths)
            DrawDeaths(wipe, scale);

        if (wipe.Party.Count == 0)
            ImGui.TextDisabled("Nobody from the party was seen for this wipe.");

        for (var i = 0; i < wipe.Party.Count; i++)
        {
            var person = wipe.Party[i];
            var label = (person.Job.Length > 0 ? person.Job + "  " : "") + person.Name + $"###who{i}";

            if (oneClick)
            {
                if (ImGui.Button(label, new Vector2(230 * scale, 0)))
                {
                    wipe.Blamed = [person.Key];
                    Done(wipe);
                    return;
                }
            }
            else
            {
                ImGui.Checkbox(label, ref ticked[i]);
            }

            if (counts.TryGetValue(person.Key, out var count))
            {
                ImGui.SameLine();
                ImGui.TextColored(Theme.Accent, count.ToString());
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip($"{TallyBook.Plural(count, "time")} this session so far");
            }

            // The plugin's guess, next to the name it is about.
            if (plugin.Configuration.ShowGuess && wipe.Guess?.Suspects.FirstOrDefault(s => s.Who == person.Key) is { Percent: >= 10 } suspect)
            {
                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Warn);
                ImGui.TextUnformatted($"{suspect.Percent}%");
                ImGui.PopStyleColor();
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("The plugin's guess:\n" + string.Join("\n", suspect.Reasons));
            }

            // Where this person stands in the order of deaths: the first ones down are the ones to look at.
            var order = wipe.Deaths.FindIndex(d => d.Who == person.Key);
            if (plugin.Configuration.ShowDeaths && order >= 0)
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"{Ordinal(order + 1)} down, {Clock(wipe.Deaths[order].AtSeconds)}");
            }
        }

        ImGui.Spacing();
        ImGui.SetNextItemWidth(260 * scale);
        ImGui.InputTextWithHint("###note", "What happened (you can leave this empty)", ref note, 120);
        ImGui.Spacing();

        if (!oneClick)
        {
            if (ImGui.Button("Save", new Vector2(80 * scale, 0)))
            {
                wipe.Blamed = Ticked(wipe);
                Done(wipe);
                return;
            }

            if (wipe.NoWipe && ImGui.IsItemHovered())
                ImGui.SetTooltip("Counts as a mistake for whoever is ticked. If this pull ends in a wipe, the ticks go to that wipe.");

            ImGui.SameLine();
        }

        if (ImGui.Button("Nobody"))
        {
            wipe.Blamed = [];
            Done(wipe);
            return;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(wipe.NoWipe ? "Close with nobody marked." : "Count the wipe, with nobody at fault.");

        if (wipe.NoWipe)
        {
            ImGui.SameLine();
            if (ImGui.Button("It was a wipe"))
                plugin.CountAsWipe(wipe);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Count this pull as a wipe (for one the plugin did not see).");

            if (wipe.Id > 0)
            {
                ImGui.SameLine();
                if (ImGui.Button("Remove"))
                    plugin.RemoveWipe(wipe);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Take this mistake off the count.");
            }
        }
        else
        {
            ImGui.SameLine();
            if (ImGui.Button("Not a wipe"))
                plugin.RemoveWipe(wipe);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Take this one off the count.");
        }
    }

    /// <summary>Who said in party chat that it was them. That is no guess, so it comes first.</summary>
    /// <returns>True when you confirmed it.</returns>
    private bool DrawOwnedUp(WipeRecord wipe)
    {
        var confirmed = false;
        string Names(List<string> keys) => string.Join(" and ", keys.Select(k => wipe.Party.FirstOrDefault(p => p.Key == k)).OfType<Person>().Select(p => (p.Job.Length > 0 ? p.Job + " " : "") + p.Name.Split(' ')[0]));
        if (wipe.OwnedUp.Count > 0)
        {
            Theme.Bullet(false);
            ImGui.TextColored(Theme.Sure, $"{Names(wipe.OwnedUp)} said it was them");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Said in party chat (\"mb\", \"that was me\"). " + (plugin.Configuration.OneClick ? "Pick them below, or somebody else." : "Already ticked below; change it as you like.") + "\nWhat was written is not kept.");
            if (!plugin.Configuration.OneClick)
            {
                ImGui.SameLine();
                confirmed = ImGui.Button("Yes, save###yes");
            }
        }

        var sorry = wipe.SaidSorry.Except(wipe.OwnedUp).ToList();
        if (sorry.Count > 0)
            ImGui.TextDisabled($"{Names(sorry)} said sorry");
        if (wipe.OwnedUp.Count + sorry.Count > 0)
            ImGui.Separator();
        return confirmed;
    }

    /// <summary>
    /// What most likely set it off and who; a click on a name ticks it. Returns who was clicked when one click saves.
    /// </summary>
    private string? DrawGuess(WipeRecord wipe, Verdict guess, float scale)
    {
        if (guess.Certain)
        {
            ImGui.TextColored(Theme.Sure, "Almost certain");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("What was recorded shows who it was, and nobody else comes close.\nIn testing on new wipes this was right 18 times out of 20.");
        }
        else if (guess.OnRecord)
        {
            ImGui.TextColored(Theme.Accent, "On record");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("The fight decides whose job this was, and the record shows it was not done.\nThat this ended the pull is the plugin's reading.");
        }
        else
        {
            ImGui.TextDisabled("Most likely cause (a guess)");
        }

        ImGui.PushTextWrapPos(460 * scale);
        ImGui.TextUnformatted(guess.Text.Length > 0 ? $"{Clock(guess.AtSeconds)}  {guess.Text}" : "Nothing stood out.");
        if (guess.Hint.Length > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
            ImGui.TextUnformatted($"Usual way: {guess.Hint}");
            ImGui.PopStyleColor();
        }

        ImGui.PopTextWrapPos();

        var people = guess.Suspects.Where(s => s.Who.Length > 0 && s.Percent >= 10 && wipe.Party.Any(p => p.Key == s.Who)).Take(3).ToList();
        if (people.Count == 0 || guess.Suspects[0] is { Who: "", Percent: >= 60 })
        {
            ImGui.TextDisabled("Nobody in particular stands out.");
        }
        else
        {
            // One click and it is settled: what counts is what you confirm, never the guess by itself.
            if (!plugin.Configuration.OneClick && wipe.OwnedUp.Count == 0)
            {
                var first = wipe.Party.First(p => p.Key == people[0].Who);
                if (ImGui.Button($"Yes, it was {first.Name.Split(' ')[0]}###yes"))
                    return first.Key;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Picks this person, saves and closes the box.");
                ImGui.SameLine();
                ImGui.TextDisabled("or");
                ImGui.SameLine();
            }

            for (var i = 0; i < people.Count; i++)
            {
                var index = wipe.Party.FindIndex(p => p.Key == people[i].Who);
                var person = wipe.Party[index];
                if (i > 0)
                    ImGui.SameLine();
                var name = (person.Job.Length > 0 ? person.Job + " " : "") + person.Name.Split(' ')[0];
                if (ImGui.Button($"{name}  {people[i].Percent}%###guess{i}"))
                {
                    if (plugin.Configuration.OneClick)
                        return person.Key;
                    ticked[index] = !ticked[index];
                }

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(string.Join("\n", people[i].Reasons) + (plugin.Configuration.OneClick ? "\n\nClick to pick this person." : "\n\nClick to tick this person."));
            }
        }

        if (guess.Story.Count > 1)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("(what went wrong)");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(string.Join("\n", guess.Story));
        }

        if (people.Count > 0 && guess.Suspects[0] is not { Who: "", Percent: >= 60 })
            DrawSureSet(wipe, guess);

        ImGui.Separator();
        return null;
    }

    /// <summary>The smallest group that holds the right person at a rate that was checked: a claim that can be kept.</summary>
    private void DrawSureSet(WipeRecord wipe, Verdict guess)
    {
        if (sure.Guess != guess || sure.Revision != plugin.Book.Revision)
        {
            var bar = SureSet.For(guess.Familiar, plugin.Book.Records);
            var names = SureSet.Names(guess, bar).Select(k => wipe.Party.FirstOrDefault(p => p.Key == k)?.Name.Split(' ')[0]).OfType<string>().ToList();
            var text = names.Count == 0 ? "The record does not tell enough to narrow it down."
                : $"{bar.Of10} times in 10 it is {(names.Count == 1 ? names[0] : "one of these: " + string.Join(", ", names))}";
            sure = (guess, plugin.Book.Revision, text, bar.Own);
        }

        ImGui.TextUnformatted(sure.Text);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(sure.Own ? "Set by your own picks: that often the person you picked was among those named here."
                : "Checked on 474 judged wipes, on groups it was not set by.\nThe more names, the less the record tells. After " + SureSet.OwnEnough + " picks of yours it goes by those.");
    }

    private (Verdict? Guess, int Revision, string Text, bool Own) sure;

    /// <summary>The deaths of the pull, first one first: what hit, the HP that was left, debuffs and mitigation.</summary>
    private void DrawDeaths(WipeRecord wipe, float scale)
    {
        var deaths = wipe.Deaths;
        if (deaths.Count == 0)
        {
            ImGui.TextDisabled("No deaths were noted for this pull.");
            ImGui.Separator();
            return;
        }

        var shown = allDeaths ? deaths.Count : Math.Min(deaths.Count, Math.Max(1, plugin.Configuration.DeathsShown));
        var width = 460 * scale;
        var lines = 0;
        for (var i = 0; i < shown; i++)
            lines += 5 + (deaths[i].OnEnemy.Count > 0 ? 1 : 0);
        var height = Math.Min(lines * ImGui.GetTextLineHeightWithSpacing(), 330 * scale);

        ImGui.TextDisabled(shown < deaths.Count ? $"Deaths, first {shown} of {deaths.Count}" : "Deaths, in order");
        if (ImGui.BeginChild("###deaths", new Vector2(width, height), false))
        {
            ImGui.PushTextWrapPos(width - (16 * scale));
            for (var i = 0; i < shown; i++)
                DrawDeath(wipe, deaths[i], i + 1);
            ImGui.PopTextWrapPos();
        }

        ImGui.EndChild();

        if (shown < deaths.Count)
        {
            if (ImGui.SmallButton($"Show all {deaths.Count}"))
                allDeaths = true;
        }
        else if (allDeaths && deaths.Count > plugin.Configuration.DeathsShown && ImGui.SmallButton("Show fewer"))
        {
            allDeaths = false;
        }

        ImGui.Separator();
    }

    private static void DrawDeath(WipeRecord wipe, DeathNote death, int number)
    {
        var person = wipe.Party.FirstOrDefault(p => p.Key == death.Who);
        var who = person != null ? (person.Job.Length > 0 ? person.Job + " " : "") + person.Name : death.Who.Split('@')[0];

        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Accent, $"{number}.  {Clock(death.AtSeconds)}  {who}");

        string cause;
        if (death.KilledBy.Length == 0)
        {
            // A debuff about to run out is the usual killer when nothing hit (Doom, Throttle).
            var ending = death.Debuffs.Where(d => d.Seconds is > 0 and <= 2).Select(d => d.Name).Distinct().ToList();
            cause = ending.Count > 0
                ? $"no hit seen; {string.Join(", ", ending)} was about to run out"
                : "no hit seen just before (damage over time, a fall, or an instant kill)";
        }
        else
            cause = death.KilledBy + (death.Source.Length > 0 ? $" ({death.Source})" : "")
                    + (death.Damage > 0 ? $", {death.Damage:N0} damage" : ", no damage number");
        Line("Killed by", cause, null);

        var percent = death.MaxHp > 0 ? (int)Math.Round(100.0 * death.Hp / death.MaxHp) : 0;
        var hp = $"{death.Hp:N0} of {death.MaxHp:N0} ({percent}%)"
                 + (death.ShieldPercent > 0 ? $", plus a shield worth {death.ShieldPercent}%" : "");
        if (death.Damage > death.Hp && death.KilledBy.Length > 0 && death.ShieldPercent == 0)
            hp += $"; short by {death.Damage - death.Hp:N0}";
        Line("HP before", hp, null);

        Line("Debuffs", death.Debuffs.Count > 0 ? string.Join(", ", death.Debuffs) : "none",
            death.Debuffs.Count > 0 ? Theme.Warn : null);

        var mitigation = death.Mitigation.Count > 0 ? string.Join(", ", death.Mitigation) : "none";
        Line("Mitigation", mitigation, death.Mitigation.Count > 0 ? Theme.Good : Theme.Bad);
        if (death.OnEnemy.Count > 0)
            Line("On the enemy", string.Join(", ", death.OnEnemy), Theme.Good);
        ImGui.EndGroup();

        if (ImGui.IsItemHovered() && (death.AlsoHitBy.Count > 0 || death.Other.Count > 0))
        {
            var more = new List<string>();
            if (death.AlsoHitBy.Count > 0)
                more.Add("Also hit just before by: " + string.Join(", ", death.AlsoHitBy));
            if (death.Other.Count > 0)
                more.Add("Other effects: " + string.Join(", ", death.Other));
            ImGui.SetTooltip(string.Join("\n", more));
        }

        ImGui.Spacing();
    }

    private static void Line(string label, string text, Vector4? color)
    {
        ImGui.TextDisabled("     " + label + ":");
        ImGui.SameLine();
        if (color.HasValue)
            ImGui.PushStyleColor(ImGuiCol.Text, color.Value);
        ImGui.TextWrapped(text);
        if (color.HasValue)
            ImGui.PopStyleColor();
    }

    private static string Clock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

    private static string Ordinal(int n) => n switch
    {
        1 => "1st",
        2 => "2nd",
        3 => "3rd",
        _ => n + "th",
    };

    private void Done(WipeRecord wipe)
    {
        wipe.Note = note.Trim();
        plugin.Keep(wipe);
        record = null;
        IsOpen = false;
    }
}
