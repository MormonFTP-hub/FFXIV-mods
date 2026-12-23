using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SongSubtitles;

public enum LyricsStatus
{
    NoSong,
    Unnamed,       // the song has no known name, so nothing to look up
    Instrumental,  // the name says it has no words
    Waiting,       // a search starts in a moment
    Searching,
    Synced,        // timed words: shown as subtitles
    PlainOnly,     // words without times: shown in the window only
    NotFound,
    OtherVersion,  // words exist, but for another arrangement of the song than the one playing
    TurnedOff,     // "no words for this song" was picked
    Offline,       // looking up is off and nothing is saved
    Error,
}

/// <summary>What is known about the current song's words. Replaced as a whole, never changed in place.</summary>
public sealed class LyricsState
{
    public uint SongId { get; init; }
    public string Title { get; init; } = "";
    public LyricsStatus Status { get; init; }
    public IReadOnlyList<LyricLine> Lines { get; init; } = [];
    public string Plain { get; init; } = "";

    /// <summary>Where the words came from, for the window: "LRCLIB: artist, album" or the file's name.</summary>
    public string Source { get; init; } = "";
    public IReadOnlyList<Candidate> Candidates { get; init; } = [];
    public long ChosenId { get; init; }
    public bool FromFile { get; init; }

    /// <summary>Length of the album track the words were timed to (0 if not known).</summary>
    public double AlbumSeconds { get; init; }

    /// <summary>True when the words came from a file named by the song's number: timed to this exact version.</summary>
    public bool ForThisVersion { get; init; }

    /// <summary>
    /// Not 0 when the lines' times are on one game file's own clock: made on it by the plugin's own table, or
    /// moved onto it by a measured correction (<see cref="Shift"/>).
    /// </summary>
    public uint TimedToFile { get; init; }

    /// <summary>
    /// The measured correction for the lyrics site's entry in use, when the plugin's table has one. It is already
    /// worked into the lines' times; kept here to say so in the window.
    /// </summary>
    public LyricShift? Shift { get; init; }

    /// <summary>
    /// Names the words in use ("lrclib:123", "file:706.lrc", "table:..."). An offset the player set belongs to
    /// the words it was set on: other words for the same song start without it.
    /// </summary>
    public string WordsKey { get; init; } = "";
    public string Error { get; init; } = "";

    public static readonly LyricsState None = new() { Status = LyricsStatus.NoSong };
}

/// <summary>
/// Finds the words for the current song: your own .lrc file first, then what was fetched before, then LRCLIB
/// (lrclib.net, a free lyrics site that needs no account). Only the song's name is sent.
/// Everything that touches the disk or the network runs off the game's thread; the result is put in place only if
/// the song is still the one it was made for.
/// </summary>
public sealed class LyricsService : IDisposable
{
    private static readonly TimeSpan SearchDelay = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan KnownEntryDelay = TimeSpan.FromSeconds(0.3);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    // An answer without usable timed words is asked for again after a while: entries get added to the site all
    // the time, and for a song of the newest patch that happens within days.
    private static readonly TimeSpan NothingKeptRecent = TimeSpan.FromDays(2);
    private static readonly TimeSpan NothingKept = TimeSpan.FromDays(21);
    private const uint RecentSongs = 200;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly Plugin plugin;
    private readonly string cacheDir;
    private readonly CancellationTokenSource disposed = new();
    private readonly object gate = new();
    private int generation;
    private volatile LyricsState state = LyricsState.None;

    // Per song: may it borrow the words of its name without the "(...)" part? Worked out on the game's thread
    // (it reads the game's own sheets for the names of the song's other versions), used by the lookups.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, bool> cuts = new();

    public LyricsService(Plugin plugin, string configDir)
    {
        this.plugin = plugin;
        cacheDir = Path.Combine(configDir, "cache");
        LyricsFolder = Path.Combine(configDir, "Lyrics");
        Directory.CreateDirectory(cacheDir);
        Directory.CreateDirectory(LyricsFolder);
    }

    /// <summary>Folder for your own files: "&lt;song number&gt;.lrc" or "&lt;song name&gt;.lrc".</summary>
    public string LyricsFolder { get; }

    public LyricsState State => state;

    /// <summary>Set when a song with timed words starts; the plugin announces it once and clears it.</summary>
    public volatile LyricsState? ToAnnounce;

    /// <summary>Set when a duty's words have been got ready; the plugin writes it to its log and clears it.</summary>
    public volatile string? PreparedNote;

    private int preparing;
    private const int MaxPreparedSearches = 4;

    private Configuration Config => plugin.Configuration;

    public void Dispose()
    {
        disposed.Cancel();
        lock (gate)
            generation++;
    }

    /// <summary>The song changed (game thread).</summary>
    public void OnSongChanged(uint songId) => Load(songId, forceSearch: false, announce: true);

    /// <summary>Look the current song up again, ignoring what was saved.</summary>
    public void SearchAgain()
    {
        // "No words for this song" would hide whatever the search finds: asking again takes that back.
        var id = plugin.Watcher.SongId;
        if (id != 0 && ChoiceFor(id) < 0)
            StoreChoice(id, 0);
        Load(id, forceSearch: true, announce: false);
    }

    /// <summary>Re-read files and choices for the current song (after a pick, or a new .lrc file).</summary>
    public void Reload() => Load(plugin.Watcher.SongId, forceSearch: false, announce: false);

    /// <summary>Use this entry for the current song from now on (0 = pick for me, -1 = no words for this song).</summary>
    public void Choose(long lrclibId)
    {
        var id = plugin.Watcher.SongId;
        if (id == 0)
            return;
        StoreChoice(id, lrclibId);
        Reload();
    }

    /// <summary>
    /// Writes the words in use to your Lyrics folder as a .lrc file you can edit. The file is named by the song's
    /// number, so its times are this very file's: <paramref name="offset"/> (what the plugin adds to this
    /// version's clock to reach the words' own times) is taken off every line. Returns the file's path.
    /// </summary>
    public string? SaveAsFile(double offset)
    {
        var s = state;
        if (s.SongId == 0 || s.Lines.Count == 0)
            return null;
        try
        {
            var path = Path.Combine(LyricsFolder, $"{s.SongId}.lrc");
            var sb = new StringBuilder();
            sb.Append("[ti:").Append(s.Title).AppendLine("]");
            var written = 0;
            foreach (var line in s.Lines)
            {
                // Sung before this cut begins: not in this file.
                var time = line.Time - offset;
                if (time < -0.3)
                    continue;
                var t = TimeSpan.FromSeconds(Math.Max(0, time));
                sb.Append('[').Append(((int)t.TotalMinutes).ToString("00")).Append(':')
                  .Append((t.Seconds + (t.Milliseconds / 1000.0)).ToString("00.00", System.Globalization.CultureInfo.InvariantCulture))
                  .Append(']').AppendLine(line.Text);
                written++;
            }

            if (written == 0)
                return null;
            Directory.CreateDirectory(LyricsFolder);
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return path;
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not write the words to the Lyrics folder");
            return null;
        }
    }

    // ------------------------------------------------------------------ loading

    /// <summary>
    /// Gets the words of songs that are about to play ready (a duty's songs, on entering it; game thread): one
    /// after the other, quietly, into the same saved answers a song's own lookup reads. Nothing on screen changes.
    /// A song the plugin's tables know costs one request; of the others only the newest are searched for, and
    /// few of them. A newer call ends the run of an older one.
    /// </summary>
    public void Prepare(IReadOnlyList<uint> songIds, string where)
    {
        var run = Interlocked.Increment(ref preparing);
        var songs = new List<(uint Id, string Title)>();
        foreach (var id in songIds)
        {
            var name = plugin.Names.Title(id);
            if (name == null)
                continue;
            NoteCut(id, name);
            // A song no table knows is chosen by its length, which is in its file.
            if (plugin.Versions.Get(id) == null && plugin.Entries.Entry(id) == null)
                plugin.Watcher.ReadAhead(id);
            songs.Add((id, name));
        }

        if (songs.Count == 0)
            return;
        var token = disposed.Token;
        Task.Run(() => PrepareAsync(run, songs, where, token), token);
    }

    private async Task PrepareAsync(int run, List<(uint Id, string Title)> songs, string where, CancellationToken token)
    {
        int ready = 0, fetched = 0, searches = 0;
        try
        {
            // The zone is still loading, and the song that starts with it goes first.
            await Task.Delay(TimeSpan.FromSeconds(4), token).ConfigureAwait(false);
            foreach (var (songId, title) in songs)
            {
                if (run != Volatile.Read(ref preparing))
                    return;

                // Its own lookup is running, or it needs none.
                if (songId == plugin.Watcher.SongId || FromFile(songId, title) != null || ChoiceFor(songId) != 0
                    || LyricsMatch.LooksInstrumental(title, plugin.Names.Comment(songId)) || plugin.Entries.Silent(songId))
                    continue;

                await FileReadAsync(songId, token).ConfigureAwait(false);
                var known = plugin.Entries.Entry(songId);
                var list = ReadCache(songId, title, out var old, out var partial);
                if (list != null && partial && known != null && list.All(c => c.Id != known.Lrclib) && Config.OnlineLookup)
                {
                    old = list;
                    list = null;
                }

                if (list == null)
                {
                    if (!Config.OnlineLookup)
                        return;
                    if (known == null && plugin.Timings.Get(plugin.Versions.TimelineKey(songId)) == null && searches++ >= MaxPreparedSearches)
                        continue;
                    var got = await FetchAsync(songId, title, false, known, old, () => run == Volatile.Read(ref preparing), null, token).ConfigureAwait(false);
                    if (got == null)
                        return;
                    list = got.Value.Found;
                    fetched++;
                    await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
                }

                var built = Build(songId, title, list);
                if (WordsWanted(songId, built) && await FetchWordsAsync(songId, title, token).ConfigureAwait(false))
                    built = FromTable(songId, title, list) ?? built;
                if (built.Status == LyricsStatus.Synced)
                    ready++;
            }

            if (ready > 0)
                PreparedNote = $"words ready for {ready} song{(ready == 1 ? "" : "s")} of {where}{(fetched > 0 ? $" ({fetched} fetched now)" : "")}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            // The site is not answering: each song's own lookup will try when it plays.
            Plugin.Log.Warning($"Getting words ready for {where} stopped: {e.Message}");
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, $"Could not get the words ready for {where}");
        }
    }

    /// <summary>
    /// A version with its own name ("- Reprise", "(Piano Version)") only borrows the main song's words when its
    /// audio was found to be a cut of the main recording. Worked out on the game's thread.
    /// </summary>
    private void NoteCut(uint songId, string name)
    {
        var baseTitle = LyricsMatch.Normalize(LyricsMatch.BaseTitle(name));
        cuts[songId] = baseTitle == LyricsMatch.Normalize(name)
                       || plugin.Versions.Siblings(songId).Any(v => LyricsMatch.Normalize(plugin.Names.Title(v.Id) ?? "") == baseTitle);
    }

    private void Load(uint songId, bool forceSearch, bool announce)
    {
        // Names are read here, on the game's thread; the rest of the work is not.
        var name = songId == 0 ? null : plugin.Names.Title(songId);
        if (name != null)
            NoteCut(songId, name);

        int gen;
        LyricsState before;
        lock (gate)
        {
            gen = ++generation;
            before = state;
            if (songId == 0)
            {
                state = LyricsState.None;
                return;
            }

            // A reload of the same song keeps showing what it has until the new answer is in.
            if (before.SongId != songId || forceSearch)
            {
                state = new LyricsState
                {
                    SongId = songId, Title = name ?? "",
                    Status = forceSearch ? LyricsStatus.Searching : LyricsStatus.Waiting,
                };
            }
        }

        var token = disposed.Token;
        var kept = before.SongId == songId && before.Lines.Count > 0 ? before : null;
        Task.Run(() => LoadAsync(gen, songId, name, forceSearch, announce, kept, token), token);
    }

    /// <summary>Puts a state in place, unless the song changed (or was asked for again) since the work began.</summary>
    private bool Set(int gen, LyricsState next, bool announce = false)
    {
        lock (gate)
        {
            if (gen != generation)
                return false;
            state = next;
        }

        if (announce && next.Status == LyricsStatus.Synced)
            ToAnnounce = next;
        return true;
    }

    private bool Current(int gen) => gen == Volatile.Read(ref generation);

    private async Task LoadAsync(int gen, uint songId, string? name, bool forceSearch, bool announce, LyricsState? kept, CancellationToken token)
    {
        var title = "";
        try
        {
            if (name == null)
            {
                // A file named by the song's number still works for a song without a name.
                Set(gen, FromFile(songId, "") ?? new LyricsState { SongId = songId, Status = LyricsStatus.Unnamed }, announce);
                // New songs get their names a few days after a patch: look for a newer list.
                if (Config.OnlineLookup)
                    plugin.Names.RefreshIfOlderThan(TimeSpan.FromHours(6));
                return;
            }

            title = name;
            var file = FromFile(songId, title);
            if (file != null)
            {
                Set(gen, file, announce);
                return;
            }

            var choice = ChoiceFor(songId);
            if (choice < 0)
            {
                Set(gen, new LyricsState { SongId = songId, Title = title, Status = LyricsStatus.TurnedOff, ChosenId = -1 });
                return;
            }

            // The version without singing gets no words, whatever was saved for the song's name (its sung version
            // shares the name). A pick made by hand, or asking again, overrides that.
            if (choice == 0 && !forceSearch
                && (LyricsMatch.LooksInstrumental(title, plugin.Names.Comment(songId)) || plugin.Entries.Silent(songId)))
            {
                Set(gen, new LyricsState { SongId = songId, Title = title, Status = LyricsStatus.Instrumental });
                return;
            }

            // The length of the game's file settles ties between entries; it is read in the background and is
            // nearly always there by now.
            await FileReadAsync(songId, token).ConfigureAwait(false);

            List<Candidate>? old = null;
            var known = plugin.Entries.Entry(songId);
            if (!forceSearch)
            {
                var cached = ReadCache(songId, title, out old, out var partial);
                // Saved with only one song's known entry (and this song, of the same name, has another), or by an
                // older search that did not find it: the entry the table names is the one its corrections are for.
                if (cached != null && partial && known != null && cached.All(c => c.Id != known.Lrclib) && Config.OnlineLookup)
                {
                    old = cached;
                    cached = null;
                }

                if (cached != null)
                {
                    var built = Build(songId, title, cached);
                    Set(gen, built, announce);
                    if (WordsWanted(songId, built) && await FetchWordsAsync(songId, title, token).ConfigureAwait(false)
                        && FromTable(songId, title, cached) is { } timed)
                        Set(gen, timed, announce);
                    return;
                }
            }

            if (!Config.OnlineLookup && !forceSearch)
            {
                Set(gen, old != null ? Build(songId, title, old) : new LyricsState { SongId = songId, Title = title, Status = LyricsStatus.Offline }, announce);
                return;
            }

            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await SearchAsync(gen, songId, title, forceSearch || attempt > 0, announce, known, old, token).ConfigureAwait(false);
                    return;
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException && !token.IsCancellationRequested)
                {
                    Plugin.Log.Warning($"Lyrics search failed for \"{title}\": {e.Message}");
                    if (!Current(gen))
                        return;

                    // Show what there is without the site: the plugin's own timings, an older answer, or what was
                    // on screen before "Search again".
                    var fallback = FromTable(songId, title, old ?? [])
                                   ?? (old != null ? Build(songId, title, old) : null);
                    if (fallback is not { Status: LyricsStatus.Synced })
                        fallback = kept ?? fallback;
                    Set(gen, fallback is { Status: LyricsStatus.Synced or LyricsStatus.PlainOnly }
                        ? fallback
                        : new LyricsState
                        {
                            SongId = songId, Title = title, Status = LyricsStatus.Error,
                            Error = e is TaskCanceledException ? "The lyrics site did not answer in time." : e.Message,
                        }, announce);

                    // Try again quietly while the song is still on.
                    if (attempt >= 2)
                        return;
                    await Task.Delay(RetryAfter, token).ConfigureAwait(false);
                    if (!Current(gen))
                        return;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, $"Could not load the words for song {songId} \"{title}\"");
            Set(gen, new LyricsState { SongId = songId, Title = title, Status = LyricsStatus.Error, Error = e.Message });
        }
    }

    /// <summary>Waits (briefly) until the song's file has been read, for a song whose length the tables don't hold.</summary>
    private async Task FileReadAsync(uint songId, CancellationToken token)
    {
        if (plugin.Versions.Get(songId) != null)
            return;
        var read = plugin.Watcher.ScdAsync(songId);
        if (!read.IsCompleted)
            await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(3), token)).ConfigureAwait(false);
    }

    private async Task SearchAsync(
        int gen, uint songId, string title, bool atOnce, bool announce, SongEntry? known, List<Candidate>? old, CancellationToken token)
    {
        var got = await FetchAsync(
            songId, title, atOnce, known, old, () => Current(gen),
            () => Set(gen, new LyricsState { SongId = songId, Title = title, Status = LyricsStatus.Searching }), token).ConfigureAwait(false);
        if (got == null)
            return;
        var found = got.Value.Found;
        var built = Build(songId, title, found);
        Set(gen, built, announce);
        if (WordsWanted(songId, built) && await FetchWordsAsync(songId, title, token).ConfigureAwait(false)
            && FromTable(songId, title, found) is { } timed)
            Set(gen, timed, announce);
    }

    /// <summary>
    /// Asks the lyrics site for a song and saves the answer. Null when the answer is no longer
    /// <paramref name="wanted"/> (the song changed while waiting to ask).
    /// </summary>
    private async Task<(List<Candidate> Found, bool Partial)?> FetchAsync(
        uint songId, string title, bool atOnce, SongEntry? known, List<Candidate>? old, Func<bool> wanted, Action? searching, CancellationToken token)
    {
        List<Candidate>? found = null;
        var partial = false;

        // The plugin's table already names the entry the search would end up with: one request, right away.
        if (known != null && !atOnce)
        {
            await Task.Delay(KnownEntryDelay, token).ConfigureAwait(false);
            if (!wanted())
                return null;
            searching?.Invoke();
            var body = await GetAsync(LyricsSearch.EntryUrl(known.Lrclib), token, missingIsNull: true).ConfigureAwait(false);
            var entry = body == null ? null : LyricsMatch.ParseEntry(body);
            if (entry != null)
            {
                var list = LyricsMatch.Merge([entry], old ?? []);
                if (Usable(songId, title, list))
                {
                    found = list;
                    partial = true;
                }
            }
        }

        if (found == null)
        {
            // Wait a moment first: songs you only pass through (a zone line, a short jingle) aren't worth a search.
            if (!atOnce)
                await Task.Delay(SearchDelay, token).ConfigureAwait(false);
            if (!wanted())
                return null;
            searching?.Invoke();
            found = await LyricsSearch.FindAsync(
                async parameters => LyricsMatch.ParseSearch((await GetAsync(LyricsSearch.Url(parameters), token).ConfigureAwait(false))!),
                title, list => Usable(songId, title, list)).ConfigureAwait(false);
        }

        // What was saved for the name before stays: another song of the name may be served by it.
        if (old != null)
            found = LyricsMatch.Merge(found, old);
        WriteCache(songId, title, found, partial);
        return (found, partial);
    }

    /// <summary>One request, tried a second time if the site did not answer.</summary>
    private static async Task<string?> GetAsync(string url, CancellationToken token, bool missingIsNull = false)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var response = await Http.Client.GetAsync(url, token).ConfigureAwait(false);
                if (missingIsNull && response.StatusCode == HttpStatusCode.NotFound)
                    return null;
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            }
            catch (Exception e) when (attempt == 0 && !token.IsCancellationRequested && e is HttpRequestException or TaskCanceledException)
            {
                await Task.Delay(1500, token).ConfigureAwait(false);
            }
        }
    }

    // ------------------------------------------------------------------ choosing

    /// <summary>The pick made by hand for a song (0 = none). Kept per timeline, so it covers every cut of the song.</summary>
    private long ChoiceFor(uint songId)
    {
        lock (Config.SongChoices)
        {
            return Config.SongChoices.TryGetValue(plugin.Versions.TimelineKey(songId), out var choice) ? choice
                : Config.SongChoices.TryGetValue(songId, out choice) ? choice
                : 0;
        }
    }

    private void StoreChoice(uint songId, long lrclibId)
    {
        lock (Config.SongChoices)
        {
            Config.SongChoices.Remove(songId);
            var key = plugin.Versions.TimelineKey(songId);
            if (lrclibId == 0)
                Config.SongChoices.Remove(key);
            else
                Config.SongChoices[key] = lrclibId;
        }

        Config.Save();
    }

    /// <summary>The plugin's own choice among a search's answers (the same rule the audit tool uses).</summary>
    private (LyricsMatch.Verdict Verdict, Candidate? Entry) Decide(uint songId, string title, IReadOnlyList<Candidate> candidates)
    {
        var isCut = cuts.GetValueOrDefault(songId);
        var version = plugin.Versions.Get(songId);
        var scd = plugin.Watcher.ScdFor(songId);
        var seconds = version?.Length ?? scd?.Duration ?? 0;

        double LengthError(double album)
        {
            if (version != null)
                return plugin.Versions.Siblings(songId).Min(v => v.AlbumError(album));
            return scd is { Duration: > 0 }
                ? SongVersion.AlbumError(scd.Duration, scd.Loops ? scd.LoopStart : 0, scd.Loops ? scd.LoopEnd : 0, album)
                : -1;
        }

        (LyricsMatch.Verdict Verdict, Candidate? Entry) Among(IReadOnlyList<Candidate> list) =>
            LyricsMatch.Choose(list, title, isCut, seconds, album => plugin.Versions.AlbumFits(songId, album), LengthError);

        // The entry the plugin's table names is what a full search ends up with, and what was measured against the
        // game's audio: it goes before whatever else an older saved answer holds.
        if (plugin.Entries.Entry(songId) is { } known
            && candidates.FirstOrDefault(c => c.Id == known.Lrclib) is { HasSynced: true } named
            && Among([named]) is { Verdict: LyricsMatch.Verdict.Use } sure)
            return sure;
        return Among(candidates);
    }

    private bool Usable(uint songId, string title, IReadOnlyList<Candidate> candidates) =>
        Decide(songId, title, candidates) is { Verdict: LyricsMatch.Verdict.Use, Entry.HasSynced: true };

    /// <summary>
    /// Turns a list of entries into what to show. A pick made by hand wins. Then the lyrics site's timed words,
    /// unless the plugin's table has its own line times for that entry: those were made where the album's times
    /// were found not to fit the game's file. A song the site has no times for gets them from the table too.
    /// </summary>
    private LyricsState Build(uint songId, string title, IReadOnlyList<Candidate> candidates)
    {
        var site = FromSite(songId, title, candidates);
        if (site.ChosenId != 0)
            return site;
        if (site.Status != LyricsStatus.Synced)
            return FromTable(songId, title, candidates) ?? site;
        if (site.Shift == null && TableReplacesSite(songId))
            return FromTable(songId, title, candidates) ?? site;
        return site;
    }

    /// <summary>True when the table's entry for this song is line times made for a timed entry of the site.</summary>
    private bool TableReplacesSite(uint songId) =>
        plugin.Timings.Get(plugin.Versions.TimelineKey(songId)) is { } timing
        && timing.Source.StartsWith(WordsSource.TimedEntry, StringComparison.Ordinal);

    /// <summary>The song's entry in the timings table, with its words if they were fetched before.</summary>
    private LyricsState? FromTable(uint songId, string title, IReadOnlyList<Candidate> candidates)
    {
        var timing = plugin.Timings.Get(plugin.Versions.TimelineKey(songId));
        if (timing == null)
            return null;
        var words = ReadWords(timing.Source);
        var lines = words == null ? null : WordsSource.Apply(words, timing.Times, timing.Hashes);
        if (lines == null)
            return null;
        return new LyricsState
        {
            SongId = songId,
            Title = title,
            Status = LyricsStatus.Synced,
            Lines = lines,
            Source = WordsSource.Describe(timing.Source) + ", timed by the plugin",
            TimedToFile = timing.File,
            WordsKey = "table:" + timing.Source,
            Candidates = candidates,
        };
    }

    /// <summary>True when the table has times for this song that would be used, but its words are not on disk yet (or no longer fit).</summary>
    private bool WordsWanted(uint songId, LyricsState built)
    {
        var timing = plugin.Timings.Get(plugin.Versions.TimelineKey(songId));
        if (timing == null || !Config.OnlineLookup || built.ChosenId != 0 || built.WordsKey.StartsWith("table:", StringComparison.Ordinal))
            return false;
        if (built.Status == LyricsStatus.Synced && (built.Shift != null || !TableReplacesSite(songId)))
            return false;
        var words = ReadWords(timing.Source, out var fetched);
        if (words == null)
            return true;
        return WordsSource.Apply(words, timing.Times, timing.Hashes) == null && DateTime.UtcNow - fetched > TimeSpan.FromDays(1);
    }

    /// <summary>Fetches the words the plugin's own line times are for, and saves them. True when they are on disk now.</summary>
    private async Task<bool> FetchWordsAsync(uint songId, string title, CancellationToken token)
    {
        try
        {
            var timing = plugin.Timings.Get(plugin.Versions.TimelineKey(songId));
            var url = timing == null ? null : WordsSource.Url(timing.Source);
            if (timing == null || url == null)
                return false;
            var body = await GetAsync(url, token).ConfigureAwait(false);
            WriteWords(timing.Source, WordsSource.Lines(timing.Source, body!));
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, $"Could not fetch the words for \"{title}\"");
            return false;
        }
    }

    /// <summary>Turns a list of entries into what to show, following a pick made by hand if there is one.</summary>
    private LyricsState FromSite(uint songId, string title, IReadOnlyList<Candidate> candidates)
    {
        Candidate? use = null;
        long chosen = 0;
        var choice = ChoiceFor(songId);
        if (choice > 0)
        {
            use = candidates.FirstOrDefault(c => c.Id == choice);
            if (use != null)
                chosen = choice;
        }

        if (use == null)
        {
            var (verdict, entry) = Decide(songId, title, candidates);
            if (verdict != LyricsMatch.Verdict.Use)
            {
                var status = verdict switch
                {
                    LyricsMatch.Verdict.OtherVersion => LyricsStatus.OtherVersion,
                    LyricsMatch.Verdict.NoWords => LyricsStatus.Instrumental,
                    _ => LyricsStatus.NotFound,
                };
                return new LyricsState { SongId = songId, Title = title, Status = status, Candidates = candidates };
            }

            use = entry!;
        }

        var lines = Lrc.Parse(use.Synced);

        // The entry's times were measured against one of the game's files: put the lines on that file's clock
        // (the plugin's table then says where every other cut of the song sits against that file).
        var timeline = plugin.Versions.TimelineKey(songId);
        var shift = lines.Count > 0 ? plugin.Entries.Shift(timeline, use.Id, use.Duration) : null;
        if (shift != null && plugin.Versions.TimelineKey(shift.File) != timeline)
            shift = null;
        if (shift != null)
            lines = shift.OnFile(lines);

        return new LyricsState
        {
            SongId = songId,
            Title = title,
            Status = lines.Count > 0 ? LyricsStatus.Synced : LyricsStatus.PlainOnly,
            Lines = lines,
            Plain = use.Plain ?? "",
            Source = $"LRCLIB: {use.Artist}{(use.Album.Length > 0 ? ", " + use.Album : "")}",
            AlbumSeconds = use.Duration,
            Shift = shift,
            TimedToFile = shift?.File ?? 0,
            WordsKey = $"lrclib:{use.Id}",
            Candidates = candidates,
            ChosenId = chosen,
        };
    }

    private LyricsState? FromFile(uint songId, string title)
    {
        try
        {
            var names = new List<string> { $"{songId}.lrc" };
            if (title.Length > 0)
                names.Add(SafeName(title) + ".lrc");
            foreach (var name in names)
            {
                var path = Path.Combine(LyricsFolder, name);
                if (!File.Exists(path))
                    continue;
                var lines = Lrc.Parse(File.ReadAllText(path));
                if (lines.Count == 0)
                    continue;
                return new LyricsState
                {
                    SongId = songId, Title = title, Status = LyricsStatus.Synced, Lines = lines,
                    Source = "Your file: " + name, FromFile = true, ForThisVersion = name == $"{songId}.lrc",
                    WordsKey = "file:" + name,
                };
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not read a file in the Lyrics folder");
        }

        return null;
    }

    // ------------------------------------------------------------------ saved words (for the timings table)

    private sealed class WordsFile
    {
        public string Source { get; set; } = "";
        public DateTime FetchedUtc { get; set; }
        public List<string> Lines { get; set; } = [];
    }

    private string WordsPath(string source) =>
        Path.Combine(cacheDir, "words_" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(source)))[..16].ToLowerInvariant() + ".json");

    private List<string>? ReadWords(string source) => ReadWords(source, out _);

    private List<string>? ReadWords(string source, out DateTime fetched)
    {
        fetched = default;
        try
        {
            var path = WordsPath(source);
            if (!File.Exists(path))
                return null;
            var file = JsonSerializer.Deserialize<WordsFile>(File.ReadAllText(path));
            if (file == null || file.Source != source)
                return null;
            fetched = file.FetchedUtc;
            return file.Lines;
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not read saved words");
            return null;
        }
    }

    private void WriteWords(string source, List<string> lines)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            var file = new WordsFile { Source = source, FetchedUtc = DateTime.UtcNow, Lines = lines };
            WriteWhole(WordsPath(source), JsonSerializer.Serialize(file, JsonOptions));
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not save words");
        }
    }

    // ------------------------------------------------------------------ saved answers of the lyrics site

    private sealed class CacheFile
    {
        public string Title { get; set; } = "";
        /// <summary>Which search made this answer; an older search's answer is asked for again.</summary>
        public int Search { get; set; }
        public DateTime FetchedUtc { get; set; }

        /// <summary>True when this is not a search's answer but only the entry the plugin's table names.</summary>
        public bool Partial { get; set; }

        /// <summary>
        /// The songs this answer was looked up for. Songs of one name share it, but a search stops as soon as the
        /// song it runs for is served: another file of that name (a remix, a cut) may need more.
        /// </summary>
        public List<uint> Songs { get; set; } = [];
        public List<Candidate> Candidates { get; set; } = [];
    }

    private string CachePath(string title) => Path.Combine(cacheDir, SafeName(title).ToLowerInvariant() + ".json");

    /// <summary>
    /// The saved answer for a song's name, or null when there is none or it is due to be asked for again
    /// (<paramref name="old"/> then holds what was saved, to fall back on if the site can't be reached).
    /// </summary>
    private List<Candidate>? ReadCache(uint songId, string title, out List<Candidate>? old, out bool partial)
    {
        old = null;
        partial = false;
        try
        {
            var path = CachePath(title);
            if (!File.Exists(path))
                return null;
            var file = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(path));
            if (file == null)
                return null;
            partial = file.Partial || file.Search < LyricsSearch.Version;
            if (!Config.OnlineLookup || Usable(songId, title, file.Candidates))
                return file.Candidates;

            // Nothing usable in it. Saved by an older, narrower search: ask again with the current one.
            // Otherwise ask again after a while.
            var recent = songId + RecentSongs >= plugin.Names.NewestId;
            var age = DateTime.UtcNow - file.FetchedUtc;
            if (file.Search < LyricsSearch.Version || file.Partial || !file.Songs.Contains(songId)
                || age > (recent ? NothingKeptRecent : NothingKept))
            {
                old = file.Candidates;
                return null;
            }

            return file.Candidates;
        }
        catch (Exception e)
        {
            Plugin.Log.Debug(e, $"Saved lyrics for \"{title}\" not readable; asking again");
            return null;
        }
    }

    private void WriteCache(uint songId, string title, List<Candidate> candidates, bool partial)
    {
        try
        {
            var songs = new List<uint> { songId };
            try
            {
                var path = CachePath(title);
                var before = File.Exists(path) ? JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(path)) : null;
                if (before != null && before.Search == LyricsSearch.Version)
                    songs.AddRange(before.Songs.Where(s => s != songId));
            }
            catch (Exception)
            {
                // An unreadable old file is simply replaced.
            }

            var file = new CacheFile
            {
                Title = title, Search = LyricsSearch.Version, FetchedUtc = DateTime.UtcNow, Partial = partial,
                Songs = songs, Candidates = candidates,
            };
            WriteWhole(CachePath(title), JsonSerializer.Serialize(file, JsonOptions));
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, $"Could not save the lyrics for \"{title}\"");
        }
    }

    /// <summary>Writes a file so that a reader never sees half of it: to a side file first, then moved into place.</summary>
    internal static void WriteWhole(string path, string text)
    {
        // A name of its own: a song's lookup and the fetch-ahead of a duty may save the same answer at once.
        var side = $"{path}.{Guid.NewGuid():N}.new";
        try
        {
            File.WriteAllText(side, text, new UTF8Encoding(false));
            File.Move(side, path, overwrite: true);
        }
        catch
        {
            File.Delete(side);
            throw;
        }
    }

    private static string SafeName(string title)
    {
        var bad = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(title.Length);
        foreach (var c in title)
            sb.Append(Array.IndexOf(bad, c) >= 0 ? '_' : c);
        var name = sb.ToString().Trim().TrimEnd('.');
        return name.Length > 80 ? name[..80] : name;
    }
}
