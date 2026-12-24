using System.Reflection;
using Dalamud.Bindings.ImGui;
foreach (var (type, names) in new (Type, string[])[] { (typeof(ImGui), ["InitApi", "CreateContext", "GetDrawData", "GetLibraryName", "SetCurrentContext"]),
    (typeof(ImFontAtlasPtr), ["GetTexDataAsRGBA32", "GetTexDataAsAlpha8", "Build", "AddFontFromFileTTF", "SetTexID", "GetGlyphRangesDefault"]) })
    foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance).Where(m => names.Contains(m.Name)).GroupBy(m => m.Name).SelectMany(g => g.OrderBy(m => m.GetParameters().Length).Take(3)))
        Console.WriteLine($"{type.Name}.{m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name))}) : {m.ReturnType.Name}");
foreach (var t in new[] { typeof(ImDrawData), typeof(ImDrawList), typeof(ImDrawCmd), typeof(ImDrawVert), typeof(ImFontAtlasTexture) })
    Console.WriteLine($"{t.Name}: {string.Join(", ", t.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.FieldType.Name + " " + f.Name))}");
Console.WriteLine(string.Join(", ", typeof(ImGui).Assembly.GetTypes().Where(t => t.Name.Contains("Api") || t.Name.Contains("Config")).Select(t => t.FullName)));
