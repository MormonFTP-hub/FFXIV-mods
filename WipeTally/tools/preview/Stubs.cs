// Just enough of Dalamud and of the plugin for the windows to draw themselves.
using System.Numerics;
using Dalamud.Bindings.ImGui;
using WipeTally;

namespace Dalamud.Configuration
{
    public interface IPluginConfiguration
    {
        int Version { get; set; }
    }
}

namespace Dalamud.Interface.Colors
{
    /// <summary>The values Dalamud has.</summary>
    public static class ImGuiColors
    {
        public static readonly Vector4 DalamudRed = new(1, 0, 0, 1), DalamudGrey = new(0.7f, 0.7f, 0.7f, 1), DalamudWhite = new(1, 1, 1, 1), DalamudOrange = new(1, 0.709f, 0, 1),
            DalamudYellow = new(1, 1, 0.4f, 1), HealerGreen = new(0, 0.8f, 0.133f, 1);
    }
}

namespace Dalamud.Interface.Utility
{
    public static class ImGuiHelpers
    {
        public static float GlobalScale => 1.5f;
        public static (Vector2 Pos, Vector2 Size) MainViewport => (Vector2.Zero, ImGui.GetIO().DisplaySize);
    }
}

namespace Dalamud.Interface.Windowing
{
    /// <summary>Calls things in the order Dalamud's window system does.</summary>
    public abstract class Window(string name, ImGuiWindowFlags flags = ImGuiWindowFlags.None)
    {
        public struct WindowSizeConstraints
        {
            public Vector2 MinimumSize, MaximumSize;
        }

        public ImGuiWindowFlags Flags = flags;
        public bool IsOpen;
        public bool RespectCloseHotkey;
        public Vector2? Size;
        public ImGuiCond SizeCondition;
        public WindowSizeConstraints? SizeConstraints;
        public Vector2 Place;

        public virtual bool DrawConditions() => true;
        public virtual void PreDraw() { }
        public virtual void PostDraw() { }
        public abstract void Draw();

        public void Frame()
        {
            if (!IsOpen || !DrawConditions())
                return;
            PreDraw();
            ImGui.SetNextWindowPos(Place, ImGuiCond.Always);
            if (Size is { } size)
                ImGui.SetNextWindowSize(size, ImGuiCond.Always);
            if (ImGui.Begin(name, ref IsOpen, Flags))
                Draw();
            ImGui.End();
            PostDraw();
        }
    }
}

namespace WipeTally
{
    public sealed class FakeBuilder
    {
        public bool ShouldUseReducedMotion => false;
    }

    public sealed class FakeInterface
    {
        public FakeBuilder UiBuilder { get; } = new();
        public void SavePluginConfig(object config) { }
    }

    public sealed class Plugin
    {
        public static FakeInterface PluginInterface { get; } = new();
        public Configuration Configuration { get; } = new();
        public TallyBook Book { get; } = new();
        public static uint Territory => 1122;
        public static bool InDuty() => true;
        public Tally TallyFor(TallyScope scope) => Book.Count(scope, DateTime.Now, Territory, Configuration.SessionGapHours);
        public static string ScopeName(TallyScope scope) => scope switch { TallyScope.Session => "This session", TallyScope.ThisDuty => "This duty", _ => "All time" };
        public bool IsPullRecord(WipeRecord record) => false;
        public void OpenFaultBox() { }
        public void Keep(WipeRecord record) { }
        public void CountAsWipe(WipeRecord record) { }
        public void Ask(WipeRecord record, bool fromWipe = false) { }
        public WipeRecord AddWipe(int pullSeconds, bool byHand) => new();
        public void RemoveWipe(WipeRecord record) { }
        public void StartSession() { }
        public void ClearAll() { }
    }
}
