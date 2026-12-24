using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WipeTally;

/// <summary>Someone who was in the party at a wipe.</summary>
public sealed class Person
{
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Job { get; set; } = "";

    /// <summary>What a tally is kept under: the name and home world, so two people with one name stay apart.</summary>
    [JsonIgnore]
    public string Key => World.Length > 0 ? Name + "@" + World : Name;
}

/// <summary>A status effect someone had: its name, the seconds left on it (0: no timer) and its stacks (0: none).</summary>
public sealed class StatusNote
{
    public uint Id { get; set; }
    public string Name { get; set; } = "";
    public int Seconds { get; set; }
    public int Stacks { get; set; }

    public override string ToString() =>
        Name + (Stacks > 1 ? $" x{Stacks}" : "") + (Seconds > 0 ? $" {Seconds}s" : "");
}

/// <summary>One death in a pull: what hit, how much HP was left, and the effects that were on at that moment.</summary>
public sealed class DeathNote
{
    /// <summary>The <see cref="Person.Key"/> of who died.</summary>
    public string Who { get; set; } = "";

    /// <summary>Seconds into the pull.</summary>
    public int AtSeconds { get; set; }

    /// <summary>HP the last moment they were alive, their maximum, and their shield as a share of the maximum.</summary>
    public uint Hp { get; set; }
    public uint MaxHp { get; set; }
    public int ShieldPercent { get; set; }

    /// <summary>The hit that killed: its name, who used it and its damage. Empty when no hit was seen.</summary>
    public string KilledBy { get; set; } = "";
    public string Source { get; set; } = "";
    public uint Damage { get; set; }

    /// <summary>Other hits taken in the seconds before, oldest first ("Name 12,345").</summary>
    public List<string> AlsoHitBy { get; set; } = new();

    public List<StatusNote> Debuffs { get; set; } = new();
    public List<StatusNote> Mitigation { get; set; } = new();
    public List<StatusNote> Other { get; set; } = new();

    /// <summary>Damage-lowering effects on the enemy that hit (Reprisal, Addle, Feint...).</summary>
    public List<string> OnEnemy { get; set; } = new();
}

/// <summary>One wipe: when, where, who was there and who you picked.</summary>
public sealed class WipeRecord
{
    public long Id { get; set; }
    public DateTime Time { get; set; }
    public string Duty { get; set; } = "";
    public uint Territory { get; set; }

    /// <summary>How long the pull lasted, in seconds (0 when not known).</summary>
    public int PullSeconds { get; set; }

    public List<Person> Party { get; set; } = new();

    /// <summary>The <see cref="Person.Key"/> of everyone picked. Empty: nobody.</summary>
    public List<string> Blamed { get; set; } = new();

    public string Note { get; set; } = "";

    /// <summary>Every death of the pull, in order.</summary>
    public List<DeathNote> Deaths { get; set; } = new();

    /// <summary>What the plugin made of it: the likely cause, and who.</summary>
    public Verdict? Guess { get; set; }

    /// <summary>Who said in party chat that it was them, and who only said sorry (<see cref="Person.Key"/>). Not what they wrote.</summary>
    public List<string> OwnedUp { get; set; } = new();
    public List<string> SaidSorry { get; set; } = new();

    /// <summary>You have picked or said "Nobody": nothing is ticked for you after that.</summary>
    [JsonIgnore] public bool Answered { get; set; }

    /// <summary>Added with the button or the command, not seen by the plugin.</summary>
    public bool ByHand { get; set; }

    /// <summary>
    /// A mistake marked in a pull that was not a wipe (someone died, the fight went on). The people picked are
    /// counted; the wipe count is not.
    /// </summary>
    public bool NoWipe { get; set; }
}

public enum TallyScope
{
    Session = 0,
    ThisDuty = 1,
    AllTime = 2,
}

public sealed record TallyRow(string Key, string Name, string World, string Job, int Count);

/// <summary>The counts for one view.</summary>
public sealed class Tally
{
    public int Wipes { get; init; }

    /// <summary>Pulls that were no wipe, but where someone was picked.</summary>
    public int Mistakes { get; init; }

    /// <summary>Wipes with nobody picked.</summary>
    public int Nobody { get; init; }

    /// <summary>Most picked first.</summary>
    public List<TallyRow> Rows { get; init; } = new();
}

/// <summary>Every wipe you logged, and the counting. Plain data: knows nothing about the game.</summary>
public sealed class TallyBook
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public List<WipeRecord> Records { get; set; } = new();

    /// <summary>Wipes from this moment on belong to the running session.</summary>
    public DateTime SessionStart { get; set; }

    /// <summary>Goes up with every change, so the windows know when to count again.</summary>
    [JsonIgnore]
    public int Revision { get; private set; }

    public void Touch() => Revision++;

    /// <summary>
    /// True when the last wipe is so long ago that the next one starts a new session (a new raid night).
    /// </summary>
    public bool SessionOver(DateTime now, double gapHours) =>
        Records.Count == 0 || (now - Records[^1].Time).TotalHours > gapHours;

    public void StartSession(DateTime now)
    {
        SessionStart = now;
        Touch();
    }

    public WipeRecord Add(DateTime now, string duty, uint territory, int pullSeconds, List<Person> party, bool byHand, double gapHours)
    {
        var record = new WipeRecord
        {
            Duty = duty,
            Territory = territory,
            PullSeconds = pullSeconds,
            Party = party,
            ByHand = byHand,
        };
        Adopt(record, now, gapHours);
        return record;
    }

    /// <summary>Put a record that was made outside the book into it. A record in the book has an Id above 0.</summary>
    public void Adopt(WipeRecord record, DateTime now, double gapHours)
    {
        if (record.Id > 0)
            return;
        if (SessionOver(now, gapHours))
            SessionStart = now;

        record.Id = Records.Count == 0 ? 1 : Records.Max(r => r.Id) + 1;
        record.Time = now;
        Records.Add(record);
        Touch();
    }

    public void Remove(WipeRecord record)
    {
        if (!Records.Remove(record))
            return;
        record.Id = 0;
        Touch();
    }

    public void Clear()
    {
        Records.Clear();
        Touch();
    }

    public IEnumerable<WipeRecord> InScope(TallyScope scope, DateTime now, uint territory, double gapHours) => scope switch
    {
        TallyScope.Session => SessionOver(now, gapHours) ? [] : Records.Where(r => r.Time >= SessionStart),
        TallyScope.ThisDuty => Records.Where(r => r.Territory == territory),
        _ => Records,
    };

    public Tally Count(TallyScope scope, DateTime now, uint territory, double gapHours)
    {
        var counts = new Dictionary<string, int>();
        var latest = new Dictionary<string, Person>();
        int wipes = 0, nobody = 0, mistakes = 0;

        foreach (var record in InScope(scope, now, territory, gapHours))
        {
            if (record.NoWipe)
            {
                if (record.Blamed.Count == 0)
                    continue;
                mistakes++;
            }
            else
            {
                wipes++;
                if (record.Blamed.Count == 0)
                    nobody++;
            }

            foreach (var key in record.Blamed.Distinct())
            {
                counts[key] = counts.GetValueOrDefault(key) + 1;
                var person = record.Party.FirstOrDefault(p => p.Key == key);
                if (person != null)
                    latest[key] = person;
            }
        }

        var rows = counts
            .Select(pair =>
            {
                latest.TryGetValue(pair.Key, out var person);
                var name = person?.Name ?? pair.Key.Split('@')[0];
                return new TallyRow(pair.Key, name, person?.World ?? "", person?.Job ?? "", pair.Value);
            })
            .OrderByDescending(r => r.Count)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new Tally { Wipes = wipes, Nobody = nobody, Mistakes = mistakes, Rows = rows };
    }

    /// <summary>The counts as plain text, to paste somewhere.</summary>
    public static string AsText(string title, Tally tally)
    {
        var lines = new List<string>
        {
            $"{title}: {Plural(tally.Wipes, "wipe")}" + (tally.Mistakes > 0 ? $", {Plural(tally.Mistakes, "mistake")} without a wipe" : ""),
        };
        lines.AddRange(tally.Rows.Select(r => $"{r.Count}  {r.Name}"));
        if (tally.Nobody > 0)
            lines.Add($"{tally.Nobody}  nobody picked");
        return string.Join(Environment.NewLine, lines);
    }

    public static string Plural(int count, string word) => count == 1 ? $"1 {word}" : $"{count} {word}s";

    /// <summary>
    /// Names short enough for the small counter: the first name, plus the first letter of the last name where two
    /// people on the list share a first name.
    /// </summary>
    public static List<string> ShortNames(IReadOnlyList<TallyRow> rows)
    {
        var first = rows.Select(r => r.Name.Split(' ')[0]).ToList();
        var result = new List<string>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var shared = first.Where((f, j) => j != i && string.Equals(f, first[i], StringComparison.OrdinalIgnoreCase)).Any();
            var parts = rows[i].Name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            result.Add(shared && parts.Length > 1 ? $"{parts[0]} {parts[^1][0]}." : first[i]);
        }

        return result;
    }

    public static string PullLength(int seconds) => seconds <= 0 ? "" : $"{seconds / 60}:{seconds % 60:00}";

    public static TallyBook Load(string path)
    {
        if (!File.Exists(path))
            return new TallyBook();
        try
        {
            return JsonSerializer.Deserialize<TallyBook>(File.ReadAllText(path), JsonOptions) ?? new TallyBook();
        }
        catch (Exception)
        {
            // Keep the file that could not be read instead of writing over it.
            try
            {
                File.Move(path, path + $".unreadable-{DateTime.Now:yyyyMMdd-HHmmss}");
            }
            catch (Exception)
            {
                // Nothing more to do; a fresh book is still better than no plugin.
            }

            return new TallyBook();
        }
    }

    public void Save(string path)
    {
        var temp = path + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temp, path, true);
    }
}
