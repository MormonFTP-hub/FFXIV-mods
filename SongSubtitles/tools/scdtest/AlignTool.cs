using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Lumina;
using Lumina.Excel.Sheets;
using SongSubtitles;

/// <summary>
/// "align" mode. Many songs come as several files: the full song, a cut for one phase of a fight, a cutscene
/// excerpt. This decodes the game's own audio and finds where each version sits inside the longest version of the
/// same song, so the plugin can show the right words at the right time whichever version plays.
///
///   align [--sqpack path] [--songs songs_en.csv] [--cache folder] [--out versions.json] [--only "title"] [--threads n]
///
/// Writes the table the plugin embeds (SongSubtitles/Data/versions.json) and prints a report.
/// </summary>
public static class AlignTool
{
    private const string SheetUrl =
        "https://docs.google.com/spreadsheets/d/1s-xJjxqp6pwS7oewNy1aOQnr3gaJbewvIBbyYchZ6No/gviz/tq?tqx=out:csv&sheet=en";

    private const int Fps = 50;          // feature frames per second
    private const int Bands = 12;
    private const int FftSize = 1024;
    private const double JoinScore = 0.55; // similarity that settles it on its own
    private const double WeakScore = 0.35; // similarity that counts when two comparisons agree

    private sealed class Song
    {
        public uint Id;
        public string Title = "";
        public string Comment = "";
        public string Path = "";
        public ScdInfo Info = null!;
        public Features? F;
    }

    private sealed class Features
    {
        public int Frames;
        public float[] Flux = [];   // onset strength per frame, mean removed
        public float[] Band = [];   // Frames x Bands log energies, mean removed per band
        public float[] BandSq = []; // prefix sums of squared band vectors (Frames + 1)
        public float[] FluxSq = []; // prefix sums of squared flux (Frames + 1)
    }

    private sealed record Placed(Song Song, Song Anchor, double Offset, double Score, uint Group);

    public static async Task Run(string[] args)
    {
        string Arg(string name, string fallback)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        var sqpack = Arg("--sqpack", @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack");
        var songsPath = Arg("--songs", "");
        var cacheDir = Arg("--cache", System.IO.Path.Combine(System.IO.Path.GetTempPath(), "songsubs-align"));
        var outPath = Arg("--out", "versions.json");
        var only = Arg("--only", "");
        var threads = int.Parse(Arg("--threads", "8"));
        var pairs = args.Contains("--pairs");
        Directory.CreateDirectory(cacheDir);

        string csv;
        if (songsPath.Length > 0)
        {
            csv = File.ReadAllText(songsPath);
        }
        else
        {
            using var http = new HttpClient();
            csv = await http.GetStringAsync(SheetUrl);
        }

        var game = new GameData(sqpack);
        var bgm = game.GetExcelSheet<BGM>()!;

        // Group the files by song: the name without "(Piano Version)", "- Reprise" and the like.
        var groups = new Dictionary<string, List<Song>>();
        foreach (var row in Csv.Parse(csv))
        {
            if (row.Count < 2 || !uint.TryParse(row[0], out var id))
                continue;
            var title = row[1].Trim();
            if (title.Length == 0 || title.Equals("None", StringComparison.OrdinalIgnoreCase))
                continue;
            var path = bgm.GetRowOrDefault(id)?.File.ExtractText();
            if (string.IsNullOrEmpty(path))
                continue;
            var key = LyricsMatch.Normalize(LyricsMatch.BaseTitle(title));
            if (key.Length == 0 || (only.Length > 0 && key != LyricsMatch.Normalize(only)))
                continue;
            if (!groups.TryGetValue(key, out var list))
                groups[key] = list = new List<Song>();
            list.Add(new Song { Id = id, Title = title, Comment = row.Count > 5 ? row[5].Trim() : "", Path = path });
        }

        var wanted = groups.Values.Where(g => g.Count > 1).SelectMany(g => g).ToList();
        Console.WriteLine($"{groups.Count(g => g.Value.Count > 1)} songs with several versions, {wanted.Count} files");

        // Decode every file once (kept in the cache folder, so a second run is quick).
        var clock = Stopwatch.StartNew();
        var done = 0;
        var failed = new ConcurrentBag<string>();
        Parallel.ForEach(wanted, new ParallelOptions { MaxDegreeOfParallelism = threads }, song =>
        {
            try
            {
                var file = game.GetFile(song.Path);
                var info = file == null ? null : ScdInfo.Parse(file.Data);
                if (file == null || info == null || info.Duration <= 0)
                {
                    failed.Add($"{song.Id} {song.Path}: not readable");
                    return;
                }

                song.Info = info;
                song.F = LoadFeatures(cacheDir, song, file.Data);
            }
            catch (Exception e)
            {
                failed.Add($"{song.Id} {song.Path}: {e.GetType().Name} {e.Message}");
            }

            var n = System.Threading.Interlocked.Increment(ref done);
            if (n % 50 == 0)
                Console.WriteLine($"  decoded {n}/{wanted.Count}  ({clock.Elapsed.TotalSeconds:F0}s)");
        });
        foreach (var f in failed.OrderBy(x => x))
            Console.WriteLine("  skipped " + f);

        // Within each song: longest file first; every other file joins the first one it lines up with.
        var placed = new ConcurrentBag<Placed>();
        var report = new ConcurrentBag<(string Key, string Text)>();
        Parallel.ForEach(groups.Where(g => g.Value.Count > 1), new ParallelOptions { MaxDegreeOfParallelism = threads }, group =>
        {
            var members = group.Value.Where(s => s.F != null).OrderByDescending(s => s.Info.Duration).ThenBy(s => s.Id).ToList();
            var groupId = members.Count > 0 ? members.Min(m => m.Id) : 0;
            var timelines = new List<List<(Song Song, double Offset)>>();
            var sb = new StringBuilder();
            foreach (var song in members)
            {
                List<(Song Song, double Offset)>? home = null;
                (double Offset, double Score, int Votes) best = (0, 0, 0);
                foreach (var timeline in timelines)
                {
                    var spot = Place(song, timeline);
                    var better = Accepted(spot) && (!Accepted(best) || spot.Score * spot.Votes > best.Score * best.Votes);
                    if (better || (!Accepted(best) && spot.Score > best.Score))
                    {
                        best = spot;
                        home = timeline;
                    }
                }

                if (home != null && Accepted(best))
                {
                    var anchor = home[0].Song;
                    home.Add((song, best.Offset));
                    placed.Add(new Placed(song, anchor, best.Offset, best.Score, groupId));
                    sb.AppendLine($"    {song.Id,5} {song.Info.Duration,6:F0}s  at {Clock(best.Offset),7} of {anchor.Id,-5} score {best.Score:F2} votes {best.Votes}  {song.Title}  {Note(song)}");
                }
                else
                {
                    timelines.Add([(song, 0)]);
                    placed.Add(new Placed(song, song, 0, 1, groupId));
                    sb.AppendLine($"    {song.Id,5} {song.Info.Duration,6:F0}s  own timeline{(home != null ? $" (best {best.Score:F2}, {best.Votes} votes, vs {home[0].Song.Id})" : "")}  {song.Title}  {Note(song)}");
                }
            }

            if (pairs)
            {
                // Every file against every longer one: shows whether the placements agree with each other.
                for (var i = 0; i < members.Count; i++)
                {
                    for (var j = 0; j < i; j++)
                    {
                        var all = Align(members[i].F!, members[j].F!);
                        sb.AppendLine($"      pair {members[i].Id,5} in {members[j].Id,-5} " + string.Join("  ", all.Select(c => $"{Clock(c.Offset)} ({c.Score:F2})")));
                    }
                }
            }

            report.Add((group.Key, $"{members.FirstOrDefault()?.Title ?? group.Key}\n{sb}"));
        });

        foreach (var (_, text) in report.OrderBy(r => r.Key))
            Console.Write(text);

        // Every file of a song with several versions goes in the table: files that share a timeline carry where
        // they sit on it; a file on its own (another arrangement) is listed so the plugin can tell it is one.
        var shared = placed.OrderBy(p => p.Song.Id).ToList();
        var onShared = placed.GroupBy(p => p.Anchor.Id).Where(g => g.Count() > 1).Sum(g => g.Count());
        var json = new StringBuilder("{\n");
        for (var i = 0; i < shared.Count; i++)
        {
            var p = shared[i];
            var info = p.Song.Info;
            json.Append(CultureInfo.InvariantCulture,
                $"  \"{p.Song.Id}\": {{ \"group\": {p.Group}, \"anchor\": {p.Anchor.Id}, \"offset\": {p.Offset:F2}, \"score\": {p.Score:F2}, \"length\": {info.Duration:F2}, \"loopStart\": {(info.Loops ? info.LoopStart : 0):F2}, \"loopEnd\": {(info.Loops ? info.LoopEnd : 0):F2} }}");
            json.Append(i + 1 < shared.Count ? ",\n" : "\n");
        }

        json.Append("}\n");
        File.WriteAllText(outPath, json.ToString(), new UTF8Encoding(false));
        Console.WriteLine($"{shared.Count} files of {shared.Select(p => p.Group).Distinct().Count()} songs, {onShared} of them on a timeline shared with another file -> {outPath}   ({clock.Elapsed.TotalSeconds:F0}s)");
    }

    /// <summary>One clear match is enough; a weaker one counts when a second comparison lands on the same spot.</summary>
    private static bool Accepted((double Offset, double Score, int Votes) spot) =>
        spot.Score >= JoinScore || (spot.Votes >= 2 && spot.Score >= WeakScore);

    private static string Note(Song s) => s.Comment.Length > 0 ? $"[{s.Comment}]" : "";

    private static string Clock(double seconds)
    {
        var sign = seconds < 0 ? "-" : "";
        seconds = Math.Abs(seconds);
        return $"{sign}{(int)seconds / 60}:{seconds % 60:00.0}";
    }

    // ---------------------------------------------------------------- Lining two files up

    /// <summary>
    /// Where <paramref name="x"/> starts on <paramref name="y"/>'s timeline (seconds; negative = before y starts)
    /// and how alike the two are there (0..1). Finds candidate spots from the rhythm of onsets, then scores each
    /// by how well the spectra agree.
    /// </summary>
    private static List<(double Offset, double Score)> Align(Features x, Features y)
    {
        var found = new List<(double Offset, double Score)>();
        int n = x.Frames, m = y.Frames;
        var minOverlap = (int)Math.Max(Math.Min(Math.Min(n, m), 10 * Fps), 0.6 * Math.Min(n, m));
        int first = -(n - minOverlap), last = m - minOverlap;
        if (last < first)
            return found;

        // Onset correlation at every lag.
        var corr = new float[last - first + 1];
        for (var lag = first; lag <= last; lag++)
        {
            int xs = Math.Max(0, -lag), ys = Math.Max(0, lag);
            var len = Math.Min(n - xs, m - ys);
            var dot = Dot(x.Flux.AsSpan(xs, len), y.Flux.AsSpan(ys, len));
            var norm = MathF.Sqrt((x.FluxSq[xs + len] - x.FluxSq[xs]) * (y.FluxSq[ys + len] - y.FluxSq[ys]));
            corr[lag - first] = norm > 1e-6f ? dot / norm : 0;
        }

        // The best spots, at least a second apart, judged again on the spectra.
        var taken = new List<int>();
        for (var pick = 0; pick < 12; pick++)
        {
            var at = -1;
            var top = float.MinValue;
            for (var i = 0; i < corr.Length; i++)
            {
                if (corr[i] > top && !taken.Any(t => Math.Abs(t - i) < Fps))
                {
                    top = corr[i];
                    at = i;
                }
            }

            if (at < 0)
                break;
            taken.Add(at);

            var lag = at + first;
            int xs = Math.Max(0, -lag), ys = Math.Max(0, lag);
            var len = Math.Min(n - xs, m - ys);
            var dot = Dot(x.Band.AsSpan(xs * Bands, len * Bands), y.Band.AsSpan(ys * Bands, len * Bands));
            var norm = MathF.Sqrt((x.BandSq[xs + len] - x.BandSq[xs]) * (y.BandSq[ys + len] - y.BandSq[ys]));
            found.Add((lag / (double)Fps, norm > 1e-6f ? dot / norm : 0));
        }

        found.Sort((p, q) => q.Score.CompareTo(p.Score));
        if (found.Count > 3)
            found.RemoveRange(3, found.Count - 3);
        return found;
    }

    /// <summary>
    /// Where a file sits on a song's timeline, decided by vote: it is lined up against every file already placed
    /// there, and each answer is turned into a spot on the shared timeline. A verse and its repeat sound alike, so
    /// one comparison can land on the wrong one; two comparisons that agree rarely do.
    /// </summary>
    private static (double Offset, double Score, int Votes) Place(Song song, List<(Song Song, double Offset)> timeline)
    {
        // Files that are copies of each other (same spot, same length: a fight's music reused for its mount) get
        // one vote between them, or a wrong answer would confirm itself.
        var spots = new List<(double Offset, double Score, (long, long) Via)>();
        foreach (var (other, otherOffset) in timeline)
        {
            var voter = ((long)Math.Round(otherOffset * 5), (long)Math.Round(other.Info.Duration));
            foreach (var (offset, score) in Align(song.F!, other.F!))
                spots.Add((otherOffset + offset, score, voter));
        }

        (double Offset, double Score, int Votes) best = (0, 0, 0);
        double bestWeight = 0;
        foreach (var spot in spots)
        {
            // Everything within 0.4 s of this spot counts as the same answer; one vote per file compared with.
            var agree = spots.Where(o => Math.Abs(o.Offset - spot.Offset) <= 0.4).ToList();
            var perFile = agree.GroupBy(o => o.Via).Select(g => g.Max(o => o.Score)).ToList();
            var weight = perFile.Sum();
            if (weight > bestWeight)
            {
                bestWeight = weight;
                var top = agree.MaxBy(o => o.Score);
                best = (top.Offset, perFile.Max(), perFile.Count);
            }
        }

        return best;
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var sum = Vector<float>.Zero;
        var i = 0;
        var w = Vector<float>.Count;
        for (; i + w <= a.Length; i += w)
            sum += new Vector<float>(a.Slice(i, w)) * new Vector<float>(b.Slice(i, w));
        var total = Vector.Sum(sum);
        for (; i < a.Length; i++)
            total += a[i] * b[i];
        return total;
    }

    // ---------------------------------------------------------------- Audio to features

    private static Features LoadFeatures(string cacheDir, Song song, byte[] scd)
    {
        var cache = System.IO.Path.Combine(cacheDir, $"{song.Id}_{scd.Length}.bin");
        float[] band;
        if (File.Exists(cache))
        {
            var bytes = File.ReadAllBytes(cache);
            band = new float[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, band, 0, band.Length * 4);
        }
        else
        {
            band = Decode(song, scd);
            var bytes = new byte[band.Length * 4];
            Buffer.BlockCopy(band, 0, bytes, 0, bytes.Length);
            File.WriteAllBytes(cache, bytes);
        }

        return Finish(band);
    }

    /// <summary>Decodes the song and returns log band energies, <see cref="Fps"/> frames per second.</summary>
    private static float[] Decode(Song song, byte[] scd)
    {
        var ogg = song.Info.ExtractOgg(scd) ?? throw new InvalidDataException("no Ogg audio");
        using var reader = new NVorbis.VorbisReader(new MemoryStream(ogg), true);
        int channels = reader.Channels, rate = reader.SampleRate;
        var hop = rate / Fps;

        // Band edges: 12 bands from 80 Hz to 8 kHz, evenly spaced on a log scale.
        var edges = new int[Bands + 1];
        for (var b = 0; b <= Bands; b++)
            edges[b] = Math.Clamp((int)Math.Round(80 * Math.Pow(100, b / (double)Bands) * FftSize / rate), 1, FftSize / 2);

        var window = new float[FftSize];
        for (var i = 0; i < FftSize; i++)
            window[i] = 0.5f - (0.5f * MathF.Cos(2 * MathF.PI * i / (FftSize - 1)));

        var frames = new List<float>();
        var ring = new float[FftSize];   // the latest samples
        long count = 0;
        var sinceFrame = 0;
        var buffer = new float[4096 * channels];
        var re = new float[FftSize];
        var im = new float[FftSize];

        int read;
        while ((read = reader.ReadSamples(buffer, 0, buffer.Length)) > 0)
        {
            for (var s = 0; s + channels <= read; s += channels)
            {
                float v = 0;
                for (var c = 0; c < channels; c++)
                    v += buffer[s + c];
                v /= channels;

                ring[(int)(count++ % FftSize)] = v;
                if (++sinceFrame < hop)
                    continue;
                sinceFrame = 0;

                // The window ends on the newest sample; before the first full window the start is silence.
                for (var i = 0; i < FftSize; i++)
                {
                    var at = count - FftSize + i;
                    re[i] = at < 0 ? 0 : ring[(int)(at % FftSize)] * window[i];
                    im[i] = 0;
                }

                Fft(re, im);
                for (var b = 0; b < Bands; b++)
                {
                    float e = 0;
                    for (var k = edges[b]; k < Math.Max(edges[b] + 1, edges[b + 1]); k++)
                        e += (re[k] * re[k]) + (im[k] * im[k]);
                    frames.Add(MathF.Log(1 + (1000 * e)));
                }
            }
        }

        return frames.ToArray();
    }

    private static Features Finish(float[] band)
    {
        var frames = band.Length / Bands;
        var f = new Features { Frames = frames, Band = band, Flux = new float[frames] };

        // Onset strength: how much the bands rise from one frame to the next.
        for (var i = 1; i < frames; i++)
        {
            float rise = 0;
            for (var b = 0; b < Bands; b++)
                rise += MathF.Max(0, band[(i * Bands) + b] - band[((i - 1) * Bands) + b]);
            f.Flux[i] = rise;
        }

        var fluxMean = frames > 0 ? f.Flux.Average() : 0;
        for (var i = 0; i < frames; i++)
            f.Flux[i] -= fluxMean;

        var means = new float[Bands];
        for (var i = 0; i < frames; i++)
        {
            for (var b = 0; b < Bands; b++)
                means[b] += band[(i * Bands) + b];
        }

        for (var b = 0; b < Bands; b++)
            means[b] /= Math.Max(1, frames);

        f.BandSq = new float[frames + 1];
        f.FluxSq = new float[frames + 1];
        double bandSum = 0, fluxSum = 0;
        for (var i = 0; i < frames; i++)
        {
            for (var b = 0; b < Bands; b++)
            {
                var v = band[(i * Bands) + b] - means[b];
                band[(i * Bands) + b] = v;
                bandSum += v * v;
            }

            fluxSum += f.Flux[i] * f.Flux[i];
            f.BandSq[i + 1] = (float)bandSum;
            f.FluxSq[i + 1] = (float)fluxSum;
        }

        return f;
    }

    /// <summary>In-place radix-2 FFT.</summary>
    private static void Fft(float[] re, float[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var angle = -2 * MathF.PI / len;
            float wr = MathF.Cos(angle), wi = MathF.Sin(angle);
            for (var i = 0; i < n; i += len)
            {
                float cr = 1, ci = 0;
                for (var k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = i + k + (len / 2);
                    var tr = (re[b] * cr) - (im[b] * ci);
                    var ti = (re[b] * ci) + (im[b] * cr);
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                    var nr = (cr * wr) - (ci * wi);
                    ci = (cr * wi) + (ci * wr);
                    cr = nr;
                }
            }
        }
    }
}
