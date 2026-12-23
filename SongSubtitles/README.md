# Song Subtitles

A Dalamud plugin for FINAL FANTASY XIV that shows the words of the song the game is playing, line by line, like
subtitles. `/songsubs` opens its window.

## How it works

| Part | File | What it does |
| --- | --- | --- |
| Which song | `BgmWatcher.cs` | Reads the game's music slots (`BGMSystem.Scenes`) every frame; the first slot with a song is what you hear. |
| How far in | `BgmWatcher.cs`, `ScdInfo.cs` | The game doesn't expose the play position, so a clock follows the game's two music players (two 0x50-byte structs at `BGMSystem`+0x18): it runs while a player's sound plays and stands still while it is paused. `ScdInfo` reads the song's length and loop points from its `.scd` file, so the clock follows the loop. When the plugin is reloaded in the middle of a song, the clock is handed to the next load (`clock.json`, good for the same run of the game and the same sound). A song that was already playing when the plugin first loads has no known position: no subtitles until it starts again, or until a line is clicked in the window (which then sets that play's clock, not a lasting offset). |
| Which layer | `BgmWatcher.cs` | 18 songs are one file with a calm and a battle layer (BGM sheet `SpecialMode` 1); "Metal" in Alexander only sings on the battle layer. The player holds the layer the game chose (+0x20: 1 calm, 2 battle); the words show on the battle layer only. Falls back to "in combat" if the players can't be read after a patch. |
| Which version | `SongVersions.cs`, `Data/versions.json` | 209 songs come as several files (full song, a cut per fight phase, cutscene excerpts, other arrangements). The table says where each cut sits inside the full recording, so a phase that starts at the second verse gets the second verse's words. Other arrangements (piano, reprise) don't borrow the main song's words. |
| The song's name | `SongNames.cs` | The Orchestrion community song sheet (kept as a file, refreshed weekly, and sooner when a song without a name plays: new songs get their names a few days after a patch), with the game's orchestrion roll names as a fallback. |
| The words | `LyricsService.cs`, `LyricsSearch.cs`, `LyricsMatch.cs` | Your own `.lrc` file, else the saved answer, else a search on [LRCLIB](https://lrclib.net): by the song's name, by its name without the "(...)" part, by name plus artist (Soken, Primals, Uematsu: gets past the site's twenty-answer limit for names like "Heroes"), then free text. Only entries whose artist or album is Final Fantasy XIV's are used without asking. An arranged version ("Rise (The Primals)", "From The Heavens (Orchestral Version)") takes the entry of that same arrangement ("Band - Rise" by THE PRIMALS, the Orchestral Arrangement Album). Entries the site marks "instrumental" end the search with "no words". One rule decides (`LyricsMatch.Choose`, used by the plugin and by the audit tool alike): the best-ranked entry is used if its times can be trusted on the file playing; an entry from an arrangement album (orchestra, piano, remix, cover) on a song the game does not call arranged is only trusted when the lengths agree within eight seconds; failing that, words without times are used (window only, unless the plugin has its own line times for them). The version marked "No vocals" never gets words, whatever was saved for the song's name. A saved answer without usable timed words is asked for again after 21 days (2 days for the newest 200 songs), and at once by another file of the same name it was not looked up for. A failed lookup is tried again quietly, and meanwhile the plugin shows what it has (its own line times, or the older answer). |
| Known entries, time corrections | `SongEntries.cs`, `Data/entries.json`, `Data/shifts.json` | Numbers only. `entries.json` (made by the audit) names the LRCLIB entry the search ends up with for each song with timed words, so a song heard for the first time costs one request and has its words within half a second. `shifts.json` (made by `tools/timing`, see below) says how far an entry's times are off the game's own audio: the album is mastered with a different lead-in, so its times run a steady 1.3 to 1.9 s late on many songs; on a few the game's cut has more bars along the way and the difference grows in steps. The lines are moved onto the measured file's clock when the words are loaded. |
| Ahead of time | `Plugin.PrepareWords`, `LyricsService.Prepare`, `LyricsMatch.PlaysIn` | On entering a duty (or a zone, unless subtitles are for duties only) the plugin looks up which songs the song list says play there ("The Omega Protocol (Ultimate) Phase 5") and gets their words ready, one after the other, before the first pull: one request for a song the tables know, a search for at most four songs of the newest patch, nothing for the rest. `song.log` gets a "words ready for N songs of ..." line. |
| No singing | `SongEntries.Silent`, `Data/silent.json` | Game files measured to hold no singing (the album version is sung and has words on the site; the game plays the tune alone: Flow in cutscenes, Amusement Park). No words show for them. |
| On screen | `Windows/SubtitleOverlay.cs` | Outlined text in the game's font; click-through unless unlocked. |
| Window | `Windows/MainWindow.cs` | Now playing, per-song timing, picking an entry, settings. |

What the game does when a song is replaced (read from the 7.x program with `tools/scdtest disasm`; the numbers are
in the sheets `tools/scdtest sheets` prints):

- The old song fades out (`BGMFadeType.FadeOutTime`, 0.2 to 7.5 s), still playing. Then its player PAUSES it and
  keeps it for 80 seconds (`BGMSystemDefine` row 3).
- If the same song is asked for again while it is kept, it carries on from where it was paused. After 80 seconds
  it is dropped and would start from the beginning. This is what a wipe and re-pull does to a boss song.
- A new song starts only after `FadeInStartTime` (0 to 4 s; 2.5 s between the zone and battle scenes).

Player states: 0 idle, 1 about to carry on, 2-4 loading, 5 playing, 6-7 fading out, 8 paused and kept. The clock
counts in states 1, 5, 6, 7 while the pause flag (+0x26) is clear. If the two players don't look right (their
"keep" time at +0 must match and be sane), the clock falls back to a timer that starts when the song id changes.
So does the clock of one song that has been "playing" for ten seconds without either player ever showing it. While
the players are readable there is no timer: a song no player holds yet has not started, and one its player let go
of has ended.

The entry `entries.json` names always goes first, also over an answer saved by an older version of the search: the
corrections are for that very entry.

LRCLIB's times are for the soundtrack album. Where a measured correction exists it is applied; where the words
still run early or late, clicking a line in the window stores an offset for that song (`Configuration.SongOffsets`).
An offset belongs to the words it was set on (`SongOffsetWords`): pick another entry or add your own file, and it
starts from nothing. A pick made by hand is stored per timeline, so it holds in every phase of a fight.

What shows when (`Plugin.TryGetSubtitle`): nothing while the song's sound has not started (the old song is still
fading), nothing for a line sung before the cut that is playing begins, a line for as long as its length takes
to sing (never past the "longest a line stays up" setting), and with "show the next line" the upcoming line alone
in the four seconds before it is sung. The window says in one line why a song with words shows nothing (turned
off, music muted, only in duties, joined mid-song).

The duty and zone (`Plugin.DutyName`, `ZoneName`) are shown in the window and written to Dalamud's log with every
song, layer, start, pause and carry-on (`[SongSubtitles] Song: ...`), so the log of a run shows which version each
phase played and what each wipe did. The same lines go to `song.log` in the plugin's config folder, because
Dalamud's own log stops taking lines at 100 MB.
"Copy details" in the window copies the same plus all timing numbers.

Files the plugin keeps (in its Dalamud config folder): `songs_en.csv` (song names), `cache\<song name>.json`
(search answers), `cache\words_*.json` (words for the plugin's own line times), `Lyrics\` (your own `.lrc` files:
`<BGM id>.lrc`, timed to that very file, or `<song name>.lrc`; an `[offset:]` tag is read), `song.log`, and
`clock.json` for the moment of a reload.

Sites the plugin reads, all three only while "Look words and song names up online" is on: LRCLIB (the song's name
or an entry's number is sent), the Final Fantasy Wiki (words of a few songs), and the public Google sheet with the
song names. Nothing about the player is sent; the User-Agent is `SongSubtitles/<version> (FFXIV Dalamud plugin)`.

## Build

    dotnet build SongSubtitles.slnx

Load `SongSubtitles\bin\Debug\SongSubtitles.dll` as a dev plugin (`/xlsettings` > Experimental > Dev Plugin Locations).

## Tests without the game running

`tools/scdtest` uses the same source files as the plugin:

    dotnet run --project tools/scdtest                       every song's length and loop points, from the installed game
    dotnet run --project tools/scdtest -- "<sqpack>" 862     one song
    dotnet run --project tools/scdtest -- selftest           51 checks of the parts that need no game: reading .lrc
                                                             text, choosing an entry, the search's order, the tables
    dotnet run --project tools/scdtest -- duty songs_en.csv "The Omega Protocol (Ultimate)"
                                                             the songs the plugin gets ready on entering that duty
    dotnet run --project tools/scdtest -- match "Answers"    which LRCLIB entry the plugin would pick (no words printed)
    dotnet run --project tools/scdtest -- lengths "<sqpack>" tools/timing/lengths.tsv
                                                             every song's length and loop points as a list (25 seconds)
    dotnet run --project tools/scdtest -- audit songs_en.csv SongSubtitles/Data/versions.json <cache folder>
                 --lengths tools/timing/lengths.tsv --entries SongSubtitles/Data/entries.json --picks tools/timing/picks.json
                                                             every named song through the plugin's own search and its
                                                             own final rule: TIMED, UNTIMED, OTHER-LENGTH,
                                                             SITE-SAYS-NO-WORDS, NONE... (half an hour the first time;
                                                             the site's answers are kept in the folder). Writes the
                                                             plugin's entries table and the timing tool's song list.
    dotnet run --project tools/scdtest -- align --out SongSubtitles/Data/versions.json
                                                             decode every multi-version song and rebuild the version table
                                                             (about a minute; run again after a patch adds music)
    dotnet run --project tools/scdtest -- versions SongSubtitles/Data/versions.json songs_en.csv "Answers"
                                                             per version: which recording the words are timed to and where it starts
    dotnet run --project tools/scdtest -- special            the layered songs (BGM sheet SpecialMode) and their channels
    dotnet run --project tools/scdtest -- sheets             standby time, scene flags and fade times
    dotnet run --project tools/scdtest -- disasm <ffxiv_dx11.exe> @85AE40 900
                                                             read the game's code at an address (the music player's update);
                                                             also: "<signature>" [bytes], refs <address>, uses <offset> <from> <to>

How the version table is made (`AlignTool.cs`): songs are grouped by name; each file is decoded (NVorbis) into 50
frames a second of 12-band energies; a file is lined up against every file of the same song already placed, by
onset correlation and then spectral similarity, and the placements vote (a verse and its repeat sound alike, so one
comparison can pick the wrong one). A file that matches nothing gets its own timeline: another arrangement.

Checked 19 Dec 2026: 1,276 of 1,295 songs give a length and loop points (the rest are empty or silent files), and
every loop point lands exactly on an audio page. Version table: 557 files of 209 songs, 434 on a timeline shared
with another file. Example: the three Bahamut Prime cuts of "Answers" start 0:00, 1:04 and 2:36 into the song, and
the first line each shows falls 0.6 to 4 seconds after the cut starts.

Audit of 23 Dec 2026 (1,267 named files): 132 files of 83 songs get timed words; 17 more have a timed entry that
is not trusted on the file (another arrangement, or an arrangement album's entry of another length: Westward
Tide, From the Heavens); 51 files have words without
times on the site (about a dozen of them really sung: Ultima, Rise of the White Raven, The Final Day, Twice
Stricken, Nightbloom, Limitless Blue, Through the Maelstrom, Invincible...; the rest are junk entries for
instrumentals); the site has nothing for Heroes, Heroes Never Die, The Hand That Gives the Rose, Ominous
Prognisticks, Revenge Twofold, Primal Judgment, Seeking Purpose, Smile, Lunacy.

## Words the lyrics site has no times for

Some sung songs exist on LRCLIB only as plain words, or not at all. For those the plugin carries its own table of
line times, `SongSubtitles/Data/timings.json`: per song a source for the words (one LRCLIB entry, or the lyrics
section of a Final Fantasy Wiki page), the game file the times were made on, and per line a start time and a small
check number. The table holds no words; the plugin reads them from the source when the song first plays
(`WordsSource.cs`, `SongTimings.cs`) and keeps them in its cache folder.

The table is made by `tools/timing/timing.py`, with nobody listening:

    scdtest words tools/timing/songs.json <folder>      the words of every listed song, read by the plugin's own code
    scdtest export --out <ogg folder> <song numbers>    the songs as audio, with their loop points
    python timing.py align jobs.json <ogg folder> <work folder> out.json     (TIMING_METHOD=whisper, then ctcstar)
    python timing.py table songs.json <ogg folder> SongSubtitles/Data/timings.json out_whisper.json out_ctcstar.json

    scdtest words check SongSubtitles/Data/timings.json <folder>     the finished table, read as the plugin reads it

It separates the singing from the instruments (Demucs) and lines the words up with it twice, by two methods that
work differently (Whisper through stable-ts; a letter-by-letter path through a speech model, MMS_FA). Neither can
be trusted alone: each is badly wrong on some songs without knowing it. So a line gets a time only when the two
put it within two seconds of each other, and a song is kept only when that holds for at least half of its lines.
Lines the two disagree on are left out (the subtitle just shows a gap there): measured on songs whose times are
known (`timing.py gate`), agreed lines were within two seconds 99% of the time, the others about one time in
three, however they were filled in. Dense choir singing is where both fail, and such songs are left out rather
than shown wrong. So is a song whose cut in the game leaves out part of the written words: the two methods must
put every line somewhere and then disagree.

The same two methods check the words the site does have times for (`timing.py calib`): each line's place in the
game's own audio is compared with the album's time for it. Where the differences sit tightly around one number,
from the first half of the song to the second, that number is the song's correction (`Data/shifts.json`). Where
two methods agree line by line on a few level stretches that start small and move one way only, the correction is
those steps ("Answers": 0.1 s, then 0.9 s from 0:56, 3.4 s from 1:47, 5.5 s from 2:57). Anything else gives no
correction and the site's times are used as they are. A difference of more than three seconds is only believed when
a second method puts at least a quarter of the lines there too: a line-up that slipped by a whole verse is just as
tight. Results can be turned into tables at any time while the run goes on (`calib` needs no speech model); the
tables in use hold 40 corrections for 35 songs, from the first 73 entries measured. A wrong line-up cannot fake a tight cluster against times
it was never shown. First results, 17 songs measured: 8 with one number (Locus 0.0, Metal - Brute Justice Mode
0.1, eScape 1.6, Dragonsong 1.6, Oblivion 1.3, Equilibrium 1.6, Thunder Rolls 1.3, Close in the Distance 1.9),
Answers in steps, 8 without (Rise (The Primals), Under the Weight, Heavensward, Wayward Daughter, Storm of Blood,
Endcaller, Triumph, From The Heavens (Orchestral Version)).

    python jobs.py list picks.json <words list>          the songs with site-timed words, for "scdtest words"
    python jobs.py jobs picks.json <words folder> . SongSubtitles/Data/versions.json
                                                         their jobs: each measured on the file the album was cut from
    python run_all.py <folder with the model cache>      everything, quietly, in the background; stop it any time
    python timing.py calib timed_jobs.json timed_truth.json shifts.json out_ctcstar.json out_whisper.json

Songs named in `first.json` (song keys) are done before all others: the ones heard most.

Three more things the runner does (`run_all.py <folder> wait again extra second voices tables`; "wait" queues it
behind a run in progress):

- `again`: site-timed songs the two methods gave no correction for get a third, "hear" (Whisper writes down what
  it hears by itself; the text is laid beside that). A line then counts where any two of the three agree.
- `extra`, `second`: a fight's cut often holds one verse of a song whose text has them all, and forcing every
  line into it makes the methods disagree. So the file is listened to first; the stretch of lines heard
  (`heard_span`) is what the two methods then line up, and half of *those* lines must be confirmed. `extra` does
  this for the songs the audit calls OTHER-LENGTH (the site's entry is another cut or arrangement: its times are
  not used, its words may still be right; `jobs.py extra-list`, `jobs.py extra`), `second` for songs without
  times that were not kept the first time.
- `voices`: where both methods find nothing to line up and the separated singing is silent (under 3 % of the
  seconds), the file has no singing; every other file of that song is then separated and measured too. The
  result, `runs/silent_new.json`, becomes `Data/silent.json`.

`run_all.py` is the way to run it beside a game: one worker, processor only, idle priority, six efficiency cores.
Every step (one song by one method) is a worker of its own that loads the one model it needs, saves and ends, so
about 2 GB is in use while a step runs and nothing between steps. A step starts only when 8.5 GB of the PC's
memory are free, and only if it fits under a total of 6 GB for everything Claude runs on the PC (the app, all
chats, their tools; `LIMIT_GB`); a watchdog ends the worker at once if that total is reached anyway. While a step
runs, the run holds the lock other heavy jobs on this PC take (`C:\gt5work\ram.lock`), and it waits its turn
between steps. A step that fails twice is left out. The run carries on where it was when started again. Its log
is `tools/timing/runs/run_all.log`; what it makes (`runs/shifts_new.json`, `runs/timings_new.json`) is looked at
before it is copied into `SongSubtitles/Data`.

The models fit in that because they are loaded lean (`timing.py`, `lean_loading`): no random fill before the
weights are read, no second copy while loading, and Whisper's weights stay 16-bit as its file has them (each
layer widens its own while it works, so the results are the same to the last digit). Only for "hear" the
decoder's layers are 8-bit, a slightly different model. The first thing a run does is check itself: a song
measured before must come out the same by both lining-up methods (`runs/lean_check.json`).

It needs Python 3.11 with torch, torchaudio, stable-ts, demucs and soundfile. On the processor a song takes four
to ten minutes (separating the singing is most of it; that part is kept in `work/timing`, which is not in the
repository, like the exported audio and the words).

## Credits

- Song list: the Orchestrion plugin's community sheet.
- `.scd` layout and the table for scrambled files: the vgmstream project (`sqex_scd.c`).
- Where the music players are: found from the function the Orchestrion plugin hooks.
- Lyrics: LRCLIB.
