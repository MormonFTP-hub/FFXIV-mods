using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SongSubtitles;

/// <summary>
/// Where the words of a song with ready-made timings come from: one entry of LRCLIB ("lrclib:123") or the lyrics
/// section of a page of the Final Fantasy Wiki ("wiki:Page title#Section"). The timings table that ships with the
/// plugin holds only times and a small check number per line; the words themselves are read from the source.
/// No Dalamud types here, so the tools project uses the very same reader when it makes the timings.
/// </summary>
public static partial class WordsSource
{
    public const string WikiApi = "https://finalfantasy.fandom.com/api.php";

    /// <summary>The address to read for a source, or null when the source is not understood.</summary>
    public static string? Url(string source)
    {
        if (source.StartsWith("lrclib:", StringComparison.Ordinal) && long.TryParse(source.AsSpan(7), out var id))
            return $"https://lrclib.net/api/get/{id}";
        if (source.StartsWith(TimedEntry, StringComparison.Ordinal) && long.TryParse(source.AsSpan(TimedEntry.Length), out var timed))
            return $"https://lrclib.net/api/get/{timed}";
        if (source.StartsWith("wiki:", StringComparison.Ordinal))
        {
            var page = source[5..];
            var hash = page.IndexOf('#');
            if (hash >= 0)
                page = page[..hash];
            return $"{WikiApi}?action=parse&prop=wikitext&redirects=1&format=json&formatversion=2&page={Uri.EscapeDataString(page)}";
        }

        return null;
    }

    /// <summary>A short name of the source for the window.</summary>
    public static string Describe(string source) =>
        source.StartsWith("wiki:", StringComparison.Ordinal) ? "Final Fantasy Wiki: " + source[5..].Split('#')[0]
        : source.StartsWith("lrclib:", StringComparison.Ordinal) ? "LRCLIB entry " + source[7..]
        : source.StartsWith(TimedEntry, StringComparison.Ordinal) ? "LRCLIB entry " + source[TimedEntry.Length..]
        : source;

    /// <summary>
    /// "lrclib-timed:123": an LRCLIB entry whose words carry album times that do not fit the game's file. Its
    /// lines are the timed ones, in time order, so the tool can compare the album's times with its own.
    /// </summary>
    public const string TimedEntry = "lrclib-timed:";

    /// <summary>
    /// For a <see cref="TimedEntry"/> source: its lines with the album's time for each, and the album track's
    /// length. Empty when the entry has no timed words.
    /// </summary>
    public static (List<LyricLine> Lines, double Seconds) TimedLines(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var synced = doc.RootElement.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            var seconds = doc.RootElement.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;
            return (Lrc.Parse(synced).Where(l => l.Text.Any(char.IsLetterOrDigit)).ToList(), seconds);
        }
        catch (JsonException)
        {
            return ([], 0);
        }
    }

    /// <summary>The lines of words in what the source's address answered. Empty when it could not be read.</summary>
    public static List<string> Lines(string source, string body)
    {
        if (source.StartsWith(TimedEntry, StringComparison.Ordinal))
            return TimedLines(body).Lines.Select(l => l.Text).ToList();

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (source.StartsWith("lrclib:", StringComparison.Ordinal))
            {
                var plain = doc.RootElement.TryGetProperty("plainLyrics", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                return PlainLines(plain);
            }

            if (source.StartsWith("wiki:", StringComparison.Ordinal))
            {
                var hash = source.IndexOf('#');
                var section = hash >= 0 ? source[(hash + 1)..] : "";
                if (doc.RootElement.TryGetProperty("parse", out var parse) && parse.TryGetProperty("wikitext", out var text))
                    return WikiLines(text.GetString() ?? "", section);
            }
        }
        catch (JsonException)
        {
        }

        return [];
    }

    public static List<string> PlainLines(string? plain) =>
        (plain ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    /// <summary>
    /// Sixteen bits of a line's plain letters and digits. Enough for the plugin to tell "this is still line 7"
    /// after a page was edited; it says nothing about the words.
    /// </summary>
    public static int LineHash(string line)
    {
        var sb = new StringBuilder(line.Length);
        foreach (var ch in line)
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
                sb.Append(ch);
            else if (ch is >= 'A' and <= 'Z')
                sb.Append((char)(ch + 32));
        }

        var hash = System.Security.Cryptography.SHA1.HashData(Encoding.ASCII.GetBytes(sb.ToString()));
        return (hash[0] << 8) | hash[1];
    }

    /// <summary>
    /// Gives each line of words its time from the table. Normally the lines are the very ones the times were made
    /// for; after an edit of the page, lines are matched by their check numbers in order and the rest get no time.
    /// Returns null when too little matches to trust.
    /// </summary>
    public static List<LyricLine>? Apply(IReadOnlyList<string> lines, IReadOnlyList<double> times, IReadOnlyList<int> hashes)
    {
        var result = new List<LyricLine>();
        if (lines.Count == 0 || times.Count != hashes.Count)
            return null;
        var mine = lines.Select(LineHash).ToList();
        var same = lines.Count == times.Count ? Enumerable.Range(0, lines.Count).Count(i => mine[i] == hashes[i]) : 0;
        if (lines.Count == times.Count && same >= lines.Count * 0.9)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (times[i] >= 0)
                    result.Add(new LyricLine(times[i], lines[i]));
            }

            return result.Count > 0 ? result : null;
        }

        // Edited since: walk both lists forward, pairing equal check numbers.
        var at = 0;
        var matched = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var found = -1;
            for (var j = at; j < hashes.Count && j < at + 8; j++)
            {
                if (hashes[j] == mine[i])
                {
                    found = j;
                    break;
                }
            }

            if (found < 0)
                continue;
            at = found + 1;
            matched++;
            if (times[found] >= 0)
                result.Add(new LyricLine(times[found], lines[i]));
        }

        return matched >= times.Count * 0.7 && result.Count > 0 ? result : null;
    }

    [GeneratedRegex(@"^==\s*Lyrics\s*==\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex LyricsHeading();

    [GeneratedRegex(@"^==[^=]", RegexOptions.Multiline)]
    private static partial Regex TopHeading();

    [GeneratedRegex(@"translation|korean|romaja|hangul", RegexOptions.IgnoreCase)]
    private static partial Regex NotSung();

    private sealed class Block
    {
        public string Heading = "";
        public string Label = "";
        public readonly List<string> Lines = [];
    }

    /// <summary>
    /// The sung words in a wiki page's "Lyrics" section. The section is a run of blocks (one per language or
    /// version, each under a "=== heading ===" or a ";label" line, often side by side in columns), with every
    /// line of words starting with a colon. <paramref name="section"/> picks the blocks under the heading or label
    /// that holds that text ("" = any); of those, the first that is not a translation is the one that is sung.
    /// </summary>
    public static List<string> WikiLines(string wikitext, string section)
    {
        var start = LyricsHeading().Match(wikitext);
        if (!start.Success)
            return [];
        var from = start.Index + start.Length;
        var end = TopHeading().Match(wikitext, from);
        var body = end.Success ? wikitext[from..end.Index] : wikitext[from..];

        var blocks = new List<Block>();
        var headings = new string[3];   // "===", "====", "=====" names in force
        Block? current = null;
        var label = "";
        Block Open()
        {
            var b = new Block { Heading = string.Join(" / ", headings.Where(h => !string.IsNullOrEmpty(h))), Label = label };
            blocks.Add(b);
            return b;
        }

        foreach (var raw in body.Split('\n'))
        {
            var row = raw.Trim();
            if (row.Length == 0)
                continue;
            if (row.StartsWith("===", StringComparison.Ordinal))
            {
                var level = Math.Min(row.TakeWhile(c => c == '=').Count(), 5) - 3;
                headings[level] = Clean(row.Trim('=', ' '));
                for (var i = level + 1; i < headings.Length; i++)
                    headings[i] = "";
                label = "";
                current = null;
            }
            else if (row[0] == ';')
            {
                label = Clean(row[1..]);
                current = null;
            }
            else if (row.StartsWith("{{Multicol", StringComparison.OrdinalIgnoreCase))
            {
                // A new column is a new block; a label does not carry over into it.
                label = "";
                current = null;
            }
            else if (row[0] == ':')
            {
                var text = Clean(row.TrimStart(':', ' '));
                if (!text.Any(char.IsLetterOrDigit))
                    continue;
                current ??= Open();
                current.Lines.Add(text);
            }
        }

        var wanted = Flat(section);
        var pool = blocks.Where(b => b.Lines.Count > 0).ToList();
        if (wanted.Length > 0)
        {
            var under = pool.Where(b => Flat(b.Heading).Contains(wanted)).ToList();
            if (under.Count == 0)
                under = pool.Where(b => Flat(b.Label).Contains(wanted)).ToList();
            pool = under;
        }

        var pick = pool.FirstOrDefault(b => !NotSung().IsMatch(b.Label) && !NotSung().IsMatch(LastPart(b.Heading)));
        return pick?.Lines ?? [];
    }

    private static string LastPart(string heading)
    {
        var cut = heading.LastIndexOf(" / ", StringComparison.Ordinal);
        return cut >= 0 ? heading[(cut + 3)..] : heading;
    }

    private static string Flat(string text) =>
        new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    [GeneratedRegex(@"<ref[^>/]*>.*?</ref>|<ref[^>]*/>|<!--.*?-->", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Notes();

    [GeneratedRegex(@"\{\{[^{}|]*\|([^{}|]*)(\|[^{}]*)?\}\}")]
    private static partial Regex TemplateWithText();

    [GeneratedRegex(@"\{\{[^{}]*\}\}")]
    private static partial Regex Template();

    [GeneratedRegex(@"\[\[(?:[^\]|]*\|)?([^\]]*)\]\]")]
    private static partial Regex Link();

    [GeneratedRegex(@"\[https?://\S+\s+([^\]]*)\]")]
    private static partial Regex OutsideLink();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex Gloss();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>Wiki markup off a line: notes, templates, links, bold and italic marks, tags.</summary>
    private static string Clean(string text)
    {
        text = Notes().Replace(text, "");
        for (var i = 0; i < 3 && text.Contains("{{", StringComparison.Ordinal); i++)
        {
            text = TemplateWithText().Replace(text, "$1");
            text = Template().Replace(text, "");
        }

        text = Link().Replace(text, "$1");
        text = OutsideLink().Replace(text, "$1");
        text = Tag().Replace(text, "");
        // What is left in square brackets is a note or the meaning of a line in another tongue, not sung.
        text = Gloss().Replace(text, "");
        text = text.Replace("'''", "").Replace("''", "").Replace("&nbsp;", " ").Replace("&amp;", "&");
        return Spaces().Replace(text, " ").Trim();
    }
}
