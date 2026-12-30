namespace LifePet.Core;

/// <summary>How to launch the Godot game world: executable + arguments.</summary>
public sealed record GameLaunch(string Exe, string Args, string? ProjectDir);

/// <summary>
/// Finds the Godot game world robustly (v0.0.9). The old search only
/// looked upward from the app's own folder, so running from a different
/// working directory (or with Godot downloaded somewhere else) failed
/// with a vague message. This locator checks, in order:
/// 1. the user-configured <c>GameExecutablePath</c>,
/// 2. next to the desktop app (<c>LifePetGame.exe</c> / <c>Godot*.exe</c>),
/// 3. <c>apps/game-godot</c> relative to the current directory and to the
///    app folder, walking up several levels from both,
/// and pairs a Godot editor exe with the project folder
/// (<c>--path apps/game-godot</c>) even when the exe itself lives
/// elsewhere (e.g. Downloads). Pure logic: file-system access is
/// injected so it is unit-testable.
/// </summary>
public static class GameLocator
{
    /// <summary>How many parent levels to walk up from each start folder.</summary>
    public const int MaxAncestorLevels = 8;

    /// <param name="configuredPath">User-saved GameExecutablePath (may be
    /// empty or stale).</param>
    /// <param name="appBaseDirectory">Folder the desktop app runs from.</param>
    /// <param name="currentDirectory">Process working directory.</param>
    /// <param name="fileExists">File existence probe.</param>
    /// <param name="listGodotExes">Lists Godot*.exe full paths in a folder
    /// (empty when the folder does not exist).</param>
    public static GameLaunch? Find(
        string? configuredPath,
        string appBaseDirectory,
        string currentDirectory,
        Func<string, bool> fileExists,
        Func<string, IEnumerable<string>> listGodotExes)
    {
        var projectDir = FindProjectDir(
            appBaseDirectory, currentDirectory, fileExists);

        // 1. Explicit user choice wins.
        if (!string.IsNullOrWhiteSpace(configuredPath) && fileExists(configuredPath))
            return LaunchFor(configuredPath, projectDir, fileExists);

        // 2. Beside the desktop app (exported game or dropped-in Godot).
        var besideGame = Path.Combine(appBaseDirectory, "LifePetGame.exe");
        if (fileExists(besideGame))
            return new GameLaunch(besideGame, "", projectDir);
        var besideGodot = FirstGodot(appBaseDirectory, listGodotExes);
        if (besideGodot is not null)
            return LaunchFor(besideGodot, projectDir, fileExists);

        // 3. apps/game-godot relative to current dir / app dir, upward.
        foreach (var gameDir in CandidateGameDirs(appBaseDirectory, currentDirectory))
        {
            if (!fileExists(Path.Combine(gameDir, "project.godot"))) continue;
            var exported = Path.Combine(gameDir, "LifePetGame.exe");
            if (fileExists(exported))
                return new GameLaunch(exported, "", gameDir);
            var editor = FirstGodot(gameDir, listGodotExes);
            if (editor is not null)
                return new GameLaunch(editor, $"--path \"{gameDir}\"", gameDir);
        }
        return null;
    }

    /// <summary>The game project folder (contains project.godot), searched
    /// from both start folders upward; also accepts a start folder that
    /// already IS apps/game-godot. Null when not found.</summary>
    public static string? FindProjectDir(
        string appBaseDirectory,
        string currentDirectory,
        Func<string, bool> fileExists)
    {
        foreach (var gameDir in CandidateGameDirs(appBaseDirectory, currentDirectory))
            if (fileExists(Path.Combine(gameDir, "project.godot")))
                return gameDir;
        return null;
    }

    /// <summary>Where the user is told to put Godot when nothing is found:
    /// the real project folder if known, else apps/game-godot under the
    /// current directory.</summary>
    public static string ExpectedGodotFolder(
        string appBaseDirectory,
        string currentDirectory,
        Func<string, bool> fileExists) =>
        FindProjectDir(appBaseDirectory, currentDirectory, fileExists)
        ?? Path.Combine(currentDirectory, "apps", "game-godot");

    /// <summary>True for a file name we accept as the game launcher:
    /// Godot*.exe (editor) or LifePetGame.exe (exported game).</summary>
    public static bool IsGameExecutableName(string path)
    {
        var name = Path.GetFileName(path);
        return name.StartsWith("Godot", StringComparison.OrdinalIgnoreCase)
               && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
               || name.Equals("LifePetGame.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>All apps/game-godot candidates: for the current directory
    /// and the app folder, each ancestor up to
    /// <see cref="MaxAncestorLevels"/> levels, plus the start folders
    /// themselves (in case one already is the game folder). De-duplicated,
    /// nearest first.</summary>
    public static IReadOnlyList<string> CandidateGameDirs(
        string appBaseDirectory, string currentDirectory)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var start in new[] { currentDirectory, appBaseDirectory })
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            var dir = start.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            for (var level = 0; level <= MaxAncestorLevels && dir.Length > 0; level++)
            {
                Add(dir); // start folder itself may be apps/game-godot
                Add(Path.Combine(dir, "apps", "game-godot"));
                var parent = Path.GetDirectoryName(dir);
                if (parent is null || parent == dir) break;
                dir = parent;
            }
        }
        return result;

        void Add(string candidate)
        {
            if (seen.Add(candidate)) result.Add(candidate);
        }
    }

    private static GameLaunch LaunchFor(
        string exe, string? projectDir, Func<string, bool> fileExists)
    {
        // An exported game runs standalone; a Godot editor needs the
        // project path — its own folder if the project sits beside it,
        // otherwise the located apps/game-godot.
        if (!Path.GetFileName(exe).StartsWith(
                "Godot", StringComparison.OrdinalIgnoreCase))
            return new GameLaunch(exe, "", projectDir);
        var exeDir = Path.GetDirectoryName(exe) ?? "";
        if (exeDir.Length > 0 && fileExists(Path.Combine(exeDir, "project.godot")))
            return new GameLaunch(exe, $"--path \"{exeDir}\"", exeDir);
        return projectDir is not null
            ? new GameLaunch(exe, $"--path \"{projectDir}\"", projectDir)
            : new GameLaunch(exe, "", null);
    }

    private static string? FirstGodot(
        string folder, Func<string, IEnumerable<string>> listGodotExes) =>
        listGodotExes(folder)
            .Where(IsGameExecutableName)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
}
