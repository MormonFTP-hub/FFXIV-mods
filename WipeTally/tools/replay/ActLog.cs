using System.Globalization;
using WipeTally;

/// <summary>One pull out of a combat log, and who owned up to it in party chat.</summary>
public sealed class ReplayedPull
{
    public PullLog Log = new();
    public DateTime Start;
    public DateTime End;
    public bool Wiped;
    public bool Cleared;
    public string Zone = "";

    /// <summary>Keys of the people who said it was them.</summary>
    public HashSet<string> OwnedUp = new();
    public List<string> Said = new();
}

/// <summary>
/// Reads an ACT network log (https://github.com/OverlayPlugin/cactbot/blob/main/docs/LogGuide.md) into pulls, noting the
/// same things the plugin notes in the game.
/// </summary>
public sealed class ActLog(GameSheets sheets)
{
    private sealed class Actor
    {
        public uint Id;
        public string Name = "";
        public string World = "";
        public uint Job;
        public int Level;
        public uint Owner;
        public uint Hp, MaxHp;
        public int Shield;
        public double X, Y, Z, Facing;
        public DateTime Moved, Acted, LowSince = DateTime.MaxValue;
        public bool Dead;
        public bool Here;
        public uint LastHitBy;
        public DateTime LastHitAt;
        public uint Tether;
        public readonly Dictionary<(uint Id, uint By), (DateTime Until, int Stacks)> Effects = new();
        public (uint Action, double Seconds, uint Target) Cast;
        public string Key => World.Length > 0 ? Name + "@" + World : Name;
    }

    private readonly Dictionary<uint, Actor> actors = new();
    private readonly List<uint> party = new();
    private bool listed;
    private uint territory;
    private string zone = "";
    private ReplayedPull? pull;
    private ReplayedPull? last;
    private readonly Dictionary<string, EnemyAction> openActions = new();
    private DateTime now;
    public List<ReplayedPull> Pulls { get; } = new();

    // What people write when it was them. Checked by hand against the log it was made from.
    private static readonly System.Text.RegularExpressions.Regex Mine = new(
        @"\b(mb|my b|my bad|mybad|my fault|that was me|was me|on me|oops|whoops|super sorry|sorry my bad|i messed|i skipped|i got too close|i thought the|i forgot|leave me my bad)\b|^\s*(sorry|sry|srry)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static readonly System.Text.RegularExpressions.Regex NotMine = new(
        @"\b(g2g|a sec|ready|food|brb|back|disc|emergency|late|memes|diff chat|switch|dont think|don't think|not sure why|have to|random|to ask|tyfp|tomorrow)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public void Read(string path)
    {
        // The game's log of today is still being written.
        Stream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            file = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(file);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length < 40)
                continue;
            var f = line.Split('|');
            if (!int.TryParse(f[0], out var type) || !DateTime.TryParse(f[1].AsSpan(0, Math.Min(27, f[1].Length)), CultureInfo.InvariantCulture, out var time))
                continue;
            now = time;
            try
            {
                Line(type, f);
            }
            catch (Exception e) when (e is IndexOutOfRangeException or FormatException or OverflowException or ArgumentException)
            {
                // A cut-off line.
            }
        }

        Finish(false, false);
    }

    private static uint Hex(string s) => s.Length == 0 ? 0 : uint.Parse(s, NumberStyles.HexNumber);
    private static uint Dec(string s) => uint.TryParse(s, out var v) ? v : 0;
    private static double Num(string s) => double.TryParse(s, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private Actor Get(uint id, string name = "")
    {
        if (!actors.TryGetValue(id, out var a))
            actors[id] = a = new Actor { Id = id, Moved = now, Acted = now };
        if (name.Length > 0)
            a.Name = name;
        return a;
    }

    private static bool Player(uint id) => id >> 28 == 1;
    private bool InParty(uint id) => party.Contains(id);
    private double At => pull == null ? 0 : (now - pull.Start).TotalSeconds;

    private void Line(int type, string[] f)
    {
        switch (type)
        {
            case 1:
                Finish(false, false);
                territory = Hex(f[2]);
                zone = f[3];
                foreach (var id in actors.Keys.Where(k => !Player(k)).ToList())
                    actors.Remove(id);
                foreach (var a in actors.Values)
                    a.Here = false;
                break;
            case 4 when Player(Hex(f[2])):
                Get(Hex(f[2])).Here = false;
                break;
            case 3:
            {
                var a = Get(Hex(f[2]), f[3]);
                a.Job = Hex(f[4]);
                a.Level = (int)Hex(f[5]);
                a.Owner = Hex(f[6]);
                a.World = f[8];
                a.Here = true;
                a.Hp = Dec(f[11]);
                a.MaxHp = Dec(f[12]);
                a.Dead = false;
                break;
            }
            case 11:
                listed = true;
                party.Clear();
                party.AddRange(f.Skip(3).Take((int)Dec(f[2])).Where(s => s.Length == 8).Select(Hex).Where(Player));
                break;
            case 0:
                Chat(f);
                break;
            case 20:
            {
                var a = Get(Hex(f[2]), f[3]);
                a.Cast = (Hex(f[4]), Num(f[8]), Hex(f[6]));
                a.Acted = now;
                break;
            }
            case 21 or 22:
                Ability(f);
                break;
            case 24:
                // Damage over time: who it came from is written there too.
                if (f[4] == "DoT" && Get(Hex(f[2]), f[3]) is { } ticked && ticked.Id >> 28 == 4 && f.Length > 17 && Hex(f[17]) is var fromId && InParty(fromId))
                    (ticked.LastHitBy, ticked.LastHitAt) = (fromId, now);
                Place(Get(Hex(f[2])), f, 13);
                break;
            case 27:
                if (pull != null && InParty(Hex(f[2])))
                    pull.Log.Markers.Add(new MarkerSeen(At, Get(Hex(f[2])).Key, Hex(f[6])));
                break;
            case 25:
                Died(Get(Hex(f[2]), f[3]), Hex(f[4]));
                break;
            case 26:
            {
                var a = Get(Hex(f[7]), f[8]);
                var seconds = Num(f[4]);
                var (id, by, stacks) = (Hex(f[2]), Hex(f[5]), (int)Hex(f[9]));
                a.Effects[(id, by)] = (seconds > 0 && seconds < 9000 ? now.AddSeconds(seconds) : DateTime.MaxValue, stacks);
                if (pull != null && InParty(a.Id) && !InParty(by) && sheets.Effect(id, out var info) && info.Kind == StatusKind.Debuff)
                    pull.Log.Effects.Add(new EffectGained(At, a.Key, id, info.Name, seconds, stacks));
                break;
            }
            case 30:
                if (Get(Hex(f[7]), f[8]) is { } lost && lost.Effects.Remove((Hex(f[2]), Hex(f[5]))) && pull != null && InParty(lost.Id) && !InParty(Hex(f[5]))
                    && sheets.Effect(Hex(f[2]), out var gone) && gone.Kind == StatusKind.Debuff)
                    pull.Log.Lost.Add(new EffectLost(At, lost.Key, Hex(f[2])));
                break;
            case 33:
                if (f[3].Equals("40000005", StringComparison.OrdinalIgnoreCase))
                    Finish(true, false);
                else if (f[3].Equals("40000010", StringComparison.OrdinalIgnoreCase) && pull != null && party.All(p => !actors.TryGetValue(p, out var a) || a.Dead))
                    Finish(true, false);  // Older game versions.
                else if (f[3].Equals("40000003", StringComparison.OrdinalIgnoreCase))
                    Finish(false, true);
                break;
            case 35:
            {
                var (from, to) = (Hex(f[2]), Hex(f[4]));
                if (!Player(from))
                    Get(from).Tether = to;
                if (!Player(to))
                    Get(to).Tether = from;
                if (pull != null && InParty(from))
                    pull.Log.Tethers.Add(new TetherSeen(At, Get(from).Key, Player(to) ? 0 : to, InParty(to) ? Get(to).Key : ""));
                else if (pull != null && InParty(to))
                    pull.Log.Tethers.Add(new TetherSeen(At, Get(to).Key, from, ""));
                break;
            }
            case 37:
                Health(Get(Hex(f[2]), f[3]), f[5], f[6], f[9]);
                Place(Get(Hex(f[2])), f, 11);
                break;
            case 38:
                Health(Get(Hex(f[2]), f[3]), f[5], f[6], f[9]);
                Place(Get(Hex(f[2])), f, 11);
                break;
            case 39:
                Health(Get(Hex(f[2]), f[3]), f[4], f[5], "");
                Place(Get(Hex(f[2])), f, 10);
                break;
            case 271:
                Place(Get(Hex(f[2])), f, 6);
                break;
            case 261:
            {
                var a = Get(Hex(f[3]));
                var (x, y, z) = (a.X, a.Y, a.Z);
                for (var i = 4; i + 1 < f.Length; i += 2)
                {
                    if (f[i] == "PosX") x = Num(f[i + 1]);
                    else if (f[i] == "PosY") y = Num(f[i + 1]);
                    else if (f[i] == "PosZ") z = Num(f[i + 1]);
                    else if (f[i] == "OwnerID") a.Owner = Hex(f[i + 1]);
                }

                Move(a, x, y, z);
                break;
            }
        }
    }

    private void Place(Actor a, string[] f, int at)
    {
        if (f.Length > at + 2 && f[at].Length > 0)
            Move(a, Num(f[at]), Num(f[at + 1]), Num(f[at + 2]));
    }

    private void Move(Actor a, double x, double y, double z)
    {
        if (Math.Abs(a.X - x) + Math.Abs(a.Y - y) > 0.3)
            a.Moved = now;
        (a.X, a.Y, a.Z) = (x, y, z);
        if (pull != null && !a.Dead && InParty(a.Id))
        {
            if (!pull.Log.Tracks.TryGetValue(a.Key, out var track))
                pull.Log.Tracks[a.Key] = track = new Track();
            track.Add(At, x, y);
        }
    }

    private void Health(Actor a, string hpText, string maxText, string shield)
    {
        if (hpText.Length == 0)
            return;
        var hp = Dec(hpText);
        if (Dec(maxText) is > 0 and var max)
            a.MaxHp = max;
        if (shield.Length > 0)
            a.Shield = (int)Dec(shield);
        if (hp == 0)
        {
            Died(a, 0);
            return;
        }

        a.Hp = hp;
        if (a.Dead)
        {
            a.Dead = false;
            if (pull != null && InParty(a.Id))
                pull.Log.Raises.Add((At, a.Key));
        }

        if (hp >= a.MaxHp * 0.7)
            a.LowSince = DateTime.MaxValue;
        else if (a.LowSince == DateTime.MaxValue)
            a.LowSince = now;
    }

    private void Died(Actor a, uint by)
    {
        if (a.Dead)
            return;
        a.Dead = true;
        if (pull == null)
            return;
        if (!Player(a.Id))
        {
            if (a.LastHitBy != 0 && a.Owner == 0)
                pull.Log.Downs.Add(new EnemyDown(At, a.Id, a.Name, Get(a.LastHitBy).Key) { SinceHit = (now - a.LastHitAt).TotalSeconds });
            return;
        }

        if (!InParty(a.Id))
            return;
        var others = party.Where(p => p != a.Id && actors.TryGetValue(p, out var o) && !o.Dead).Select(p => actors[p].Z).OrderBy(z => z).ToList();
        pull.Log.Deaths.Add(new DeathSeen
        {
            At = At, Who = a.Key, Hp = a.Hp, MaxHp = a.MaxHp, ShieldPercent = a.Shield, Debuffs = On(a, StatusKind.Debuff),
            Fell = others.Count > 0 ? others[others.Count / 2] - a.Z : 0,
            StoodStill = (now - a.Moved).TotalSeconds, DidNothing = (now - a.Acted).TotalSeconds,
            LowFor = a.LowSince == DateTime.MaxValue ? 0 : (now - a.LowSince).TotalSeconds,
        });
    }

    private List<EffectSeen> On(Actor a, StatusKind kind)
    {
        var list = new List<EffectSeen>();
        foreach (var ((id, by), (until, stacks)) in a.Effects)
        {
            if (until < now.AddSeconds(-1) || !sheets.Effect(id, out var info) || info.Kind != kind)
                continue;
            list.Add(new EffectSeen(id, info.Name, InParty(by) ? Get(by).Key : "",
                until == DateTime.MaxValue ? 0 : Math.Max(0.1, (until - now).TotalSeconds), stacks is > 0 and < 100 ? stacks : 0, info.Cleansable));
        }

        return list;
    }

    private void Ability(string[] f)
    {
        var (sourceId, targetId, action) = (Hex(f[2]), Hex(f[6]), Hex(f[4]));
        var source = Get(sourceId, f[3]);
        source.Acted = now;
        if (f[40].Length > 0)
        {
            Move(source, Num(f[40]), Num(f[41]), Num(f[42]));
            source.Facing = Num(f[43]);
        }

        if (f[30].Length > 0 && targetId != 0)
            Move(Get(targetId, f[7]), Num(f[30]), Num(f[31]), Num(f[32]));
        var ownerId = InParty(source.Owner) ? source.Owner : sourceId;
        var hostile = targetId >> 28 == 4 && Get(targetId).Owner == 0;
        long damage = -1;
        for (var i = 8; i + 1 < 24; i += 2)
        {
            var flags = Hex(f[i]);
            if ((flags & 0xFF) is not (3 or 5 or 6))
                continue;
            var v = Hex(f[i + 1]);
            damage = Math.Max(0, damage) + ((v & 0x4000) != 0 ? ((v & 0xFF) << 16) | (v >> 16) : v >> 16);
        }

        // Before the first hit of an older log nobody is known to be in the party yet.
        if (!listed && pull == null && territory != 0 && damage >= 0 && ((Player(ownerId) && hostile) || (sourceId >> 28 == 4 && source.Owner == 0 && Player(targetId))))
            Begin(Player(ownerId) ? ownerId : 0);
        if (InParty(ownerId))
        {
            if (pull != null && InParty(targetId) && Jobs.RoleOf(sheets.Job(Get(ownerId).Job)) == Role.Healer)
            {
                long healed = 0;
                for (var i = 8; i + 1 < 24; i += 2)
                    if ((Hex(f[i]) & 0xFF) == 4 && Hex(f[i + 1]) is var h)
                        healed += (h & 0x4000) != 0 ? ((h & 0xFF) << 16) | (h >> 16) : h >> 16;
                if (healed > 0)
                    pull.Log.Heals.Add(new HealSeen(Math.Round(At, 1), Get(ownerId).Key, Get(targetId, f[7]).Key, healed));
            }

            if (hostile && damage >= 0)
            {
                (Get(targetId, f[7]).LastHitBy, Get(targetId).LastHitAt) = (ownerId, now);
                if (pull == null && party.Count > 0)
                    Begin(ownerId);
            }

            if (pull != null && ownerId == sourceId && (Jobs.IsMitigation(sheets.Action(action)) || sheets.Action(action) == "Esuna")
                && !pull.Log.Mitigation.Any(m => m.Who == source.Key && m.Action == sheets.Action(action) && At - m.At < 1))
                pull.Log.Mitigation.Add(new MitigationUsed(At, source.Key, sheets.Action(action), InParty(targetId) && targetId != sourceId ? Get(targetId).Key : ""));
            return;
        }

        if (sourceId >> 28 != 4 || source.Owner != 0)
            return;
        if (pull == null)
        {
            if (!InParty(targetId) || damage < 0 || party.Count == 0)
                return;
            Begin(0);
        }

        // Older logs do not number the hits: one enemy using one action at one moment is one.
        var number = f.Length > 46 && f[44].Length > 0 ? f[2] + f[44] : f[2] + f[4] + f[1][..Math.Min(22, f[1].Length)];
        if (!openActions.TryGetValue(number, out var seen))
        {
            openActions[number] = seen = new EnemyAction
            {
                At = At, Id = action, Name = sheets.Action(action), SourceId = sourceId, Source = f[3],
                SourceHpPercent = Dec(f[35]) > 0 ? 100.0 * Dec(f[34]) / Dec(f[35]) : -1, SourceMaxHp = Dec(f[35]),
                SourceHitBy = source.LastHitBy != 0 ? Get(source.LastHitBy).Key : "",
                From = f[40].Length > 0 ? new Spot((float)source.X, (float)source.Y) : null, Facing = source.Facing,
                Tethered = InParty(source.Tether) ? Get(source.Tether).Key : "",
                CastSeconds = source.Cast.Action == action ? source.Cast.Seconds : 0,
                OnEnemy = source.Effects.Where(e => e.Value.Until > now && sheets.Effect(e.Key.Id, out var i) && i.Weakens)
                    .Select(e => { sheets.Effect(e.Key.Id, out var i); return new EffectSeen(e.Key.Id, i.Name, InParty(e.Key.By) ? Get(e.Key.By).Key : ""); }).ToList(),
            };
            pull!.Log.Actions.Add(seen);
            var aimed = source.Cast.Action == action && InParty(source.Cast.Target) ? source.Cast.Target : InParty(targetId) ? targetId : 0;
            seen.Aimed = aimed != 0 ? Get(aimed).Key : "";
        }

        if (!InParty(targetId))
            return;
        var target = Get(targetId, f[7]);
        if (target.Dead)
            return;
        if (Dec(f[24]) > 0)
            target.Hp = Dec(f[24]);
        seen.Targets.Add(new TargetSeen
        {
            Who = target.Key, Damage = damage, Hp = target.Hp, MaxHp = Dec(f[25]) > 0 ? Dec(f[25]) : target.MaxHp, ShieldPercent = target.Shield,
            Debuffs = On(target, StatusKind.Debuff), Mitigation = On(target, StatusKind.Mitigation),
        });
    }

    private void Begin(uint by)
    {
        // Older logs do not list the party: everyone with a job who is here.
        if (!listed)
        {
            party.Clear();
            party.AddRange(actors.Values.Where(a => Player(a.Id) && a.Job is > 0 && sheets.Job(a.Job).Length > 0 && a.Here).OrderBy(a => a.Id).Select(a => a.Id));
            if (party.Count is < 4 or > 8)
            {
                party.Clear();
                return;
            }
        }

        pull = new ReplayedPull { Start = now, Zone = zone };
        pull.Log.Territory = territory;
        pull.Log.PulledBy = by != 0 ? Get(by).Key : "";
        foreach (var id in party)
        {
            var a = Get(id);
            a.Dead = false;
            pull.Log.Party.Add(new Fighter { Key = a.Key, Name = a.Name, Job = sheets.Job(a.Job), Level = a.Level });
        }

        openActions.Clear();
    }

    private void Finish(bool wiped, bool cleared)
    {
        if (pull == null)
            return;
        pull.End = now;
        pull.Log.Length = At;
        pull.Wiped = wiped;
        pull.Cleared = cleared;
        if (pull.Log.Party.Count > 1 && pull.Log.Length > 5)
        {
            Pulls.Add(pull);
            last = pull;
        }

        pull = null;
        foreach (var a in actors.Values)
        {
            a.Tether = 0;
            a.LastHitBy = 0;
        }
    }

    private void Chat(string[] f)
    {
        if (f[2].ToUpperInvariant() != "000E" || !Mine.IsMatch(f[4]) || NotMine.IsMatch(f[4]))
            return;
        // Said during a pull: about that one, unless it only just began.
        var about = pull != null && At > 25 ? pull : last;
        if (about == null || (about == last && (now - about.End).TotalSeconds > 130))
            return;
        var speaker = about.Log.Party.FirstOrDefault(p => p.Name.Length > 0 && f[3].Contains(p.Name, StringComparison.Ordinal));
        if (speaker == null)
            return;
        about.OwnedUp.Add(speaker.Key);
        about.Said.Add($"{speaker.Job}: {f[4]}");
    }
}
