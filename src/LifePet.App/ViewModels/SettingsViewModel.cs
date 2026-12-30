using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LifePet.App.Services;
using LifePet.Core;

namespace LifePet.App.ViewModels;

/// <summary>One row in the settings app lists.</summary>
public sealed partial class AppRowViewModel : ObservableObject
{
    public string ProcessName { get; }
    public string Title { get; }
    [ObservableProperty] private string _categoryText = "";

    public AppRowViewModel(string processName, string title)
    {
        ProcessName = processName;
        Title = title;
    }

    public string Display => string.IsNullOrWhiteSpace(Title) || Title == ProcessName
        ? ProcessName
        : $"{ProcessName} — {Title}";
}

/// <summary>
/// Lock settings: categorize apps (distraction / work / essential) from the
/// running-apps list or by typing a process name, and tune the thresholds.
/// Everything persists through the pet service settings.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IPetService _pet;

    public ILocalizationService Loc { get; }
    public FlowDirection FlowDirection => Loc.FlowDirection;

    public ObservableCollection<AppRowViewModel> RunningApps { get; } = new();
    public ObservableCollection<AppRowViewModel> CategorizedApps { get; } = new();

    [ObservableProperty] private string _manualProcessName = "";
    [ObservableProperty] private string _distractionThresholdText = "";
    [ObservableProperty] private string _workNapIdleText = "";
    [ObservableProperty] private string _shortFocusText = "";
    [ObservableProperty] private string _lockCooldownText = "";
    [ObservableProperty] private string _statusText = "";

    public SettingsViewModel(IPetService pet, ILocalizationService loc)
    {
        _pet = pet;
        Loc = loc;
        var s = _pet.Settings;
        _distractionThresholdText = s.DistractionThresholdMinutes.ToString();
        _workNapIdleText = s.WorkNapIdleMinutes.ToString();
        _shortFocusText = s.ShortFocusMinutes.ToString();
        _lockCooldownText = s.LockCooldownMinutes.ToString();
        RefreshLists();
    }

    [RelayCommand]
    private void RefreshLists()
    {
        RunningApps.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.MainWindowHandle == IntPtr.Zero) continue;
                var name = process.ProcessName;
                if (!seen.Add(name)) continue;
                RunningApps.Add(MakeRow(name, process.MainWindowTitle));
            }
            catch { /* process exited while listing; skip it */ }
            finally { process.Dispose(); }
        }

        CategorizedApps.Clear();
        foreach (var name in _pet.Settings.DistractionApps
                     .Concat(_pet.Settings.WorkApps)
                     .Concat(_pet.Settings.EssentialApps)
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            CategorizedApps.Add(MakeRow(name, ""));
        }
    }

    private AppRowViewModel MakeRow(string processName, string title)
    {
        var row = new AppRowViewModel(processName, title);
        row.CategoryText = CategoryLabel(_pet.Settings.GetAppCategory(processName));
        return row;
    }

    private string CategoryLabel(AppCategory category) => Loc.Format(category switch
    {
        AppCategory.Distraction => "settings.category.distraction",
        AppCategory.Work => "settings.category.work",
        AppCategory.Essential => "settings.category.essential",
        _ => "settings.category.none",
    });

    [RelayCommand]
    private void CategorizeDistraction(AppRowViewModel? row) =>
        Categorize(row?.ProcessName, AppCategory.Distraction);

    [RelayCommand]
    private void CategorizeWork(AppRowViewModel? row) =>
        Categorize(row?.ProcessName, AppCategory.Work);

    [RelayCommand]
    private void CategorizeEssential(AppRowViewModel? row) =>
        Categorize(row?.ProcessName, AppCategory.Essential);

    [RelayCommand]
    private void CategorizeNone(AppRowViewModel? row) =>
        Categorize(row?.ProcessName, AppCategory.Unclassified);

    [RelayCommand]
    private void ManualDistraction() => Categorize(ManualProcessName, AppCategory.Distraction);

    [RelayCommand]
    private void ManualWork() => Categorize(ManualProcessName, AppCategory.Work);

    [RelayCommand]
    private void ManualEssential() => Categorize(ManualProcessName, AppCategory.Essential);

    private void Categorize(string? processName, AppCategory category)
    {
        var name = LockPolicy.NormalizeProcessName(processName);
        if (name.Length == 0) return;
        if (LockPolicy.IsBuiltInEssential(name))
        {
            StatusText = Loc.Format("settings.builtInEssential",
                new Dictionary<string, string> { ["app"] = name });
            return;
        }
        _pet.Settings.SetAppCategory(name, category);
        _pet.Save();
        ManualProcessName = "";
        StatusText = Loc.Format("settings.savedCategory", new Dictionary<string, string>
        {
            ["app"] = name,
            ["category"] = CategoryLabel(category),
        });
        RefreshLists();
    }

    [RelayCommand]
    private void SaveThresholds()
    {
        var s = _pet.Settings;
        s.DistractionThresholdMinutes = ParseMinutes(DistractionThresholdText, s.DistractionThresholdMinutes);
        s.WorkNapIdleMinutes = ParseMinutes(WorkNapIdleText, s.WorkNapIdleMinutes);
        s.ShortFocusMinutes = ParseMinutes(ShortFocusText, s.ShortFocusMinutes);
        s.LockCooldownMinutes = ParseMinutes(LockCooldownText, s.LockCooldownMinutes);
        _pet.Save();
        DistractionThresholdText = s.DistractionThresholdMinutes.ToString();
        WorkNapIdleText = s.WorkNapIdleMinutes.ToString();
        ShortFocusText = s.ShortFocusMinutes.ToString();
        LockCooldownText = s.LockCooldownMinutes.ToString();
        StatusText = Loc.Format("settings.savedThresholds");
    }

    private static int ParseMinutes(string text, int fallback) =>
        int.TryParse(text.Trim(), out var value) ? Math.Clamp(value, 0, 24 * 60) : fallback;
}
