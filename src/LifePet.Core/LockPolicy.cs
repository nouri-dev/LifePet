namespace LifePet.Core;

/// <summary>User-chosen category of an application, for the sleep-lock.</summary>
public enum AppCategory
{
    Unclassified,
    /// <summary>Browser/games/social: the main lock target.</summary>
    Distraction,
    /// <summary>e.g. Visual Studio: only a brief nap while the user is idle,
    /// whistle wakes instantly, never locked while coding/building.</summary>
    Work,
    /// <summary>Essential: the pet never sleeps on it.</summary>
    Essential,
}

public enum LockAction
{
    None,
    NapOnWorkApp,
    LockDistractionApp,
}

/// <summary>What kind of sleep is currently on an app (drives unlock rules).</summary>
public enum LockKind
{
    DistractionLock,
    WorkNap,
    /// <summary>Manual "test lock" from the menu; whistle wakes it.</summary>
    ManualLock,
}

public enum UnlockTrigger
{
    Whistle,
    ShortFocusCompleted,
    NewCommit,
    Emergency,
}

/// <summary>Everything the lock policy needs to decide, gathered by the app.
/// UI-free and language-neutral: the decision carries a localization key.</summary>
public sealed record LockContext(
    AppCategory Category,
    TimeSpan ForegroundDuration,
    TimeSpan IdleTime,
    double? MostStaleProjectDays,
    bool FocusSessionActive,
    PetCondition Condition,
    bool RecentProjectActivity,
    TimeSpan? TimeSinceLastUnlock);

public sealed record LockDecision(LockAction Action, string ReasonKey)
{
    public static readonly LockDecision None = new(LockAction.None, "lock.reason.none");
}

/// <summary>
/// The sleep-lock policy: the pet is a focus guardian, not a nuisance.
/// Distraction apps get locked only when there is a real reason (a stale
/// project, an active focus session, or a hungry/sick pet); work apps only
/// get a brief nap while the user is idle; essential apps are never touched.
/// </summary>
public static class LockPolicy
{
    /// <summary>Built-in essential processes (without .exe). These always win
    /// over user categorization: the pet never sleeps on them.</summary>
    public static readonly IReadOnlySet<string> BuiltInEssentialProcesses =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "taskmgr", "csrss", "winlogon", "dwm", "sihost",
            "SearchHost", "StartMenuExperienceHost", "TextInputHost",
            "SystemSettings", "mmc", "regedit", "LifePet.App",
        };

    public static string NormalizeProcessName(string? name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        return trimmed;
    }

    public static bool IsBuiltInEssential(string processName) =>
        BuiltInEssentialProcesses.Contains(NormalizeProcessName(processName));

    public static LockDecision Decide(LockContext context, LifePetSettings settings)
    {
        if (context.Condition == PetCondition.Dead) return LockDecision.None;

        // Cooldown after any unlock: never instantly re-lock/re-nap.
        if (context.TimeSinceLastUnlock is { } sinceUnlock &&
            sinceUnlock < TimeSpan.FromMinutes(Math.Max(0, settings.LockCooldownMinutes)))
            return new LockDecision(LockAction.None, "lock.reason.cooldown");

        return context.Category switch
        {
            AppCategory.Distraction => DecideDistraction(context, settings),
            AppCategory.Work => DecideWork(context, settings),
            // Essential and unclassified apps are never slept on.
            _ => LockDecision.None,
        };
    }

    private static LockDecision DecideDistraction(LockContext context, LifePetSettings settings)
    {
        if (context.ForegroundDuration <
            TimeSpan.FromMinutes(Math.Max(0, settings.DistractionThresholdMinutes)))
            return LockDecision.None;

        // A lock needs a real reason; otherwise it is just a nuisance.
        if (context.FocusSessionActive)
            return new LockDecision(LockAction.LockDistractionApp, "lock.reason.focus");
        if (context.MostStaleProjectDays is >= 1)
            return new LockDecision(LockAction.LockDistractionApp, "lock.reason.staleProject");
        if (context.Condition is PetCondition.Hungry or PetCondition.Sick or PetCondition.Critical)
            return new LockDecision(LockAction.LockDistractionApp, "lock.reason.petNeedsYou");
        return LockDecision.None;
    }

    private static LockDecision DecideWork(LockContext context, LifePetSettings settings)
    {
        // Never nap on a work app while the user is coding/building:
        // recent input (low idle), recent project activity, or an active
        // focus session all block the nap. Only a truly idle user gets one.
        if (context.FocusSessionActive || context.RecentProjectActivity)
            return LockDecision.None;
        if (context.IdleTime <
            TimeSpan.FromMinutes(Math.Max(0, settings.WorkNapIdleMinutes)))
            return LockDecision.None;
        return new LockDecision(LockAction.NapOnWorkApp, "lock.reason.workIdle");
    }

    /// <summary>
    /// Unlock rules. A distraction lock opens only through real activity
    /// (short focus completed or a new commit) or the emergency button;
    /// whistling only makes the pet stir. A work nap (and the manual test
    /// lock) wakes instantly on a whistle.
    /// </summary>
    public static bool CanUnlock(LockKind kind, UnlockTrigger trigger) => trigger switch
    {
        UnlockTrigger.Emergency => true, // always available, costs XP
        UnlockTrigger.Whistle => kind != LockKind.DistractionLock,
        UnlockTrigger.ShortFocusCompleted => true,
        UnlockTrigger.NewCommit => true,
        _ => false,
    };
}
