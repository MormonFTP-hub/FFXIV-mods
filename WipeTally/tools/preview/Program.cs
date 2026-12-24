// preview <folder>: a picture of the windows in every look. The names are invented.
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using WipeTally;
using WipeTally.Windows;
using Window = Dalamud.Interface.Windowing.Window;

unsafe
{
    const int width = 1500, height = 1010;
    const float scale = 1.5f;
    var folder = args.Length > 0 ? args[0] : ".";
    Directory.CreateDirectory(folder);
    ImGui.InitApi(new HexaGen.Runtime.NativeLibraryContext(Path.Combine(AppContext.BaseDirectory, "cimgui.dll")));
    ImGui.SetCurrentContext(ImGui.CreateContext());
    var io = ImGui.GetIO();
    io.DisplaySize = new Vector2(width, height);
    io.IniFilename = null;
    var assets = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"XIVLauncher\dalamudAssets");
    var font = Directory.GetFiles(assets, "NotoSansCJKjp-Medium.otf", SearchOption.AllDirectories).First();
    io.Fonts.AddFontFromFileTTF(font, 17 * scale, default, io.Fonts.GetGlyphRangesDefault());
    io.Fonts.Build();
    byte* pixels;
    int wide, tall;
    io.Fonts.GetTexDataAsRGBA32(0, &pixels, &wide, &tall);
    var (fw, fh) = (wide, tall);
    var atlas = new uint[fw * fh];
    new ReadOnlySpan<uint>(pixels, fw * fh).CopyTo(atlas);
    io.Fonts.SetTexID(0, new ImTextureID(1));
    DalamudStyle();

    foreach (var (look, name, _) in Theme.Looks)
    {
        foreach (var settings in new[] { false, true })
        {
            var plugin = Example();
            plugin.Configuration.Look = look;
            Theme.Use(look);
            var main = new MainWindow(plugin) { IsOpen = true, Place = new Vector2(30, 30), Size = new Vector2(settings ? 800 : 690, settings ? 950 : 560) };
            if (look == Look.GirliePop)
                (plugin.Book.Records[^1].OwnedUp, plugin.Book.Records[^1].SaidSorry, plugin.Book.Records[^1].Blamed) = ([], [], []);
            var ask = new AskWindow(plugin) { Place = new Vector2(745, 30) };
            ask.Show(plugin.Book.Records[^1], true);
            var counter = new OverlayWindow(plugin) { Place = new Vector2(30, 640) };
            Window[] windows = settings ? [main] : [main, ask, counter];
            // Some frames for the sizes to settle; then the Settings tab is clicked.
            for (var frame = 0; frame < 30; frame++)
            {
                io.DeltaTime = 0.25f;
                var tab = settings && frame is > 5 and < 9 ? SettingsTab() : new Vector2(-50, -50);
                io.AddMousePosEvent(tab.X, tab.Y);
                io.AddMouseButtonEvent(0, settings && frame == 7);
                ImGui.NewFrame();
                foreach (var w in windows)
                    w.Frame();
                ImGui.Render();
            }

            Save(Path.Combine(folder, $"{name.ToLowerInvariant().Replace(' ', '-')}{(settings ? "-settings" : "")}.png"), ImGui.GetDrawData(), settings ? 860 : width, height);
        }
    }

    // Where the Settings tab lies in each look, at this size.
    static Vector2 SettingsTab() => Theme.Current switch { Look.Lightless => new(252, 171), Look.GirliePop => new(277, 177), _ => new(237, 93) };

    // Dalamud's standard style, roughly; in the game Classic wears whatever you set there.
    static void DalamudStyle()
    {
        var style = ImGui.GetStyle();
        ImGui.StyleColorsDark();
        (style.WindowRounding, style.FrameRounding, style.PopupRounding, style.GrabRounding, style.TabRounding, style.ScrollbarRounding) = (4, 4, 4, 3, 4, 9);
        (style.WindowBorderSize, style.FrameBorderSize) = (0, 0);
        style.Colors[(int)ImGuiCol.WindowBg] = new Vector4(0.06f, 0.06f, 0.06f, 0.93f);
        style.Colors[(int)ImGuiCol.FrameBg] = new Vector4(0.29f, 0.29f, 0.29f, 0.54f);
        style.Colors[(int)ImGuiCol.TitleBgActive] = new Vector4(0.15f, 0.15f, 0.15f, 1);
        style.Colors[(int)ImGuiCol.TitleBg] = new Vector4(0.02f, 0.02f, 0.02f, 1);
        style.Colors[(int)ImGuiCol.CheckMark] = new Vector4(0.86f, 0.86f, 0.86f, 1);
        style.Colors[(int)ImGuiCol.SliderGrab] = new Vector4(0.54f, 0.54f, 0.54f, 1);
        style.Colors[(int)ImGuiCol.Button] = new Vector4(0.41f, 0.41f, 0.41f, 0.4f);
        style.Colors[(int)ImGuiCol.Tab] = new Vector4(0.23f, 0.23f, 0.23f, 0.86f);
        style.Colors[(int)ImGuiCol.TabActive] = new Vector4(0.42f, 0.42f, 0.42f, 1);
        style.ScaleAllSizes(scale);
    }

    void Save(string path, ImDrawDataPtr data, int w, int h)
    {
        // Something like a raid arena behind it, so that see-through parts show as such.
        var image = new Vector3[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var far = Vector2.Distance(new Vector2(x, y), new Vector2(w * 0.5f, h * 0.75f)) / 900f;
                var tile = ((x / 60) + (y / 60)) % 2 == 0 ? 0.02f : 0;
                image[(y * w) + x] = Vector3.Lerp(new Vector3(0.42f, 0.50f, 0.58f), new Vector3(0.10f, 0.13f, 0.22f), Math.Clamp(far, 0, 1)) + new Vector3(tile);
            }

        for (var n = 0; n < data.CmdListsCount; n++)
        {
            var list = data.CmdLists[n];
            for (var c = 0; c < list->CmdBuffer.Size; c++)
            {
                var cmd = list->CmdBuffer[c];
                for (var i = 0; i < cmd.ElemCount; i += 3)
                {
                    ImDrawVert V(int k) => list->VtxBuffer[(int)(list->IdxBuffer[(int)cmd.IdxOffset + i + k] + cmd.VtxOffset)];
                    Triangle(image, w, h, cmd.ClipRect, V(0), V(1), V(2));
                }
            }
        }

        WritePng(path, image, w, h);
        Console.WriteLine($"{path}  ({data.CmdListsCount} windows, {data.TotalVtxCount} points)");
    }

    void Triangle(Vector3[] image, int w, int h, Vector4 clip, ImDrawVert a, ImDrawVert b, ImDrawVert c)
    {
        var area = ((b.Pos.X - a.Pos.X) * (c.Pos.Y - a.Pos.Y)) - ((b.Pos.Y - a.Pos.Y) * (c.Pos.X - a.Pos.X));
        if (Math.Abs(area) < 1e-6f)
            return;
        var x0 = Math.Max(Math.Max(0, (int)clip.X), (int)MathF.Floor(MathF.Min(a.Pos.X, MathF.Min(b.Pos.X, c.Pos.X))));
        var x1 = Math.Min(Math.Min(w, (int)clip.Z), (int)MathF.Ceiling(MathF.Max(a.Pos.X, MathF.Max(b.Pos.X, c.Pos.X))) + 1);
        var y0 = Math.Max(Math.Max(0, (int)clip.Y), (int)MathF.Floor(MathF.Min(a.Pos.Y, MathF.Min(b.Pos.Y, c.Pos.Y))));
        var y1 = Math.Min(Math.Min(h, (int)clip.W), (int)MathF.Ceiling(MathF.Max(a.Pos.Y, MathF.Max(b.Pos.Y, c.Pos.Y))) + 1);
        static Vector4 Rgba(uint v) => new((v & 255) / 255f, ((v >> 8) & 255) / 255f, ((v >> 16) & 255) / 255f, (v >> 24) / 255f);
        var (ca, cb, cc) = (Rgba(a.Col), Rgba(b.Col), Rgba(c.Col));
        // An edge two triangles share belongs to one of them only, or see-through shapes get a seam.
        static bool Owns(Vector2 p, Vector2 q) => (p.Y == q.Y && q.X < p.X) || q.Y > p.Y;
        var turn = Math.Sign(area);
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var (px, py) = (x + 0.5f, y + 0.5f);
                var u = (((b.Pos.X - px) * (c.Pos.Y - py)) - ((b.Pos.Y - py) * (c.Pos.X - px))) / area;
                var v = (((c.Pos.X - px) * (a.Pos.Y - py)) - ((c.Pos.Y - py) * (a.Pos.X - px))) / area;
                var t = 1 - u - v;
                bool In(float k, Vector2 p, Vector2 q) => k > 0 || (k == 0 && (turn > 0 ? Owns(p, q) : Owns(q, p)));
                if (!In(u, b.Pos, c.Pos) || !In(v, c.Pos, a.Pos) || !In(t, a.Pos, b.Pos))
                    continue;
                var color = (ca * u) + (cb * v) + (cc * t);
                var uv = (a.Uv * u) + (b.Uv * v) + (c.Uv * t);
                var alpha = color.W * Sample(uv);
                ref var at = ref image[(y * w) + x];
                at = Vector3.Lerp(at, new Vector3(color.X, color.Y, color.Z), Math.Clamp(alpha, 0, 1));
            }
    }

    // The font picture is white; only how solid it is matters.
    float Sample(Vector2 uv)
    {
        var (x, y) = ((uv.X * fw) - 0.5f, (uv.Y * fh) - 0.5f);
        var (ix, iy) = ((int)MathF.Floor(x), (int)MathF.Floor(y));
        float A(int px, int py) => (atlas[(Math.Clamp(py, 0, fh - 1) * fw) + Math.Clamp(px, 0, fw - 1)] >> 24) / 255f;
        var (dx, dy) = (x - ix, y - iy);
        return (((A(ix, iy) * (1 - dx)) + (A(ix + 1, iy) * dx)) * (1 - dy)) + (((A(ix, iy + 1) * (1 - dx)) + (A(ix + 1, iy + 1) * dx)) * dy);
    }
}

static void WritePng(string path, Vector3[] image, int w, int h)
{
    var raw = new byte[((w * 3) + 1) * h];
    for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var (v, at) = (image[(y * w) + x], (y * ((w * 3) + 1)) + 1 + (x * 3));
            (raw[at], raw[at + 1], raw[at + 2]) = ((byte)Math.Clamp(v.X * 255, 0, 255), (byte)Math.Clamp(v.Y * 255, 0, 255), (byte)Math.Clamp(v.Z * 255, 0, 255));
        }

    using var packed = new MemoryStream();
    using (var z = new ZLibStream(packed, CompressionLevel.Optimal, true))
        z.Write(raw);
    using var file = File.Create(path);
    file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
    void Part(string kind, byte[] body)
    {
        var all = System.Text.Encoding.ASCII.GetBytes(kind).Concat(body).ToArray();
        Span<byte> four = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(four, body.Length);
        file.Write(four);
        file.Write(all);
        var crc = 0xFFFFFFFFu;
        foreach (var b in all)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }

        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(four, ~crc);
        file.Write(four);
    }

    var head = new byte[13];
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(head, w);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), h);
    (head[8], head[9]) = (8, 2);
    Part("IHDR", head);
    Part("IDAT", packed.ToArray());
    Part("IEND", []);
}

static Plugin Example()
{
    var plugin = new Plugin();
    List<Person> party =
    [
        new() { Name = "Tank Example", World = "Example", Job = "PLD" }, new() { Name = "Shield Sample", World = "Example", Job = "DRK" },
        new() { Name = "Healer Example", World = "Example", Job = "WHM" }, new() { Name = "Fairy Sample", World = "Example", Job = "SCH" },
        new() { Name = "Ninja Example", World = "Example", Job = "NIN" }, new() { Name = "Snake Sample", World = "Example", Job = "VPR" },
        new() { Name = "Dancer Example", World = "Example", Job = "DNC" }, new() { Name = "Mage Sample", World = "Example", Job = "BLM" },
    ];
    var picks = new[] { 5, 7, 5, 2, 6, 5, 7, 1, 6 };
    for (var i = 0; i < picks.Length; i++)
    {
        var old = plugin.Book.Add(DateTime.Now.AddMinutes(-90 + (i * 8)), "The Omega Protocol (Ultimate)", 1122, 60 + (i * 7), party, false, 4);
        old.Blamed = [party[picks[i]].Key];
    }

    var wipe = plugin.Book.Add(DateTime.Now, "The Omega Protocol (Ultimate)", 1122, 51, party, false, 4);
    wipe.Guess = new Verdict
    {
        Certain = true, Familiar = true, AtSeconds = 47, Text = "VPR Snake had First in Line and did not take their Blaster tether; DNC Dancer had it",
        Hint = "Numbers 3, 4, 1, 2 take the tethers, out at the wall and away from the towers",
        Suspects = [new() { Who = party[5].Key, Percent = 78 }, new() { Who = party[6].Key, Percent = 12 }],
        Story = ["0:47 one", "0:49 two"],
    };
    wipe.OwnedUp = [party[5].Key];
    wipe.SaidSorry = [party[6].Key];
    wipe.Blamed = [party[5].Key];
    wipe.Deaths =
    [
        new() { Who = party[6].Key, AtSeconds = 48, Hp = 61200, MaxHp = 74100, KilledBy = "Blaster", Source = "Omega", Damage = 148000, Debuffs = [new() { Name = "Third in Line", Seconds = 4 }], Mitigation = [] },
        new() { Who = party[2].Key, AtSeconds = 49, Hp = 70300, MaxHp = 72800, KilledBy = "Blaster", Source = "Omega", Damage = 139500, Debuffs = [new() { Name = "Magic Vulnerability Up", Seconds = 2 }], Mitigation = [new() { Name = "Shield Samba", Seconds = 9 }] },
    ];
    return plugin;
}
