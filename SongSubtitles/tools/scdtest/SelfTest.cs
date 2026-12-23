using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SongSubtitles;

/// <summary>
/// "selftest" mode: checks the parts of the plugin that need no game: reading .lrc text, choosing an entry,
/// the search's order, the tables. Made-up entries only; prints one line per check and ends with the count.
/// </summary>
public static class SelfTest
{
    private static int passed;
    private static int failed;

    public static async Task<int> Run()
    {
        Lyrics();
        Names();
        Choosing();
        Tables();
        await Search();
        Console.WriteLine($"{passed} checks fine, {failed} not");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok)
    {
        if (ok)
        {
            passed++;
            return;
        }

        failed++;
        Console.WriteLine("NOT FINE: " + what);
    }

    private static Candidate Entry(long id, string track, string artist, string album, double seconds, bool timed = true, bool words = true) =>
        new(id, track, artist, album, seconds, timed ? "[00:01.00] la\n[00:05.00] la la" : null, words ? "la\nla la" : null);

    private static void Lyrics()
    {
        var lines = Lrc.Parse("[00:10.00] one\n[00:05.50] two\n[01:00.00][02:00.00] three");
        Check("lines come out in time order", lines.Select(l => l.Text).SequenceEqual(["two", "one", "three", "three"]));
        Check("minutes and hundredths are read", Math.Abs(lines[0].Time - 5.5) < 1e-9 && Math.Abs(lines[3].Time - 120) < 1e-9);

        var same = Lrc.Parse("[00:10.00] first\n[00:10.00] second\n[00:10.00] third");
        Check("lines with one time keep their order", same.Select(l => l.Text).SequenceEqual(["first", "second", "third"]));

        var shifted = Lrc.Parse("[offset:+500]\n[00:10.00] one");
        Check("the offset tag moves the lines sooner", shifted.Count == 1 && Math.Abs(shifted[0].Time - 9.5) < 1e-9);
        var later = Lrc.Parse("[offset: -1500]\n[00:10.00] one");
        Check("a negative offset tag moves them later", later.Count == 1 && Math.Abs(later[0].Time - 11.5) < 1e-9);

        // A tag a million characters long must be turned down, not copied onto the stack.
        var huge = Lrc.Parse("[0:" + new string('1', 1_000_000) + "] boom\n[00:02.00] fine");
        Check("an absurd time tag is ignored", huge.Count(l => l.Text == "fine") == 1 && huge.All(l => l.Time < 100));

        LyricLine[] sung = [new(10, "a"), new(20, "b"), new(30, "c"), new(40, "d")];
        Check("the next line is the one after", Lrc.NextText(sung, 0, 12, 15, 0, 0, 0) == "b" && Lrc.NextText(sung, 0, 12, 5, 0, 0, 0) == null);
        Check("where the file loops, the next line is the first after the loop's start", Lrc.NextText(sung, 2, 32, 15, 15, 35, 36) == "b"
            && Lrc.NextText(sung, 1, 22, 15, 15, 35, 36) == "c" && Lrc.NextText(sung, 2, 32, 4, 15, 35, 36) == null);
        Check("where the file ends, nothing is next", Lrc.NextText(sung, 2, 32, 15, 0, 0, 35) == null);

        Check("the line at a time is the last one begun", Lrc.IndexAt(lines, 7) == 0 && Lrc.IndexAt(lines, 1) == -1 && Lrc.IndexAt(lines, 500) == 3);
    }

    private static void Names()
    {
        const string bjm = "Metal - Brute Justice Mode (The Primals)";
        var band = Entry(1, "Band:Metal - Brute Justice Mode", "THE PRIMALS", "THE PRIMALS", 215);
        var other = Entry(2, "Band - Metal", "THE PRIMALS", "THE PRIMALS", 166);
        Check("the band's entry of the same song is the same arrangement", LyricsMatch.SameArrangement(band, bjm));
        Check("another song of the band is not (Metal is not Brute Justice Mode)", !LyricsMatch.SameArrangement(other, bjm));
        Check("and is not named like it either", !LyricsMatch.TitleMatches(other, bjm, allowBaseTitle: false));
        Check("nor the other way round", !LyricsMatch.TitleMatches(Entry(3, "Metal - Brute Justice Mode", "Masayoshi Soken", "HEAVENSWARD: FINAL FANTASY XIV Original Soundtrack", 300), "Metal"));
        Check("it wins the pick", LyricsMatch.Pick([other, band], bjm, 0, allowBaseTitle: false)?.Id == 1);
        Check("with only the other song on offer, nothing is picked", LyricsMatch.Pick([other], bjm, 0, allowBaseTitle: false) == null);

        Check("Band:Rise is Rise (The Primals)", LyricsMatch.SameArrangement(Entry(4, "Band:Rise", "THE PRIMALS", "THE PRIMALS", 226), "Rise (The Primals)"));
        Check("a plain name matches whatever its case", LyricsMatch.TitleMatches(Entry(5, "Close In The Distance", "Masayoshi Soken", "ENDWALKER: FINAL FANTASY XIV Original Soundtrack", 449), "Close in the Distance"));
        Check("a name with brackets matches the plain song", LyricsMatch.TitleMatches(Entry(6, "Dragonsong (Piano)", "Keiko", "FINAL FANTASY XIV Piano Collections", 200), "Dragonsong"));
        Check("'Deliverance' is not a live album", !LyricsMatch.IsArrangedEntry(Entry(7, "Deliverance", "Masayoshi Soken", "ENDWALKER: FINAL FANTASY XIV Original Soundtrack", 200)));
        Check("the no-vocals note is seen", LyricsMatch.LooksInstrumental("Tomorrow and Tomorrow", "No vocals"));
        Check("a layered song's note is not", !LyricsMatch.LooksInstrumental("Metal", "Instrumental, vocals begin when in combat"));
    }

    private static void Choosing()
    {
        static (LyricsMatch.Verdict, Candidate?) Choose(IReadOnlyList<Candidate> list, string title, double file, bool fits = true) =>
            LyricsMatch.Choose(list, title, isCut: true, file, _ => fits, album => file > 0 ? Math.Abs(album - file) : -1);

        var soundtrack = Entry(10, "Westward Tide", "Masayoshi Soken", "STORMBLOOD: FINAL FANTASY XIV Original Soundtrack", 143);
        var arranged = Entry(11, "Westward Tide", "THE PRIMALS", "Journeys: FINAL FANTASY XIV Arrangement Album", 217);
        var wordsOnly = Entry(12, "Westward Tide", "Masayoshi Soken", "STORMBLOOD: FINAL FANTASY XIV Original Soundtrack", 143, timed: false);

        Check("the soundtrack entry beats the arrangement album's", Choose([arranged, soundtrack], "Westward Tide", 143) is (LyricsMatch.Verdict.Use, { Id: 10 }));
        Check("an arrangement album's times are not put on the original track", Choose([arranged], "Westward Tide", 143).Item1 == LyricsMatch.Verdict.OtherVersion);
        Check("unless the lengths agree", Choose([arranged with { Duration = 146 }], "Westward Tide", 143).Item1 == LyricsMatch.Verdict.Use);
        Check("nor when the file's length is not known", Choose([arranged], "Westward Tide", 0).Item1 == LyricsMatch.Verdict.OtherVersion);
        Check("words without times are used instead when there are some", Choose([arranged, wordsOnly], "Westward Tide", 143) is (LyricsMatch.Verdict.Use, { Id: 12 }));
        Check("an arrangement album's words without times are fine", Choose([arranged with { Synced = null }], "Westward Tide", 143).Item1 == LyricsMatch.Verdict.Use);
        Check("an entry that fits no file of the song is another version", Choose([soundtrack], "Westward Tide", 143, fits: false).Item1 == LyricsMatch.Verdict.OtherVersion);
        Check("no entry at all is nothing", Choose([], "Westward Tide", 143).Item1 == LyricsMatch.Verdict.Nothing);
        Check("an unrelated artist's song of the same name is nothing", Choose([Entry(13, "Westward Tide", "Some Band", "Some Album", 143)], "Westward Tide", 143).Item1 == LyricsMatch.Verdict.Nothing);

        var noWords = new Candidate(14, "Prelude", "Masayoshi Soken", "A REALM REBORN: FINAL FANTASY XIV Original Soundtrack", 100, null, null, Instrumental: true);
        Check("a song the site lists without words says so", Choose([noWords], "Prelude", 100).Item1 == LyricsMatch.Verdict.NoWords);

        var fanPiano = Entry(15, "Answers (Walk Free) (Arr. by Somebody)", "Somebody", "A Final Fantasy XIV Piano Collection", 380);
        Check("somebody else's piano version, far off in length, is not the game's", Choose([fanPiano], "Answers (Piano Version)", 132).Item1 == LyricsMatch.Verdict.OtherVersion);
        var band = Entry(16, "Band:Rise", "THE PRIMALS", "THE PRIMALS", 226);
        Check("the band's own entry is used for the band's version", Choose([band], "Rise (The Primals)", 195) is (LyricsMatch.Verdict.Use, { Id: 16 }));
    }

    private static void Tables()
    {
        var entries = new SongEntries(
            """{"706":{"lrclib":37149188,"seconds":287},"725":{"lrclib":34812759,"seconds":226}}""",
            """{"272":[{"lrclib":4797504,"seconds":343.0,"file":382,"shift":1.55,"lines":25}]}""");
        Check("a known entry is found", entries.Entry(706) is { Lrclib: 37149188 } && entries.Entry(1) == null && entries.Count == 2);
        Check("a correction is found by its entry", entries.Shift(272, 4797504, 0) is { File: 382, Shift: 1.55 });

        Check("a duty finds its songs in the list", LyricsMatch.PlaysIn("The Omega Protocol (Ultimate) Phase 5 (Omega M + Omega F)", "The Omega Protocol (Ultimate)")
            && LyricsMatch.PlaysIn("The Final Coil of Bahamut (Turn 4) (Bahamut Prime)", "the Final Coil of Bahamut - Turn 4")
            && LyricsMatch.PlaysIn("Alexander - The Burden of the Son (Brute Justice) phase 2", "Alexander - The Burden of the Son (Savage)")
            && LyricsMatch.PlaysIn("The Weapon's Refrain (Ultimate) phase 3 (Titan), Eden's Gate: Sepulture (Savage) phase 3 (Titan)", "Eden\u2019s Gate: Sepulture (Savage)")
            && LyricsMatch.PlaysIn("Anabaseios: The Twelfth Circle / Anabaseios: The Twelfth Circle: Savage (Athena)", "Anabaseios: The Twelfth Circle (Savage)"));
        Check("also where the list uses a shorter name", LyricsMatch.PlaysIn("Heavyweight M4", "AAC Heavyweight M4 (Savage)"));
        Check("but not another duty's, a general theme or the fight's mount", !LyricsMatch.PlaysIn("AAC Cruiserweight M1, Dancing Green's theme", "AAC Cruiserweight M4 (Savage)")
            && !LyricsMatch.PlaysIn("Alexander boss theme", "Alexander - The Burden of the Son (Savage)")
            && !LyricsMatch.PlaysIn("The Navel (Extreme) (Titan) mount", "The Navel (Extreme)")
            && !LyricsMatch.PlaysIn("Sunforged / Abyssos: The Eighth Circle (Savage) (Hephaistos) mount", "Abyssos: The Eighth Circle (Savage)")
            && !LyricsMatch.PlaysIn("", "The Navel"));

        var quiet = new SongEntries("{}", "{}", "[782, 830]");
        Check("a file measured to hold no singing is known", quiet.Silent(830) && !quiet.Silent(831) && quiet.SilentCount == 2 && !entries.Silent(830));

        var stepped = new SongEntries("{}", """{"132":[{"lrclib":1,"seconds":429,"file":844,"shift":-0.05,"steps":[[107,-3.4],[56,-0.9]],"lines":31}]}""").Shift(132, 1, 0)!;
        Check("a correction with steps gives each stretch its own", stepped.At(10) == -0.05 && stepped.At(56) == -0.9 && stepped.At(100) == -0.9 && stepped.At(300) == -3.4);
        var moved = stepped.OnFile([new LyricLine(10, "a"), new LyricLine(60, "b"), new LyricLine(120, "c")]);
        Check("and moves the lines onto the file's clock", moved.Count == 3 && Math.Abs(moved[0].Time - 10.05) < 1e-9 && Math.Abs(moved[1].Time - 60.9) < 1e-9 && Math.Abs(moved[2].Time - 123.4) < 1e-9);
        var late = new SongEntries("{}", """{"1":[{"lrclib":1,"seconds":100,"file":1,"shift":1.5,"lines":20}]}""").Shift(1, 1, 0)!;
        Check("a line sung before the file begins is left out", late.OnFile([new LyricLine(0.5, "a"), new LyricLine(1.4, "b"), new LyricLine(5, "c")]).Select(l => l.Text).SequenceEqual(["b", "c"]));
        Check("and by another upload of the same length", entries.Shift(272, 999, 343.4) is { Shift: 1.55 });
        var close = new SongEntries("{}", """{"1":[{"lrclib":1,"seconds":270,"file":1,"shift":1.1,"lines":20},{"lrclib":2,"seconds":271,"file":1,"shift":2.6,"lines":20}]}""");
        Check("of two measured entries that close, the nearer one counts", close.Shift(1, 9, 270.9) is { Shift: 2.6 } && close.Shift(1, 9, 270.2) is { Shift: 1.1 });
        Check("but not for another length or song", entries.Shift(272, 999, 350) == null && entries.Shift(273, 4797504, 343) == null);

        var versions = new SongVersions(
            """
            {"272":{"group":272,"anchor":272,"offset":0,"score":1,"length":300,"loopStart":0,"loopEnd":0},
             "382":{"group":272,"anchor":272,"offset":12.5,"score":0.9,"length":200,"loopStart":0,"loopEnd":0}}
            """);
        Check("a cut's place on the timeline is carried to the measured file", Math.Abs(versions.OffsetTo(272, 382) + 12.5) < 1e-9 && versions.OffsetTo(382, 382) == 0);
        Check("an album cut that plays the loop twice fits", SongVersion.AlbumError(200, 20, 200, 375) == 0 && SongVersion.AlbumError(200, 0, 0, 375) == 175);
    }

    private static async Task Search()
    {
        const string title = "Insatiable (The Primals)";
        var asked = new List<string>();
        var original = Enumerable.Range(0, 45).Select(i => Entry(100 + i, "Insatiable", "Masayoshi Soken", "SHADOWBRINGERS: FINAL FANTASY XIV Original Soundtrack", 305)).ToList();
        var band = Entry(1, "Band: Insatiable", "THE PRIMALS", "THE PRIMALS - Out of the Shadows", 327);

        Task<List<Candidate>> Query(IReadOnlyList<(string Key, string Value)> parameters)
        {
            var text = string.Join("&", parameters.Select(p => p.Key + "=" + p.Value));
            asked.Add(text);
            return Task.FromResult(text.Contains("primals", StringComparison.OrdinalIgnoreCase) ? new List<Candidate> { band } : original);
        }

        // The caller only takes the band's own entry: the search must go on past the original's.
        var found = await LyricsSearch.FindAsync(Query, title, list => list.Any(c => c.Id == 1));
        Check("the search goes on until the caller is served", found.Any(c => c.Id == 1));
        Check("the entry named for the arrangement survives the cut at forty", found.Count <= 40 && found[0].Id == 1);

        asked.Clear();
        await LyricsSearch.FindAsync(Query, "Insatiable", list => list.Count > 0);
        Check("and stops at once when it is", asked.Count == 1);
    }
}
