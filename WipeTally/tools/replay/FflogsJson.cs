using System.Text.Json;
using WipeTally;

/// <summary>
/// Pulls out of saved FFLogs events (the JSON its API gives, with sourceResources and targetResources), noting the same things
/// as <see cref="ActLog"/>. Older files have no tethers and head markers.
/// </summary>
public sealed class FflogsJson(GameSheets sheets)
{
    private static readonly Dictionary<string, string> JobNames = new()
    {
        ["Paladin"] = "PLD", ["Warrior"] = "WAR", ["DarkKnight"] = "DRK", ["Gunbreaker"] = "GNB", ["WhiteMage"] = "WHM", ["Scholar"] = "SCH", ["Astrologian"] = "AST", ["Sage"] = "SGE",
        ["Monk"] = "MNK", ["Dragoon"] = "DRG", ["Ninja"] = "NIN", ["Samurai"] = "SAM", ["Reaper"] = "RPR", ["Viper"] = "VPR", ["Bard"] = "BRD", ["Machinist"] = "MCH", ["Dancer"] = "DNC",
        ["BlackMage"] = "BLM", ["Summoner"] = "SMN", ["RedMage"] = "RDM", ["Pictomancer"] = "PCT",
    };

    private static long Num(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (long)v.GetDouble() : 0;
    private static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    /// <param name="territory">The report does not say which duty by the game's own number.</param>
    public List<ReplayedPull> Read(string path, uint territory, string zone)
    {
        using var file = File.OpenRead(path);
        using var doc = JsonDocument.Parse(file);
        return doc.RootElement.GetProperty("fights").EnumerateObject().Select(f => f.Value.GetProperty("rawDetails")).Select(raw => Pull(raw.GetProperty("fights")[0],
            raw.GetProperty("masterData").GetProperty("actors").EnumerateArray(), raw.GetProperty("events").GetProperty("data").EnumerateArray(), territory, zone)).OfType<ReplayedPull>().ToList();
    }

    /// <summary>One pull from its parts, as a saved file or the API gives them.</summary>
    public ReplayedPull? Pull(JsonElement fight, IEnumerable<JsonElement> actors, IEnumerable<JsonElement> events, uint territory, string zone)
    {
        var (start, end) = (Num(fight, "startTime"), Num(fight, "endTime"));
        var pull = new ReplayedPull { Zone = zone, Start = DateTime.UnixEpoch.AddMilliseconds(start), End = DateTime.UnixEpoch.AddMilliseconds(end), Wiped = !(fight.TryGetProperty("kill", out var k) && k.ValueKind == JsonValueKind.True) };
        var log = pull.Log;
        (log.Territory, log.Length) = (territory, (end - start) / 1000.0);

        var enemies = new Dictionary<long, string>();
        var players = new Dictionary<long, Fighter>();
        var pets = new HashSet<long>();
        var fighting = fight.GetProperty("friendlyPlayers").EnumerateArray().Select(p => p.GetInt64()).ToHashSet();
        foreach (var a in actors)
        {
            var id = Num(a, "id");
            var job = JobNames.GetValueOrDefault(Text(a, "subType"), "");
            if (Text(a, "type") == "Player" && job.Length > 0 && fighting.Contains(id))
                players[id] = new Fighter { Key = $"{job}{id}", Name = $"{job}{id}", Job = job };
            else if (Text(a, "type") == "Pet")
                pets.Add(id);
            else if (Text(a, "type") != "Player")
                enemies[id] = Text(a, "name");
        }

        log.Party = players.Values.ToList();
        if (players.Count < 4)
            return null;
        var seenActions = new Dictionary<(long, long), EnemyAction>();
        var hp = new Dictionary<long, (uint Hp, uint Max, int Shield)>();
        var effects = players.Keys.ToDictionary(p => p, _ => new Dictionary<(uint Id, long By), (double Until, int Stacks)>());
        var dead = new HashSet<long>();
        var casts = new Dictionary<(long, long), double>();
        // Who an enemy is tied to right now.
        var tied = new Dictionary<(long, long), string>();
        // Effects that ended, and how it was when someone's HP ran out: when, the HP before, and what they carried.
        var taken = new List<(double At, long Who, uint Id, long By, double Until, int Stacks)>();
        var emptied = new Dictionary<long, (double At, uint Hp, uint Max, int Shield, List<EffectSeen> Debuffs)>();

        List<EffectSeen> On(long who, double at, StatusKind kind) => effects[who].Where(e => e.Value.Until >= at - 0.3 && sheets.Effect(e.Key.Id, out var i) && i.Kind == kind)
            .Select(e => { sheets.Effect(e.Key.Id, out var i); return new EffectSeen(e.Key.Id, i.Name, players.GetValueOrDefault(e.Key.By)?.Key ?? "", e.Value.Until > 9000 ? 0 : Math.Max(0.1, e.Value.Until - at), e.Value.Stacks, i.Cleansable); }).ToList();

        // What was still on someone at a moment that is over: it all falls off when they die, and the death is noted two seconds late.
        List<EffectSeen> Had(long who, double at) => On(who, at, StatusKind.Debuff).Concat(taken.Where(t => t.Who == who && t.At >= at - 0.3 && sheets.Effect(t.Id, out var i) && i.Kind == StatusKind.Debuff)
            .Select(t => { sheets.Effect(t.Id, out var i); return new EffectSeen(t.Id, i.Name, players.GetValueOrDefault(t.By)?.Key ?? "", t.Until > 9000 ? 0 : Math.Max(0.1, t.Until - at), t.Stacks, i.Cleansable); })).ToList();

        foreach (var e in events)
        {
            var at = (Num(e, "timestamp") - start) / 1000.0;
            var (from, to, ability) = (Num(e, "sourceID"), Num(e, "targetID"), (uint)Num(e, "abilityGameID"));
            foreach (var (who, name) in new[] { (from, "sourceResources"), (to, "targetResources") })
            {
                if (!players.TryGetValue(who, out var p) || !e.TryGetProperty(name, out var r) || r.ValueKind != JsonValueKind.Object || dead.Contains(who))
                    continue;
                if (!log.Tracks.TryGetValue(p.Key, out var track))
                    log.Tracks[p.Key] = track = new Track();
                if (Num(r, "x") != 0)
                    track.Add(at, Num(r, "x") / 100.0, Num(r, "y") / 100.0);
                if (Text(e, "type") != "damage")
                    hp[who] = ((uint)Num(r, "hitPoints"), (uint)Num(r, "maxHitPoints"), (int)Num(r, "absorb"));
            }

            var type = Text(e, "type");
            var hostile = !players.ContainsKey(from) && !pets.Contains(from) && from != 0;
            switch (type)
            {
                case "begincast" when hostile:
                    casts[(from, Num(e, "sourceInstance"))] = Num(e, "duration") / 1000.0;
                    break;
                case "cast" when hostile:
                    Action(e, at, from, ability, to);
                    break;
                case "cast" when players.TryGetValue(from, out var user):
                    if ((Jobs.IsMitigation(sheets.Action(ability)) || sheets.Action(ability) == "Esuna"))
                        log.Mitigation.Add(new MitigationUsed(at, user.Key, sheets.Action(ability), to != from ? players.GetValueOrDefault(to)?.Key ?? "" : ""));
                    if (log.PulledBy.Length == 0)
                        log.PulledBy = user.Key;
                    break;
                // Decided now, taken half a second later. A hit that comes to somebody who has fallen by then is only noted here:
                // without it two spreads into each other look like one.
                case "calculateddamage" when hostile && players.TryGetValue(to, out var due) && !dead.Contains(to) && !(emptied.TryGetValue(to, out var gone0) && at > gone0.At + 0.8):
                {
                    var action = Action(e, at, from, ability, to);
                    if (e.TryGetProperty("targetResources", out var before) && before.ValueKind == JsonValueKind.Object)
                        hp[to] = ((uint)Num(before, "hitPoints"), (uint)Num(before, "maxHitPoints"), (int)Num(before, "absorb"));
                    Take(action, due, to, Num(e, "amount") + Num(e, "absorbed"));
                    break;
                }
                // Ticks of something they carry, summed up by FFLogs under its own numbers or the effect's: nobody's attack.
                case "damage" when hostile && ability >= 500_000 && players.ContainsKey(to):
                    if (e.TryGetProperty("targetResources", out var ticked) && ticked.ValueKind == JsonValueKind.Object)
                    {
                        var had = hp.GetValueOrDefault(to);
                        hp[to] = ((uint)Num(ticked, "hitPoints"), (uint)Num(ticked, "maxHitPoints"), (int)Num(ticked, "absorb"));
                        if (hp[to].Hp == 0 && !emptied.ContainsKey(to))
                            emptied[to] = (at, had.Hp, had.Max, had.Shield, On(to, at, StatusKind.Debuff));
                    }

                    break;
                case "damage" when hostile && players.TryGetValue(to, out var hit):
                {
                    var action = Action(e, at, from, ability, to);
                    var known = hp.GetValueOrDefault(to);
                    if (!dead.Contains(to))
                        Take(action, hit, to, Num(e, "amount") + Num(e, "absorbed") + Num(e, "overkill"));
                    if (e.TryGetProperty("targetResources", out var r) && r.ValueKind == JsonValueKind.Object)
                    {
                        hp[to] = ((uint)Num(r, "hitPoints"), (uint)Num(r, "maxHitPoints"), (int)Num(r, "absorb"));
                        if (hp[to].Hp == 0 && !emptied.ContainsKey(to))
                            emptied[to] = (at, known.Hp, known.Max, known.Shield, On(to, at, StatusKind.Debuff));
                    }

                    break;
                }
                case "applydebuff" or "refreshdebuff" or "applydebuffstack" or "applybuff" or "refreshbuff" when players.TryGetValue(to, out var got) && ability > 1_000_000:
                {
                    var id = ability - 1_000_000;
                    var seconds = Num(e, "duration") / 1000.0;
                    effects[to][(id, from)] = (seconds is > 0 and < 9000 ? at + seconds : 99999, (int)Num(e, "stack"));
                    if (sheets.Effect(id, out var info) && info.Name == "Transcendent" && dead.Remove(to))
                        log.Raises.Add((at, got.Key));
                    if (hostile && sheets.Effect(id, out info) && info.Kind == StatusKind.Debuff)
                        log.Effects.Add(new EffectGained(at, got.Key, id, info.Name, seconds, (int)Num(e, "stack")));
                    break;
                }
                case "removedebuff" or "removebuff" when players.TryGetValue(to, out var lost) && ability > 1_000_000:
                    if (effects[to].TryGetValue((ability - 1_000_000, from), out var was))
                        taken.Add((at, to, ability - 1_000_000, from, was.Until, was.Stacks));
                    if (effects[to].Remove((ability - 1_000_000, from)) && hostile && type == "removedebuff")
                        log.Lost.Add(new EffectLost(at, lost.Key, ability - 1_000_000));
                    break;
                case "heal" when players.TryGetValue(from, out var healer) && players.TryGetValue(to, out var healed) && healer.Role == Role.Healer && !(e.TryGetProperty("tick", out var tick) && tick.ValueKind == JsonValueKind.True):
                    log.Heals.Add(new HealSeen(Math.Round(at, 1), healer.Key, healed.Key, Num(e, "amount") + Num(e, "overheal")));
                    break;
                // The one marked is the source here, and the player of a tether too.
                case "headmarker" when players.TryGetValue(players.ContainsKey(from) ? from : to, out var marked):
                    log.Markers.Add(new MarkerSeen(at, marked.Key, (uint)Num(e, "markerID")));
                    break;
                case "tether" when players.ContainsKey(from) || players.ContainsKey(to):
                {
                    var (who, other, instance) = players.ContainsKey(from) ? (from, to, Num(e, "targetInstance")) : (to, from, Num(e, "sourceInstance"));
                    if (players.TryGetValue(other, out var second))
                    {
                        log.Tethers.Add(new TetherSeen(at, players[who].Key, 0, second.Key));
                        break;
                    }

                    tied[(other, instance)] = players[who].Key;
                    log.Tethers.Add(new TetherSeen(at, players[who].Key, (uint)(0x40000000 + (other * 100) + instance), ""));
                    break;
                }
                case "death" when players.TryGetValue(to, out var fallen) && dead.Add(to):
                {
                    var last = hp.GetValueOrDefault(to);
                    foreach (var gone in tied.Where(x => x.Value == fallen.Key).Select(x => x.Key).ToList())
                        tied.Remove(gone);
                    // Noted two seconds after the fact, to the tenth.
                    var fell = emptied.TryGetValue(to, out var ran) && at - ran.At < 4;
                    var when = fell ? ran.At + 0.2 : at - 1.8;
                    log.Deaths.Add(new DeathSeen
                    {
                        At = when, Who = fallen.Key, Hp = fell ? ran.Hp : last.Hp, MaxHp = fell ? ran.Max : last.Max, ShieldPercent = fell ? ran.Shield : last.Shield,
                        Debuffs = fell ? ran.Debuffs : Had(to, when - 0.2),
                    });
                    emptied.Remove(to);
                    effects[to].Clear();
                    break;
                }
            }
        }

        log.Actions = log.Actions.OrderBy(a => a.At).ToList();
        log.Deaths = log.Deaths.OrderBy(d => d.At).ToList();
        return pull;

        void Take(EnemyAction action, Fighter who, long id, long damage)
        {
            var known = hp.GetValueOrDefault(id);
            if (action.Targets.All(t => t.Who != who.Key))
                action.Targets.Add(new TargetSeen
                {
                    Who = who.Key, Damage = damage, Hp = known.Hp, MaxHp = known.Max, ShieldPercent = known.Shield, Debuffs = On(id, action.At, StatusKind.Debuff), Mitigation = On(id, action.At, StatusKind.Mitigation),
                });
        }

        EnemyAction Action(JsonElement e, double at, long from, uint ability, long to)
        {
            // The damage comes a moment after the cast that decided it; both carry the same packet number.
            var key = (from * 1000 + Num(e, "sourceInstance"), Num(e, "packetID") != 0 ? Num(e, "packetID") : -(long)(at * 1000));
            if (seenActions.TryGetValue(key, out var seen) && seen.Id == ability)
                return seen;
            var action = new EnemyAction
            {
                At = at, Id = ability, Name = sheets.Action(ability), SourceId = (uint)(0x40000000 + (from * 100) + Num(e, "sourceInstance")), Source = enemies.GetValueOrDefault(from, ""),
                Aimed = players.GetValueOrDefault(to)?.Key ?? "", CastSeconds = casts.GetValueOrDefault((from, Num(e, "sourceInstance"))),
                Tethered = tied.GetValueOrDefault((from, Num(e, "sourceInstance"))) ?? "",
            };
            if (e.TryGetProperty("sourceResources", out var r) && r.ValueKind == JsonValueKind.Object && Num(r, "maxHitPoints") > 0)
            {
                action.From = new Spot(Num(r, "x") / 100f, Num(r, "y") / 100f);
                action.Facing = Num(r, "facing") / 100.0;
                action.SourceMaxHp = (uint)Num(r, "maxHitPoints");
                action.SourceHpPercent = 100.0 * Num(r, "hitPoints") / Num(r, "maxHitPoints");
            }

            casts.Remove((from, Num(e, "sourceInstance")));
            seenActions[key] = action;
            log.Actions.Add(action);
            return action;
        }
    }
}
