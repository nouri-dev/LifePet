namespace LifePet.Core;

/// <summary>How the pet looks right now, beyond its health condition.
/// Working = agent/project activity is happening; Sleepy = user idle long.</summary>
public enum PetVisualState
{
    Normal,
    Working,
    Sleepy,
}

/// <summary>One-shot body reaction the app animates.</summary>
public enum PetReaction
{
    None,
    Jump,
    Hop,
    Shake,
    PawPress,
    Walk,
}

/// <summary>
/// Maps real activity to a visual reaction. UI-free and language-neutral:
/// the app turns <see cref="PetReaction"/> into animation + generated sound.
/// </summary>
public static class ReactionMapper
{
    /// <summary>How long after agent/project activity the pet stays Working.</summary>
    public static readonly TimeSpan WorkingWindow = TimeSpan.FromMinutes(2);

    /// <summary>User idle time after which the pet looks Sleepy.</summary>
    public static readonly TimeSpan SleepyAfterIdle = TimeSpan.FromMinutes(10);

    public static PetReaction ForActivity(ActivityEvent e) => e.Tag switch
    {
        "build-success" or "commit" => PetReaction.Jump,
        "build-failed" or "patch-failed" => PetReaction.Shake,
        "patch" or "session-start" => PetReaction.Hop,
        "focus-session" => PetReaction.Jump,
        _ => e.Outcome == ActivityOutcome.Failure
            ? PetReaction.Shake
            : PetReaction.Hop,
    };

    /// <summary>True for events that mean "the agent / project is active now"
    /// (patch, build, session start, file change), as opposed to rewards
    /// like a finished focus session.</summary>
    public static bool IsAgentActivity(ActivityEvent e) =>
        e.Kind == ActivityKind.Coding;

    public static PetVisualState VisualState(
        PetCondition condition,
        DateTimeOffset? lastAgentActivityAt,
        TimeSpan idleTime,
        DateTimeOffset now)
    {
        // Health always wins over mood: a sick/dead pet never looks "working".
        if (condition is PetCondition.Sick or PetCondition.Critical
            or PetCondition.Dead)
            return PetVisualState.Normal;
        if (lastAgentActivityAt is { } at && now - at < WorkingWindow)
            return PetVisualState.Working;
        if (idleTime >= SleepyAfterIdle)
            return PetVisualState.Sleepy;
        return PetVisualState.Normal;
    }
}
