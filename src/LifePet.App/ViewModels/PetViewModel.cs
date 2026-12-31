using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LifePet.App.Services;
using LifePet.App.Views;
using LifePet.Core;
using Microsoft.Extensions.Logging;
using ActivityEvent = LifePet.Core.ActivityEvent;

namespace LifePet.App.ViewModels;

/// <summary>
/// Presentation logic for the desktop pet. All user-facing text comes from
/// <see cref="ILocalizationService"/>; no hard-coded sentences here.
/// </summary>
public sealed partial class PetViewModel : ObservableObject
{
    private readonly IPetService _pet;
    private readonly ISoundService _sound;
    private readonly IDialogService _dialogs;
    private readonly IActiveWindowProbe _windowProbe;
    private readonly ILogger<PetViewModel> _logger;
    private readonly DispatcherTimer _blinkTimer;
    private readonly DispatcherTimer _foregroundTimer;
    private DispatcherTimer? _focusTimer;
    private LockOverlayWindow? _lockOverlay;
    private LockOverlayViewModel? _lockOverlayVm;
    private LockKind _lockKind;
    private string _lockedAppName = "";
    private string? _foregroundProcess;
    private DateTimeOffset _foregroundSince = DateTimeOffset.Now;
    private DateTimeOffset? _lastUnlockAt;
    private SettingsWindow? _settingsWindow;
    private readonly DispatcherTimer _walkTimer;
    private DateTimeOffset? _lastMischiefAt;
    private DateTimeOffset _lastFileChangeBubbleAt = DateTimeOffset.MinValue;
    private TimeSpan _lastIdleTime = TimeSpan.Zero;
    private DateTimeOffset _awakeUntil = DateTimeOffset.MinValue;
    private readonly Random _random = new();
    private PetLocation _previousLocation = PetLocation.OutsideDesktop;
    private DateTimeOffset _hideBodyUntil = DateTimeOffset.MinValue;
    private DispatcherTimer? _bodyRevealTimer;

    /// <summary>Window animates these body reactions (walk/jump/shake...).</summary>
    public event Action<PetReaction>? ReactionRequested;

    /// <summary>Set by the window while the user drags the pet.</summary>
    public bool IsDragging { get; set; }

    /// <summary>Core's roaming gate (v0.0.9): the window asks before and
    /// during every trip, so dragging/locking/sleep/sickness stops it.</summary>
    public bool RoamingAllowed => RoamPlanner.CanRoam(new RoamContext(
        MovementEnabled: _pet.Settings.MovementEnabled,
        IsDragging: IsDragging,
        LockActive: _lockOverlay is not null,
        VisualState: VisualState,
        Condition: _pet.Condition,
        Location: _pet.State.Location));

    public ILocalizationService Loc { get; }

    [ObservableProperty] private string _bubbleText = "";
    [ObservableProperty] private string _statsLine = "";
    [ObservableProperty] private string _statsDetail = "";
    [ObservableProperty] private Brush _bodyBrush = Brushes.LightGreen;
    [ObservableProperty] private double _eyeScaleY = 1;
    [ObservableProperty] private Geometry _mouthGeometry =
        Geometry.Parse("M 0,0 Q 10,10 20,0");
    [ObservableProperty] private string _statusGlyph = "";
    [ObservableProperty] private PetVisualState _visualState = PetVisualState.Normal;
    [ObservableProperty] private bool _pawVisible;

    /// <summary>Selected character pack id; the window rebuilds the
    /// vector art whenever this (or condition/visual state) changes.</summary>
    [ObservableProperty] private string _characterId = CharacterRegistry.DefaultId;
    [ObservableProperty] private PetCondition _conditionValue = PetCondition.Happy;

    /// <summary>Lux's magic sparkle burst: Core-timed (whistle/commit/
    /// mischief/focus), refreshed from state, never ambient.</summary>
    [ObservableProperty] private bool _sparklesVisible;

    /// <summary>Lux ability levels from Core for the art renderer.</summary>
    [ObservableProperty] private CharacterArt.LuxArt _luxArt = new();

    /// <summary>True until the user answers the first-run character
    /// card picker (existing installs without a choice are asked once).</summary>
    public bool NeedsCharacterChoice => !_pet.State.CharacterChosen;

    public bool IsLux => CharacterId == "lux";

    /// <summary>True while the pet is inside its house in the game world;
    /// the desktop character hides and only the tray icon stays.</summary>
    [ObservableProperty] private bool _isAtHome;
    [ObservableProperty] private double _pawOffsetY;

    public FlowDirection FlowDirection => Loc.FlowDirection;

    public bool IsHardcore
    {
        get => _pet.State.Hardcore;
        set
        {
            if (value == _pet.State.Hardcore) return;
            if (value && !_dialogs.Confirm(
                    Loc.Format("msg.hardcoreWarningTitle"),
                    Loc.Format("msg.hardcoreWarning")))
            {
                OnPropertyChanged(); // revert the checkmark
                return;
            }
            _pet.State.Hardcore = value;
            _pet.Save();
            Say(value ? "msg.hardcoreOn" : "msg.hardcoreOff");
            OnPropertyChanged();
        }
    }

    public bool SoundOn
    {
        get => _pet.Settings.SoundEnabled;
        set
        {
            _pet.Settings.SoundEnabled = value;
            _sound.Enabled = value;
            _pet.Save();
            OnPropertyChanged();
        }
    }

    public bool MovementOn
    {
        get => _pet.Settings.MovementEnabled;
        set
        {
            _pet.Settings.MovementEnabled = value;
            _pet.Save();
            OnPropertyChanged();
        }
    }

    public bool MischiefOn
    {
        get => _pet.Settings.MischiefEnabled;
        set
        {
            _pet.Settings.MischiefEnabled = value;
            _pet.Save();
            OnPropertyChanged();
        }
    }

    public PetViewModel(
        IPetService pet,
        ILocalizationService loc,
        ISoundService sound,
        IDialogService dialogs,
        IActiveWindowProbe windowProbe,
        ILogger<PetViewModel> logger)
    {
        _pet = pet;
        Loc = loc;
        _sound = sound;
        _dialogs = dialogs;
        _windowProbe = windowProbe;
        _logger = logger;
        _sound.Enabled = _pet.Settings.SoundEnabled;

        _pet.Message += (key, args) =>
        {
            BubbleText = Loc.Format(key, args);
            switch (key)
            {
                case "msg.buildSuccess": _sound.Play(PetSound.BuildSuccess); break;
                case "msg.commit": _sound.Play(PetSound.Commit); break;
                case "msg.focus": _sound.Play(PetSound.Happy); break;
                case "msg.buildFailed": _sound.Play(PetSound.BuildFailed); break;
            }
        };
        _pet.StateChanged += Refresh;
        _pet.ActivityApplied += OnActivityApplied;
        _pet.ProjectFilesChanged += OnProjectFilesChanged;
        Loc.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(FlowDirection));
            Refresh();
        };

        _blinkTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.4) };
        _blinkTimer.Tick += async (_, _) =>
        {
            // Natural blink phases for the painted eyelids:
            // fast close, short hold, slower open (mirrors Godot).
            EyeScaleY = 0.55;
            PawOffsetY = PawOffsetY == 0 ? -6 : 0; // typing paws while working
            await Task.Delay(60);
            EyeScaleY = 0.1;
            await Task.Delay(70);
            EyeScaleY = 0.55;
            await Task.Delay(80);
            EyeScaleY = _pet.Condition == PetCondition.Dead ? 0.1
                : VisualState == PetVisualState.Sleepy ? 0.35 : 1;
        };
        _blinkTimer.Start();

        // Foreground-app monitor: feeds the Core lock policy every 2s.
        _foregroundTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _foregroundTimer.Tick += (_, _) => MonitorForeground();
        _foregroundTimer.Start();

        // Roaming nudges (v0.0.9): every few seconds ask Core whether the
        // pet may roam; the window then executes a full curved trip across
        // the work area with a look-around pause. Interval varies so the
        // rhythm never feels metronomic.
        _walkTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _walkTimer.Tick += (_, _) =>
        {
            _walkTimer.Interval = TimeSpan.FromSeconds(5 + _random.Next(9));
            if (RoamingAllowed)
                ReactionRequested?.Invoke(PetReaction.Walk);
        };
        _walkTimer.Start();

        Say("msg.idle", new Dictionary<string, string> { ["name"] = _pet.State.Name });
        Refresh();
    }

    [RelayCommand]
    private void Whistle()
    {
        _sound.Play(PetSound.Whistle);
        if (_lockOverlay is not null)
        {
            if (LockPolicy.CanUnlock(_lockKind, UnlockTrigger.Whistle))
            {
                CloseLock(UnlockTrigger.Whistle);
            }
            else
            {
                // Distraction lock: the pet only stirs. Real activity or
                // the emergency button opens it, not the whistle.
                _lockOverlayVm?.SetStatus("lock.whistleStir");
                Say(IsLux && _pet.State.LuxSovereignLock
                    ? "msg.luxSovereignStir" : "msg.whistleStir");
            }
            return;
        }
        if (_pet.State.Location == PetLocation.Home)
        {
            // Whistling on the desktop calls the pet out of its house;
            // Core guarantees the body is visible afterwards.
            var (location, _) =
                LocationRules.WhistleDesktop(_pet.State.Location);
            _pet.SetLocation(location);
            Say("msg.cameOutside");
            Refresh();
            return;
        }
        _awakeUntil = DateTimeOffset.Now.AddMinutes(5);
        _pet.RecordWhistle(); // Lux sparkle burst (Core-timed)
        _sound.Play(PetSound.WhistleResponse);
        if (_pet.Settings.MovementEnabled)
            ReactionRequested?.Invoke(PetReaction.Walk);
        SayFlavor("msg.whistle", "msg.luxWhistle");
        Refresh();
    }

    private void OnActivityApplied(ActivityEvent e)
    {
        if (IsLux && e.Tag == "commit") Say("msg.luxCommit");
        if (IsLux && e.Tag == "build-success") Say("msg.luxBuild");
        if (_pet.Settings.MovementEnabled && !IsDragging)
            ReactionRequested?.Invoke(ReactionMapper.ForActivity(e));
        if (e.Tag == "session-start")
            Say("msg.agentWorking",
                new Dictionary<string, string> { ["source"] = e.Source });
        Refresh();
        if (_lockOverlay is null || _lockKind != LockKind.DistractionLock) return;
        if (e.Tag == "commit" &&
            LockPolicy.CanUnlock(_lockKind, UnlockTrigger.NewCommit))
        {
            CloseLock(UnlockTrigger.NewCommit, celebrate: true);
        }
        else if (e.Tag == "focus-session" &&
                 LockPolicy.CanUnlock(_lockKind, UnlockTrigger.ShortFocusCompleted))
        {
            CloseLock(UnlockTrigger.ShortFocusCompleted, celebrate: true);
        }
    }

    private void OnProjectFilesChanged(string projectName)
    {
        ReactionRequested?.Invoke(PetReaction.Hop);
        var now = DateTimeOffset.Now;
        if (now - _lastFileChangeBubbleAt > TimeSpan.FromSeconds(30) &&
            _lockOverlay is null)
        {
            _lastFileChangeBubbleAt = now;
            Say("msg.filesChanged",
                new Dictionary<string, string> { ["name"] = projectName });
        }
        Refresh();
    }

    private void MaybeMischief()
    {
        if (_lockOverlay is not null || IsDragging) return;
        var now = DateTimeOffset.Now;
        var decision = MischiefPolicy.Decide(new MischiefContext(
            Enabled: _pet.Settings.MischiefEnabled,
            Now: now,
            LastMischiefAt: _lastMischiefAt,
            IdleTime: _lastIdleTime,
            Condition: _pet.Condition,
            MostStaleProjectDays: _pet.MostStaleProjectDays,
            HasStaleProject: _pet.MostStaleProjectFolder is not null,
            FocusSessionActive: _focusTimer is not null,
            LockActive: _lockOverlay is not null), _pet.Settings);
        if (decision.Action == MischiefAction.None) return;
        _lastMischiefAt = now;
        _sound.Play(PetSound.Mischief);
        switch (decision.Action)
        {
            case MischiefAction.OpenStaleProject
                when _pet.MostStaleProjectFolder is { } folder:
                ReactionRequested?.Invoke(PetReaction.Walk);
                OpenPath(folder);
                if (IsLux) Say("msg.luxMischief");
                else Say("msg.mischiefProject", new Dictionary<string, string>
                {
                    ["name"] = System.IO.Path.GetFileName(folder.TrimEnd(
                        System.IO.Path.DirectorySeparatorChar)),
                    ["days"] = ((int)(_pet.MostStaleProjectDays ?? 0)).ToString(),
                });
                _pet.RecordMischief(decision.Action, folder);
                break;
            case MischiefAction.OpenDiary:
                ReactionRequested?.Invoke(PetReaction.Hop);
                OpenDiary();
                Say("msg.mischiefDiary");
                _pet.RecordMischief(decision.Action, "");
                break;
            default: // FakeKeyPress: animation + sound, never a real key
                ReactionRequested?.Invoke(PetReaction.PawPress);
                _sound.Play(PetSound.KeyPress);
                Say("msg.mischiefKey");
                _pet.RecordMischief(decision.Action, "");
                break;
        }
    }

    private void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Mischief open failed");
        }
    }

    private void MonitorForeground()
    {
        _lastIdleTime = _windowProbe.GetIdleTime();
        RefreshVisualState();
        MaybeMischief();
        if (_lockOverlay is not null) return;
        var foreground = _windowProbe.GetForeground();
        var now = DateTimeOffset.Now;
        if (foreground is null)
        {
            _foregroundProcess = null;
            return;
        }
        if (!string.Equals(foreground.ProcessName, _foregroundProcess,
                StringComparison.OrdinalIgnoreCase))
        {
            _foregroundProcess = foreground.ProcessName;
            _foregroundSince = now;
        }
        if (foreground.Bounds.Width < 50 || foreground.Bounds.Height < 50) return;

        var settings = _pet.Settings;
        var context = new LockContext(
            Category: settings.GetAppCategory(foreground.ProcessName),
            ForegroundDuration: now - _foregroundSince,
            IdleTime: _lastIdleTime,
            MostStaleProjectDays: _pet.MostStaleProjectDays,
            FocusSessionActive: _focusTimer is not null,
            Condition: _pet.Condition,
            RecentProjectActivity: _pet.LastProjectActivityAt is { } at &&
                                   now - at < TimeSpan.FromMinutes(10),
            TimeSinceLastUnlock: _lastUnlockAt is { } unlocked
                ? now - unlocked : null);
        var decision = LockPolicy.Decide(context, settings);
        switch (decision.Action)
        {
            case LockAction.LockDistractionApp:
                ShowLock(foreground, LockKind.DistractionLock, decision.ReasonKey);
                break;
            case LockAction.NapOnWorkApp:
                ShowLock(foreground, LockKind.WorkNap, decision.ReasonKey);
                break;
        }
    }

    [RelayCommand]
    private void StartFocus() => StartFocusTimer(_pet.Settings.FocusMinutes);

    private void StartFocusTimer(int minutes)
    {
        if (_focusTimer is not null)
        {
            _lockOverlayVm?.SetStatus("lock.focusAlreadyRunning");
            return;
        }
        _pet.RefreshFocusState(true);
        Say(IsLux ? "msg.luxFocus" : "msg.focusStarted",
            new Dictionary<string, string> { ["minutes"] = minutes.ToString() });
        _focusTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(minutes) };
        _focusTimer.Tick += (_, _) =>
        {
            _focusTimer?.Stop();
            _focusTimer = null;
            _pet.ApplyActivity(ActivityEvent.FocusSession(minutes, DateTimeOffset.Now));
        };
        _focusTimer.Start();
    }

    [RelayCommand]
    private void AddProject()
    {
        var folder = _dialogs.PickFolder();
        if (folder is not null) _pet.AddProjectFolder(folder);
    }

    [RelayCommand]
    private void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(new SettingsViewModel(_pet, Loc));
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    [RelayCommand]
    private void SimulateDay() => _pet.SimulateNeglectDay();

    [RelayCommand]
    private void SimulateCommit() => _pet.SimulateCommit();

    [RelayCommand]
    private void OpenDiary()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_pet.DiaryPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Opening diary failed");
        }
    }

    [RelayCommand]
    private void ExportHistory()
    {
        try
        {
            var path = _pet.ExportHistory();
            Say("msg.historyExported");
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Exporting history failed");
        }
    }

    [RelayCommand]
    private void OpenGame()
    {
        // The game world is a separate Godot program sharing state.json.
        // Opening it does not teleport the pet: if the pet is outside, the
        // house is empty and the in-game whistle calls it home.
        var launch = FindGameLaunch();
        if (launch is null)
        {
            // Never a vague dead end: say exactly where Godot was
            // expected and offer to pick the file by hand (saved for
            // next time).
            var expected = GameLocator.ExpectedGodotFolder(
                AppContext.BaseDirectory, Environment.CurrentDirectory, File.Exists);
            Say("msg.gameMissing", new Dictionary<string, string>
                { ["path"] = expected });
            var pick = _dialogs.Confirm(
                Loc.Format("msg.gameMissingTitle"),
                Loc.Format("msg.gameMissingDetail",
                    new Dictionary<string, string> { ["path"] = expected }));
            if (pick && PickAndSaveGodot()) OpenGame();
            return;
        }
        try
        {
            var process = Process.Start(new ProcessStartInfo(launch.Exe, launch.Args)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(launch.Exe) ?? "",
            });
            if (process is null)
                throw new InvalidOperationException(
                    Loc.Format("msg.gameLaunchNoProcess"));
            Say(_pet.State.Location == PetLocation.Home
                ? "msg.gameOpenedHome" : "msg.gameOpenedOutside");
        }
        catch (Exception ex)
        {
            // Found but failed to run: show the real error and record it
            // in history + diary instead of pretending it is missing.
            _logger.LogWarning(ex, "Opening game world failed");
            _pet.RecordGameLaunchFailed($"{launch.Exe} {launch.Args} — {ex.Message}");
            Say("msg.gameLaunchFailed",
                new Dictionary<string, string> { ["error"] = ex.Message });
            _dialogs.ShowMessage(
                Loc.Format("msg.gameMissingTitle"),
                Loc.Format("msg.gameLaunchFailedDetail",
                    new Dictionary<string, string>
                    {
                        ["exe"] = launch.Exe,
                        ["error"] = ex.Message,
                    }));
        }
    }

    /// <summary>Menu entry: choose the Godot executable by hand; the path
    /// is saved in settings and used from then on.</summary>
    [RelayCommand]
    private void PickGodot()
    {
        if (PickAndSaveGodot()) OpenGame();
    }

    private bool PickAndSaveGodot()
    {
        var picked = _dialogs.PickExecutable(
            Loc.Format("msg.pickGodotTitle"),
            Loc.Format("msg.pickGodotFilter"));
        if (picked is null) return false;
        if (!GameLocator.IsGameExecutableName(picked))
        {
            _dialogs.ShowMessage(
                Loc.Format("msg.gameMissingTitle"),
                Loc.Format("msg.pickGodotInvalid",
                    new Dictionary<string, string>
                        { ["name"] = Path.GetFileName(picked) }));
            return false;
        }
        _pet.Settings.GameExecutablePath = picked;
        _pet.Save();
        Say("msg.godotSaved",
            new Dictionary<string, string> { ["path"] = picked });
        return true;
    }

    private GameLaunch? FindGameLaunch() => GameLocator.Find(
        _pet.Settings.GameExecutablePath,
        AppContext.BaseDirectory,
        Environment.CurrentDirectory,
        File.Exists,
        folder =>
        {
            try
            {
                return Directory.Exists(folder)
                    ? Directory.EnumerateFiles(folder, "Godot*.exe")
                    : Enumerable.Empty<string>();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Listing Godot executables failed");
                return Enumerable.Empty<string>();
            }
        });

    [RelayCommand]
    private async Task TestLock()
    {
        if (_lockOverlay is not null) return;
        for (var seconds = 3; seconds >= 1; seconds--)
        {
            Say("msg.lockCountdown",
                new Dictionary<string, string> { ["seconds"] = seconds.ToString() });
            await Task.Delay(1000);
        }
        var target = _windowProbe.GetForeground();
        if (target is null || _windowProbe.IsProtectedSystemProcess(target.ProcessName) ||
            target.Bounds.Width < 50 || target.Bounds.Height < 50)
        {
            Say("msg.systemAppProtected");
            return;
        }
        ShowLock(target, LockKind.ManualLock, "lock.reason.manual");
    }

    private DispatcherTimer? _sparkleTimer;

    /// <summary>Character-flavored speech: Lux speaks like a wise star-mage sovereign,
    /// everyone else uses the generic line.</summary>
    private void SayFlavor(string genericKey, string luxKey) =>
        Say(IsLux ? luxKey : genericKey);

    [RelayCommand]
    private void SelectCharacter(string? characterId)
    {
        if (characterId is not null) _pet.SelectCharacter(characterId);
    }

    [RelayCommand]
    private void SetLanguage(string? code)
    {
        if (code is null) return;
        Loc.SetLanguage(code);
        _pet.Save();
        Say("msg.idle", new Dictionary<string, string> { ["name"] = _pet.State.Name });
    }

    [RelayCommand]
    private void Exit()
    {
        _pet.Save();
        Application.Current.Shutdown();
    }

    private void ShowLock(ActiveWindowInfo target, LockKind kind, string reasonKey)
    {
        if (_lockOverlay is not null) return;
        _lockKind = kind;
        _lockedAppName = target.ProcessName;
        _lockOverlayVm = new LockOverlayViewModel(
            Loc, _pet.State.Name, target.ProcessName,
            kind, reasonKey, _pet.Settings.ShortFocusMinutes,
            CharacterId, _pet.Condition,
            CharacterArt.LuxArt.FromState(_pet.State) with
            {
                SovereignLock = IsLux && kind == LockKind.DistractionLock,
            },
            onWhistle: () => Whistle(),
            onEmergency: () =>
            {
                _pet.EmergencyUnlock();
                CloseLock(UnlockTrigger.Emergency);
            },
            onStartShortFocus: () =>
            {
                StartFocusTimer(_pet.Settings.ShortFocusMinutes);
                _lockOverlayVm?.SetStatus("lock.focusRunning",
                    new Dictionary<string, string>
                    {
                        ["minutes"] = _pet.Settings.ShortFocusMinutes.ToString(),
                    });
            },
            onCheckCommit: () =>
            {
                _lockOverlayVm?.SetStatus("lock.checkingCommit");
                _pet.PollNow(); // a new commit unlocks via OnActivityApplied
                if (_lockOverlay is not null)
                    _lockOverlayVm?.SetStatus("lock.noCommitYet");
            });
        _lockOverlay = new LockOverlayWindow { DataContext = _lockOverlayVm };

        // GetWindowRect returns physical pixels; WPF positions in DIPs.
        var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow);
        _lockOverlay.Left = target.Bounds.Left / dpi.DpiScaleX;
        _lockOverlay.Top = target.Bounds.Top / dpi.DpiScaleY;
        _lockOverlay.Width = target.Bounds.Width / dpi.DpiScaleX;
        _lockOverlay.Height = target.Bounds.Height / dpi.DpiScaleY;
        _lockOverlay.Closed += (_, _) =>
        {
            _lockOverlay = null;
            _lockOverlayVm = null;
            _pet.LockActive = false;
        };
        _pet.LockActive = true;
        _pet.SetLocation(PetLocation.SleepingOnApp);
        _lockOverlay.Show();
        _pet.RecordLockStarted(_lockedAppName, kind);
        _sound.Play(PetSound.Snore);
        Say(kind == LockKind.WorkNap ? "msg.napping"
                : IsLux && kind == LockKind.DistractionLock
                    ? "msg.luxSovereignLock" : "msg.locked",
            new Dictionary<string, string> { ["app"] = target.ProcessName });
    }

    private void CloseLock(UnlockTrigger trigger, bool celebrate = false)
    {
        if (_lockOverlay is null) return;
        var appName = _lockedAppName;
        var kind = _lockKind;
        _lockOverlay.Close(); // Closed handler clears state
        _pet.SetLocation(PetLocation.OutsideDesktop);
        _lastUnlockAt = DateTimeOffset.Now;
        _foregroundSince = DateTimeOffset.Now; // fresh duration after unlock
        _pet.RecordLockEnded(appName, kind, trigger);
        if (celebrate)
        {
            _sound.Play(PetSound.Happy);
            Say(IsLux ? "msg.luxUnlocked" : "msg.unlockedRealActivity");
        }
        else if (trigger == UnlockTrigger.Whistle)
        {
            Say("msg.unlocked");
        }
        else if (trigger == UnlockTrigger.Emergency)
        {
            Say("msg.emergencyUnlocked",
                new Dictionary<string, string>
                {
                    ["lost"] = PetEngine.EmergencyUnlockXpPenalty.ToString(),
                });
        }
    }

    private void RefreshVisualState()
    {
        var idle = DateTimeOffset.Now < _awakeUntil
            ? TimeSpan.Zero : _lastIdleTime;
        VisualState = ReactionMapper.VisualState(
            _pet.Condition, _pet.LastAgentActivityAt, idle,
            DateTimeOffset.Now);
    }

    private void Say(string key, IReadOnlyDictionary<string, string>? args = null) =>
        BubbleText = Loc.Format(key, args);

    private void Refresh()
    {
        var state = _pet.State;
        // Leaving the house: the game world animates the pet walking
        // out of the door for ~1.6s after Core flips the location.
        // Keep the desktop body hidden until that finishes so there
        // are never two copies of the pet on screen at once.
        if (_previousLocation == PetLocation.Home &&
            state.Location == PetLocation.OutsideDesktop)
        {
            _hideBodyUntil = DateTimeOffset.Now.AddSeconds(1.7);
            _bodyRevealTimer?.Stop();
            _bodyRevealTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1.75),
            };
            _bodyRevealTimer.Tick += (_, _) =>
            {
                _bodyRevealTimer?.Stop();
                Refresh();
            };
            _bodyRevealTimer.Start();
        }
        _previousLocation = state.Location;
        IsAtHome = !LocationRules.IsDesktopBodyVisible(state.Location) ||
            DateTimeOffset.Now < _hideBodyUntil;
        CharacterId = CharacterRegistry.Selected(state).Id;
        var condition = _pet.Condition;
        ConditionValue = condition;
        StatsLine = Loc.Format("stats.line", new Dictionary<string, string>
        {
            ["level"] = state.Level.ToString(),
            // Stage name from the character's own definition
            // (dormant star lantern / dormant core...), never a
            // generic "egg" label for every character.
            ["stage"] = CharacterRegistry.Selected(state)
                .EvolutionStageNameKeys[(int)state.EvolutionStage],
            ["condition"] = "condition." + condition.ToString().ToLowerInvariant(),
            ["xp"] = state.Xp.ToString(),
        });
        StatsDetail = Loc.Format("stats.detail", new Dictionary<string, string>
        {
            // One source, one number everywhere: truncate exactly
            // like the game shell's int(value) so desktop and house
            // never show different happiness/energy values.
            ["health"] = ((int)state.Health).ToString(),
            ["hunger"] = ((int)state.Hunger).ToString(),
            ["happiness"] = ((int)state.Happiness).ToString(),
            ["energy"] = ((int)state.Energy).ToString(),
        });
        BodyBrush = new SolidColorBrush(condition switch
        {
            PetCondition.Happy => Color.FromRgb(0x8C, 0xDC, 0x5A),
            PetCondition.Hungry => Color.FromRgb(0xF2, 0xB8, 0x4C),
            PetCondition.Sick => Color.FromRgb(0xC9, 0xC9, 0x7A),
            PetCondition.Critical => Color.FromRgb(0xD9, 0x7A, 0x6A),
            PetCondition.Dead => Color.FromRgb(0x9A, 0x9A, 0x9A),
            _ => Colors.LightGreen,
        });
        MouthGeometry = Geometry.Parse(condition switch
        {
            PetCondition.Happy => "M 0,0 Q 10,12 20,0",
            PetCondition.Hungry => "M 0,6 Q 10,-4 20,6",
            PetCondition.Sick or PetCondition.Critical => "M 0,8 Q 10,-2 20,8",
            PetCondition.Dead => "M 0,4 L 20,4",
            _ => "M 0,0 Q 10,10 20,0",
        });
        RefreshVisualState();
        StatusGlyph = condition switch
        {
            PetCondition.Sick or PetCondition.Critical => "✚",
            _ when VisualState == PetVisualState.Working => "⌨",
            _ when VisualState == PetVisualState.Sleepy || state.Energy < 30 => "💤",
            _ => "",
        };
        if (VisualState == PetVisualState.Working &&
            condition == PetCondition.Happy)
        {
            BodyBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0xC9, 0xA8));
            MouthGeometry = Geometry.Parse("M 4,2 Q 10,8 16,2");
        }
        PawVisible = VisualState == PetVisualState.Working;
        LuxArt = CharacterArt.LuxArt.FromState(state);
        var now = DateTimeOffset.Now;
        SparklesVisible = LuxAbilities.SparklesActive(state, now);
        _sparkleTimer?.Stop();
        if (SparklesVisible)
        {
            var remaining = state.LuxSparkleUntilUnix
                - now.ToUnixTimeMilliseconds() / 1000.0;
            _sparkleTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(Math.Max(0.05, remaining)),
            };
            _sparkleTimer.Tick += (_, _) =>
            {
                _sparkleTimer?.Stop();
                Refresh();
            };
            _sparkleTimer.Start();
        }
        OnPropertyChanged(nameof(IsHardcore));
        OnPropertyChanged(nameof(SoundOn));
        OnPropertyChanged(nameof(MovementOn));
        OnPropertyChanged(nameof(MischiefOn));
    }
}
