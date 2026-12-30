using System.Diagnostics;
using System.Globalization;

namespace LifePet.Core;

public sealed record GitProjectInfo(
    string Folder,
    bool IsGitRepo,
    string? LastCommitHash,
    DateTimeOffset? LastCommitAt,
    string? LastCommitMessage,
    int DirtyFileCount,
    string? ErrorKey)
{
    public double DaysStale(DateTimeOffset now) =>
        LastCommitAt is { } at ? Math.Max(0, (now - at).TotalDays) : double.PositiveInfinity;

    public string DisplayName => Path.GetFileName(Folder.TrimEnd(
        Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
}

/// <summary>
/// Read-only probing of user-added project folders through the git CLI.
/// It never writes to a repository: only `git log` and `git status`.
/// </summary>
public static class GitProjectProbe
{
    public static GitProjectInfo Probe(string folder)
    {
        if (!Directory.Exists(folder))
            return new GitProjectInfo(folder, false, null, null, null, 0, "error.folderMissing");

        var log = RunGit(folder, "log", "-1", "--format=%H%x1f%cI%x1f%s");
        if (log is null)
            return new GitProjectInfo(folder, false, null, null, null, 0,
                "error.notGitRepo");

        var parts = log.Trim().Split('\u001f');
        string? hash = parts.Length > 0 ? parts[0] : null;
        DateTimeOffset? at = parts.Length > 1 &&
            DateTimeOffset.TryParse(parts[1], CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;
        string? message = parts.Length > 2 ? parts[2] : null;

        var status = RunGit(folder, "status", "--porcelain");
        var dirty = status is null ? 0 :
            status.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

        return new GitProjectInfo(folder, true, hash, at, message, dirty, null);
    }

    private static string? RunGit(string folder, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo("git")
            {
                WorkingDirectory = folder,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-C");
            psi.ArgumentList.Add(folder);
            foreach (var arg in args) psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(5000))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* best effort */ }
                return null;
            }
            return process.ExitCode == 0 ? output : null;
        }
        catch
        {
            return null; // git missing, folder locked, etc. — probing must never crash the pet
        }
    }
}
