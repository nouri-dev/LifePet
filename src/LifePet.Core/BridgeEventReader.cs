using System.Text.Json;

namespace LifePet.Core;

/// <summary>
/// Tolerant reader for ChatAgentBridge activity events at
/// &lt;project&gt;/.chatbridge/events.jsonl. Each line is one JSON object;
/// field names are matched loosely (type/event/kind, status/result,
/// timestamp/ts) so the bridge side can evolve. Missing file = no events.
/// Malformed lines are skipped, never fatal.
/// </summary>
public static class BridgeEventReader
{
    public static string EventsPathFor(string projectFolder) =>
        Path.Combine(projectFolder, ".chatbridge", "events.jsonl");

    /// <summary>Reads events after <paramref name="skipLines"/> already-seen
    /// lines. Returns the events and the new total line count.</summary>
    public static (IReadOnlyList<ActivityEvent> Events, int TotalLines) ReadNew(
        string projectFolder, int skipLines)
    {
        var path = EventsPathFor(projectFolder);
        if (!File.Exists(path)) return (Array.Empty<ActivityEvent>(), 0);
        string[] lines;
        try { lines = File.ReadAllLines(path); }
        catch { return (Array.Empty<ActivityEvent>(), skipLines); }
        var source = Path.GetFileName(projectFolder.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var events = ParseLines(lines.Skip(Math.Max(0, skipLines)), source);
        return (events, lines.Length);
    }

    public static IReadOnlyList<ActivityEvent> ParseLines(IEnumerable<string> lines, string source)
    {
        var events = new List<ActivityEvent>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var e = TryParseLine(line, source);
            if (e is not null) events.Add(e);
        }
        return events;
    }

    private static ActivityEvent? TryParseLine(string line, string source)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            string Get(params string[] names)
            {
                foreach (var name in names)
                    if (root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
                        return v.GetString() ?? "";
                return "";
            }

            var type = Get("type", "event", "kind").ToLowerInvariant();
            var status = Get("status", "result", "outcome").ToLowerInvariant();
            var message = Get("message", "detail", "description");
            var at = DateTimeOffset.Now;
            var tsText = Get("timestamp", "ts", "at", "time");
            if (DateTimeOffset.TryParse(tsText, out var parsed)) at = parsed;

            var failed = status.Contains("fail") || status.Contains("error") ||
                         type.Contains("fail");
            var succeeded = status.Contains("ok") || status.Contains("success") ||
                            status.Contains("applied") || status == "";

            if (type.Contains("session") || type.Contains("task-start") ||
                type.Contains("pack"))
                return ActivityEvent.SessionStarted(source, at);

            if (type.Contains("patch"))
                return failed
                    ? new ActivityEvent(ActivityKind.Coding, "patch-failed", source,
                        message, at, ActivityOutcome.Failure)
                    : ActivityEvent.PatchApplied(source, at);

            if (type.Contains("build") || type.Contains("test"))
            {
                if (failed) return ActivityEvent.BuildFailed(source, at);
                if (succeeded) return ActivityEvent.BuildSucceeded(source, at);
            }

            return null; // unknown event type: ignore quietly
        }
        catch
        {
            return null; // malformed line
        }
    }
}
