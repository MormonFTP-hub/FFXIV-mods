using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Game.DutyState;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using WipeTally.Windows;

namespace WipeTally;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IPartyList PartyList { get; private set; } = null!;
    [PluginService] internal static IDutyState DutyState { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider GameInterop { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private const string CommandName = "/wipetally";
    private const string AltCommand = "/wipes";
    private const string ChatTag = "Wipe Tally";

    /// <summary>A pull that ended this long ago can still be opened with a right-click to mark a mistake.</summary>
    private const long RecentPullMs = 10 * 60 * 1000;

    public Configuration Configuration { get; }
    public TallyBook Book { get; }

    private readonly string bookFile;
    private readonly WipeDetector detector = new();
    private readonly DeathTracker deathTracker;
    private readonly Predictor predictor;
    private readonly WindowSystem windowSystem = new("WipeTally");
    private readonly MainWindow mainWindow;
    private readonly AskWindow askWindow;
    private readonly OverlayWindow overlayWindow;
    private readonly Dictionary<TallyScope, (int Revision, uint Territory, long Minute, Tally Tally)> tallies = new();

    // Set by the duty's own events, read on the next frame.
    private volatile bool dutyWiped;
    private volatile bool dutyCompleted;

    // The record of the pull that is running or just ended. Until someone is picked in it, or the pull wipes, it is
    // a draft that is not in the book (Id 0).
    private WipeRecord? pullRecord;
    private int pullSeen;
    private int deathsSeen;
    private long lastCombat = long.MinValue / 2;

    // For "mb" in party chat: when the last pull was over, and the record of the one before the running one.
    private long pullEnded = long.MinValue / 2;
    private (WipeRecord? Record, long Ended) previous = (null, long.MinValue / 2);

    /// <summary>Said this long after a pull it is still about that pull, and this early in the next one it is about the last.</summary>
    private const long AboutLastPullMs = 130_000;
    private const long NewPullMs = 25_000;

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        bookFile = Path.Combine(PluginInterface.GetPluginConfigDirectory(), "wipes.json");
        Book = TallyBook.Load(bookFile);
        predictor = new Predictor(PluginInterface.GetPluginConfigDirectory());
        deathTracker = new DeathTracker();
        deathTracker.Recorder.Finished += predictor.Learn;

        Theme.Use(Configuration.Look);
        mainWindow = new MainWindow(this);
        askWindow = new AskWindow(this);
        overlayWindow = new OverlayWindow(this);
        windowSystem.AddWindow(mainWindow);
        windowSystem.AddWindow(askWindow);
        windowSystem.AddWindow(overlayWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Wipe Tally. \"/wipetally who\" (open the who-was-at-fault box), \"add\" (log a wipe now and ask who), \"undo\" (take the last wipe back), " +
                          "\"new\" (start a new session), \"move\" / \"lock\" (the small counter), \"hide\" / \"show\".",
        });
        CommandManager.AddHandler(AltCommand, new CommandInfo(OnCommand) { HelpMessage = "Same as /wipetally." });

        DutyState.DutyWiped += OnDutyWiped;
        DutyState.DutyCompleted += OnDutyCompleted;
        Framework.Update += OnUpdate;
        ChatGui.ChatMessage += OnChat;
        PluginInterface.UiBuilder.Draw += windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleMainUi;
    }

    public void Dispose()
    {
        Framework.Update -= OnUpdate;
        DutyState.DutyWiped -= OnDutyWiped;
        DutyState.DutyCompleted -= OnDutyCompleted;
        ChatGui.ChatMessage -= OnChat;
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleMainUi;
        CommandManager.RemoveHandler(CommandName);
        CommandManager.RemoveHandler(AltCommand);
        windowSystem.RemoveAllWindows();
        deathTracker.Dispose();
        deathTracker.Recorder.Finish();
    }

    public void ToggleMainUi() => mainWindow.Toggle();

    public static uint Territory => ClientState.TerritoryType;

    public static bool InDuty() =>
        Condition[ConditionFlag.BoundByDuty] || Condition[ConditionFlag.BoundByDuty56] || Condition[ConditionFlag.BoundByDuty95];

    /// <summary>The duty you are in, or the zone outside one.</summary>
    public static string PlaceName()
    {
        var territory = DataManager.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(ClientState.TerritoryType);
        var duty = territory?.ContentFinderCondition.ValueNullable?.Name.ExtractText() ?? "";
        if (duty.Length > 0)
            return char.ToUpperInvariant(duty[0]) + duty[1..];
        return territory?.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
    }

    /// <summary>The counts for a view; counted again only when something changed.</summary>
    public Tally TallyFor(TallyScope scope)
    {
        var now = DateTime.Now;
        var minute = now.Ticks / TimeSpan.TicksPerMinute;
        if (tallies.TryGetValue(scope, out var cached) && cached.Revision == Book.Revision && cached.Territory == Territory
            && cached.Minute == minute)
            return cached.Tally;

        var tally = Book.Count(scope, now, Territory, Configuration.SessionGapHours);
        tallies[scope] = (Book.Revision, Territory, minute, tally);
        return tally;
    }

    public static string ScopeName(TallyScope scope) => scope switch
    {
        TallyScope.Session => "This session",
        TallyScope.ThisDuty => "This duty",
        _ => "All time",
    };

    /// <summary>True for the record of the pull that is running or just ended.</summary>
    public bool IsPullRecord(WipeRecord record) => record == pullRecord;

    /// <summary>
    /// Open the box by hand (a right-click on the counter, or /wipetally who): for the pull that is running or just
    /// ended, else for the last thing logged.
    /// </summary>
    public void OpenFaultBox()
    {
        var recent = detector.PullRunning
                     || (deathTracker.DeathCount > 0 && Environment.TickCount64 - lastCombat < RecentPullMs);
        if (pullRecord is { Id: 0 } && !recent)
            pullRecord = null;

        var record = PullRecord(recent) ?? (Book.Records.Count > 0 ? Book.Records[^1] : null);
        if (record == null)
        {
            ChatGui.Print("Nothing to mark yet: no pull is running and nothing has been logged.", ChatTag);
            return;
        }

        askWindow.Show(record, false);
    }

    /// <summary>Have the pull judged for this record; the answer comes in a moment later (see <see cref="OnUpdate"/>).</summary>
    private void AskPredictor(WipeRecord record) =>
        predictor.Judge(deathTracker.Recorder.Log, Book, verdict => judged.Enqueue((record, verdict)));

    private readonly System.Collections.Concurrent.ConcurrentQueue<(WipeRecord Record, Verdict Verdict)> judged = new();

    /// <summary>The record of the running pull; made as a draft when there is none yet.</summary>
    private WipeRecord? PullRecord(bool create)
    {
        if (pullRecord != null || !create)
            return pullRecord;

        var start = detector.PullStart;
        pullRecord = new WipeRecord
        {
            Time = DateTime.Now,
            Duty = PlaceName(),
            Territory = Territory,
            PullSeconds = start >= 0 ? (int)((Environment.TickCount64 - start) / 1000) : 0,
            Party = PartyNow(),
            Deaths = deathTracker.Deaths(),
            NoWipe = true,
        };
        AskPredictor(pullRecord);
        return pullRecord;
    }

    /// <summary>
    /// The box was filled in. A wipe is saved as it is. A pull that was no wipe is kept only when someone was picked
    /// or something was written; it counts as a mistake.
    /// </summary>
    public void Keep(WipeRecord record)
    {
        record.Answered = true;
        var empty = record.Blamed.Count == 0 && record.Note.Length == 0;
        if (record.Id == 0)
        {
            if (empty)
                return;
            Book.Adopt(record, DateTime.Now, Configuration.SessionGapHours);
        }
        else if (record.NoWipe && empty)
        {
            Book.Remove(record);
        }

        SaveBook();
    }

    /// <summary>A pull the plugin did not see as a wipe was one after all.</summary>
    public void CountAsWipe(WipeRecord record)
    {
        record.NoWipe = false;
        record.ByHand = true;
        Book.Adopt(record, DateTime.Now, Configuration.SessionGapHours);
        SaveBook();
    }

    /// <summary>Call after changing a wipe: counts again and writes the file.</summary>
    public void SaveBook()
    {
        Book.Touch();
        try
        {
            Book.Save(bookFile);
        }
        catch (Exception e)
        {
            Log.Error(e, "Could not save the wipes");
        }
    }

    /// <summary>Open the "who was at fault?" box for a wipe (a new one, or an old one to change).</summary>
    public void Ask(WipeRecord record, bool fromWipe = false) => askWindow.Show(record, fromWipe);

    /// <summary>Log a wipe now, with the party as it is, and ask who.</summary>
    public WipeRecord AddWipe(int pullSeconds, bool byHand)
    {
        WipeRecord record;
        if (pullRecord is { NoWipe: true } marked && (!byHand || detector.PullRunning || marked.Id == 0))
        {
            // Mistakes were already marked in this pull (or its box is open): they become this wipe.
            record = marked;
            record.NoWipe = false;
            record.ByHand = byHand;
            if (pullSeconds > 0)
                record.PullSeconds = pullSeconds;
            foreach (var person in PartyNow().Where(p => record.Party.All(q => q.Key != p.Key)))
                record.Party.Add(person);
            if (record.Id == 0)
                Book.Adopt(record, DateTime.Now, Configuration.SessionGapHours);
            else
                record.Time = DateTime.Now;
        }
        else
        {
            record = Book.Add(DateTime.Now, PlaceName(), Territory, pullSeconds, PartyNow(), byHand, Configuration.SessionGapHours);
        }

        record.Deaths = deathTracker.Deaths();
        pullRecord = record;
        SaveBook();
        AskPredictor(record);
        if (byHand || Configuration.AskOnWipe)
            Ask(record, !byHand);
        return record;
    }

    public void RemoveWipe(WipeRecord record)
    {
        askWindow.Forget(record);
        Book.Remove(record);
        if (pullRecord == record)
            pullRecord = null;
        SaveBook();
    }

    public void StartSession()
    {
        Book.StartSession(DateTime.Now);
        SaveBook();
    }

    public void ClearAll()
    {
        askWindow.IsOpen = false;
        pullRecord = null;
        Book.Clear();
        SaveBook();
    }

    /// <summary>Everyone in your party right now (just you when you are alone).</summary>
    public static List<Person> PartyNow()
    {
        var party = new List<Person>();
        foreach (var member in PartyList)
        {
            var name = member.Name.TextValue;
            if (name.Length == 0)
                continue;
            party.Add(new Person
            {
                Name = name,
                World = member.World.ValueNullable?.Name.ExtractText() ?? "",
                Job = member.ClassJob.ValueNullable?.Abbreviation.ExtractText() ?? "",
            });
        }

        if (party.Count == 0 && ObjectTable.LocalPlayer is { } me)
        {
            party.Add(new Person
            {
                Name = me.Name.TextValue,
                World = me.HomeWorld.ValueNullable?.Name.ExtractText() ?? "",
                Job = me.ClassJob.ValueNullable?.Abbreviation.ExtractText() ?? "",
            });
        }

        return party;
    }

    /// <summary>True when everyone in the party who is here with you is dead.</summary>
    private static bool PartyAllDead()
    {
        if (PartyList.Length == 0)
            return ObjectTable.LocalPlayer is { } me && me.MaxHp > 0 && me.CurrentHp == 0;

        var here = 0;
        foreach (var member in PartyList)
        {
            if (member.MaxHP == 0 || member.Territory.RowId != ClientState.TerritoryType)
                continue;
            here++;
            if (member.CurrentHP > 0)
                return false;
        }

        return here > 0;
    }

    private const uint TheUnendingCoil = 733;

    private void OnDutyWiped(IDutyStateEventArgs args) => dutyWiped = true;

    private void OnDutyCompleted(IDutyStateEventArgs args) => dutyCompleted = true;

    private void OnUpdate(IFramework framework)
    {
        var now = Environment.TickCount64;
        var inCombat = Condition[ConditionFlag.InCombat];
        var inDuty = InDuty();
        var watching = inDuty || !Configuration.OnlyInDuties;

        // In an alliance raid your own party lying dead is not a wipe; there, only the duty's own sign counts.
        // Nor in The Unending Coil of Bahamut, where Teraflare kills everyone as part of the fight.
        var watchDeaths = watching && Configuration.CountAllDead && !PartyList.IsAlliance && Territory != TheUnendingCoil;
        var allDead = watching && PartyAllDead();

        deathTracker.Update(now, detector.PullNumber, detector.PullStart, detector.PullRunning, watching);

        while (judged.TryDequeue(out var answer))
        {
            answer.Record.Guess = answer.Verdict;
            if (answer.Record.Id > 0)
                SaveBook();
            Log.Information($"Likely cause of {(answer.Record.Id > 0 ? $"wipe {answer.Record.Id}" : "the deaths so far")}: {answer.Verdict.Cause} at {answer.Verdict.AtSeconds} s, attack {answer.Verdict.Attack:X}");
        }

        if (dutyCompleted)
        {
            dutyCompleted = false;
            detector.OnDutyCompleted();
        }

        if (detector.PullRunning && detector.PullNumber == pullSeen)
            pullEnded = now;
        var pull = detector.Update(now, inCombat, allDead, watchDeaths, Territory);
        if (dutyWiped)
        {
            dutyWiped = false;
            pull ??= detector.OnDutyWiped(now);
        }

        if (inCombat)
            lastCombat = now;

        var deathCount = deathTracker.DeathCount;
        var newPull = detector.PullNumber != pullSeen;
        if (newPull)
        {
            // The next pull started: the record of the last one is finished, and a box left open for it goes away
            // (what was ticked in it is kept), unless you are filling it in for an older wipe.
            pullSeen = detector.PullNumber;
            previous = (pullRecord, pullEnded);
            if (Configuration.CloseOnPull)
                askWindow.OnPullStarted();
            pullRecord = null;
        }
        else if (pullRecord != null)
        {
            // Deaths keep coming in while the box is open, and people who fall after a wipe was called still
            // belong to that wipe.
            if (deathCount != pullRecord.Deaths.Count)
            {
                pullRecord.Deaths = deathTracker.Deaths();
                AskPredictor(pullRecord);
                if (pullRecord.Id > 0)
                    SaveBook();
            }

            if (pullRecord.NoWipe && inCombat && detector.PullRunning && detector.PullStart >= 0)
                pullRecord.PullSeconds = (int)((now - detector.PullStart) / 1000);
        }

        if (pull.HasValue)
        {
            var record = AddWipe(pull.Value, false);
            Log.Information($"Wipe {record.Id} in {record.Duty} after {record.PullSeconds} s, party of {record.Party.Count}, {record.Deaths.Count} deaths noted");
        }
        else if (!newPull && deathCount > deathsSeen && Configuration.AskOnDeath && detector.PullRunning)
        {
            // Someone died and the pull goes on: bring the box up for this pull, unless you have it open for an
            // older wipe.
            var record = PullRecord(true)!;
            if (!askWindow.IsOpen || askWindow.Showing == record || askWindow.OpenedByItself)
                askWindow.Show(record, true);
        }

        deathsSeen = deathCount;
    }

    /// <summary>Party chat only, read as it comes by: whether somebody says it was them. What was written is not kept.</summary>
    private void OnChat(IHandleableChatMessage message)
    {
        if (!Configuration.ListenForMyBad || message.LogKind is not (XivChatType.Party or XivChatType.CrossParty))
            return;
        var said = OwnUp.Read(message.Message.TextValue);
        if (said == Owning.None)
            return;

        var now = Environment.TickCount64;
        var early = detector.PullRunning && detector.PullStart >= 0 && now - detector.PullStart < NewPullMs;
        var record = detector.PullRunning && !early ? PullRecord(deathTracker.DeathCount > 0)
            : early ? (now - previous.Ended < AboutLastPullMs ? previous.Record : null)
            : now - pullEnded < AboutLastPullMs ? pullRecord : null;
        var sender = message.Sender.TextValue;
        if (record?.Party.FirstOrDefault(p => p.Name.Length > 0 && sender.Contains(p.Name, StringComparison.Ordinal)) is not { } who)
            return;

        var list = said == Owning.Clear ? record.OwnedUp : record.SaidSorry;
        if (list.Contains(who.Key))
            return;
        list.Add(who.Key);
        Log.Information($"{who.Job} {(said == Owning.Clear ? "owned up to" : "said sorry after")} {(record.Id > 0 ? $"wipe {record.Id}" : "this pull")}");
        if (said == Owning.Clear && !record.Answered && !askWindow.TickFor(record, who.Key) && !record.Blamed.Contains(who.Key))
            record.Blamed.Add(who.Key);
        if (record.Id > 0)
            SaveBook();
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "add":
            case "wipe":
                AddWipe(0, true);
                break;
            case "undo":
                if (Book.Records.Count == 0)
                {
                    ChatGui.Print("There is no wipe to take back.", ChatTag);
                }
                else
                {
                    var last = Book.Records[^1];
                    RemoveWipe(last);
                    ChatGui.Print($"Took back the wipe from {last.Time:HH:mm}" + (last.Duty.Length > 0 ? $" in {last.Duty}." : "."), ChatTag);
                }

                break;
            case "new":
                StartSession();
                ChatGui.Print("New session: the counter starts from zero. Older wipes stay under \"All time\".", ChatTag);
                break;
            case "move":
            case "unlock":
                Configuration.ShowOverlay = true;
                Configuration.LockOverlay = false;
                Configuration.Save();
                ChatGui.Print("Drag the small counter where you want it, then type /wipetally lock.", ChatTag);
                break;
            case "lock":
                Configuration.LockOverlay = true;
                Configuration.Save();
                break;
            case "hide":
                Configuration.ShowOverlay = false;
                Configuration.Save();
                break;
            case "show":
                Configuration.ShowOverlay = true;
                Configuration.Save();
                break;
            case "ask":
            case "who":
            case "fault":
                OpenFaultBox();
                break;
            default:
                ToggleMainUi();
                break;
        }
    }
}
