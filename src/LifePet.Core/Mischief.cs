namespace LifePet.Core;

/// <summary>Harmless mischief the pet may do on its own. It never deletes
/// anything and never sends real keystrokes into the user's code.</summary>
public enum MischiefAction
{
    None,
    /// <summary>Open the most stale tracked project folder in Explorer.</summary>
    OpenStaleProject,
    /// <summary>Open its own diary/story file.</summary>
    OpenDiary,
    /// <summary>Fake extra-key-press animation + sound only.</summary>
    FakeKeyPress,
}

/// <summary>Everything the mischief policy needs, gathered by the app.</summary>
public sealed record MischiefContext(
    bool Enabled,
    DateTimeOffset Now,
    DateTimeOffset? LastMischiefAt,
    TimeSpan IdleTime,
    PetCondition Condition,
    double? MostStaleProjectDays,
    bool HasStaleProject,
    bool FocusSessionActive,
    bool LockActive);

public sealed record MischiefDecision(MischiefAction Action, string ReasonKey)
{
    public static readonly MischiefDecision None =
        new(MischiefAction.None, "mischief.reason.none");
}

/// <summary>
/// When may the pet be mischievous? Only occasionally (cooldown), never
/// during a focus session or a lock, never when sick/critical/dead, and
/// only with a reason: the user is idle, the pet is hungry, or a project
/// has been slept on for days. The mischief itself points back at real
/// work: it opens the stale project or the diary, or pretends to press
/// a key (animation + sound, never a real keystroke).
/// </summary>
public static class MischiefPolicy
{
    public static readonly TimeSpan DefaultCooldown = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan IdleTrigger = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DiaryIdleTrigger = TimeSpan.FromMinutes(10);
    public const double StaleProjectDays = 3;

    public static MischiefDecision Decide(
        MischiefContext context, LifePetSettings settings)
    {
        if (!context.Enabled || !settings.MischiefEnabled)
            return MischiefDecision.None;
        if (context.FocusSessionActive || context.LockActive)
            return MischiefDecision.None;
        if (context.Condition is PetCondition.Sick or PetCondition.Critical
            or PetCondition.Dead)
            return MischiefDecision.None;

        var cooldown = TimeSpan.FromMinutes(
            Math.Max(1, settings.MischiefCooldownMinutes));
        if (context.LastMischiefAt is { } last &&
            context.Now - last < cooldown)
            return MischiefDecision.None;

        var stale = context.HasStaleProject &&
                    context.MostStaleProjectDays >= StaleProjectDays;
        var idle = context.IdleTime >= IdleTrigger;
        var hungry = context.Condition == PetCondition.Hungry;
        if (!stale && !idle && !hungry)
            return MischiefDecision.None;

        if (stale)
            return new MischiefDecision(
                MischiefAction.OpenStaleProject, "mischief.reason.staleProject");
        if (context.IdleTime >= DiaryIdleTrigger)
            return new MischiefDecision(
                MischiefAction.OpenDiary, "mischief.reason.idle");
        return new MischiefDecision(
            MischiefAction.FakeKeyPress,
            hungry ? "mischief.reason.hungry" : "mischief.reason.idle");
    }
}
