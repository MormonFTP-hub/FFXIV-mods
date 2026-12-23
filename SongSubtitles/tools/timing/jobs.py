"""
Makes the timing tool's job lists for songs the lyrics site has timed words for.

Those words are timed to the soundtrack album. The game's file is often the same recording with a different
lead-in (the words then run a steady second or two off), and sometimes another cut altogether (the words then
drift or jump). The timing tool measures which it is, song by song; this script only prepares its lists.
Never prints words: names and numbers only.

    python jobs.py list <picks.json> <out words_list.json>
        picks.json comes from "scdtest audit ... --picks". Writes the list for "scdtest words".
    python jobs.py jobs <picks.json> <words folder> <out folder> [<versions.json>]
        After "scdtest words <words_list.json> <words folder>". Writes timed_jobs.json, timed_truth.json and
        timed_songs.json into the out folder and prints the song numbers whose audio is needed.
        With the plugin's versions.json, a song that comes as several files is measured on the file whose length
        fits the album track best (the one the plugin takes the album's times to be made on), not on the longest.
    python jobs.py extra-list <picks.json> <out words_list.json>
    python jobs.py extra <picks.json> <words folder> <out folder>
        The same two steps for the songs the audit calls OTHER-LENGTH: the site's entry is for another cut or
        arrangement, so its times are not used, but its words may be what the game's file sings. They get line
        times of the plugin's own, made on the game's file (extra_jobs.json, extra_songs.json).
"""
import json
import os
import sys
from collections import Counter, defaultdict


def timed_groups(picks_path):
    """timeline -> {lrclib id -> rows}, for songs that get timed words from the site."""
    rows = [r for r in json.load(open(picks_path, encoding="utf-8")) if r["status"] == "TIMED" and r["timed"] and r["lrclib"]]
    groups = defaultdict(lambda: defaultdict(list))
    for r in rows:
        groups[r["timeline"]][r["lrclib"]].append(r)
    return groups


def keys_for(groups):
    """(key, timeline, lrclib id, rows) per job; the entry most files of a timeline use gets the plain key."""
    for timeline, by_entry in sorted(groups.items()):
        ranked = sorted(by_entry.items(), key=lambda kv: (-len(kv[1]), kv[0]))
        for n, (entry, rows) in enumerate(ranked):
            yield (str(timeline) if n == 0 else f"{timeline}-{entry}"), timeline, entry, rows


def album_error(length, loop_start, loop_end, album):
    """SongVersion.AlbumError of the plugin: how far an album track of that length is from this file."""
    once = abs(album - length)
    if loop_end <= loop_start:
        return once
    twice = (loop_end + (loop_end - loop_start)) - album
    return min(once, 0 if -3 <= twice <= 20 else min(abs(twice + 3), abs(twice - 20)))


def reference(versions, timeline, album):
    """SongVersions.Reference of the plugin: the file of a timeline the album track was made from."""
    siblings = [(int(k), v) for k, v in versions.items() if v["anchor"] == timeline]
    if not siblings or album <= 0:
        return timeline
    return min(siblings, key=lambda kv: (album_error(kv[1]["length"], kv[1]["loopStart"], kv[1]["loopEnd"], album), kv[1]["offset"], kv[0]))[0]


def cmd_list(args):
    groups = timed_groups(args[0])
    out = [{"key": key, "source": f"lrclib-timed:{entry}"} for key, _, entry, _ in keys_for(groups)]
    json.dump(out, open(args[1], "w", encoding="utf-8"), indent=1)
    print(f"{len(out)} entries for {len(groups)} songs")


def cmd_jobs(args):
    groups = timed_groups(args[0])
    words, out = args[1], args[2]
    versions = json.load(open(args[3], encoding="utf-8")) if len(args) > 3 else {}
    os.makedirs(out, exist_ok=True)
    jobs, truth, songs = [], {}, []
    need = set()
    skipped = Counter()
    for key, timeline, entry, rows in keys_for(groups):
        lines_path = os.path.join(words, key + ".txt")
        times_path = os.path.join(words, key + ".times.json")
        if not os.path.exists(lines_path) or not os.path.exists(times_path):
            skipped["not read"] += 1
            continue
        lines = [l for l in open(lines_path, encoding="utf-8").read().split("\n") if l.strip()]
        timed = json.load(open(times_path, encoding="utf-8"))
        if len(lines) < 4 or len(lines) != len(timed["times"]):
            skipped["too few lines" if len(lines) < 4 else "lines and times differ"] += 1
            continue
        letters = sum(ch.isalpha() for l in lines for ch in l)
        latin = sum(("a" <= ch.lower() <= "z") for l in lines for ch in l)
        seconds = timed["seconds"] or rows[0]["seconds"]
        file = reference(versions, timeline, seconds)
        job = {
            "key": key, "ogg": file, "lines": os.path.abspath(lines_path),
            "language": "en" if letters == 0 or latin / letters >= 0.6 else "ja",
            "lrclib": entry, "album": seconds, "timeline": timeline,
        }
        # Play the file as the album does: through its loop again, for as long as the album track runs.
        if seconds > 0:
            job["unroll"] = seconds
        else:
            job["passes"] = 2
        jobs.append(job)
        # The album's time for each line, and the album's length (a time past it is a mistake in the entry).
        truth[key] = [[t, seconds if seconds > 0 else 1e9] for t in timed["times"]]
        songs.append({"key": key, "source": f"lrclib-timed:{entry}", "ids": sorted({r["id"] for r in rows}),
                      "title": rows[0]["title"], "status": "TIMED", "timeline": timeline})
        need.add(file)
    json.dump(jobs, open(os.path.join(out, "timed_jobs.json"), "w", encoding="utf-8"), indent=1)
    json.dump(truth, open(os.path.join(out, "timed_truth.json"), "w", encoding="utf-8"))
    json.dump(songs, open(os.path.join(out, "timed_songs.json"), "w", encoding="utf-8"), indent=1)
    print(f"{len(jobs)} jobs; skipped: {dict(skipped) or 'none'}")
    print("audio needed: " + " ".join(str(n) for n in sorted(need)))


def other_length(picks_path):
    """timeline -> (lrclib id, rows) for the OTHER-LENGTH songs; the entry most of a timeline's files were given."""
    rows = [r for r in json.load(open(picks_path, encoding="utf-8")) if r["status"] == "OTHER-LENGTH" and r["lrclib"]]
    groups = defaultdict(list)
    for r in rows:
        groups[r["timeline"]].append(r)
    for timeline, group in sorted(groups.items()):
        entry = Counter(r["lrclib"] for r in group).most_common(1)[0][0]
        yield timeline, entry, group


def cmd_extra_list(args):
    out = [{"key": str(timeline), "source": f"lrclib:{entry}"} for timeline, entry, _ in other_length(args[0])]
    json.dump(out, open(args[1], "w", encoding="utf-8"), indent=1)
    print(f"{len(out)} songs")


def cmd_extra(args):
    words, out = args[1], args[2]
    jobs, songs = [], []
    for timeline, entry, rows in other_length(args[0]):
        lines_path = os.path.join(words, f"{timeline}.txt")
        lines = [l for l in open(lines_path, encoding="utf-8").read().split("\n") if l.strip()] if os.path.exists(lines_path) else []
        if len(lines) < 4:
            print(f"{timeline}\tskipped: {len(lines)} lines")
            continue
        letters = sum(ch.isalpha() for l in lines for ch in l)
        latin = sum(("a" <= ch.lower() <= "z") for l in lines for ch in l)
        # The file as it is, once through: a cut holds what it holds.
        jobs.append({"key": str(timeline), "ogg": timeline, "lines": os.path.abspath(lines_path),
                     "language": "en" if letters == 0 or latin / letters >= 0.6 else "ja"})
        songs.append({"key": str(timeline), "source": f"lrclib:{entry}", "ids": sorted({r["id"] for r in rows}),
                      "title": rows[0]["title"], "status": "OTHER-LENGTH"})
    json.dump(jobs, open(os.path.join(out, "extra_jobs.json"), "w", encoding="utf-8"), indent=1)
    json.dump(songs, open(os.path.join(out, "extra_songs.json"), "w", encoding="utf-8"), indent=1)
    print(f"{len(jobs)} jobs")
    print("audio needed: " + " ".join(str(j["ogg"]) for j in jobs))


if __name__ == "__main__":
    mode = sys.argv[1] if len(sys.argv) > 1 else ""
    {"list": cmd_list, "jobs": cmd_jobs, "extra-list": cmd_extra_list, "extra": cmd_extra}.get(mode, lambda a: print(__doc__))(sys.argv[2:])
