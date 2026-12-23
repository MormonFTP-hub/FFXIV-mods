using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;

namespace SongSubtitles.Windows;

/// <summary>The subtitles themselves: outlined text in the game's own font, in a box you can't click (unless unlocked).</summary>
public sealed class SubtitleOverlay : IDisposable
{
    private const string TestLine = "Song Subtitles: the words of the song show here";
    private const string TestNext = "and the line after it here";

    private readonly Plugin plugin;
    private readonly List<string> wrapped = new();

    private IFontHandle? font;
    private float fontSize;
    private long fontMadeAt;
    private long testUntil;
    private Vector2 appliedCenter = new(-1, -1);

    public SubtitleOverlay(Plugin plugin)
    {
        this.plugin = plugin;
    }

    private Configuration Config => plugin.Configuration;

    /// <summary>Show a sample line for a few seconds (to check size, colour and place).</summary>
    public void ShowTestLine(double seconds) =>
        testUntil = Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);

    public void Dispose()
    {
        font?.Dispose();
        font = null;
    }

    public void Draw()
    {
        // In a fight the box never takes clicks, even if it was left unlocked.
        var unlocked = !Config.Locked && !Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat];
        if (!plugin.TryGetSubtitle(out var line, out var next, out var alpha))
        {
            if (!unlocked && Stopwatch.GetTimestamp() >= testUntil)
                return;
            line = TestLine;
            next = Config.ShowNextLine ? TestNext : null;
            alpha = 1f;
        }

        EnsureFont();
        using var pushed = font is { Available: true } ? font.Push() : null;

        var scale = ImGuiHelpers.GlobalScale;
        var viewport = ImGuiHelpers.MainViewport;
        var lineHeight = ImGui.GetTextLineHeight();
        var pad = 10f * scale;
        var width = MathF.Max(240f * scale, viewport.Size.X * Math.Clamp(Config.WidthFraction, 0.2f, 1f));
        var rows = Config.ShowNextLine ? 4 : 3;
        var size = new Vector2(width, (lineHeight * rows) + (pad * 2));

        var center = new Vector2(Config.CenterX, Config.CenterY);
        var position = viewport.Pos + (viewport.Size * center) - (size / 2);

        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse
                    | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings
                    | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking;
        if (unlocked)
        {
            // Follow the settings sliders, otherwise leave the box where it was dragged.
            ImGui.SetNextWindowPos(position, center == appliedCenter ? ImGuiCond.Appearing : ImGuiCond.Always);
            ImGui.SetNextWindowBgAlpha(0.5f);
        }
        else
        {
            flags |= ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBackground;
            ImGui.SetNextWindowPos(position, ImGuiCond.Always);
        }

        appliedCenter = center;
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGuiHelpers.ForceNextWindowMainViewport();

        if (ImGui.Begin("###SongSubtitlesOverlay", flags))
        {
            var windowPos = ImGui.GetWindowPos();
            if (unlocked)
                RememberPlace(windowPos, size, viewport);
            DrawLines(windowPos, size, pad, lineHeight, line, next, alpha);
        }

        ImGui.End();
    }

    private void RememberPlace(Vector2 windowPos, Vector2 size, ImGuiViewportPtr viewport)
    {
        if (viewport.Size.X < 1 || viewport.Size.Y < 1)
            return;
        var now = (windowPos + (size / 2) - viewport.Pos) / viewport.Size;
        now = Vector2.Clamp(now, Vector2.Zero, Vector2.One);
        if (Vector2.DistanceSquared(now, appliedCenter) >= 1e-7f)
        {
            Config.CenterX = now.X;
            Config.CenterY = now.Y;
            appliedCenter = now;
            moved = true;
        }

        // Saved once, when the box is let go.
        if (moved && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            moved = false;
            Config.Save();
        }
    }

    private bool moved;

    private void DrawLines(Vector2 windowPos, Vector2 size, float pad, float lineHeight, string line, string? next, float alpha)
    {
        var maxWidth = size.X - (pad * 2);
        wrapped.Clear();
        Wrap(line, maxWidth, wrapped);
        var mainCount = wrapped.Count;
        if (next != null)
            Wrap(next, maxWidth, wrapped);

        // With the next line shown too, the line being sung always starts at the same height (one row above the
        // middle) and the next one goes below it: nothing hops when a next line comes or goes. On its own, the
        // line is centred.
        var rows = Math.Min(wrapped.Count, 3);
        var y = Config.ShowNextLine
            ? windowPos.Y + (size.Y / 2) - lineHeight
            : windowPos.Y + ((size.Y - (lineHeight * rows)) / 2);

        var text = Config.TextColor;
        var outline = Config.OutlineColor;
        var drawList = ImGui.GetWindowDrawList();
        var thickness = MathF.Max(1f, MathF.Round(ImGui.GetFontSize() / 15f));

        for (var i = 0; i < rows; i++)
        {
            var row = wrapped[i];
            if (row.Length == 0)
            {
                y += lineHeight;
                continue;
            }

            var a = i < mainCount ? alpha : alpha * 0.55f;
            var x = windowPos.X + ((size.X - ImGui.CalcTextSize(row).X) / 2);
            DrawOutlined(drawList, new Vector2(MathF.Round(x), MathF.Round(y)), row,
                ImGui.GetColorU32(text with { W = text.W * a }),
                ImGui.GetColorU32(outline with { W = outline.W * a * a }),
                thickness);
            y += lineHeight;
        }
    }

    private static void DrawOutlined(ImDrawListPtr drawList, Vector2 pos, string text, uint color, uint outline, float t)
    {
        // A soft drop shadow, then the outline in eight directions, then the text.
        drawList.AddText(pos + new Vector2(t + 1, t + 1), outline, text);
        for (var dx = -1; dx <= 1; dx++)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                if (dx != 0 || dy != 0)
                    drawList.AddText(pos + new Vector2(dx * t, dy * t), outline, text);
            }
        }

        drawList.AddText(pos, color, text);
    }

    /// <summary>Breaks a line at spaces so each piece fits; a word longer than the box (or text without spaces) breaks anywhere.</summary>
    private static void Wrap(string text, float maxWidth, List<string> into)
    {
        if (ImGui.CalcTextSize(text).X <= maxWidth)
        {
            into.Add(text);
            return;
        }

        var current = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (ImGui.CalcTextSize(candidate).X <= maxWidth)
            {
                current = candidate;
                continue;
            }

            if (current.Length > 0)
                into.Add(current);
            current = word;
            while (ImGui.CalcTextSize(current).X > maxWidth && current.Length > 1)
            {
                var fit = current.Length - 1;
                while (fit > 1 && ImGui.CalcTextSize(current[..fit]).X > maxWidth)
                    fit--;
                if (char.IsLowSurrogate(current[fit]) && fit > 1)
                    fit--;
                into.Add(current[..fit]);
                current = current[fit..];
            }
        }

        if (current.Length > 0)
            into.Add(current);
    }

    private void EnsureFont()
    {
        var want = Math.Clamp(Config.FontSize, 12f, 96f);
        if (font != null && MathF.Abs(want - fontSize) < 0.01f)
            return;

        // While the size slider is being dragged, don't build a font for every step.
        var now = Stopwatch.GetTimestamp();
        if (font != null && Stopwatch.GetElapsedTime(fontMadeAt, now).TotalSeconds < 0.3)
            return;

        try
        {
            var made = Plugin.PluginInterface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, want));
            font?.Dispose();
            font = made;
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not make the subtitle font; using the default one");
        }

        fontSize = want;
        fontMadeAt = now;
    }
}
