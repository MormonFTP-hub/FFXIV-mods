using System.Text.Json.Nodes;
using Lumina;
using Lumina.Excel.Sheets;
using Penumbra.GameData.Files;
using Penumbra.GameData.Files.MaterialStructs;
using Penumbra.GameData.Files.StainMapStructs;

// Dyes for the Raid Night exporter: one JSON request per stdin line, one JSON line back on stdout.
//   {"op":"stains"}                         -> {"stains":[{"id","name","color"}]}   (the game's Stain sheet)
//   {"op":"dye","file":F,"stains":[a,b]}    -> {"table","rows"} the material's colour table after Penumbra's own
//                                              MtrlFile.ApplyDye with stainingtemplate(_gud).stm, the same call PMP
//                                              Viewer's game-shader renderer makes; rows in xivserve's "mtrl" format
// argument: the game's sqpack folder
var game = new GameData(args[0], new LuminaOptions { PanicOnSheetChecksumMismatch = false });
var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
StmFile<DyePack>? stm = null;
StmFile<LegacyDyePack>? stmLegacy = null;
stdout.WriteLine("{\"ready\":true}");

string? line;
while ((line = Console.ReadLine()) != null)
{
    if (line.Length == 0)
        continue;
    JsonNode result;
    try
    {
        var req = JsonNode.Parse(line)!.AsObject();
        result = req["op"]!.GetValue<string>() switch
        {
            "stains" => Stains(),
            "dye"    => Dye(req),
            "probe"  => Probe(req),
            var op   => throw new Exception($"unknown op {op}"),
        };
    }
    catch (Exception e)
    {
        result = new JsonObject { ["error"] = e.GetType().Name + ": " + e.Message };
    }

    stdout.WriteLine(result.ToJsonString());
}

return;

JsonNode Stains()
{
    var arr = new JsonArray();
    foreach (var s in game.GetExcelSheet<Stain>()!)
    {
        var name = s.Name.ExtractText();
        if (s.RowId == 0 || string.IsNullOrEmpty(name))
            continue;
        arr.Add(new JsonObject { ["id"] = s.RowId, ["name"] = name, ["color"] = s.Color });
    }

    return new JsonObject { ["stains"] = arr };
}

JsonNode Probe(JsonObject req)
{
    var o = new JsonObject();
    var mt = typeof(MtrlFile);
    o["applyDye"] = new JsonArray(mt.GetMethods().Where(m => m.Name.Contains("Dye")).Select(m => (JsonNode)JsonValue.Create(m.ToString())!).ToArray());
    var st = typeof(StmFile<DyePack>);
    o["stm"] = new JsonArray(st.GetMethods().Where(m => m.DeclaringType == st).Select(m => (JsonNode)JsonValue.Create(m.ToString())!).ToArray());
    o["stmProps"] = new JsonArray(st.GetProperties().Select(p => (JsonNode)JsonValue.Create(p.PropertyType.Name + " " + p.Name)!).ToArray());
    o["keyType"] = new JsonArray(typeof(StmKeyType).GetMembers().Select(m => (JsonNode)JsonValue.Create(m.MemberType + " " + m.ToString())!).ToArray());
    stm ??= game.GetFile(StmFile<DyePack>.GudPath)?.Data is { } sb ? new StmFile<DyePack>(sb) : null;
    o["gudPath"] = StmFile<DyePack>.GudPath;
    if (stm != null)
    {
        var entries = st.GetProperty("Entries")?.GetValue(stm);
        o["entries"] = entries?.ToString();
        if (entries is System.Collections.IEnumerable en)
        {
            var keys = new JsonArray();
            foreach (var e in en) { keys.Add(JsonValue.Create(e?.ToString())); if (keys.Count > 12) break; }
            o["entryKeys"] = keys;
        }
    }
    if (stm != null)
    {
        var tries = new JsonArray();
        foreach (var k in new uint[] { 200, 301, 400, 1200, 1301, 1400, 2200 })
            foreach (var sid in new byte[] { 1, 10, 92 })
            {
                var ok = stm.TryGetValue((StmKeyType)k, (Penumbra.GameData.Structs.StainId)sid, out var pack);
                tries.Add(JsonValue.Create($"{k}/{sid}: {ok} {(ok ? pack.DiffuseColor.ToString() : "")}"));
            }
        o["tries"] = tries;
    }
    var mtrl = new MtrlFile(File.ReadAllBytes(req["file"]!.GetValue<string>()));
    if (mtrl.DyeTable is ColorDyeTable dt)
    {
        var rows = new JsonArray();
        for (var r = 0; r < ColorDyeTable.NumRows; r++)
        {
            var row = dt[r];
            var ro = new JsonObject();
            foreach (var pr in row.GetType().GetProperties())
                try { ro[pr.Name] = JsonValue.Create(pr.GetValue(row)?.ToString()); } catch { }
            rows.Add(ro);
        }
        o["dyeRows"] = rows;
    }
    return o;
}

JsonNode Dye(JsonObject req)
{
    var mtrl = new MtrlFile(File.ReadAllBytes(req["file"]!.GetValue<string>()));
    var ids = req["stains"]!.AsArray().Take(2)
        .Select(x => (Penumbra.GameData.Structs.StainId)(byte)Math.Clamp(x!.GetValue<int>(), 0, 255)).ToArray();
    var applied = false;
    if (mtrl.DyeTable != null)
    {
        if (mtrl.Table is ColorTable)
        {
            stm ??= game.GetFile(StmFile<DyePack>.GudPath)?.Data is { } b ? new StmFile<DyePack>(b) : null;
            if (stm != null)
            {
                // stainingtemplate_gud.stm keys its templates 1000 up from the numbers Dawntrail dye tables store
                // (row template 200 -> key 1200); Penumbra's ApplyDye looks the stored number up as it is and finds
                // nothing, so shift the rows' template the way the game does before handing them over
                if (mtrl.DyeTable is ColorDyeTable dt)
                {
                    var probe = ids.FirstOrDefault(x => x.Id > 0);
                    for (var r = 0; r < ColorDyeTable.NumRows; r++)
                    {
                        var t = (uint)dt[r].Template;
                        if (t != 0 && probe.Id > 0 && !stm.TryGetValue((StmKeyType)t, probe, out _)
                         && stm.TryGetValue((StmKeyType)(t + 1000), probe, out _))
                            dt[r].Template = (ushort)(t + 1000);
                    }
                }

                applied = mtrl.ApplyDye(stm, ids);
            }
        }
        else if (mtrl.Table is LegacyColorTable)
        {
            stmLegacy ??= game.GetFile(StmFile<LegacyDyePack>.LegacyPath)?.Data is { } b ? new StmFile<LegacyDyePack>(b) : null;
            if (stmLegacy != null)
                applied = mtrl.ApplyDye(stmLegacy, ids);
        }
    }

    if (applied && req["out"] is { } outPath)          // the dyed material as a file, for the game-shader renderer
        File.WriteAllBytes(outPath.GetValue<string>(), mtrl.Write());

    static JsonArray C(Penumbra.GameData.Structs.HalfColor c) => [(float)c.Red, (float)c.Green, (float)c.Blue];
    var o = new JsonObject { ["applied"] = applied, ["dyeTable"] = mtrl.DyeTable?.GetType().Name, ["tableType"] = mtrl.Table?.GetType().Name,
        ["stm"] = stm != null, ["stmLegacy"] = stmLegacy != null };
    var rows = new JsonArray();
    switch (mtrl.Table)
    {
        case ColorTable t:
            o["table"] = "dawntrail";
            for (var r = 0; r < ColorTable.NumRows; r++)
            {
                var row = t[r];
                rows.Add(new JsonObject
                {
                    ["diffuse"] = C(row.DiffuseColor), ["specular"] = C(row.SpecularColor), ["emissive"] = C(row.EmissiveColor),
                    ["roughness"] = (float)row.Roughness, ["metalness"] = (float)row.Metalness, ["sheen"] = (float)row.SheenRate,
                    ["anisotropy"] = (float)row.Anisotropy, ["shader"] = row.ShaderId, ["tile"] = row.TileIndex, ["tileAlpha"] = (float)row.TileAlpha,
                    ["sphereMask"] = (float)row.SphereMapMask, ["sphere"] = row.SphereMapIndex, ["scalar3"] = (float)row.Scalar3,
                });
            }

            break;
        case LegacyColorTable t:
            o["table"] = "legacy";
            for (var r = 0; r < LegacyColorTable.NumRows; r++)
            {
                var row = t[r];
                rows.Add(new JsonObject
                {
                    ["diffuse"] = C(row.DiffuseColor), ["specular"] = C(row.SpecularColor), ["emissive"] = C(row.EmissiveColor),
                    ["shininess"] = (float)row.Shininess, ["specularMask"] = (float)row.SpecularMask, ["tile"] = row.TileIndex,
                });
            }

            break;
        default:
            o["table"] = null;
            break;
    }

    o["rows"] = rows;
    return o;
}
