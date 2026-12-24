using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace WipeTally.Windows;

/// <summary>The small counter on screen: how many wipes, and who has how many.</summary>
public sealed class OverlayWindow : ThemedWindow
{
    private const ImGuiWindowFlags LockedFlags = ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoInputs;

    private readonly Plugin plugin;
    private bool pressedOnMe;
    private Vector2 pressedAt;

    public OverlayWindow(Plugin plugin)
        : base("Wipe Tally Counter###WipeTallyOverlay",
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav)
    {
        this.plugin = plugin;
        IsOpen = true;
        RespectCloseHotkey = false;
    }

    public override bool DrawConditions()
    {
        var config = plugin.Configuration;
        if (!config.ShowOverlay)
            return false;
        if (!config.LockOverlay)
            return true;
        if (config.OverlayOnlyInDuties && !Plugin.InDuty())
            return false;
        var tally = plugin.TallyFor(config.OverlayScope);
        return !config.OverlayHideWhenEmpty || tally.Wipes > 0 || tally.Rows.Count > 0;
    }

    protected override bool IsCounter => true;

    public override void PreDraw()
    {
        base.PreDraw();
        var config = plugin.Configuration;
        if (config.LockOverlay)
            Flags |= LockedFlags;
        else
            Flags &= ~LockedFlags;

        var viewport = ImGuiHelpers.MainViewport;
        ImGui.SetNextWindowPos(viewport.Pos + new Vector2(viewport.Size.X * 0.02f, viewport.Size.Y * 0.30f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(config.LockOverlay ? config.OverlayOpacity : MathF.Max(config.OverlayOpacity, 0.6f));
    }

    public override void Draw()
    {
        var config = plugin.Configuration;
        var tally = plugin.TallyFor(config.OverlayScope);
        ImGui.SetWindowFontScale(Math.Clamp(config.OverlayScale, 0.6f, 2.5f));

        Theme.Bullet(true);
        ImGui.TextDisabled("Wipes");
        ImGui.SameLine();
        ImGui.TextColored(Theme.CounterAccent, tally.Wipes.ToString());

        if (config.OverlayNames && tally.Rows.Count > 0)
        {
            var shown = Math.Min(tally.Rows.Count, Math.Max(1, config.OverlayRows));
            var names = config.OverlayFullNames ? null : TallyBook.ShortNames(tally.Rows);
            if (ImGui.BeginTable("###counts", 2, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoSavedSettings))
            {
                for (var i = 0; i < shown; i++)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Theme.CounterAccent, tally.Rows[i].Count.ToString());
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(names != null ? names[i] : tally.Rows[i].Name);
                }

                ImGui.EndTable();
            }

            if (tally.Rows.Count > shown)
                ImGui.TextDisabled($"+{tally.Rows.Count - shown} more");
        }

        if (!config.LockOverlay)
        {
            ImGui.TextDisabled("Drag me, then /wipetally lock");
            if (config.OverlayRightClick)
                ImGui.TextDisabled("Right-click: who was at fault");
        }

        if (config.OverlayRightClick)
            WatchRightClick(config.LockOverlay);
    }

    /// <summary>
    /// A right-click on the counter opens the "who was at fault" box. Locked, the counter takes no input and ImGui
    /// can't say it is hovered, so go by its rectangle. A press that turns into a drag is the camera, not a click.
    /// </summary>
    private void WatchRightClick(bool locked)
    {
        var mouse = ImGui.GetMousePos();
        bool over;
        if (locked)
        {
            var min = ImGui.GetWindowPos();
            var max = min + ImGui.GetWindowSize();
            over = mouse.X >= min.X && mouse.Y >= min.Y && mouse.X < max.X && mouse.Y < max.Y
                   && !ImGui.GetIO().WantCaptureMouse;
        }
        else
        {
            over = ImGui.IsWindowHovered();
        }

        if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            pressedOnMe = over;
            pressedAt = mouse;
        }

        if (!ImGui.IsMouseReleased(ImGuiMouseButton.Right))
            return;

        var click = pressedOnMe && over && Vector2.Distance(mouse, pressedAt) < 6 * ImGuiHelpers.GlobalScale;
        pressedOnMe = false;
        if (click)
            plugin.OpenFaultBox();
    }
}
