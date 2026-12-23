using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Network;
using Lumina.Excel.Sheets;
using CSCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectId = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectId;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace WipeTally;

/// <summary>
/// Notes every death in the party during a pull: the hit that killed, the HP that was left, and the debuffs and
/// mitigation that were on when the hit was decided (the moment the game sent it, before the damage shows).
/// </summary>
public sealed unsafe class DeathTracker : IDisposable
{
    private const int MaxDeaths = 48;
    private const int MaxListed = 14;
    private const long StatusEveryMs = 250;
    private const long AfterPullMs = 10_000;

    private sealed record StatusInfo(string Name, string English, StatusKind Kind, bool WeakensEnemy, bool Stacks, bool Cleansable);

    private sealed class Effects
    {
        public List<StatusNote> Debuffs = new();
        public List<StatusNote> Mitigation = new();
        public List<StatusNote> Other = new();
    }

    private sealed class Hit
    {
        public HitSeen Seen = null!;
        public Effects? Effects;
        public List<string> OnEnemy = new();
    }

    private sealed class Member
    {
        public string Key = "";
        public bool Alive;
        public uint Hp;
        public uint MaxHp;
        public int Shield;
        public Effects? Effects;
        public long EffectsAt;
        public readonly List<Hit> Hits = new();
    }

    private readonly Dictionary<string, Member> byKey = new();
    private readonly Dictionary<uint, Member> byEntity = new();
    private readonly Dictionary<uint, StatusInfo?> statusInfo = new();
    private readonly Dictionary<uint, string> actionNames = new();
    private readonly List<DeathNote> deaths = new();
    private readonly Hook<ActionEffectHandler.Delegates.Receive>? receiveHook;
    private readonly Hook<PacketDispatcher.Delegates.HandleActorControlPacket>? controlHook;

    /// <summary>What the game calls it when a mark appears over someone's head.</summary>
    private const uint MarkOverHead = 34;
    private readonly HashSet<uint> marksSeen = new();

    private int pullNumber = -1;
    private long pullStart = -1;
    private long lastOpen = long.MinValue / 2;
    private bool watching;
    private bool watchHere;
    private readonly PullRecorder recorder;
    private readonly Dictionary<uint, string> englishNames = new();

    public DeathTracker()
    {
        recorder = new PullRecorder(Seen);
        try
        {
            receiveHook = Plugin.GameInterop.HookFromAddress<ActionEffectHandler.Delegates.Receive>(
                ActionEffectHandler.Addresses.Receive.Value, ReceiveDetour);
            receiveHook.Enable();
        }
        catch (Exception e)
        {
            // Deaths are still noted, with HP and effects; only "what hit" is missing.
            Plugin.Log.Warning(e, "Could not watch incoming hits; death reports will not name the hit");
        }

        try
        {
            controlHook = Plugin.GameInterop.HookFromAddress<PacketDispatcher.Delegates.HandleActorControlPacket>(
                PacketDispatcher.Addresses.HandleActorControlPacket.Value, ControlDetour);
            controlHook.Enable();
        }
        catch (Exception e)
        {
            // The prediction then goes by jobs and effects only.
            Plugin.Log.Warning(e, "Could not watch the marks over people's heads");
        }
    }

    private void ControlDetour(uint entityId, uint category, uint arg1, uint arg2, uint arg3, uint arg4, uint arg5, uint arg6, uint arg7, uint arg8,
        GameObjectId targetId, bool isRecorded)
    {
        controlHook!.Original(entityId, category, arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8, targetId, isRecorded);
        if (category != MarkOverHead || !watchHere)
            return;
        try
        {
            recorder.Marked(Environment.TickCount64, entityId, arg1);
            // To compare with the numbers the prediction knows, once per mark.
            if (marksSeen.Add(arg1))
                Plugin.Log.Information($"Mark over a head: {arg1:X} in {Plugin.Territory}");
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Failed to note a mark");
        }
    }

    /// <summary>The whole pull, written down for the prediction.</summary>
    public PullRecorder Recorder => recorder;

    /// <summary>True when the hit that killed can be named.</summary>
    public bool SeesHits => receiveHook != null;

    /// <summary>The deaths of the running pull (or of the last one, until the next starts), in order.</summary>
    public List<DeathNote> Deaths() => deaths.ToList();

    public int DeathCount => deaths.Count;

    public void Dispose()
    {
        receiveHook?.Dispose();
        controlHook?.Dispose();
    }

    /// <summary>Call every frame, before the wipe detector.</summary>
    /// <param name="now">A clock in milliseconds.</param>
    /// <param name="pull">The detector's pull number.</param>
    /// <param name="pullStartMs">When that pull started, or -1 when none is running.</param>
    /// <param name="running">Whether that pull is still going on.</param>
    /// <param name="watch">Whether deaths count here (in a duty, or anywhere if set so).</param>
    public void Update(long now, int pull, long pullStartMs, bool running, bool watch)
    {
        watchHere = watch;
        recorder.Update(now, pull, running, watch);
        if (pull != pullNumber)
        {
            pullNumber = pull;
            deaths.Clear();
        }

        if (pullStartMs >= 0)
        {
            pullStart = pullStartMs;
            lastOpen = now;
        }

        // A wipe is often called while the last people are still falling: keep noting deaths a little longer.
        watching = watch && now - lastOpen <= AfterPullMs;

        byEntity.Clear();
        if (!watch)
            return;

        if (Plugin.PartyList.Length == 0)
        {
            if (Plugin.ObjectTable.LocalPlayer is { } me)
            {
                var key = new Person { Name = me.Name.TextValue, World = me.HomeWorld.ValueNullable?.Name.ExtractText() ?? "" }.Key;
                recorder.See(now, me.EntityId, key, () => Describe(key, me.Name.TextValue, me.ClassJob.ValueNullable, me.Level), me, me.CurrentHp, me.MaxHp);
                Track(now, key, me.EntityId, me, me.CurrentHp, me.MaxHp);
            }

            return;
        }

        foreach (var member in Plugin.PartyList)
        {
            var name = member.Name.TextValue;
            if (name.Length == 0 || member.EntityId is 0 or 0xE0000000)
                continue;
            var key = new Person { Name = name, World = member.World.ValueNullable?.Name.ExtractText() ?? "" }.Key;
            var chara = member.GameObject as IBattleChara;
            recorder.See(now, member.EntityId, key, () => Describe(key, name, member.ClassJob.ValueNullable, member.Level), chara,
                chara?.CurrentHp ?? member.CurrentHP, chara?.MaxHp ?? member.MaxHP);
            Track(now, key, member.EntityId, chara, chara?.CurrentHp ?? member.CurrentHP, chara?.MaxHp ?? member.MaxHP);
        }
    }

    private static Fighter Describe(string key, string name, ClassJob? job, int level) =>
        new() { Key = key, Name = name, Job = job?.Abbreviation.ExtractText() ?? "", Level = level };

    /// <summary>
    /// Effects on someone, by English name (the prediction is written for those). <paramref name="kind"/> null: the
    /// damage-lowering effects on an enemy.
    /// </summary>
    private List<EffectSeen> Seen(IBattleChara chara, StatusKind? kind)
    {
        var list = new List<EffectSeen>();
        foreach (var status in chara.StatusList)
        {
            if (status == null || status.StatusId == 0 || Info(status.StatusId) is not { } info)
                continue;
            if (kind.HasValue ? info.Kind != kind : !info.WeakensEnemy)
                continue;
            var seconds = status.RemainingTime;
            list.Add(new EffectSeen(status.StatusId, info.English, byEntity.TryGetValue(status.SourceId, out var by) ? by.Key : "",
                seconds is > 0 and < 9000 ? seconds : 0, info.Stacks && status.Param is > 0 and < 100 ? status.Param : 0, info.Cleansable));
        }

        return list;
    }

    private void Track(long now, string key, uint entityId, IBattleChara? chara, uint hp, uint maxHp)
    {
        if (!byKey.TryGetValue(key, out var m))
            byKey[key] = m = new Member { Key = key };
        byEntity[entityId] = m;
        if (maxHp == 0)
            return;

        if (hp > 0)
        {
            m.Alive = true;
            m.Hp = hp;
            m.MaxHp = maxHp;
            m.Shield = chara?.ShieldPercentage ?? 0;
            if (chara != null && watching && now - m.EffectsAt >= StatusEveryMs)
            {
                m.Effects = Read(chara);
                m.EffectsAt = now;
            }
        }
        else if (m.Alive)
        {
            m.Alive = false;
            if (watching)
                NoteDeath(m, now);
        }
    }

    private void NoteDeath(Member m, long now)
    {
        if (deaths.Count >= MaxDeaths)
            return;

        var recent = m.Hits.Where(h => now - h.Seen.At <= DeathLogic.HitWindowMs).ToList();
        var seen = DeathLogic.Killer(recent.Select(h => h.Seen).ToList(), now, m.Hp);
        var killer = recent.LastOrDefault(h => ReferenceEquals(h.Seen, seen));

        // The effects at the moment the hit was decided are the ones that counted; without a hit, the last ones seen.
        var effects = killer?.Effects ?? m.Effects ?? new Effects();
        var note = new DeathNote
        {
            Who = m.Key,
            AtSeconds = pullStart >= 0 ? (int)Math.Max(0, (now - pullStart) / 1000) : 0,
            Hp = m.Hp,
            MaxHp = m.MaxHp,
            ShieldPercent = m.Shield,
            KilledBy = killer?.Seen.Action ?? "",
            Source = killer?.Seen.Source ?? "",
            Damage = killer?.Seen.Damage ?? 0,
            AlsoHitBy = recent.Where(h => h != killer && h.Seen.Damage > 0)
                .Select(h => $"{h.Seen.Action} {h.Seen.Damage:N0}").ToList(),
            Debuffs = effects.Debuffs,
            Mitigation = effects.Mitigation,
            Other = effects.Other,
            OnEnemy = killer?.OnEnemy ?? new List<string>(),
        };
        deaths.Add(note);
        m.Hits.Clear();
    }

    private Effects Read(IBattleChara chara)
    {
        var effects = new Effects();
        foreach (var status in chara.StatusList)
        {
            if (status == null || status.StatusId == 0 || Info(status.StatusId) is not { } info)
                continue;
            var list = info.Kind switch
            {
                StatusKind.Mitigation => effects.Mitigation,
                StatusKind.Debuff => effects.Debuffs,
                _ => effects.Other,
            };
            if (list.Count >= MaxListed)
                continue;
            var seconds = status.RemainingTime;
            list.Add(new StatusNote
            {
                Id = status.StatusId,
                Name = info.Name,
                Seconds = seconds > 0 && seconds < 36000 ? (int)MathF.Ceiling(seconds) : 0,
                Stacks = info.Stacks && status.Param is > 0 and < 100 ? status.Param : 0,
            });
        }

        return effects;
    }

    /// <summary>Damage-lowering effects on an enemy, by name.</summary>
    private List<string> ReadEnemy(IBattleChara enemy)
    {
        var names = new List<string>();
        foreach (var status in enemy.StatusList)
        {
            if (status == null || status.StatusId == 0 || Info(status.StatusId) is not { WeakensEnemy: true } info)
                continue;
            if (!names.Contains(info.Name))
                names.Add(info.Name);
        }

        return names;
    }

    private StatusInfo? Info(uint id)
    {
        if (statusInfo.TryGetValue(id, out var cached))
            return cached;

        StatusInfo? info = null;
        try
        {
            // Shown in your game's language; sorted by the English text, which is what the rules are written for.
            var shown = Plugin.DataManager.GetExcelSheet<Status>().GetRowOrDefault(id);
            var english = Plugin.DataManager.GetExcelSheet<Status>(ClientLanguage.English).GetRowOrDefault(id) ?? shown;
            var name = shown?.Name.ExtractText() ?? "";
            if (english != null && name.Length > 0)
            {
                var englishName = english.Value.Name.ExtractText();
                var help = english.Value.Description.ExtractText();
                info = new StatusInfo(name, englishName, DeathLogic.Classify(english.Value.StatusCategory, englishName, help),
                    DeathLogic.WeakensEnemy(englishName, help), english.Value.MaxStacks > 0, english.Value.CanDispel);
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Debug(e, $"Could not read status {id}");
        }

        statusInfo[id] = info;
        return info;
    }

    private string ActionName(byte type, uint id)
    {
        if (type != 1)
            return "";
        if (actionNames.TryGetValue(id, out var cached))
            return cached;
        var name = Plugin.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(id)?.Name.ExtractText() ?? "";
        if (name.Length > 0)
            name = char.ToUpperInvariant(name[0]) + name[1..];
        actionNames[id] = name;
        return name;
    }

    private void ReceiveDetour(
        uint casterEntityId,
        CSCharacter* casterPtr,
        Vector3* targetPos,
        ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects,
        GameObjectId* targetEntityIds)
    {
        receiveHook!.Original(casterEntityId, casterPtr, targetPos, header, effects, targetEntityIds);

        try
        {
            if (watchHere && byEntity.Count > 0 && header != null && effects != null && targetEntityIds != null)
            {
                var now = Environment.TickCount64;
                Record(now, casterEntityId, header, effects, targetEntityIds);
                if (watching)
                    OnActionEffect(now, casterEntityId, header, effects, targetEntityIds);
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Failed to read an incoming hit");
        }
    }

    /// <summary>Pass every action of the party and of enemies on to the recorder.</summary>
    private void Record(long now, uint casterId, ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects, GameObjectId* targets)
    {
        var count = Math.Min((int)header->NumTargets, 32);
        long DamageTo(int i) =>
            DeathLogic.Damage(new ReadOnlySpan<byte>((byte*)effects + (i * sizeof(ActionEffectHandler.TargetEffects)), 64));

        var caster = byEntity.ContainsKey(casterId) ? null : Plugin.ObjectTable.SearchByEntityId(casterId) as IBattleNpc;
        var owned = caster != null && caster.OwnerId is not (0 or 0xE0000000);
        var member = byEntity.ContainsKey(casterId) ? casterId : owned && byEntity.ContainsKey(caster!.OwnerId) ? caster.OwnerId : 0;
        if (member != 0)
        {
            var hit = new List<IBattleNpc>();
            for (var i = 0; i < count; i++)
            {
                if (DamageTo(i) >= 0 && Plugin.ObjectTable.SearchByEntityId(targets[i].ObjectId) is IBattleNpc { OwnerId: 0 or 0xE0000000 } enemy)
                    hit.Add(enemy);
            }

            for (var i = 0; i < count; i++)
            {
                if (byEntity.ContainsKey(targets[i].ObjectId)
                    && DeathLogic.Healing(new ReadOnlySpan<byte>((byte*)effects + (i * sizeof(ActionEffectHandler.TargetEffects)), 64)) is > 0 and var healed)
                    recorder.Healed(now, member, targets[i].ObjectId, healed);
            }

            recorder.PartyActed(now, member, member != casterId, EnglishName((byte)header->ActionType, header->ActionId), hit,
                count > 0 ? targets[0].ObjectId : 0);
            return;
        }

        if (caster == null || owned)
            return;
        var hits = new List<(uint, IBattleChara?, long)>();
        for (var i = 0; i < count; i++)
        {
            var id = targets[i].ObjectId;
            if (byEntity.ContainsKey(id))
                hits.Add((id, Plugin.ObjectTable.SearchByEntityId(id) as IBattleChara, DamageTo(i)));
        }

        recorder.EnemyActed(now, caster, header->ActionId, EnglishName((byte)header->ActionType, header->ActionId),
            header->AnimationTargetId.ObjectId, hits);
    }

    /// <summary>English name of an action; empty for auto-attacks and for what has no name.</summary>
    private string EnglishName(byte type, uint id)
    {
        if (type != 1)
            return "";
        if (englishNames.TryGetValue(id, out var cached))
            return cached;
        var name = Plugin.DataManager.GetExcelSheet<LuminaAction>(ClientLanguage.English).GetRowOrDefault(id)?.Name.ExtractText() ?? "";
        if (name.Equals("attack", StringComparison.OrdinalIgnoreCase) || name == "攻撃")
            name = "";
        if (name.Length > 0)
            name = char.ToUpperInvariant(name[0]) + name[1..];
        englishNames[id] = name;
        return name;
    }

    private void OnActionEffect(long now, uint casterId, ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects, GameObjectId* targets)
    {
        // Only what enemies do: not the party's own actions, and not a player's pet.
        if (byEntity.ContainsKey(casterId) || Plugin.ObjectTable.SearchByEntityId(casterId) is not IBattleNpc caster)
            return;
        if (caster.OwnerId is not (0 or 0xE0000000))
            return;

        string? action = null;
        List<string>? onEnemy = null;
        var count = Math.Min((int)header->NumTargets, 32);
        for (var i = 0; i < count; i++)
        {
            var targetId = targets[i].ObjectId;
            if (!byEntity.TryGetValue(targetId, out var m) || !m.Alive)
                continue;

            var bytes = new ReadOnlySpan<byte>((byte*)effects + (i * sizeof(ActionEffectHandler.TargetEffects)), 64);
            var damage = DeathLogic.Damage(bytes);

            if (action == null)
            {
                action = ActionName((byte)header->ActionType, header->ActionId);
                if (action.Length == 0)
                    action = "Auto-attack or unnamed hit";  // bosses' auto-attacks have no name in the game's list
            }

            onEnemy ??= ReadEnemy(caster);
            var target = Plugin.ObjectTable.SearchByEntityId(targetId) as IBattleChara;
            m.Hits.Add(new Hit
            {
                Seen = new HitSeen(now, action, caster.Name.TextValue, damage < 0 ? 0 : (uint)Math.Min(damage, uint.MaxValue)),
                Effects = target != null ? Read(target) : null,
                OnEnemy = onEnemy,
            });
            if (m.Hits.Count > 10)
                m.Hits.RemoveAt(0);
        }
    }
}
