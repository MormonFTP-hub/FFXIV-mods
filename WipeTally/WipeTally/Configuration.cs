using System;
using Dalamud.Configuration;

namespace WipeTally;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;

    /// <summary>Show the "who was at fault?" box after a wipe. Off: wipes are still counted.</summary>
    public bool AskOnWipe { get; set; } = true;

    /// <summary>Clicking a name saves right away (one person per wipe). Off: tick any number, then Save.</summary>
    public bool OneClick { get; set; } = false;

    /// <summary>Put the box away when the next pull starts. The wipe stays counted and can be filled in later.</summary>
    public bool CloseOnPull { get; set; } = true;

    /// <summary>Show the deaths of the pull in the box: what hit, HP left, debuffs, mitigation.</summary>
    public bool ShowDeaths { get; set; } = true;

    /// <summary>How many deaths the box lists before "show all" (the first ones matter most).</summary>
    public int DeathsShown { get; set; } = 6;

    /// <summary>Show who most likely caused the wipe, and why.</summary>
    public bool ShowGuess { get; set; } = true;

    /// <summary>Notice in party chat when somebody says it was them, and tick them.</summary>
    public bool ListenForMyBad { get; set; } = true;

    /// <summary>Open the box for the running pull when someone in the party dies.</summary>
    public bool AskOnDeath { get; set; } = true;

    /// <summary>A right-click on the small counter opens the box.</summary>
    public bool OverlayRightClick { get; set; } = true;

    /// <summary>Only watch for wipes inside duties.</summary>
    public bool OnlyInDuties { get; set; } = true;

    /// <summary>Also count it when everyone in your party is dead (for duties that don't reset by themselves).</summary>
    public bool CountAllDead { get; set; } = true;

    /// <summary>Hours without a wipe after which the next one starts a new session.</summary>
    public float SessionGapHours { get; set; } = 4f;

    // The small counter on screen.
    public bool ShowOverlay { get; set; } = true;
    public bool LockOverlay { get; set; } = false;
    public bool OverlayOnlyInDuties { get; set; } = false;
    public bool OverlayHideWhenEmpty { get; set; } = false;
    public TallyScope OverlayScope { get; set; } = TallyScope.Session;
    public bool OverlayNames { get; set; } = true;
    public bool OverlayFullNames { get; set; } = false;
    public int OverlayRows { get; set; } = 8;
    public float OverlayScale { get; set; } = 1f;
    public float OverlayOpacity { get; set; } = 0.45f;

    /// <summary>How the windows look.</summary>
    public Look Look { get; set; } = Look.Classic;

    /// <summary>What the main window's Tallies tab shows.</summary>
    public TallyScope WindowScope { get; set; } = TallyScope.Session;

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
