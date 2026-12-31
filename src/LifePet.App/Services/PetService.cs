using System.IO;
using System.Windows.Threading;
using LifePet.Core;
using Microsoft.Extensions.Logging;

namespace LifePet.App.Services;

/// <summary>
/// Owns the pet's runtime: persisted state, the core engine, polling of
/// user-added git projects and ChatAgentBridge events, diary writing in the
/// selected language, and saving. No UI logic lives here.
/// </summary>
public interface IPetService
{
    PetState State { get; }
    LifePetSettings Settings { get; }
    PetCondition Condition { get; }
    bool LockActive { get; set; }
    /// <summary>Days since the stalest tracked project's last commit.</summary>
    double? MostStaleProjectDays { get; }
    /// <summary>Last real project/agent activity (commit, patch, build).</summary>
    DateTimeOffset? LastProjectActivityAt { get; }
    /// <summary>Folder of the stalest tracked project, if any.</summary>
    string? MostStaleProjectFolder { get; }
    /// <summary>Last agent activity (bridge event or project file change).</summary>
    DateTimeOffset? LastAgentActivityAt { get; }
    /// <summary>Project files changed on disk (debounced, display name).</summary>
    event Action<string>? ProjectFilesChanged;

    /// <summary>Raised with a localization key + args for the speech bubble.</summary>
    event Action<string, IReadOnlyDictionary<string, string>?>? Message;
    event Action? StateChanged;
    /// <summary>Raised when real activity happens while a lock overlay is up.</summary>
    event Action? RealActivityWhileLocked;
    /// <summary>Every applied activity (commit/focus/patch/build...).</summary>
    event Action<ActivityEvent>? ActivityApplied;

    void Start();
    void Save();
    void ApplyActivity(ActivityEvent e);
    void SimulateNeglectDay();
    void SimulateCommit();
    void AddProjectFolder(string folder);
    void EmergencyUnlock();
    void PollNow();
    void RecordLockStarted(string appName, LockKind kind);
    void RecordLockEnded(string appName, LockKind kind, UnlockTrigger trigger);
    void RecordMischief(MischiefAction action, string detail);
    /// <summary>A whistle reached the pet (Lux sparkle burst, Core).</summary>
    void RecordWhistle();
    /// <summary>Focus session started/stopped (Lux lanterns/hat, Core).</summary>
    void RefreshFocusState(bool focusActive);
    /// <summary>Game world could not be launched: recorded in history and
    /// the diary with the exact error, so the failure is never silent.</summary>
    void RecordGameLaunchFailed(string detail);
    /// <summary>Switches the selected character pack (animal or
    /// non-animal). Core validates and preserves every stat.</summary>
    void SelectCharacter(string characterId);
    /// <summary>Sets the shared pet location (home / outside / sleeping
    /// on an app) and persists it for the Godot game world.</summary>
    void SetLocation(PetLocation location);
    /// <summary>Processes pending shell intents (Godot whistle/send-outside)
    /// through Core rules exactly once. See docs/api-contracts-fa.md.</summary>
    void ProcessIntents();
    /// <summary>Exports the full SQLite history to plain JSON + markdown
    /// files next to state.json (data ownership). Returns the JSON path.</summary>
    string ExportHistory();
    string DiaryPath { get; }
}

public sealed class PetService : IPetService
{
    private readonly ILocalizationService _loc;
    private readonly ILogger<PetService> _logger;
    private readonly PersistedData _data;
    private readonly PetEngine _engine;
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _intentTimer;
    private readonly HistoryStore _history;
    private readonly ProjectWatcherService _watcher;
    private int _diaryWritten;
    private readonly HashSet<string> _staleWarned = new();

    public PetState State => _data.State;
    public LifePetSettings Settings => _data.Settings;
    public PetCondition Condition => State.ConditionAt(DateTimeOffset.Now);
    public bool LockActive { get; set; }
    public double? MostStaleProjectDays { get; private set; }
    public DateTimeOffset? LastProjectActivityAt { get; private set; }
    public string? MostStaleProjectFolder { get; private set; }
    public DateTimeOffset? LastAgentActivityAt { get; private set; }
    public event Action<string>? ProjectFilesChanged;
    public string DiaryPath => PetStore.DefaultDiaryPath;

    public event Action<string, IReadOnlyDictionary<string, string>?>? Message;
    public event Action? StateChanged;
    public event Action? RealActivityWhileLocked;
    public event Action<ActivityEvent>? ActivityApplied;

    public PetService(ILocalizationService loc, ILogger<PetService> logger,
        ProjectWatcherService watcher)
    {
        _loc = loc;
        _logger = logger;
        _watcher = watcher;
        _watcher.ProjectFilesChanged += name =>
        {
            LastAgentActivityAt = DateTimeOffset.Now;
            LastProjectActivityAt = DateTimeOffset.Now;
            ProjectFilesChanged?.Invoke(name);
        };
        _data = PetStore.Load(PetStore.DefaultStatePath);
        _history = new HistoryStore(PetStore.DefaultHistoryDbPath);
        _engine = new PetEngine(_data.State);
        _loc.SetLanguage(_data.Settings.Language);
        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _pollTimer.Tick += (_, _) => Poll();
        // Intents are user-paced (whistle button): answer within a second.
        _intentTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _intentTimer.Tick += (_, _) => ProcessIntents();
    }

    public void Start()
    {
        _engine.Tick(DateTimeOffset.Now);
        FlushDiary();
        ProcessIntents();
        Poll();
        _watcher.Watch(_data.Settings.ProjectFolders);
        _pollTimer.Start();
        _intentTimer.Start();
        Save();
        StateChanged?.Invoke();
    }

    public void Save()
    {
        _data.Settings.Language = _loc.Language;
        try { PetStore.Save(PetStore.DefaultStatePath, _data); }
        catch (Exception ex) { _logger.LogWarning(ex, "Saving pet state failed"); }
    }

    public void ApplyActivity(ActivityEvent e)
    {
        var result = _engine.ApplyActivity(e);
        RecordHistory($"activity.{e.Tag}", result.MessageKey,
            new Dictionary<string, string>
            {
                ["kind"] = e.Kind.ToString(),
                ["source"] = e.Source,
                ["outcome"] = e.Outcome.ToString(),
                ["xp"] = result.XpGained.ToString(),
                ["coins"] = result.CoinsGained.ToString(),
                ["balance"] = State.Coins.ToString(),
            }, e.Timestamp);
        FlushDiary();
        Save();
        Message?.Invoke(result.MessageKey, result.MessageArgs);
        if (e.Kind == ActivityKind.Coding)
        {
            LastProjectActivityAt = DateTimeOffset.Now;
            LastAgentActivityAt = DateTimeOffset.Now;
        }
        ActivityApplied?.Invoke(e);
        if (LockActive && result.XpGained > 0) RealActivityWhileLocked?.Invoke();
        StateChanged?.Invoke();
    }

    public void SimulateNeglectDay()
    {
        // Shift the clocks back a day, then tick: the penalty ladder applies
        // exactly as if a real day of neglect had passed.
        State.LastActivityAt = State.LastActivityAt.AddDays(-1);
        State.LastTickAt = State.LastTickAt.AddDays(-1);
        _engine.Tick(DateTimeOffset.Now);
        FlushDiary();
        Save();
        Message?.Invoke("msg.simulatedDay", null);
        StateChanged?.Invoke();
    }

    public void SimulateCommit() =>
        ApplyActivity(ActivityEvent.Commit("simulation", "simulated commit", DateTimeOffset.Now));

    public void AddProjectFolder(string folder)
    {
        if (!_data.Settings.ProjectFolders.Contains(folder))
            _data.Settings.ProjectFolders.Add(folder);
        // Baseline: existing commits/bridge events are not rewarded retroactively.
        var info = GitProjectProbe.Probe(folder);
        if (info.LastCommitHash is not null)
            _data.LastCommitSeen[folder] = info.LastCommitHash;
        var (_, totalLines) = BridgeEventReader.ReadNew(folder, int.MaxValue);
        _data.BridgeLinesSeen[folder] = totalLines;
        _watcher.Watch(folder);
        Save();
        Message?.Invoke("msg.projectAdded",
            new Dictionary<string, string> { ["name"] = info.DisplayName });
        StateChanged?.Invoke();
    }

    public void EmergencyUnlock()
    {
        _engine.ApplyEmergencyUnlockPenalty(DateTimeOffset.Now);
        RecordHistory("lock.emergencyUnlock", "diary.emergencyUnlock.title");
        FlushDiary();
        Save();
        StateChanged?.Invoke();
    }

    /// <summary>Force a project poll now (the lock overlay's
    /// "check for a new commit" button).</summary>
    public void PollNow() => Poll();

    public void RecordLockStarted(string appName, LockKind kind)
    {
        _engine.RecordLockStarted(appName, kind, DateTimeOffset.Now);
        RecordHistory("lock.started", "diary.lock.title",
            new Dictionary<string, string>
            { ["app"] = appName, ["kind"] = kind.ToString() });
        FlushDiary();
        Save();
    }

    public void RecordLockEnded(string appName, LockKind kind, UnlockTrigger trigger)
    {
        _engine.RecordLockEnded(appName, kind, trigger, DateTimeOffset.Now);
        RecordHistory("lock.ended", "diary.unlock.title",
            new Dictionary<string, string>
            {
                ["app"] = appName, ["kind"] = kind.ToString(),
                ["trigger"] = trigger.ToString(),
            });
        FlushDiary();
        Save();
    }

    public void RecordMischief(MischiefAction action, string detail)
    {
        _engine.RecordMischief(action, detail, DateTimeOffset.Now);
        RecordHistory("mischief", "diary.mischief.title",
            new Dictionary<string, string>
            { ["action"] = action.ToString(), ["detail"] = detail });
        FlushDiary();
        Save();
    }

    public void RecordWhistle()
    {
        _engine.RecordWhistle(DateTimeOffset.Now);
        Save();
        StateChanged?.Invoke();
    }

    public void RefreshFocusState(bool focusActive)
    {
        _engine.RefreshFocusState(focusActive, DateTimeOffset.Now);
        Save();
        StateChanged?.Invoke();
    }

    public void RecordGameLaunchFailed(string detail)
    {
        RecordHistory("game.launchFailed", "diary.gameLaunchFailed.title",
            new Dictionary<string, string> { ["detail"] = detail });
        var now = DateTimeOffset.Now;
        var markdown =
            $"## {now:yyyy-MM-dd HH:mm} — {_loc.Format("diary.gameLaunchFailed.title")}\n\n" +
            $"{_loc.Format("diary.gameLaunchFailed.text", new Dictionary<string, string> { ["name"] = State.Name, ["detail"] = detail })}\n\n";
        try { DiaryWriter.Append(DiaryPath, markdown, _loc.Format("diary.header")); }
        catch (Exception ex) { _logger.LogWarning(ex, "Writing diary failed"); }
    }

    public void SelectCharacter(string characterId)
    {
        if (!CharacterRegistry.TrySwitch(
                _data.State, characterId, _loc.Language, out var definition))
            return;
        RecordHistory("character.selected", "game.character.selected",
            new Dictionary<string, string> { ["character"] = definition.Id });
        Save();
        // Bubble = the character's own greeting (personality
        // reaction), not a system notification repeated as speech.
        Message?.Invoke($"character.{definition.Id}.greeting",
            new Dictionary<string, string>());
        StateChanged?.Invoke();
    }

    public void SetLocation(PetLocation location)
    {
        if (_data.State.Location == location) return;
        _data.State.Location = location;
        RecordHistory("location.changed", "game.location",
            new Dictionary<string, string> { ["location"] = location.ToString() });
        Save();
        StateChanged?.Invoke();
    }

    /// <summary>
    /// The brain side of the intent contract: read intents.jsonl, apply
    /// Core rules exactly once per intent id, persist the last result in
    /// state.json for the shell to display. Shells never compute rules.
    /// </summary>
    public void ProcessIntents()
    {
        try
        {
            if (!File.Exists(PetStore.DefaultIntentsPath)) return;
            var lines = File.ReadAllLines(PetStore.DefaultIntentsPath);
            var before = _data.State.Location;
            var results = IntentProcessor.Process(
                _data.State, lines, _data.ProcessedIntentIds,
                DateTimeOffset.Now, _loc.Language);
            if (results.Count == 0) return;

            foreach (var result in results)
            {
                _data.LastIntentResult = result;
                RecordHistory($"intent.{result.Type}", result.ReasonKey,
                    new Dictionary<string, string>
                    {
                        ["accepted"] = result.Accepted.ToString(),
                        ["location"] = result.Location.ToString(),
                        ["coins"] = result.Coins.ToString(),
                        ["item"] = result.ItemId ?? "",
                        ["activity"] = result.ActivityId ?? "",
                    }, result.ProcessedAt, dedupeKey: $"intent:{result.IntentId}");
            }
            if (_data.State.Location != before)
                RecordHistory("location.changed", "game.location",
                    new Dictionary<string, string>
                    { ["location"] = _data.State.Location.ToString() });
            Save();
            Message?.Invoke(results[^1].ReasonKey, null);
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Processing shell intents failed");
        }
    }

    public string ExportHistory()
    {
        var json = _history.ExportJson(PetStore.DefaultHistoryExportJsonPath);
        _history.ExportMarkdown(PetStore.DefaultHistoryExportMarkdownPath);
        return json;
    }

    private void RecordHistory(string type, string detailKey,
        IReadOnlyDictionary<string, string>? parameters = null,
        DateTimeOffset? at = null, string? dedupeKey = null)
    {
        try { _history.Record(type, detailKey, parameters, at, dedupeKey); }
        catch (Exception ex) { _logger.LogWarning(ex, "Recording history failed"); }
    }

    private void Poll()
    {
        ProcessIntents();
        var now = DateTimeOffset.Now;
        _engine.Tick(now);
        MostStaleProjectDays = null;
        MostStaleProjectFolder = null;
        foreach (var folder in _data.Settings.ProjectFolders.ToList())
        {
            try { PollProject(folder, now); }
            catch (Exception ex) { _logger.LogWarning(ex, "Polling {Folder} failed", folder); }
        }
        FlushDiary();
        Save();
        StateChanged?.Invoke();
    }

    private void PollProject(string folder, DateTimeOffset now)
    {
        var info = GitProjectProbe.Probe(folder);
        if (info.IsGitRepo && info.LastCommitHash is not null)
        {
            var seen = _data.LastCommitSeen.GetValueOrDefault(folder);
            if (seen is not null && seen != info.LastCommitHash &&
                info.LastCommitAt is { } commitAt)
            {
                var wasStale = _staleWarned.Contains(folder);
                _staleWarned.Remove(folder);
                ApplyActivity(ActivityEvent.Commit(info.DisplayName,
                    info.LastCommitMessage ?? "", commitAt, returnToStale: wasStale));
            }
            _data.LastCommitSeen[folder] = info.LastCommitHash;

            var staleDays = info.DaysStale(now);
            if (MostStaleProjectDays is null || staleDays > MostStaleProjectDays)
            {
                MostStaleProjectDays = staleDays;
                MostStaleProjectFolder = folder;
            }
            if (info.DirtyFileCount > 0)
                LastProjectActivityAt = now; // uncommitted work in progress
            if (staleDays >= 3 && _staleWarned.Add(folder))
            {
                Message?.Invoke("msg.staleProject", new Dictionary<string, string>
                {
                    ["name"] = info.DisplayName,
                    ["days"] = ((int)staleDays).ToString(),
                });
            }
        }

        var skip = _data.BridgeLinesSeen.GetValueOrDefault(folder);
        var (events, total) = BridgeEventReader.ReadNew(folder, skip);
        _data.BridgeLinesSeen[folder] = total;
        foreach (var e in events) ApplyActivity(e);
    }

    /// <summary>Renders new engine diary entries in the selected language and
    /// appends them to LifePet-Diary.md.</summary>
    private void FlushDiary()
    {
        while (_diaryWritten < _engine.DiaryEntries.Count)
        {
            var entry = _engine.DiaryEntries[_diaryWritten++];
            RecordHistory("diary", entry.TitleKey, entry.Args, entry.Timestamp,
                dedupeKey: $"diary:{entry.Timestamp:o}:{entry.TitleKey}");
            var markdown =
                $"## {entry.Timestamp:yyyy-MM-dd HH:mm} — {_loc.Format(entry.TitleKey, entry.Args)}\n\n" +
                $"{_loc.Format(entry.TextKey, entry.Args)}\n\n";
            try { DiaryWriter.Append(DiaryPath, markdown, _loc.Format("diary.header")); }
            catch (Exception ex) { _logger.LogWarning(ex, "Writing diary failed"); }
        }
    }
}
