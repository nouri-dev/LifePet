using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LifePet.App.Services;
using LifePet.Core;

namespace LifePet.App.ViewModels;

/// <summary>
/// The sleeping-pet lock overlay, in two modes:
/// DistractionLock — whistle only stirs the pet; unlock by completing a
/// short focus session, a new commit, or the emergency button (XP penalty).
/// WorkNap / ManualLock — whistle wakes instantly.
/// The overlay only blocks clicks on that window; it never closes apps.
/// </summary>
public sealed partial class LockOverlayViewModel : ObservableObject
{
    private readonly Action _onWhistle;
    private readonly Action _onEmergency;
    private readonly Action? _onStartShortFocus;
    private readonly Action? _onCheckCommit;

    public ILocalizationService Loc { get; }
    public LockKind Kind { get; }
    public string TitleText { get; }
    public string BodyText { get; }
    public FlowDirection FlowDirection => Loc.FlowDirection;

    public bool IsDistractionLock => Kind == LockKind.DistractionLock;
    public Visibility DistractionButtonsVisibility =>
        IsDistractionLock ? Visibility.Visible : Visibility.Collapsed;

    [ObservableProperty] private string _statusText = "";

    public LockOverlayViewModel(
        ILocalizationService loc, string petName, string appName,
        LockKind kind, string reasonKey, int shortFocusMinutes,
        Action onWhistle, Action onEmergency,
        Action? onStartShortFocus = null, Action? onCheckCommit = null)
    {
        Loc = loc;
        Kind = kind;
        _onWhistle = onWhistle;
        _onEmergency = onEmergency;
        _onStartShortFocus = onStartShortFocus;
        _onCheckCommit = onCheckCommit;
        TitleText = Loc.Format(kind == LockKind.WorkNap ? "lock.napTitle" : "lock.title");
        var bodyKey = kind switch
        {
            LockKind.WorkNap => "lock.napText",
            LockKind.DistractionLock => "lock.distractionText",
            _ => "lock.text",
        };
        BodyText = Loc.Format(bodyKey, new Dictionary<string, string>
        {
            ["name"] = petName,
            ["app"] = appName,
            ["minutes"] = shortFocusMinutes.ToString(),
            ["reason"] = Loc.Format(reasonKey),
        });
    }

    public void SetStatus(string key,
        IReadOnlyDictionary<string, string>? args = null) =>
        StatusText = Loc.Format(key, args);

    [RelayCommand]
    private void Whistle() => _onWhistle();

    [RelayCommand]
    private void StartShortFocus() => _onStartShortFocus?.Invoke();

    [RelayCommand]
    private void CheckCommit() => _onCheckCommit?.Invoke();

    [RelayCommand]
    private void Emergency() => _onEmergency();
}
