using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using CSCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace WipeTally;

/// <summary>
/// Writes down a pull while it happens, for <see cref="FaultFinder"/>: enemy attacks and who they reached, effects,
/// deaths, raises, mitigation used, enemies killed. Fed by <see cref="DeathTracker"/>.
/// </summary>
public sealed unsafe class PullRecorder(Func<IBattleChara, StatusKind?, List<EffectSeen>> readEffects)
{
    private const long LookAroundEveryMs = 200;
    private const long SamePullMs = 8_000;
    private const long AfterPullMs = 10_000;
    private const int MaxActions = 20_000;
    private const long PlaceEveryMs = 150;
    private const long TetherLastsMs = 1_500;
    private const int MaxPlaces = 20_000;
    private const int MaxHeals = 40_000;

    private sealed class Seen
    {
        public string Key = "";
        public uint Hp;
        public uint MaxHp;
        public int Shield;
        public bool Alive;
        public Vector3 Position;
        public long MovedAt;
        public long ActedAt;
        public long LowSince = -1;
        public long EffectsAt;
        public long PlacedAt;
        public List<EffectSeen> Debuffs = new();
    }

    private sealed class Enemy
    {
        public string Name = "";
        public bool Alive;
        public string LastHitBy = "";
        public string Tethered = "";
        public long TetherSeen;
        public uint CastId;
        public double CastSeconds;
        public bool Interruptible;
    }

    private readonly Dictionary<uint, Seen> party = new();
    private readonly Dictionary<uint, Enemy> enemies = new();
    private PullLog? log;
    private long started;
    private long closedAt = -1;
    private int pullNumber = -1;
    private long lookedAt;

    /// <summary>The running pull, or the last one until the next starts.</summary>
    public PullLog? Log => log;

    /// <summary>Called with a pull that is over, when the next one starts or you leave.</summary>
    public event Action<PullLog>? Finished;

    private double At(long now) => (now - started) / 1000.0;

    private bool Recording(long now) => log != null && (closedAt < 0 || now - closedAt <= AfterPullMs) && log.Actions.Count < MaxActions;

    private void Begin(long now)
    {
        Finish();
        log = new PullLog { Territory = Plugin.Territory };
        started = now;
        closedAt = -1;
        enemies.Clear();
        foreach (var p in party.Values)
        {
            p.LowSince = -1;
            p.MovedAt = p.ActedAt = now;
        }
    }

    public void Finish()
    {
        var done = log;
        log = null;
        if (done is { Party.Count: > 0, Length: > 5 })
            Finished?.Invoke(done);
    }

    /// <summary>Every frame, before the party members are passed to <see cref="See"/>.</summary>
    public void Update(long now, int pull, bool running, bool watch)
    {
        if (!watch)
        {
            Finish();
            party.Clear();
            enemies.Clear();
            pullNumber = pull;
            return;
        }

        if (pull != pullNumber)
        {
            pullNumber = pull;
            // The first hit comes a moment before the game says "in combat": that is the same pull.
            if (log == null || closedAt >= 0 || now - started > SamePullMs)
                Begin(now);
        }

        if (log == null)
            return;
        if (running)
        {
            closedAt = -1;
            log.Length = At(now);
        }
        else if (closedAt < 0 && now - started > SamePullMs)
        {
            closedAt = now;
        }

        if (Recording(now) && now - lookedAt >= LookAroundEveryMs)
        {
            lookedAt = now;
            LookAround(now);
        }
    }

    /// <summary>One party member, every frame.</summary>
    public void See(long now, uint entityId, string key, Func<Fighter> describe, IBattleChara? chara, uint hp, uint maxHp)
    {
        if (!party.TryGetValue(entityId, out var p) || p.Key != key)
            party[entityId] = p = new Seen { Key = key, MovedAt = now, ActedAt = now };
        var recording = Recording(now);
        if (recording && log!.Find(key) == null)
            log.Party.Add(describe());
        if (maxHp == 0)
            return;

        if (chara != null)
        {
            if (Vector3.DistanceSquared(p.Position, chara.Position) > 0.09f)
            {
                p.MovedAt = now;
                p.Position = chara.Position;
            }

            if (chara.IsCasting)
                p.ActedAt = now;
            if (recording && hp > 0 && now - p.PlacedAt >= PlaceEveryMs)
            {
                p.PlacedAt = now;
                Place(now, p, chara.Position);
            }
        }

        if (hp > 0)
        {
            if (!p.Alive && p.MaxHp > 0 && recording && log!.IsDead(key, At(now)))
                log.Raises.Add((At(now), key));
            p.Alive = true;
            p.Hp = hp;
            p.MaxHp = maxHp;
            p.Shield = chara?.ShieldPercentage ?? 0;
            if (hp >= maxHp * 0.7)
                p.LowSince = -1;
            else if (p.LowSince < 0)
                p.LowSince = now;

            if (chara != null && recording && now - p.EffectsAt >= LookAroundEveryMs)
            {
                p.EffectsAt = now;
                NoteEffects(now, p, readEffects(chara, StatusKind.Debuff));
            }
        }
        else if (p.Alive)
        {
            p.Alive = false;
            if (recording)
            {
                var others = party.Values.Where(o => o != p && o.Alive).Select(o => o.Position.Y).OrderBy(y => y).ToList();
                log!.Deaths.Add(new DeathSeen
                {
                    At = At(now), Who = key, Hp = p.Hp, MaxHp = p.MaxHp, ShieldPercent = p.Shield, Debuffs = p.Debuffs,
                    Fell = others.Count > 0 ? others[others.Count / 2] - p.Position.Y : 0,
                    StoodStill = (now - p.MovedAt) / 1000.0, DidNothing = (now - p.ActedAt) / 1000.0,
                    LowFor = p.LowSince < 0 ? 0 : (now - p.LowSince) / 1000.0,
                });
            }
        }
    }

    private void NoteEffects(long now, Seen p, List<EffectSeen> debuffs)
    {
        foreach (var e in debuffs)
        {
            if (e.By.Length > 0)
                continue;
            var before = p.Debuffs.FirstOrDefault(o => o.Id == e.Id && o.By.Length == 0);
            if (before == null || e.Seconds > before.Seconds + 1 || e.Stacks > before.Stacks)
                log!.Effects.Add(new EffectGained(At(now), p.Key, e.Id, e.Name, e.Seconds, e.Stacks));
        }

        foreach (var o in p.Debuffs)
            if (o.By.Length == 0 && debuffs.All(e => e.Id != o.Id))
                log!.Lost.Add(new EffectLost(At(now), p.Key, o.Id));
        p.Debuffs = debuffs;
    }

    /// <summary>Where someone is, seen from above (the game's second number is the height).</summary>
    private void Place(long now, Seen p, Vector3 at)
    {
        if (!log!.Tracks.TryGetValue(p.Key, out var track))
            log.Tracks[p.Key] = track = new Track();
        if (track.Count < MaxPlaces)
            track.Add(At(now), at.X, at.Z);
    }

    /// <summary>Someone's action healed someone; only what healers do is kept.</summary>
    public void Healed(long now, uint byId, uint onId, long amount)
    {
        if (Recording(now) && log!.Heals.Count < MaxHeals && party.TryGetValue(byId, out var by) && party.TryGetValue(onId, out var on) && log.Find(by.Key)?.Role == Role.Healer)
            log.Heals.Add(new HealSeen(At(now), by.Key, on.Key, amount));
    }

    /// <summary>A mark appeared over someone's head.</summary>
    public void Marked(long now, uint memberId, uint mark)
    {
        if (Recording(now) && party.TryGetValue(memberId, out var p))
            log!.Markers.Add(new MarkerSeen(At(now), p.Key, mark));
    }

    private Enemy Get(uint id, string name)
    {
        if (!enemies.TryGetValue(id, out var e))
            enemies[id] = e = new Enemy { Name = name };
        return e;
    }

    /// <summary>Tethers, casts, and enemies that ran out of HP.</summary>
    private void LookAround(long now)
    {
        foreach (var o in Plugin.ObjectTable)
        {
            if (o is not IBattleChara chara || chara.Address == nint.Zero)
                continue;
            var mine = party.TryGetValue(chara.EntityId, out var member);
            if (!mine && (chara is not IBattleNpc || chara.OwnerId is not (0 or 0xE0000000)))
                continue;

            foreach (ref var tether in ((CSCharacter*)chara.Address)->Vfx.Tethers)
            {
                if (tether.Id == 0)
                    continue;
                var other = tether.TargetId.ObjectId;
                if (mine && party.TryGetValue(other, out var mate))
                    Tied(now, member!.Key, 0, mate.Key);
                else if (mine)
                    Tie(now, other, "", member!.Key);
                else if (party.TryGetValue(other, out var tied))
                    Tie(now, chara.EntityId, chara.Name.TextValue, tied.Key);
            }

            if (mine)
                continue;
            if (chara.IsCasting)
            {
                var caster = Get(chara.EntityId, chara.Name.TextValue);
                caster.CastId = chara.CastActionId;
                caster.CastSeconds = chara.TotalCastTime;
                caster.Interruptible = chara.IsCastInterruptible;
            }

            if (!enemies.TryGetValue(chara.EntityId, out var enemy))
                continue;
            if (chara.CurrentHp > 0)
            {
                enemy.Alive = true;
            }
            else if (enemy.Alive)
            {
                enemy.Alive = false;
                if (enemy.LastHitBy.Length > 0)
                    log!.Downs.Add(new EnemyDown(At(now), chara.EntityId, chara.Name.TextValue, enemy.LastHitBy));
            }
        }
    }

    private void Tie(long now, uint enemyId, string name, string who)
    {
        var enemy = Get(enemyId, name);
        if (enemy.Tethered != who)
            log!.Tethers.Add(new TetherSeen(At(now), who, enemyId, ""));
        enemy.Tethered = who;
        enemy.TetherSeen = now;
    }

    /// <summary>Two party members tied to each other: noted once, and again when it comes back.</summary>
    private void Tied(long now, string who, uint enemy, string other)
    {
        if (!log!.Tethers.Any(t => t.Who == who && t.Other == other && t.At > At(now) - 15))
            log.Tethers.Add(new TetherSeen(At(now), who, enemy, other));
    }

    /// <summary>Someone in the party (or their pet) used something.</summary>
    /// <param name="hitEnemies">The enemies it damaged.</param>
    /// <param name="onId">The one it was used on.</param>
    public void PartyActed(long now, uint memberId, bool byPet, string englishAction, IReadOnlyList<IBattleNpc> hitEnemies, uint onId)
    {
        if (!party.TryGetValue(memberId, out var p))
            return;
        if (!byPet)
            p.ActedAt = now;

        if (hitEnemies.Count > 0 && !Recording(now))
        {
            Begin(now);
            log!.PulledBy = p.Key;
        }

        if (!Recording(now))
            return;
        foreach (var enemy in hitEnemies)
        {
            var e = Get(enemy.EntityId, enemy.Name.TextValue);
            e.LastHitBy = p.Key;
            e.Alive |= enemy.CurrentHp > 0;
        }

        if (!byPet && (Jobs.IsMitigation(englishAction) || englishAction == "Esuna"))
            log!.Mitigation.Add(new MitigationUsed(At(now), p.Key, englishAction, onId != memberId && party.TryGetValue(onId, out var on) ? on.Key : ""));
    }

    /// <summary>An enemy used something.</summary>
    /// <param name="hits">Everyone in the party it reached, with the damage (-1: none).</param>
    public void EnemyActed(long now, IBattleNpc source, uint actionId, string name, uint aimedAt, IReadOnlyList<(uint Id, IBattleChara? Chara, long Damage)> hits)
    {
        if (!Recording(now))
        {
            if (!hits.Any(h => h.Damage >= 0))
                return;
            Begin(now);
        }

        var enemy = Get(source.EntityId, source.Name.TextValue);
        var action = new EnemyAction
        {
            At = At(now), Id = actionId, Name = name, SourceId = source.EntityId, Source = source.Name.TextValue,
            SourceHpPercent = source.MaxHp > 0 ? 100.0 * source.CurrentHp / source.MaxHp : -1, SourceMaxHp = source.MaxHp,
            Tethered = now - enemy.TetherSeen < TetherLastsMs ? enemy.Tethered : "", SourceHitBy = enemy.LastHitBy,
            CastSeconds = enemy.CastId == actionId ? enemy.CastSeconds : 0,
            From = new Spot(source.Position.X, source.Position.Z), Facing = source.Rotation,
            Interruptible = enemy.CastId == actionId && enemy.Interruptible,
            OnEnemy = readEffects(source, null),
        };

        if (party.TryGetValue(aimedAt, out var aimed) || (hits.Count > 0 && party.TryGetValue(hits[0].Id, out aimed)))
            action.Aimed = aimed!.Key;
        foreach (var (id, chara, damage) in hits)
        {
            if (!party.TryGetValue(id, out var p) || !p.Alive)
                continue;
            // Where they were when it was decided: that is what counts.
            if (chara != null)
                Place(now, p, chara.Position);
            action.Targets.Add(new TargetSeen
            {
                Who = p.Key, Damage = damage, Hp = chara?.CurrentHp ?? p.Hp, MaxHp = chara?.MaxHp ?? p.MaxHp, ShieldPercent = p.Shield,
                Debuffs = chara != null ? readEffects(chara, StatusKind.Debuff) : p.Debuffs,
                Mitigation = chara != null ? readEffects(chara, StatusKind.Mitigation) : new List<EffectSeen>(),
            });
        }

        log!.Actions.Add(action);
    }
}
