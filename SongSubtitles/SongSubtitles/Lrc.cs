using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SongSubtitles;

/// <summary>One timed line of a song's words.</summary>
public readonly record struct LyricLine(double Time, string Text);

/// <summary>Reads timed lyrics in the common .lrc form: <c>[01:23.45] words</c>, one line per row.</summary>
public static class Lrc
{
    public static List<LyricLine> Parse(string? text)
    {
        var lines = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(text))
            return lines;

        var times = new List<double>();
        var shift = 0.0;
        foreach (var raw in text.Split('\n'))
        {
            var row = raw.AsSpan().Trim();
            times.Clear();

            // [offset:+500]: every line half a second sooner (thousandths of a second, as lyrics players read it).
            if (row.StartsWith("[offset:", StringComparison.OrdinalIgnoreCase) && row.IndexOf(']') is var end and > 8
                && double.TryParse(row[8..end].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)
                && Math.Abs(ms) < 3_600_000)
            {
                shift = ms / 1000.0;
                continue;
            }

            // A row may carry several time tags when the same words come back later in the song.
            while (row.Length > 2 && row[0] == '[')
            {
                var close = row.IndexOf(']');
                if (close < 0)
                    break;
                var tag = row[1..close];
                if (!TryTime(tag, out var t))
                {
                    // [ar:...], [ti:...], [offset:...] and the like: not words.
                    if (tag.IndexOf(':') > 0 && times.Count == 0)
                        row = default;
                    break;
                }

                times.Add(t);
                row = row[(close + 1)..].TrimStart();
            }

            if (times.Count == 0)
                continue;
            var words = StripWordTags(row.ToString()).Trim();
            foreach (var t in times)
                lines.Add(new LyricLine(t, words));
        }

        if (shift != 0)
        {
            for (var i = 0; i < lines.Count; i++)
                lines[i] = lines[i] with { Time = Math.Max(0, lines[i].Time - shift) };
        }

        // A stable sort: lines with the same time keep the order they were written in.
        var order = 0;
        var keyed = lines.Select(l => (Line: l, Order: order++)).ToList();
        keyed.Sort((a, b) => a.Line.Time != b.Line.Time ? a.Line.Time.CompareTo(b.Line.Time) : a.Order.CompareTo(b.Order));
        return keyed.Select(k => k.Line).ToList();
    }

    /// <summary>Index of the line being sung at <paramref name="position"/> seconds, or -1 before the first one.</summary>
    public static int IndexAt(IReadOnlyList<LyricLine> lines, double position)
    {
        int lo = 0, hi = lines.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (lines[mid].Time <= position)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return found;
    }

    /// <summary>
    /// The words that come next after line <paramref name="index"/>, if they come within <paramref name="reach"/>
    /// seconds. The game's file does not run through the whole text: where it loops, the line after the loop's end
    /// is the first one after its start, and where it ends, nothing follows. All times are in the words' own time;
    /// <paramref name="loopEnd"/> not above <paramref name="loopStart"/> means no loop, <paramref name="end"/> 0
    /// that the file's length is not known.
    /// </summary>
    public static string? NextText(
        IReadOnlyList<LyricLine> lines, int index, double position, double reach, double loopStart, double loopEnd, double end)
    {
        var loops = loopEnd > loopStart + 1;
        var stop = loops ? loopEnd : end > 0 ? end : double.MaxValue;
        for (var i = index + 1; i < lines.Count && lines[i].Time < stop; i++)
        {
            if (lines[i].Time - position >= reach)
                return null;
            if (lines[i].Text.Length > 0)
                return lines[i].Text;
        }

        if (!loops)
            return null;
        var untilLoop = loopEnd - position;
        for (var i = 0; i < lines.Count && lines[i].Time < loopEnd; i++)
        {
            if (lines[i].Time < loopStart || lines[i].Text.Length == 0)
                continue;
            return untilLoop + (lines[i].Time - loopStart) < reach ? lines[i].Text : null;
        }

        return null;
    }

    private static bool TryTime(ReadOnlySpan<char> tag, out double seconds)
    {
        seconds = 0;
        var colon = tag.IndexOf(':');
        if (colon <= 0)
            return false;
        if (!int.TryParse(tag[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes))
            return false;
        var rest = tag[(colon + 1)..];
        // A time is a few characters. Anything long is not one, and must not reach the stack buffer below: the
        // text comes from a public site.
        if (rest.Length is 0 or > 16)
            return false;
        // mm:ss.xx, and the rarer mm:ss:xx
        var second = rest.IndexOf(':');
        Span<char> fixedUp = stackalloc char[rest.Length];
        rest.CopyTo(fixedUp);
        if (second > 0)
            fixedUp[second] = '.';
        if (!double.TryParse(fixedUp, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s))
            return false;
        seconds = minutes * 60 + s;
        return true;
    }

    /// <summary>Drops per-word time tags like &lt;00:12.34&gt; that some files carry inside a line.</summary>
    private static string StripWordTags(string s)
    {
        if (s.IndexOf('<') < 0)
            return s;
        var sb = new System.Text.StringBuilder(s.Length);
        var i = 0;
        while (i < s.Length)
        {
            if (s[i] == '<')
            {
                var close = s.IndexOf('>', i);
                if (close > i && TryTime(s.AsSpan(i + 1, close - i - 1), out _))
                {
                    i = close + 1;
                    continue;
                }
            }

            sb.Append(s[i++]);
        }

        return sb.ToString();
    }
}
