using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LifePet.Core;
using LifePet.App.Services;
using LifePet.App.ViewModels;

namespace LifePet.App.Views;

/// <summary>
/// View only: dragging, initial placement, hotkey hookup, and building the
/// language submenu from whatever resource files exist (adding a language =
/// adding one JSON file; it shows up here automatically).
/// </summary>
public partial class PetWindow : Window
{
    private readonly PetViewModel _viewModel;
    private readonly HotkeyService _hotkey;
    private readonly DispatcherTimer _animTimer;
    private readonly Queue<PetReaction> _reactions = new();
    private PetReaction _current = PetReaction.None;
    private double _animT;
    // Roaming (v0.0.9): Core plans each curved trip + look-around pause;
    // this window only executes the plan and stops the moment Core's
    // gate closes (drag / lock / sleep / sickness).
    private readonly RoamPlanner _roamPlanner = new();
    private RoamPlan? _roamPlan;
    private PetPoint _roamFrom;
    private bool _roaming;
    private bool _roamPausing;
    private double _roamPauseElapsed;

    public PetWindow(PetViewModel viewModel, HotkeyService hotkey)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _hotkey = hotkey;
        DataContext = viewModel;
        TrayIcon.IconSource = CreateTrayIcon();
        BuildLanguageMenu(LanguageMenuPet);
        BuildLanguageMenu(LanguageMenuTray);
        BuildCharacterMenu(CharacterMenuPet);
        BuildCharacterMenu(CharacterMenuTray);
        RebuildCharacterArt();
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PetViewModel.CharacterId)
                or nameof(PetViewModel.ConditionValue)
                or nameof(PetViewModel.VisualState)
                or nameof(PetViewModel.EyeScaleY)
                or nameof(PetViewModel.PawOffsetY)
                or nameof(PetViewModel.PawVisible)
                or nameof(PetViewModel.SparklesVisible)
                or nameof(PetViewModel.LuxArt))
                RebuildCharacterArt();
            if (e.PropertyName is nameof(PetViewModel.CharacterId))
            {
                // Soft fade-in for the new character (no hard cut).
                PetBody.BeginAnimation(OpacityProperty, new DoubleAnimation(
                    0.15, 1.0, TimeSpan.FromMilliseconds(450))
                {
                    EasingFunction = new QuadraticEase
                    {
                        EasingMode = EasingMode.EaseOut,
                    },
                });
            }
            if (e.PropertyName is nameof(PetViewModel.CharacterId)
                or nameof(PetViewModel.FlowDirection))
            {
                BuildCharacterMenu(CharacterMenuPet);
                BuildCharacterMenu(CharacterMenuTray);
            }
        };
        Loaded += OnLoaded;
        Closed += (_, _) => _hotkey.Dispose();
        _viewModel.ReactionRequested += reaction =>
            Dispatcher.Invoke(() => EnqueueReaction(reaction));
        _animTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _animTimer.Tick += (_, _) => AnimateStep();
    }

    // Tray icon drawn in code (no binary asset in the repo).
    private static BitmapSource CreateTrayIcon()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x7E, 0xD9, 0x57)), null,
                new Point(32, 34), 26, 24);
            dc.DrawEllipse(Brushes.White, null, new Point(23, 30), 6, 7);
            dc.DrawEllipse(Brushes.White, null, new Point(41, 30), 6, 7);
            dc.DrawEllipse(Brushes.Black, null, new Point(23, 31), 3, 3.5);
            dc.DrawEllipse(Brushes.Black, null, new Point(41, 31), 3, 3.5);
        }
        var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private void BuildLanguageMenu(MenuItem parent)
    {
        foreach (var code in _viewModel.Loc.AvailableLanguages)
        {
            parent.Items.Add(new MenuItem
            {
                Header = code == "fa" ? "فارسی" : code == "en" ? "English" : code,
                Command = _viewModel.SetLanguageCommand,
                CommandParameter = code,
            });
        }
    }

    // Character picker submenu, built from the Core registry so a new
    // character pack appears here automatically.
    private void BuildCharacterMenu(MenuItem parent)
    {
        parent.Items.Clear();
        foreach (var character in CharacterRegistry.All)
        {
            var kind = _viewModel.Loc.Format(
                character.Kind == CharacterKind.Animal
                    ? "character.kind.animal"
                    : "character.kind.nonAnimal");
            parent.Items.Add(new MenuItem
            {
                Header = $"{_viewModel.Loc.Format(character.NameKey)} ({kind})",
                ToolTip = _viewModel.Loc.Format(character.DescriptionKey),
                IsCheckable = true,
                IsChecked = character.Id == _viewModel.CharacterId,
                Command = _viewModel.SelectCharacterCommand,
                CommandParameter = character.Id,
            });
        }
    }

    private void RebuildCharacterArt()
    {
        // Whistle/blink/sparkle rebuilds must always land on a fully
        // visible body (v0.0.10: Lux turned invisible, only eyes left).
        CharacterHost.Opacity = 1;
        CharacterHost.Visibility = Visibility.Visible;
        PetBody.Opacity = 1;
        if (FlipTransform.ScaleX == 0) FlipTransform.ScaleX = 1;
        if (SquashTransform.ScaleX == 0) SquashTransform.ScaleX = 1;
        if (SquashTransform.ScaleY == 0) SquashTransform.ScaleY = 1;
        CharacterHost.Content = CharacterArt.Build(
            _viewModel.CharacterId,
            _viewModel.ConditionValue,
            _viewModel.VisualState,
            _viewModel.EyeScaleY,
            pawUp: _viewModel.PawOffsetY < -2,
            sparkles: _viewModel.SparklesVisible,
            lux: _viewModel.LuxArt);
    }

    private CharacterPickerWindow? _pickerWindow;

    private void CharacterCards_Click(object sender, RoutedEventArgs e) =>
        ShowCharacterPicker();

    /// <summary>Card picker: first run asks once; the menu reopens it
    /// any time to switch (stats/history preserved by Core).</summary>
    private void ShowCharacterPicker()
    {
        if (_pickerWindow is not null)
        {
            _pickerWindow.Activate();
            return;
        }
        _pickerWindow = new CharacterPickerWindow(
            _viewModel.Loc,
            _viewModel.CharacterId,
            id => _viewModel.SelectCharacterCommand.Execute(id));
        _pickerWindow.Closed += (_, _) => _pickerWindow = null;
        _pickerWindow.Show();
        _pickerWindow.Activate();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel.NeedsCharacterChoice)
            Dispatcher.BeginInvoke(ShowCharacterPicker);
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 24;
        Top = area.Bottom - Height - 12;
        _hotkey.WhistlePressed += (_, _) =>
            Dispatcher.Invoke(() => _viewModel.WhistleCommand.Execute(null));
        _hotkey.Attach(this);
    }

    private void PetBody_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            _viewModel.WhistleCommand.Execute(null);
            return;
        }
        CancelRoam();
        _viewModel.IsDragging = true;
        try { DragMove(); }
        finally { _viewModel.IsDragging = false; }
        ClampToWorkArea();
    }

    // ------------------------------------------------------------ movement
    // Roaming trips planned by Core (curved path across the whole work
    // area, variable speed, optional hop, look-around pause), plus
    // jumps/hops/shakes via BobTransform. Roaming stops immediately when
    // Core's gate closes: dragging, lock overlay, sleepy, sick, at home.

    private void EnqueueReaction(PetReaction reaction)
    {
        if (reaction == PetReaction.None || _viewModel.IsDragging) return;
        if (reaction == PetReaction.Walk)
        {
            if (_roaming || !_viewModel.RoamingAllowed) return;
            if (_current == PetReaction.None) { StartRoam(); return; }
            // Another reaction is playing: queue one trip behind it.
            if (!_reactions.Contains(PetReaction.Walk) && _reactions.Count < 4)
                _reactions.Enqueue(reaction);
            return;
        }
        if (_reactions.Count < 4) _reactions.Enqueue(reaction);
        if (!_animTimer.IsEnabled) StartNextReaction();
    }

    private void StartRoam()
    {
        var area = SystemParameters.WorkArea;
        _roamFrom = new PetPoint(Left, Top);
        _roamPlan = _roamPlanner.NextPlan(
            _roamFrom,
            new PetRect(area.Left, area.Top, area.Width, area.Height),
            Width, Height);
        _roaming = true;
        _roamPausing = false;
        _roamPauseElapsed = 0;
        _current = PetReaction.Walk;
        _animT = 0;
        FlipTransform.ScaleX = RoamPlanner.FacingAt(_roamFrom, _roamPlan, 0);
        _animTimer.Start();
    }

    private void CancelRoam()
    {
        _roaming = false;
        _roamPausing = false;
        _roamPlan = null;
        if (_current == PetReaction.Walk)
        {
            _current = PetReaction.None;
            BobTransform.Y = 0;
            StartNextReaction();
        }
    }

    private void StartNextReaction()
    {
        if (_reactions.Count == 0)
        {
            _current = PetReaction.None;
            BobTransform.X = 0;
            _animTimer.Stop();
            return;
        }
        _current = _reactions.Dequeue();
        _animT = 0;
        if (_current == PetReaction.Walk)
        {
            if (_viewModel.RoamingAllowed) { StartRoam(); return; }
            _current = PetReaction.None;
            StartNextReaction();
            return;
        }
        if (_current == PetReaction.PawPress)
            _viewModel.PawVisible = true;
        _animTimer.Start();
    }

    private void AnimateStep()
    {
        _animT += 0.016;
        var done = false;
        switch (_current)
        {
            case PetReaction.Walk:
            {
                if (_roamPlan is null || !_viewModel.RoamingAllowed)
                {
                    CancelRoam(); // gate closed mid-trip: stop where we are
                    ClampToWorkArea();
                    return;
                }
                if (!_roamPausing)
                {
                    var t = Math.Min(1, _animT / _roamPlan.DurationSeconds);
                    var pos = RoamPlanner.Sample(_roamFrom, _roamPlan, t);
                    Left = pos.X;
                    Top = pos.Y;
                    FlipTransform.ScaleX =
                        RoamPlanner.FacingAt(_roamFrom, _roamPlan, t);
                    BobTransform.Y = -Math.Abs(Math.Sin(_animT * 10)) * 4
                        - Math.Sin(t * Math.PI) * _roamPlan.HopHeight;
                    if (t >= 1)
                    {
                        // Arrived: pause and look around before next trip.
                        _roamPausing = true;
                        _roamPauseElapsed = 0;
                        BobTransform.Y = 0;
                        FlipTransform.ScaleX = _roamPlan.LookDirection;
                    }
                }
                else
                {
                    _roamPauseElapsed += 0.016;
                    var pause = _roamPlan.PauseSeconds;
                    // Look one way, then the other, then settle.
                    FlipTransform.ScaleX = _roamPauseElapsed < pause / 3
                        ? _roamPlan.LookDirection
                        : _roamPauseElapsed < pause * 2 / 3
                            ? -_roamPlan.LookDirection
                            : _roamPlan.LookDirection;
                    done = _roamPauseElapsed >= pause;
                    if (done)
                    {
                        _roaming = false;
                        _roamPausing = false;
                        _roamPlan = null;
                    }
                }
                break;
            }
            case PetReaction.Jump:
            {
                const double duration = 0.7;
                var t = Math.Min(1, _animT / duration);
                BobTransform.Y = -Math.Sin(t * Math.PI) * 46;
                done = t >= 1;
                break;
            }
            case PetReaction.Hop:
            {
                const double duration = 0.45;
                var t = Math.Min(1, _animT / duration);
                BobTransform.Y = -Math.Sin(t * Math.PI) * 18;
                done = t >= 1;
                break;
            }
            case PetReaction.Shake:
            {
                const double duration = 0.6;
                BobTransform.X = Math.Sin(_animT * 40) * 6;
                BobTransform.Y = 4; // sad droop
                done = _animT >= duration;
                break;
            }
            case PetReaction.PawPress:
            {
                const double duration = 0.8;
                _viewModel.PawOffsetY =
                    -Math.Abs(Math.Sin(_animT * 18)) * 8;
                done = _animT >= duration;
                if (done) _viewModel.PawVisible =
                    _viewModel.VisualState == PetVisualState.Working;
                break;
            }
            default:
                done = true;
                break;
        }
        if (done)
        {
            BobTransform.X = 0;
            BobTransform.Y = 0;
            ClampToWorkArea();
            StartNextReaction();
        }
    }

    private void ClampToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width));
        Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
    }
}
