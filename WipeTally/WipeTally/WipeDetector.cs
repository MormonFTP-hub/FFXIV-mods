namespace WipeTally;

/// <summary>
/// Decides when a wipe happened, from what the game shows each frame. Plain logic: knows nothing about the game.
///
/// Two signs count as a wipe:
///  - the duty itself says so (the screen fades and the fight resets): <see cref="OnDutyWiped"/>;
///  - everyone in the party has been dead for a few seconds: <see cref="Update"/>.
/// Both usually happen for the same wipe; it is counted once.
/// </summary>
public sealed class WipeDetector
{
    /// <summary>Fighting that starts again this soon after it stopped is the same pull (a cutscene between phases).</summary>
    public const long SamePullMs = 15_000;

    /// <summary>Everyone has to stay dead this long. Leaves room for a raise that was already on its way.</summary>
    public const long AllDeadMs = 5_000;

    private bool inCombat;
    private bool pullOpen;
    private bool wiped;
    private long pullStart = -1;
    private long combatEnd;
    private long deadSince = -1;
    private uint territory;

    /// <summary>Goes up each time a new pull starts.</summary>
    public int PullNumber { get; private set; }

    /// <summary>A pull is going on and has not been counted as a wipe.</summary>
    public bool PullRunning => pullOpen;

    /// <summary>When the running pull started on the caller's clock, or -1 when no pull is running.</summary>
    public long PullStart => pullStart;

    /// <summary>
    /// Call every frame. Returns the length of the pull in seconds when a wipe was just seen, else null.
    /// </summary>
    /// <param name="now">A clock in milliseconds.</param>
    /// <param name="inCombatNow">You are in a fight.</param>
    /// <param name="allDead">Everyone in the party is dead.</param>
    /// <param name="watchDeaths">Whether "everyone is dead" may count as a wipe here.</param>
    /// <param name="territoryNow">The zone you are in.</param>
    public int? Update(long now, bool inCombatNow, bool allDead, bool watchDeaths, uint territoryNow)
    {
        if (territoryNow != territory)
        {
            territory = territoryNow;
            Reset();
        }

        if (inCombatNow && !inCombat)
        {
            if (!pullOpen || pullStart < 0 || now - combatEnd > SamePullMs)
            {
                pullStart = now;
                PullNumber++;
            }

            pullOpen = true;
            wiped = false;
            deadSince = -1;
        }
        else if (!inCombatNow && inCombat)
        {
            combatEnd = now;
        }

        inCombat = inCombatNow;

        // The fight ended and people are standing: it was won, or left.
        if (pullOpen && !inCombat && !allDead && now - combatEnd > SamePullMs)
            pullOpen = false;

        if (!watchDeaths || !pullOpen || wiped || !allDead)
        {
            deadSince = -1;
            return null;
        }

        if (deadSince < 0)
        {
            deadSince = now;
            return null;
        }

        return now - deadSince >= AllDeadMs ? Fire(now) : null;
    }

    /// <summary>The duty reported a wipe. Returns the pull length in seconds, or null when it was counted already.</summary>
    public int? OnDutyWiped(long now) => wiped ? null : Fire(now);

    /// <summary>The duty was cleared: whatever was going on is over.</summary>
    public void OnDutyCompleted()
    {
        pullOpen = false;
        pullStart = -1;
        deadSince = -1;
    }

    private void Reset()
    {
        inCombat = false;
        pullOpen = false;
        wiped = false;
        pullStart = -1;
        deadSince = -1;
    }

    private int Fire(long now)
    {
        var seconds = pullStart >= 0 ? (int)((now - pullStart) / 1000) : 0;
        wiped = true;
        pullOpen = false;
        pullStart = -1;
        deadSince = -1;
        return seconds;
    }
}
