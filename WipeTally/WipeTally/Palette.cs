using System.Numerics;

namespace WipeTally;

/// <summary>How the windows look. The numbers are saved: only add at the end.</summary>
public enum Look
{
    /// <summary>Dalamud's own style, whatever you set there.</summary>
    Classic,

    /// <summary>Near-black and purple with a starry header, after Lightless Sync.</summary>
    Lightless,

    /// <summary>Pink, round, with hearts and sparkles.</summary>
    GirliePop,
}

/// <summary>What floats in the header.</summary>
public enum Sprinkles
{
    Stars,
    Hearts,
}

/// <summary>The colours and shapes of one look. No ImGui in here, so that the checks can hold text against its background.</summary>
public sealed record Palette
{
    public required Vector4 Text { get; init; }
    public required Vector4 Muted { get; init; }
    public required Vector4 Window { get; init; }
    public required Vector4 Panel { get; init; }
    public required Vector4 Popup { get; init; }
    public required Vector4 Border { get; init; }
    public required Vector4 Line { get; init; }
    public required Vector4 Title { get; init; }
    public required Vector4 TitleActive { get; init; }
    public required Vector4 Field { get; init; }
    public required Vector4 FieldHover { get; init; }
    public required Vector4 FieldActive { get; init; }
    public required Vector4 Button { get; init; }
    public required Vector4 ButtonHover { get; init; }
    public required Vector4 ButtonActive { get; init; }
    public required Vector4 Tab { get; init; }
    public required Vector4 TabActive { get; init; }
    public required Vector4 TableHeader { get; init; }
    public required Vector4 TableRow { get; init; }
    public required Vector4 Grab { get; init; }
    public required Vector4 Check { get; init; }
    public required Vector4 Bar { get; init; }

    // Words with a meaning.
    public required Vector4 Accent { get; init; }
    public required Vector4 Good { get; init; }
    public required Vector4 Bad { get; init; }
    public required Vector4 Warn { get; init; }

    // The header band.
    public required Vector4 BandTop { get; init; }
    public required Vector4 BandBottom { get; init; }
    public required Vector4 BandText { get; init; }
    public required Vector4 BandMuted { get; init; }
    public required Vector4 Sprinkle { get; init; }
    public required Vector4 SprinkleToo { get; init; }
    public required Sprinkles Shape { get; init; }

    // The small counter lies on the game itself, see-through: it needs its own.
    public required Vector4 Counter { get; init; }
    public required Vector4 CounterText { get; init; }
    public required Vector4 CounterMuted { get; init; }
    public required Vector4 CounterAccent { get; init; }

    public required float WindowRounding { get; init; }
    public required float Rounding { get; init; }
    public required float BorderSize { get; init; }

    /// <summary>Round fields, boxes and buttons: without it an empty box can hardly be seen.</summary>
    public required float FieldBorder { get; init; }
    public required Vector2 WindowPadding { get; init; }
    public required Vector2 FramePadding { get; init; }
    public required Vector2 ItemSpacing { get; init; }

    private static Vector4 C(uint rgb, float alpha = 1) => new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);

    /// <summary>The colours of a look; null for Classic, which leaves everything to Dalamud.</summary>
    public static Palette? Of(Look look) => look switch
    {
        Look.Lightless => Lightless,
        Look.GirliePop => GirliePop,
        _ => null,
    };

    private static readonly Palette Lightless = new()
    {
        Text = C(0xFFFFFF), Muted = C(0x9A9A9A),
        Window = C(0x171717, 0.86f), Panel = C(0x171717, 0.26f), Popup = C(0x171717, 0.97f),
        Border = C(0x505050), Line = C(0x4B4B4B, 0.47f), Title = C(0x181818, 0.91f), TitleActive = C(0x1E1E1E),
        Field = C(0x282828), FieldHover = C(0x3A3A3A), FieldActive = C(0x1E1E1E),
        Button = C(0x323232), ButtonHover = C(0x9375D1), ButtonActive = C(0x7F61BE),
        Tab = C(0x282828), TabActive = C(0x9375D1), TableHeader = C(0x303030), TableRow = C(0xFFFFFF, 0.06f),
        Grab = C(0x656565), Check = C(0xAD8AF5), Bar = C(0x7F61BE),
        Accent = C(0xBE9EFF), Good = C(0x7CD68A), Bad = C(0xF07070), Warn = C(0xFFB366),
        BandTop = C(0x140D26), BandBottom = C(0x2A1B47), BandText = C(0xFFFFFF), BandMuted = C(0xB9A9DC),
        Sprinkle = C(0xFFFFFF), SprinkleToo = C(0x66CCFF), Shape = Sprinkles.Stars,
        Counter = C(0x120C20), CounterText = C(0xFFFFFF), CounterMuted = C(0xB9A9DC), CounterAccent = C(0xBE9EFF),
        WindowRounding = 7, Rounding = 4, BorderSize = 1.5f, FieldBorder = 1,
        WindowPadding = new Vector2(8, 8), FramePadding = new Vector2(6, 3), ItemSpacing = new Vector2(6, 5),
    };

    private static readonly Palette GirliePop = new()
    {
        Text = C(0x5A1140), Muted = C(0x94447A),
        Window = C(0xFFE9F3, 0.97f), Panel = C(0xFFFFFF, 0.35f), Popup = C(0xFFF6FA, 0.99f),
        Border = C(0xFF8CC3), Line = C(0xFF8CC3, 0.65f), Title = C(0xFFC4DF), TitleActive = C(0xFFA3CF),
        Field = C(0xFFFFFF), FieldHover = C(0xFFDCEC), FieldActive = C(0xFFC9E2),
        Button = C(0xFFB3D7), ButtonHover = C(0xFF94C8), ButtonActive = C(0xFF7DBC),
        Tab = C(0xFFD3E7), TabActive = C(0xFF9ECB), TableHeader = C(0xFFC4DF), TableRow = C(0xFF7AB8, 0.13f),
        Grab = C(0xFF7AB8), Check = C(0xF0257F), Bar = C(0xFF9ECB),
        Accent = C(0xC2116B), Good = C(0x13714A), Bad = C(0xC4142F), Warn = C(0x9C4A00),
        BandTop = C(0xFF6FB5), BandBottom = C(0xFFB8DA), BandText = C(0x4A0A33), BandMuted = C(0x6B1F4F),
        Sprinkle = C(0xFFFFFF), SprinkleToo = C(0xFFF3A8), Shape = Sprinkles.Hearts,
        Counter = C(0xB3156A), CounterText = C(0xFFFFFF), CounterMuted = C(0xFFD3E7), CounterAccent = C(0xFFE27A),
        WindowRounding = 14, Rounding = 10, BorderSize = 2, FieldBorder = 1,
        WindowPadding = new Vector2(10, 10), FramePadding = new Vector2(9, 4), ItemSpacing = new Vector2(7, 6),
    };

    /// <summary>How well one colour reads on another, 1 to 21 (4.5 is the usual minimum for text); see-through ones over the game's colour.</summary>
    public static double Contrast(Vector4 text, Vector4 back, Vector4 behind)
    {
        static double Light(Vector4 c)
        {
            static double One(double v) => v <= 0.03928 ? v / 12.92 : System.Math.Pow((v + 0.055) / 1.055, 2.4);
            return (0.2126 * One(c.X)) + (0.7152 * One(c.Y)) + (0.0722 * One(c.Z));
        }

        static Vector4 Over(Vector4 top, Vector4 under) => new((top.X * top.W) + (under.X * (1 - top.W)), (top.Y * top.W) + (under.Y * (1 - top.W)), (top.Z * top.W) + (under.Z * (1 - top.W)), 1);
        var ground = Over(back, behind);
        var (a, b) = (Light(Over(text, ground)), Light(ground));
        return (System.Math.Max(a, b) + 0.05) / (System.Math.Min(a, b) + 0.05);
    }
}
