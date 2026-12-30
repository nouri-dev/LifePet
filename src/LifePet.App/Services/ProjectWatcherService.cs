using System.IO;
using System.Windows.Threading;

namespace LifePet.App.Services;

/// <summary>
/// Watches tracked project folders for real file changes (the pet's
/// "eyes" on the agent working). Debounced, and build/VCS internals
/// (bin, obj, .git, .chatbridge, node_modules) are ignored so a build
/// does not look like a thousand edits. Read-only: never writes.
/// </summary>
public sealed class ProjectWatcherService : IDisposable
{
    private static readonly string[] IgnoredSegments =
        ["bin", "obj", ".git", ".chatbridge", "node_modules", ".vs"];

    private readonly Dictionary<string, FileSystemWatcher> _watchers = new();
    private readonly Dictionary<string, DispatcherTimer> _debounce = new();

    /// <summary>Raised on the UI thread with the project display name,
    /// at most once per debounce window per folder.</summary>
    public event Action<string>? ProjectFilesChanged;

    public void Watch(IEnumerable<string> folders)
    {
        foreach (var folder in folders) Watch(folder);
    }

    public void Watch(string folder)
    {
        if (_watchers.ContainsKey(folder) || !Directory.Exists(folder)) return;
        try
        {
            var watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
                EnableRaisingEvents = true,
            };
            watcher.Changed += (_, e) => OnChange(folder, e.FullPath);
            watcher.Created += (_, e) => OnChange(folder, e.FullPath);
            watcher.Renamed += (_, e) => OnChange(folder, e.FullPath);
            watcher.Error += (_, _) => { /* watcher loss is not fatal */ };
            _watchers[folder] = watcher;
        }
        catch
        {
            // A folder that cannot be watched simply is not watched.
        }
    }

    private void OnChange(string folder, string fullPath)
    {
        var relative = Path.GetRelativePath(folder, fullPath);
        var segments = relative.Split(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (segments.Any(seg => IgnoredSegments.Contains(
                seg, StringComparer.OrdinalIgnoreCase)))
            return;

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        dispatcher.BeginInvoke(() =>
        {
            if (!_debounce.TryGetValue(folder, out var timer))
            {
                timer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(2),
                };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    ProjectFilesChanged?.Invoke(DisplayName(folder));
                };
                _debounce[folder] = timer;
            }
            timer.Stop();
            timer.Start(); // restart: fire 2s after the last change
        });
    }

    private static string DisplayName(string folder) =>
        Path.GetFileName(folder.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

    public void Dispose()
    {
        foreach (var watcher in _watchers.Values) watcher.Dispose();
        foreach (var timer in _debounce.Values) timer.Stop();
        _watchers.Clear();
        _debounce.Clear();
    }
}
