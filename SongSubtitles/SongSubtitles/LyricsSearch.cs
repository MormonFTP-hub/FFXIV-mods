using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SongSubtitles;

/// <summary>
/// The questions put to the lyrics site for one song, in order, stopping as soon as a usable entry turns up.
/// No Dalamud types here: the plugin and tools/scdtest ("audit") run the very same search.
/// </summary>
public static class LyricsSearch
{
    public const string SearchUrl = "https://lrclib.net/api/search";

    /// <summary>Raise when the search below changes, so answers saved by the older search are asked for again.</summary>
    public const int Version = 4;

    // Who the game's songs are filed under. Asking by name and artist together gets past the twenty-answer limit
    // for names shared with many other songs ("Heroes", "Ultima", "Give It All").
    private static readonly string[] Artists = ["Soken", "Primals", "Uematsu"];

    /// <summary>
    /// Asks by the song's full name, then by its name without the "(...)" part, then by name with each artist the
    /// game's music is filed under, then by free text with the game's name, then (for an arranged version) by
    /// free text with the arrangement's name. <paramref name="query"/> takes the parameters of one request.
    /// <paramref name="usable"/> says whether the answers so far hold an entry the caller would show as subtitles:
    /// the caller's own final rule, so the search does not stop at an entry that rule then turns down.
    /// </summary>
    public static async Task<List<Candidate>> FindAsync(
        Func<IReadOnlyList<(string Key, string Value)>, Task<List<Candidate>>> query, string title,
        Func<IReadOnlyList<Candidate>, bool>? usable = null)
    {
        bool Good(List<Candidate> list, string _) => usable != null ? usable(list) : GoodByName(list, title);

        var found = await query([("track_name", title)]).ConfigureAwait(false);
        var baseTitle = LyricsMatch.BaseTitle(title);
        if (baseTitle.Length == 0)
            baseTitle = title;

        if (!Good(found, title) && baseTitle != title)
            found = LyricsMatch.Merge(found, await query([("track_name", baseTitle)]).ConfigureAwait(false));

        // The band's versions are filed under THE PRIMALS: ask there first for "... (The Primals)".
        var artists = LyricsMatch.ArrangementWords(title).Contains("primals") ? Artists.OrderBy(a => a == "Primals" ? 0 : 1) : Artists.AsEnumerable();
        foreach (var artist in artists)
        {
            if (Good(found, title))
                break;
            found = LyricsMatch.Merge(found, await query([("track_name", baseTitle), ("artist_name", artist)]).ConfigureAwait(false));
        }

        if (!Good(found, title))
            found = LyricsMatch.Merge(found, await query([("q", $"{baseTitle} final fantasy xiv")]).ConfigureAwait(false));

        // "Rise (The Primals)" is filed as "Band - Rise" by THE PRIMALS; "(Orchestral Version)" as "Orchestra: ...".
        if (!Good(found, title))
        {
            foreach (var word in LyricsMatch.ArrangementWords(title))
            {
                found = LyricsMatch.Merge(found, await query([("q", $"{baseTitle} {word}")]).ConfigureAwait(false));
                if (Good(found, title))
                    break;
            }
        }

        // Keep what could be this song; the rest (other artists' songs of another name) is noise. The list is cut
        // at forty: entries named exactly like the song first (an arranged version's own entry must not drop off
        // behind forty entries of the original), then those with timed words, then those with words.
        var exact = LyricsMatch.Normalize(title);
        return found.Where(c => c.Related || LyricsMatch.TitleMatches(c, title))
            .OrderBy(c => LyricsMatch.Normalize(c.Track) == exact || LyricsMatch.SameArrangement(c, title) ? 0 : 1)
            .ThenBy(c => c.HasSynced ? 0 : c.HasPlain ? 1 : 2).Take(40).ToList();
    }

    /// <summary>The address of one search request.</summary>
    public static string Url(IReadOnlyList<(string Key, string Value)> parameters) =>
        SearchUrl + "?" + string.Join("&", parameters.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));

    /// <summary>The address of one entry, by its number.</summary>
    public static string EntryUrl(long id) => $"https://lrclib.net/api/get/{id}";

    /// <summary>True when the answers so far hold an entry with timed words that is named like the song.</summary>
    private static bool GoodByName(IEnumerable<Candidate> found, string title) =>
        LyricsMatch.Pick(found, title, 0) is { HasSynced: true };
}
