using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SongSubtitles;

/// <summary>One entry a lyrics search returned.</summary>
public sealed record Candidate(
    long Id,
    string Track,
    string Artist,
    string Album,
    double Duration,
    string? Synced,
    string? Plain,
    bool Instrumental = false)
{
    [JsonIgnore]
    public bool HasSynced => !string.IsNullOrWhiteSpace(Synced);
    [JsonIgnore]
    public bool HasPlain => !string.IsNullOrWhiteSpace(Plain);

    /// <summary>True when the artist or album says this is Final Fantasy XIV music.</summary>
    [JsonIgnore]
    public bool Related => LyricsMatch.IsRelated(Artist, Album);
}

/// <summary>
/// Picks the right entry out of a lyrics search. Song names like "Answers" or "Rise" are shared with plenty of
/// unrelated songs, so an entry is only used on its own when its artist or album is Final Fantasy XIV's.
/// No Dalamud types here, so the tools project can test it.
/// </summary>
public static partial class LyricsMatch
{
    [GeneratedRegex(
        @"soken|uematsu|primals|final\s*fantasy|ff\s*xiv|ff\s*14|square\s*enix|endwalker|shadowbringers|stormblood|heavensward|dawntrail|realm\s*reborn|eorzea|祖堅|植松|ファイナルファンタジー",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RelatedPattern();

    [GeneratedRegex(@"original\s*sound\s*track|\bost\b|before\s*meteor", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SoundtrackPattern();

    // Short words only as whole words: "live" also sits inside "Deliverance", "cover" inside "Discovery".
    [GeneratedRegex(
        @"\bpulse\b|remix|symphon|orchestra|piano|arrange|primals|duality|scions|journeys|acoustic|\blive\b|concert|\bcover\b|lofi|lo-fi|\bchill\b|\bband\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArrangedPattern();

    /// <summary>True when the entry's album or name says it is an arranged recording (band, orchestra, piano, remix).</summary>
    public static bool IsArrangedEntry(Candidate c) => ArrangedPattern().IsMatch(c.Album) || ArrangedPattern().IsMatch(c.Track);

    /// <summary>True when the game's own name for the song says it is an arranged version ("(The Primals)").</summary>
    public static bool NamesArrangement(string title) => ArrangementsIn(VariantPart(title)).Count > 0;

    // Albums that say outright that they are another recording. The band's own albums are not in here: for the
    // band's own songs (the Arcadion's) they are the very recording the game plays.
    [GeneratedRegex(
        @"\bpulse\b|remix|symphon|orchestra|piano|arrange|duality|scions|journeys|acoustic|\blive\b|concert|\bcover\b|lofi|lo-fi|\bchill\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OtherRecordingPattern();

    /// <summary>
    /// True for an entry from an arrangement album (orchestra, piano, remix, cover) offered for a song the game
    /// does not call arranged: another recording, with its own tempo and length, so its times only fit if the
    /// lengths happen to agree.
    /// </summary>
    public static bool ArrangedForPlain(Candidate c, string title) =>
        (OtherRecordingPattern().IsMatch(c.Album) || OtherRecordingPattern().IsMatch(c.Track))
        && !NamesArrangement(title) && !SameArrangement(c, title);

    private static double LastLineTime(string synced)
    {
        var lines = Lrc.Parse(synced);
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i].Text.Length > 0)
                return lines[i].Time;
        }

        return 0;
    }

    public static bool IsRelated(string artist, string album) =>
        RelatedPattern().IsMatch(artist) || RelatedPattern().IsMatch(album);

    /// <summary>Lower case letters and digits only, so "Close In The Distance" and "Close in the Distance" match.</summary>
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormKC))
        {
            if (char.IsLetterOrDigit(c))
                sb.Append(char.ToLowerInvariant(c));
        }

        return sb.ToString();
    }

    /// <summary>The name without a trailing "(...)", "~ ..." or " - ..." part: "Dragonsong (Piano)" gives "Dragonsong".</summary>
    public static string BaseTitle(string title)
    {
        var cut = title.Length;
        foreach (var mark in new[] { " (", " ~", " - ", " [" })
        {
            var at = title.IndexOf(mark, StringComparison.Ordinal);
            if (at > 0 && at < cut)
                cut = at;
        }

        return title[..cut].Trim();
    }

    [GeneratedRegex(@"\bno\s+vocals?\b|\bwithout\s+vocals?\b|instrumental|karaoke|off[\s-]?vocal", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoWordsPattern();

    [GeneratedRegex(@"\bvocals?\s+(begin|start|come|kick|enter)|\bwith\s+vocals?\b|\bvocals?\s*\+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HasWordsPattern();

    /// <summary>
    /// True when the song list's "where it plays" text names this duty or zone. The list is written by hand
    /// ("The Final Coil of Bahamut (Turn 4) (Bahamut Prime)", "AAC Cruiserweight M4, Howling Blade's theme",
    /// "Heavyweight M4"), the game's own names differ in punctuation and carry the difficulty at the end
    /// ("The Final Coil of Bahamut - Turn 4", "AAC Heavyweight M4 (Savage)"), so both are reduced to their words.
    /// The mount a fight drops plays the song too, and is listed with the fight's name: not counted.
    /// </summary>
    public static bool PlaysIn(string locations, string place)
    {
        var key = PlaceWords(Regex.Replace(place, @"(\s*\([^()]*\))+\s*$", ""));
        if (key.Length < 4 || locations.Length == 0)
            return false;
        var whole = " " + PlaceWords(locations) + " ";
        if (whole.Contains(" mount ", StringComparison.Ordinal) && !locations.Contains('/') && !locations.Contains(','))
            return false;
        foreach (var raw in locations.Split('/', ','))
        {
            var part = PlaceWords(raw);
            if (part.Length == 0 || (" " + part + " ").Contains(" mount ", StringComparison.Ordinal))
                continue;
            if ((" " + part + " ").Contains(" " + key + " ", StringComparison.Ordinal))
                return true;

            // The list's shorter name inside the game's longer one ("Heavyweight M4"): two words at least.
            var bare = PlaceWords(Regex.Replace(raw, @"\([^()]*\)", " "));
            if (bare.Contains(' ') && bare.Length >= 8 && (" " + key + " ").Contains(" " + bare + " ", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>A place's name as lower-case words: no punctuation, no leading "the".</summary>
    private static string PlaceWords(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Replace("'", "").Replace("\u2019", "").ToLowerInvariant())
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && words[0] == "the")
            words.RemoveAt(0);
        return string.Join(' ', words);
    }

    /// <summary>
    /// True when the song's name or its note in the song list says this version has no singing. A note like
    /// "Instrumental, vocals begin when in combat" (a layered song) does not count: that one does have words.
    /// </summary>
    public static bool LooksInstrumental(string title, string comment = "") =>
        NoWordsPattern().IsMatch(title) || (NoWordsPattern().IsMatch(comment) && !HasWordsPattern().IsMatch(comment));

    // How an arranged version is named in the game ("Rise (The Primals)", "Moebius (Orchestral Version)") and on
    // the albums ("Band - Rise" by THE PRIMALS, "Orchestra: Moebius"). First word of each row is what to search by.
    private static readonly string[][] Arrangements =
    [
        ["primals", "band"],
        ["orchestra", "orchestral", "symphony", "symphonic"],
        ["piano", "keiko"],
        ["remix", "pulse"],
    ];

    [GeneratedRegex(@"^\s*(band|piano|orchestra|orchestral|orchestrion|remix)\s*[:\-–—~]\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArrangedPrefix();

    /// <summary>The arrangements a text names (rows of <see cref="Arrangements"/>).</summary>
    private static List<int> ArrangementsIn(string text)
    {
        var found = new List<int>();
        for (var i = 0; i < Arrangements.Length; i++)
        {
            if (Arrangements[i].Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase)))
                found.Add(i);
        }

        return found;
    }

    /// <summary>The part of a song's name after its main name: "(The Primals)", "- Brute Justice Mode (The Primals)".</summary>
    private static string VariantPart(string title) => title[Math.Min(title.Length, BaseTitle(title).Length)..];

    /// <summary>Words to search an arranged version by ("primals", "orchestra"); none for a plain song.</summary>
    public static IEnumerable<string> ArrangementWords(string title) =>
        ArrangementsIn(VariantPart(title)).Select(i => Arrangements[i][0]);

    /// <summary>An entry's name without "Band - " in front: "Band - Rise" gives "Rise".</summary>
    public static string WithoutArrangedPrefix(string track) => ArrangedPrefix().Replace(track, "");

    /// <summary>
    /// True when the song is an arranged version (band, orchestra, piano, remix) and the entry is that same
    /// arrangement of the same song: "Rise (The Primals)" and "Band - Rise" by THE PRIMALS.
    /// </summary>
    public static bool SameArrangement(Candidate c, string title)
    {
        var wanted = ArrangementsIn(VariantPart(title));
        if (wanted.Count == 0)
            return false;

        // The whole name may carry a middle part: "Metal - Brute Justice Mode (The Primals)" is filed as
        // "Band - Metal - Brute Justice Mode". That middle part is the song's name too: "Band - Metal" is another
        // song, and must not pass for it (nor the other way round).
        var track = WithoutArrangedPrefix(c.Track);
        var named = Normalize(StripParentheses(track)) == Normalize(StripParentheses(title))
                    || (Normalize(BaseTitle(track)) == Normalize(BaseTitle(title)) && PlainName(track) && PlainName(title));
        if (!named)
            return false;

        var text = $"{c.Track} {c.Album} {c.Artist}";
        return wanted.All(i => Arrangements[i].Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]", RegexOptions.CultureInvariant)]
    private static partial Regex Parentheses();

    private static string StripParentheses(string s) => Parentheses().Replace(s, "");

    /// <summary>
    /// False when a name has a middle part that is itself part of the song's name ("Metal - Brute Justice Mode"),
    /// true when it has none or the part only names an arrangement ("Rise - Band", "Moebius ~ Orchestral Version").
    /// </summary>
    private static bool PlainName(string name)
    {
        var bare = StripParentheses(name);
        var rest = bare[Math.Min(bare.Length, BaseTitle(bare).Length)..];
        return Normalize(rest).Length == 0 || ArrangementsIn(rest).Count > 0;
    }

    /// <summary>
    /// True when the entry is named like the song. With <paramref name="allowBaseTitle"/> the song's name may lose
    /// its "(...)" or "- ..." part first: fine for a cut of the same recording, wrong for another arrangement
    /// ("Answers - Reprise" is not "Answers"). An arranged version also matches an entry of that same arrangement.
    /// </summary>
    public static bool TitleMatches(Candidate c, string title, bool allowBaseTitle = true)
    {
        var track = Normalize(c.Track);
        if (track.Length == 0)
            return false;
        if (track == Normalize(title) || (Normalize(BaseTitle(c.Track)) == Normalize(title) && PlainName(c.Track)))
            return true;
        if (SameArrangement(c, title))
            return true;
        // The band's own songs are filed as "Band: Back to the Drawing Board" even on their first album.
        if (Normalize(WithoutArrangedPrefix(c.Track)) == Normalize(title))
            return true;
        return allowBaseTitle && track == Normalize(BaseTitle(title));
    }

    /// <summary>
    /// The entry to use without asking: Final Fantasy XIV's, named like the song, with timed words if any has them.
    /// <paramref name="gameSeconds"/> (the length of the game's file, 0 if unknown) breaks ties: the soundtrack cut
    /// usually runs the song once or twice through.
    /// </summary>
    public static Candidate? Pick(IEnumerable<Candidate> candidates, string title, double gameSeconds, bool allowBaseTitle = true) =>
        Ranked(candidates, title, gameSeconds, allowBaseTitle).FirstOrDefault();

    /// <summary>Every entry that could be used without asking, best first (see <see cref="Pick"/>).</summary>
    public static List<Candidate> Ranked(IEnumerable<Candidate> candidates, string title, double gameSeconds, bool allowBaseTitle = true)
    {
        var scored = new List<(Candidate Entry, double Score, int Order)>();
        foreach (var c in candidates)
        {
            if (!c.Related || !TitleMatches(c, title, allowBaseTitle) || (!c.HasSynced && !c.HasPlain))
                continue;

            double score = c.HasSynced ? 100 : 0;
            if (Normalize(c.Track) == Normalize(title))
                score += 10;

            // The game plays the soundtrack recording, not the band, piano, orchestra or remix albums.
            if (SoundtrackPattern().IsMatch(c.Album))
                score += 20;
            if (SameArrangement(c, title))
                score += 25;
            else if (IsArrangedEntry(c))
                score -= 20;

            // Timed words that run past the entry's own length were pasted from another cut.
            if (c.HasSynced && c.Duration > 0 && LastLineTime(c.Synced!) > c.Duration + 10)
                score -= 8;

            if (gameSeconds > 0 && c.Duration > 0)
            {
                var once = Math.Abs(c.Duration - gameSeconds) / gameSeconds;
                var twice = Math.Abs(c.Duration - (gameSeconds * 2)) / (gameSeconds * 2);
                score += 5 * (1 - Math.Min(1, Math.Min(once, twice)));
            }

            scored.Add((c, score, scored.Count));
        }

        // Best first; of two equally good ones, the one the site listed first.
        scored.Sort((a, b) => a.Score != b.Score ? b.Score.CompareTo(a.Score) : a.Order.CompareTo(b.Order));
        return scored.Select(x => x.Entry).ToList();
    }

    /// <summary>What to do with a search's answers for one song.</summary>
    public enum Verdict
    {
        Nothing,       // no entry is clearly this song
        NoWords,       // the site lists the song as having no words
        OtherVersion,  // the entry found is timed to another recording of the song
        Use,
    }

    /// <summary>
    /// The one place that decides which entry a song gets, used by the plugin and by the audit tool alike.
    /// <paramref name="isCut"/>: the song may borrow the words of its name without the "(...)" part.
    /// <paramref name="gameSeconds"/>: length of the game's file, 0 if not known (only breaks ties).
    /// <paramref name="fitsTimeline"/>: false when an album track of that length clearly belongs to another
    /// arrangement of the song (see SongVersions.AlbumFits).
    /// <paramref name="lengthError"/>: how many seconds an album track of that length is off from what the game's
    /// file would give (once through, or with the loop played again); below 0 when the file's length is not known.
    /// </summary>
    public static (Verdict Verdict, Candidate? Entry) Choose(
        IReadOnlyList<Candidate> candidates, string title, bool isCut, double gameSeconds,
        Func<double, bool> fitsTimeline, Func<double, double> lengthError)
    {
        var ranked = Ranked(candidates, title, gameSeconds, allowBaseTitle: isCut);
        if (ranked.Count == 0)
            return (ListedWithoutWords(candidates, title) ? Verdict.NoWords : Verdict.Nothing, null);

        // The best entry, if its times can be trusted on this file. Failing that, words without times (shown in
        // the window, and the plugin's own table may have times for them): never the next timed entry down the
        // list, which is a worse match by every other measure.
        if (Fits(ranked[0]))
            return (Verdict.Use, ranked[0]);
        foreach (var c in ranked)
        {
            if (!c.HasSynced && c.Duration > 0 && Fits(c))
                return (Verdict.Use, c);
        }

        return (Verdict.OtherVersion, ranked[0]);

        bool Fits(Candidate c)
        {
            // An entry that names this very arrangement ("Band - Rise" for "Rise (The Primals)") is taken at its
            // word, unless its length is far off this file's: somebody else's piano version of the same song.
            if (SameArrangement(c, title))
            {
                var off = c.Duration > 0 ? lengthError(c.Duration) : -1;
                return off <= 45;
            }

            // Same name, other arrangement (the piano version, the remix): the words would run at the wrong times.
            if (!fitsTimeline(c.Duration))
                return false;

            // An arrangement album's timed entry on the game's original track: only if the lengths agree closely.
            // Words without times carry no such risk.
            if (c.HasSynced && ArrangedForPlain(c, title))
            {
                var error = lengthError(c.Duration);
                if (error < 0 || error > 8)
                    return false;
            }

            return true;
        }
    }

    /// <summary>
    /// True when the lyrics site lists this very song (Final Fantasy XIV's, same name) as having no words, and
    /// no entry of it has any.
    /// </summary>
    public static bool ListedWithoutWords(IEnumerable<Candidate> candidates, string title)
    {
        var mine = candidates.Where(c => c.Related && TitleMatches(c, title)).ToList();
        return mine.Any(c => c.Instrumental) && !mine.Any(c => c.HasSynced || c.HasPlain);
    }

    /// <summary>
    /// Reads the answer of LRCLIB's search (a JSON list). Entries without any words are left out, except those
    /// the site marks as "no words in this song": they tell the plugin to stop looking.
    /// </summary>
    public static List<Candidate> ParseSearch(string json)
    {
        var list = new List<Candidate>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("id", out var idEl) || !idEl.TryGetInt64(out var id))
                continue;
            var instrumental = e.TryGetProperty("instrumental", out var inst) && inst.ValueKind == JsonValueKind.True;
            var c = new Candidate(
                id,
                Str(e, "trackName") ?? Str(e, "name") ?? "",
                Str(e, "artistName") ?? "",
                Str(e, "albumName") ?? "",
                e.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0,
                instrumental ? null : Str(e, "syncedLyrics"),
                instrumental ? null : Str(e, "plainLyrics"),
                instrumental);
            if (c.HasSynced || c.HasPlain || c.Instrumental)
                list.Add(c);
        }

        return list;
    }

    /// <summary>Reads the answer for one entry asked for by its number (a JSON object). Null when it has no words.</summary>
    public static Candidate? ParseEntry(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return null;
        return ParseSearch("[" + json + "]").FirstOrDefault();
    }

    /// <summary>Joins search answers, first seen first, without repeats.</summary>
    public static List<Candidate> Merge(params IEnumerable<Candidate>[] lists)
    {
        var seen = new HashSet<long>();
        return lists.SelectMany(l => l).Where(c => seen.Add(c.Id)).ToList();
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
