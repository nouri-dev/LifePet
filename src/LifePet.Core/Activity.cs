namespace LifePet.Core;

/// <summary>
/// Kinds of real activity that can feed the pet. v0.1 wires up Coding and Focus;
/// the rest exist so future modules (study, writing, exercise, habits, custom
/// activities) plug into the same generic engine without changing the core.
/// </summary>
public enum ActivityKind
{
    Coding,
    Focus,
    Study,
    Writing,
    Exercise,
    Habit,
    Custom,
}

public enum ActivityOutcome
{
    Success,
    Failure,
    Neutral,
}

/// <summary>
/// One unit of real activity reported by an activity source (git probe,
/// ChatAgentBridge events, focus timer, or a future module).
/// The core is language-neutral: it never produces user-facing sentences,
/// only message keys + parameters that the app localizes (fa/en/...).
/// <see cref="Description"/> carries raw user data only (e.g. a commit
/// message), never a sentence composed by the core.
/// </summary>
/// <param name="Kind">Activity category.</param>
/// <param name="Tag">Fine-grained tag, e.g. "commit", "build-success",
/// "build-failed", "patch", "focus-session". Used for reward sizing and
/// anti-spam cooldowns.</param>
/// <param name="Source">Where it came from, e.g. a project folder name.</param>
/// <param name="Description">Raw detail from the source (commit message...).</param>
/// <param name="Timestamp">When the activity happened.</param>
/// <param name="Outcome">Success/failure; a failed build is not food.</param>
/// <param name="Intensity">Scale factor, e.g. focus minutes / 25.</param>
/// <param name="IsReturnToStaleProject">True when the activity revives a
/// project that had been untouched for days; earns a bonus.</param>
public sealed record ActivityEvent(
    ActivityKind Kind,
    string Tag,
    string Source,
    string Description,
    DateTimeOffset Timestamp,
    ActivityOutcome Outcome = ActivityOutcome.Success,
    double Intensity = 1.0,
    bool IsReturnToStaleProject = false)
{
    public static ActivityEvent Commit(string source, string message, DateTimeOffset at,
        bool returnToStale = false) =>
        new(ActivityKind.Coding, "commit", source, message, at,
            IsReturnToStaleProject: returnToStale);

    public static ActivityEvent BuildSucceeded(string source, DateTimeOffset at) =>
        new(ActivityKind.Coding, "build-success", source, "", at);

    public static ActivityEvent BuildFailed(string source, DateTimeOffset at) =>
        new(ActivityKind.Coding, "build-failed", source, "", at,
            ActivityOutcome.Failure);

    public static ActivityEvent PatchApplied(string source, DateTimeOffset at) =>
        new(ActivityKind.Coding, "patch", source, "", at);

    /// <summary>An agent/task session started (ChatAgentBridge pack).
    /// Neutral: showing up counts, but it is not food by itself.</summary>
    public static ActivityEvent SessionStarted(string source, DateTimeOffset at) =>
        new(ActivityKind.Coding, "session-start", source, "", at,
            ActivityOutcome.Neutral);

    public static ActivityEvent FocusSession(int minutes, DateTimeOffset at) =>
        new(ActivityKind.Focus, "focus-session", "focus", minutes.ToString(), at,
            Intensity: Math.Max(0.2, minutes / 25.0));
}

/// <summary>What the engine decided about one activity event.
/// <see cref="MessageKey"/> + <see cref="MessageArgs"/> are localized by the app.</summary>
public sealed record ActivityResult(
    int XpGained,
    bool BlockedByCooldown,
    string MessageKey,
    IReadOnlyDictionary<string, string> MessageArgs,
    DiaryEntry? Diary,
    int CoinsGained = 0);
