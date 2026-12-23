using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Lumina.Excel.Sheets;

namespace SongSubtitles;

/// <summary>
/// The name of each song. The game only knows names for orchestrion rolls, so the full list comes from the song sheet
/// the Orchestrion plugin's community keeps (kept as a file after the first fetch); the game's own roll names fill in
/// when that sheet can't be reached.
/// </summary>
public sealed class SongNames
{
    private const string SheetUrl =
        "https://docs.google.com/spreadsheets/d/1s-xJjxqp6pwS7oewNy1aOQnr3gaJbewvIBbyYchZ6No/gviz/tq?tqx=out:csv&sheet=en";

    private static readonly TimeSpan RefreshAfter = TimeSpan.FromDays(7);

    private readonly string cachePath;
    private readonly Dictionary<string, string> rollNames = new(StringComparer.OrdinalIgnoreCase);
    private volatile Dictionary<uint, SongRow> sheetNames = new();

    /// <param name="online">False keeps the plugin off the network: the saved list and the game's roll names only.</param>
    public SongNames(string configDir, bool online)
    {
        cachePath = Path.Combine(configDir, "songs_en.csv");
        LoadRollNames();

        try
        {
            if (File.Exists(cachePath))
            {
                sheetNames = ReadSheet(File.ReadAllText(cachePath));
                fetched = File.GetLastWriteTimeUtc(cachePath);
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not read the saved song list");
        }

        NewestId = sheetNames.Count > 0 ? sheetNames.Keys.Max() : 0;
        if (online)
            RefreshIfOlderThan(RefreshAfter);
    }

    private DateTime fetched = DateTime.MinValue;
    private long lastTry;
    private int refreshing;

    /// <summary>The highest song number the list knows: songs near it are from the newest patch.</summary>
    public uint NewestId { get; private set; }

    /// <summary>
    /// Fetches the song list again, in the background, when the saved one is older than <paramref name="age"/>.
    /// At most one try every half hour.
    /// </summary>
    public void RefreshIfOlderThan(TimeSpan age)
    {
        if (DateTime.UtcNow - fetched < age)
            return;
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref lastTry);
        if (last != 0 && now - last < 30 * 60 * 1000)
            return;
        if (Interlocked.CompareExchange(ref refreshing, 1, 0) != 0)
            return;
        Interlocked.Exchange(ref lastTry, now);
        Task.Run(RefreshAsync);
    }

    /// <summary>How many song names are known from the community sheet.</summary>
    public int SheetCount => sheetNames.Count;

    /// <summary>Goes up when a newer song list has arrived, so a song without a name can be looked at again.</summary>
    public int Revision => revision;

    private volatile int revision;

    public string? Title(uint bgmId)
    {
        if (sheetNames.TryGetValue(bgmId, out var row) && IsRealName(row.Title))
            return row.Title;
        var path = FilePath(bgmId);
        return path != null && rollNames.TryGetValue(path, out var roll) ? roll : null;
    }

    /// <summary>What the song list says about this exact file: "Band / vocals portion", "No vocals", or nothing.</summary>
    public string Comment(uint bgmId) => sheetNames.TryGetValue(bgmId, out var row) ? row.Comment : "";

    /// <summary>Where the song list says this exact file plays: a duty and phase, a zone, a cutscene.</summary>
    public string Locations(uint bgmId) => sheetNames.TryGetValue(bgmId, out var row) ? row.Locations : "";

    /// <summary>The songs the list says play in this duty or zone, lowest number first.</summary>
    public List<uint> SongsAt(string place)
    {
        var songs = new List<uint>();
        if (place.Length == 0)
            return songs;
        foreach (var (id, row) in sheetNames)
        {
            if (IsRealName(row.Title) && LyricsMatch.PlaysIn(row.Locations, place))
                songs.Add(id);
        }

        songs.Sort();
        return songs;
    }

    public static string? FilePath(uint bgmId)
    {
        var row = Plugin.DataManager.GetExcelSheet<BGM>().GetRowOrDefault(bgmId);
        var path = row?.File.ExtractText();
        return string.IsNullOrEmpty(path) ? null : path;
    }

    private static bool IsRealName(string name) =>
        name.Length > 0 && !name.Equals("None", StringComparison.OrdinalIgnoreCase);

    private void LoadRollNames()
    {
        try
        {
            var rolls = Plugin.DataManager.GetExcelSheet<Orchestrion>();
            foreach (var path in Plugin.DataManager.GetExcelSheet<OrchestrionPath>())
            {
                var file = path.File.ExtractText();
                if (string.IsNullOrEmpty(file))
                    continue;
                var name = rolls.GetRowOrDefault(path.RowId)?.Name.ExtractText();
                if (!string.IsNullOrEmpty(name))
                    rollNames.TryAdd(file, name);
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not read the orchestrion roll names");
        }
    }

    private async Task RefreshAsync()
    {
        try
        {
            var text = await Http.Client.GetStringAsync(SheetUrl).ConfigureAwait(false);
            var names = ReadSheet(text);
            if (names.Count < 100)
                throw new InvalidDataException($"The song sheet came back with only {names.Count} rows");
            sheetNames = names;
            NewestId = names.Keys.Max();
            fetched = DateTime.UtcNow;
            revision++;
            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            LyricsService.WriteWhole(cachePath, text);
            Plugin.Log.Information($"Song list updated: {names.Count} songs");
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not fetch the song list; using the saved one and the game's roll names");
        }
        finally
        {
            Interlocked.Exchange(ref refreshing, 0);
        }
    }

    // Columns: ID, Title, Alt Title, Special Mode Title, Locations, Comments
    private static Dictionary<uint, SongRow> ReadSheet(string csv)
    {
        var names = new Dictionary<uint, SongRow>();
        foreach (var row in Csv.Parse(csv))
        {
            if (row.Count >= 2 && uint.TryParse(row[0], out var id))
                names[id] = new SongRow(row[1].Trim(), row.Count > 4 ? row[4].Trim() : "", row.Count > 5 ? row[5].Trim() : "");
        }

        return names;
    }

    private readonly record struct SongRow(string Title, string Locations, string Comment);
}

internal static class Http
{
    public static readonly HttpClient Client = Create();

    private static HttpClient Create()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var version = typeof(Http).Assembly.GetName().Version?.ToString(3) ?? "0";
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"SongSubtitles/{version}");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("(FFXIV Dalamud plugin)");
        return client;
    }
}
