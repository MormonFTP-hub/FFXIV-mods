using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace WipeTally.Windows;

/// <summary>Puts the chosen look on the windows. Classic changes nothing at all.</summary>
public static class Theme
{
    public static readonly (Look Look, string Name, string Tip)[] Looks =
    [
        (Look.Classic, "Classic", "The look it always had: your own Dalamud style."),
        (Look.Lightless, "Lightless", "Dark and purple with a starry header, like Lightless Sync."),
        (Look.GirliePop, "Girlie pop", "Pink and round, with hearts and sparkles."),
    ];

    private static Look look;
    private static Palette? palette;

    /// <summary>Called when the plugin starts and when you pick another one.</summary>
    public static void Use(Look chosen) => (look, palette) = (chosen, Palette.Of(chosen));

    public static Look Current => look;

    // Words with a meaning keep it in every look.
    public static Vector4 Accent => palette?.Accent ?? ImGuiColors.DalamudYellow;
    public static Vector4 Good => palette?.Good ?? ImGuiColors.HealerGreen;
    public static Vector4 Bad => palette?.Bad ?? ImGuiColors.DalamudRed;
    public static Vector4 Warn => palette?.Warn ?? ImGuiColors.DalamudOrange;
    public static Vector4 Sure => palette?.Good ?? new Vector4(0.45f, 0.85f, 0.5f, 1f);
    public static Vector4 CounterAccent => palette?.CounterAccent ?? ImGuiColors.DalamudYellow;

    /// <summary>Returns how many colours and sizes were set, for <see cref="Pop"/>.</summary>
    public static (int Colors, int Sizes) Push(bool counter)
    {
        if (palette is not { } p)
            return (0, 0);
        var (colors, sizes) = (0, 0);
        void Color(ImGuiCol which, Vector4 value)
        {
            ImGui.PushStyleColor(which, value);
            colors++;
        }

        void Size(ImGuiStyleVar which, float value)
        {
            ImGui.PushStyleVar(which, value * ImGuiHelpers.GlobalScale);
            sizes++;
        }

        void Room(ImGuiStyleVar which, Vector2 value)
        {
            ImGui.PushStyleVar(which, value * ImGuiHelpers.GlobalScale);
            sizes++;
        }

        Color(ImGuiCol.Text, counter ? p.CounterText : p.Text);
        Color(ImGuiCol.TextDisabled, counter ? p.CounterMuted : p.Muted);
        Color(ImGuiCol.WindowBg, counter ? p.Counter : p.Window);
        Color(ImGuiCol.ChildBg, p.Panel);
        Color(ImGuiCol.PopupBg, p.Popup);
        Color(ImGuiCol.Border, p.Border);
        Color(ImGuiCol.BorderShadow, Vector4.Zero);
        Color(ImGuiCol.TitleBg, p.Title);
        Color(ImGuiCol.TitleBgActive, p.TitleActive);
        Color(ImGuiCol.TitleBgCollapsed, p.Title);
        Color(ImGuiCol.FrameBg, p.Field);
        Color(ImGuiCol.FrameBgHovered, p.FieldHover);
        Color(ImGuiCol.FrameBgActive, p.FieldActive);
        Color(ImGuiCol.Button, p.Button);
        Color(ImGuiCol.ButtonHovered, p.ButtonHover);
        Color(ImGuiCol.ButtonActive, p.ButtonActive);
        Color(ImGuiCol.Header, p.Button);
        Color(ImGuiCol.HeaderHovered, p.ButtonHover);
        Color(ImGuiCol.HeaderActive, p.ButtonActive);
        Color(ImGuiCol.Tab, p.Tab);
        Color(ImGuiCol.TabHovered, p.ButtonHover);
        Color(ImGuiCol.TabActive, p.TabActive);
        Color(ImGuiCol.TabUnfocused, p.Tab);
        Color(ImGuiCol.TabUnfocusedActive, p.TabActive);
        Color(ImGuiCol.Separator, p.Line);
        Color(ImGuiCol.SeparatorHovered, p.ButtonHover);
        Color(ImGuiCol.SeparatorActive, p.ButtonActive);
        Color(ImGuiCol.ScrollbarBg, Vector4.Zero);
        Color(ImGuiCol.ScrollbarGrab, p.Grab);
        Color(ImGuiCol.ScrollbarGrabHovered, p.ButtonHover);
        Color(ImGuiCol.ScrollbarGrabActive, p.ButtonActive);
        Color(ImGuiCol.SliderGrab, p.Grab);
        Color(ImGuiCol.SliderGrabActive, p.Check);
        Color(ImGuiCol.CheckMark, p.Check);
        Color(ImGuiCol.ResizeGrip, Vector4.Zero);
        Color(ImGuiCol.ResizeGripHovered, p.ButtonHover);
        Color(ImGuiCol.ResizeGripActive, p.ButtonActive);
        Color(ImGuiCol.TableHeaderBg, p.TableHeader);
        Color(ImGuiCol.TableBorderStrong, p.Line);
        Color(ImGuiCol.TableBorderLight, p.Line);
        Color(ImGuiCol.TableRowBg, Vector4.Zero);
        Color(ImGuiCol.TableRowBgAlt, p.TableRow);
        Color(ImGuiCol.PlotHistogram, p.Bar);
        Color(ImGuiCol.TextSelectedBg, p.ButtonActive);

        Room(ImGuiStyleVar.WindowPadding, p.WindowPadding);
        Room(ImGuiStyleVar.FramePadding, p.FramePadding);
        Room(ImGuiStyleVar.ItemSpacing, counter ? new Vector2(6, 3) : p.ItemSpacing);
        Size(ImGuiStyleVar.WindowRounding, p.WindowRounding);
        Size(ImGuiStyleVar.WindowBorderSize, p.BorderSize);
        Size(ImGuiStyleVar.PopupBorderSize, p.BorderSize);
        Size(ImGuiStyleVar.FrameBorderSize, p.FieldBorder);
        Size(ImGuiStyleVar.ChildRounding, p.Rounding);
        Size(ImGuiStyleVar.FrameRounding, p.Rounding);
        Size(ImGuiStyleVar.PopupRounding, p.Rounding);
        Size(ImGuiStyleVar.ScrollbarRounding, p.Rounding);
        Size(ImGuiStyleVar.GrabRounding, p.Rounding);
        Size(ImGuiStyleVar.TabRounding, p.Rounding);
        return (colors, sizes);
    }

    public static void Pop((int Colors, int Sizes) pushed)
    {
        if (pushed.Sizes > 0)
            ImGui.PopStyleVar(pushed.Sizes);
        if (pushed.Colors > 0)
            ImGui.PopStyleColor(pushed.Colors);
    }

    /// <summary>
    /// The band at the top of a window: a gradient with stars or hearts, a headline and a quieter line under it. In Classic
    /// it is plain text; <paramref name="classic"/>: whether to show it there at all.
    /// </summary>
    public static void Band(string headline, string under, bool classic)
    {
        if (palette is not { } p)
        {
            if (!classic)
                return;
            ImGui.TextUnformatted(headline);
            if (under.Length > 0)
                ImGui.TextDisabled(under);
            ImGui.Separator();
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var pad = 7 * scale;
        var height = (pad * 2) + ImGui.GetTextLineHeight() + (under.Length > 0 ? ImGui.GetTextLineHeightWithSpacing() : 0);
        // From edge to edge, whatever the padding of the window is.
        var from = new Vector2(ImGui.GetWindowPos().X, ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().WindowPadding.Y);
        var to = new Vector2(from.X + ImGui.GetWindowWidth(), from.Y + height);
        var draw = ImGui.GetWindowDrawList();
        // The window's own clip ends at its padding; the border stays free.
        var edge = new Vector2(p.BorderSize * scale, 0);
        draw.PushClipRect(from + edge, to - edge, false);
        var (top, bottom) = (ImGui.GetColorU32(p.BandTop), ImGui.GetColorU32(p.BandBottom));
        draw.AddRectFilledMultiColor(from, to, top, top, bottom, bottom);
        var words = ImGui.GetStyle().WindowPadding.X + Math.Max(ImGui.CalcTextSize(headline).X, ImGui.CalcTextSize(under).X) + (8 * scale);
        Scatter(draw, p, from, to - from, words, scale);
        draw.PopClipRect();

        var left = ImGui.GetCursorPosX();
        var y = ImGui.GetCursorPosY() - ImGui.GetStyle().WindowPadding.Y;
        ImGui.SetCursorPos(new Vector2(left, y + pad));
        ImGui.TextColored(p.BandText, headline);
        if (under.Length > 0)
            ImGui.TextColored(p.BandMuted, under);
        ImGui.SetCursorPos(new Vector2(left, y + height + (6 * scale)));
    }

    /// <summary>A small star or heart in front of a line of text.</summary>
    public static void Bullet(bool counter)
    {
        if (palette is not { } p)
            return;
        var size = ImGui.GetTextLineHeight();
        var at = ImGui.GetCursorScreenPos() + new Vector2(size * 0.45f, size * 0.52f);
        var color = ImGui.GetColorU32(counter ? p.CounterAccent : p.Accent);
        var draw = ImGui.GetWindowDrawList();
        if (p.Shape == Sprinkles.Hearts)
            Heart(draw, at, size * 0.36f, color);
        else
            Sparkle(draw, at, size * 0.42f, color);
        ImGui.Dummy(new Vector2(size * 0.9f, size));
        ImGui.SameLine();
    }

    /// <summary>Three dots in the colours of a look, for the picker.</summary>
    public static void Swatch(Look which)
    {
        var p = Palette.Of(which);
        Vector4[] colors = p != null ? [p.Window with { W = 1 }, p.ButtonHover, p.Accent] : [new(0.06f, 0.06f, 0.06f, 1), ImGuiColors.DalamudWhite, ImGuiColors.DalamudYellow];
        var size = ImGui.GetTextLineHeight();
        var at = ImGui.GetCursorScreenPos() + new Vector2(size * 0.5f, ImGui.GetFrameHeight() * 0.5f);
        var draw = ImGui.GetWindowDrawList();
        for (var i = 0; i < colors.Length; i++)
        {
            draw.AddCircleFilled(at + new Vector2(i * size * 0.72f, 0), size * 0.42f, ImGui.GetColorU32(new Vector4(0.5f, 0.5f, 0.5f, 1)));
            draw.AddCircleFilled(at + new Vector2(i * size * 0.72f, 0), size * 0.36f, ImGui.GetColorU32(colors[i]));
        }

        ImGui.Dummy(new Vector2(size * 2.5f, ImGui.GetFrameHeight()));
    }

    // ---- stars and hearts ----------------------------------------------------------------------------------------

    /// <summary>Always the same scattered places; only how bright they are and, for hearts, how high, changes with time.</summary>
    /// <param name="words">How far the text reaches: nothing floats behind it.</param>
    private static void Scatter(ImDrawListPtr draw, Palette p, Vector2 from, Vector2 size, float words, float scale)
    {
        var still = Plugin.PluginInterface.UiBuilder.ShouldUseReducedMotion;
        var time = still ? 0 : ImGui.GetTime();
        static float Dice(int i, int n) => (float)Frac(Math.Sin((i * 127.1) + (n * 311.7)) * 43758.5453);
        // By area, so that a wide window is not emptier than a narrow one.
        var many = Math.Clamp((int)(size.X * size.Y / (620 * scale * scale)), 8, 70);
        for (var i = 0; i < many; i++)
        {
            var twinkle = 0.55f + (0.45f * (float)Math.Sin((time * (0.8 + Dice(i, 3))) + (Dice(i, 4) * 6.28)));
            var x = from.X + (Dice(i, 1) * size.X);
            if (x < from.X + words)
                continue;
            if (p.Shape == Sprinkles.Stars)
            {
                var at = new Vector2(x, from.Y + (Dice(i, 2) * size.Y));
                var bright = ImGui.GetColorU32(p.Sprinkle with { W = 0.25f + (0.65f * twinkle * Dice(i, 5)) });
                if (i % 9 == 0)
                    Sparkle(draw, at, (2.2f + (1.8f * twinkle)) * scale, bright);
                else
                    draw.AddCircleFilled(at, (0.6f + (0.7f * Dice(i, 6))) * scale, bright);
            }
            else
            {
                // Hearts drift up slowly and come in again from below; every third one is a sparkle that stays.
                if (i % 3 == 2)
                {
                    Sparkle(draw, new Vector2(x, from.Y + (Dice(i, 2) * size.Y)), (2 + (2.4f * twinkle)) * scale, ImGui.GetColorU32(p.SprinkleToo with { W = 0.35f + (0.55f * twinkle) }));
                    continue;
                }

                var rise = (float)Frac(Dice(i, 2) - (time * (0.03 + (0.04 * Dice(i, 7)))));
                var at = new Vector2(x + (2 * scale * (float)Math.Sin((time * 0.9) + i)), from.Y + (((rise * 1.4f) - 0.2f) * size.Y));
                // Mixed with the band instead of see-through: its two halves overlap.
                var ground = Vector4.Lerp(p.BandTop, p.BandBottom, Math.Clamp((at.Y - from.Y) / size.Y, 0, 1));
                Heart(draw, at, (2.6f + (3.2f * Dice(i, 6))) * scale, ImGui.GetColorU32(Vector4.Lerp(ground, p.Sprinkle, 0.3f + (0.45f * Dice(i, 5)))));
            }
        }

        // A shooting star now and then.
        if (p.Shape != Sprinkles.Stars || still)
            return;
        const double every = 7, lasts = 0.9;
        var turn = (int)(time / every);
        var gone = (time % every) / lasts;
        if (gone >= 1)
            return;
        var start = from + new Vector2(size.X * (0.15f + (0.6f * Dice(turn, 11))), size.Y * 0.1f * Dice(turn, 12));
        var head = start + (new Vector2(size.X * 0.28f, size.Y * 0.8f) * (float)gone);
        var fade = (float)Math.Sin(gone * Math.PI);
        for (var i = 0; i < 8; i++)
        {
            var (a, b) = (head - (new Vector2(5, 2.6f) * scale * i), head - (new Vector2(5, 2.6f) * scale * (i + 1)));
            draw.AddLine(a, b, ImGui.GetColorU32(p.SprinkleToo with { W = fade * (1 - (i / 8f)) }), 1.6f * scale);
        }
    }

    private static double Frac(double v) => v - Math.Floor(v);

    /// <summary>Four points with waisted sides.</summary>
    private static void Sparkle(ImDrawListPtr draw, Vector2 at, float size, uint color)
    {
        var waist = size * 0.26f;
        draw.AddQuadFilled(at + new Vector2(0, -size), at + new Vector2(waist, 0), at + new Vector2(0, size), at + new Vector2(-waist, 0), color);
        draw.AddQuadFilled(at + new Vector2(-size, 0), at + new Vector2(0, -waist), at + new Vector2(size, 0), at + new Vector2(0, waist), color);
    }

    /// <summary>For solid colours: made of two halves that overlap a little.</summary>
    private static void Heart(ImDrawListPtr draw, Vector2 at, float size, uint color)
    {
        // Each half is without dents, which is what can be filled; a little over the middle, so that no line shows there.
        var over = size * 0.14f;
        foreach (var side in new[] { -1, 1 })
        {
            draw.PathLineTo(at + new Vector2(-side * over, size * 0.93f));
            draw.PathLineTo(at + new Vector2(0, size));
            for (var i = 0; i <= 8; i++)
            {
                // From the lower tip round the lobe to the notch.
                var turn = Math.PI * (0.12 - (i / 8.0 * 1.0));
                draw.PathLineTo(at + new Vector2(side * size * (0.5f + (0.5f * (float)Math.Cos(turn))), size * (-0.28f + (0.5f * (float)Math.Sin(turn)))));
            }

            draw.PathLineTo(at + new Vector2(0, -0.28f * size));
            draw.PathLineTo(at + new Vector2(-side * over, -0.1f * size));
            draw.PathFillConvex(color);
        }
    }
}

/// <summary>A window that wears the chosen look.</summary>
public abstract class ThemedWindow(string name, ImGuiWindowFlags flags = ImGuiWindowFlags.None) : Window(name, flags)
{
    private (int Colors, int Sizes) pushed;

    /// <summary>The small counter has its own colours.</summary>
    protected virtual bool IsCounter => false;

    public override void PreDraw() => pushed = Theme.Push(IsCounter);

    public override void PostDraw()
    {
        Theme.Pop(pushed);
        pushed = (0, 0);
    }
}
