namespace LifePet.Core;

/// <summary>Events that may burst Lux's magic sparkles. Core decides
/// duration + intensity per event; shells only draw star particles
/// until <see cref="PetState.LuxSparkleUntilUnix"/>.</summary>
public enum LuxSparkleEvent
{
    None,
    Whistle,
    Commit,
    BuildSuccess,
    Mischief,
    Focus,
}

/// <summary>Everything Core needs to judge Lux's ability levels.
/// Gathered by the app/engine; shells never compute these rules.</summary>
public sealed record LuxAbilityContext(
    bool FocusActive = false,
    bool AgentWorking = false,
    LuxSparkleEvent Sparkle = LuxSparkleEvent.None,
    /// <summary>null = lock state unchanged (keep current sovereign
    /// flag); otherwise the lock kind now in force, or null-kind
    /// sentinel via <see cref="LockEnded"/>.</summary>
    LockKind? LockStarted = null,
    bool LockEnded = false);

/// <summary>Snapshot of the five ability levels after an evaluation
/// (mirrors the persisted PetState fields).</summary>
public sealed record LuxAbilitySnapshot(
    double LanternLevel,
    bool LanternPulse,
    double SparkleIntensity,
    string HatMood,
    bool SovereignLock,
    int StarCoreLevel,
    double StarCoreBrightness);

/// <summary>
/// Lux's five exclusive abilities as real rules (v0.3.2), not card
/// text: lantern-glow, magic-sparkles, hat-magic, sovereign-lock and
/// star-core. Core evaluates them from the true simulation state
/// (condition, energy, happiness, XP/level, focus/agent activity,
/// lock kind) and persists the levels in PetState; the WPF desktop
/// and the Godot house only render those numbers. Other characters
/// are untouched: their lock stays the plain lock, and no ability
/// field ever changes their presentation.
/// </summary>
public static class LuxAbilities
{
    public const string LuxId = "lux";

    public static bool IsLux(PetState state) =>
        CharacterRegistry.Find(state.CharacterId).Id == LuxId;

    /// <summary>Star-core level from real progress: XP milestones
    /// (level = 1 + XP/100, so these track evolution stages).</summary>
    public static int StarCoreLevelFor(int xp, int level) =>
        level >= 20 ? 5 :
        level >= 10 ? 4 :
        level >= 5 ? 3 :
        level >= 2 ? 2 :
        xp >= 50 ? 1 : 0;

    /// <summary>(duration seconds, intensity) per sparkle event.</summary>
    public static (double Seconds, double Intensity) SparkleSpec(
        LuxSparkleEvent e) => e switch
        {
            LuxSparkleEvent.Whistle => (1.6, 0.8),
            LuxSparkleEvent.Commit => (2.4, 1.0),
            LuxSparkleEvent.BuildSuccess => (2.0, 0.9),
            LuxSparkleEvent.Mischief => (1.8, 0.85),
            LuxSparkleEvent.Focus => (2.0, 0.9),
            _ => (0.0, 0.0),
        };

    /// <summary>
    /// Recomputes every ability level from the simulation state and
    /// writes them into <paramref name="state"/> for the shells.
    /// Safe to call on every tick/activity/lock change.
    /// </summary>
    public static LuxAbilitySnapshot Evaluate(
        PetState state, DateTimeOffset now, LuxAbilityContext? context = null)
    {
        context ??= new LuxAbilityContext();
        var condition = state.ConditionAt(now);
        var sleepy = state.Energy < 25 && condition == PetCondition.Happy;
        var working = context.FocusActive || context.AgentWorking;

        // 1) Lantern glow: real work = bright + pulsing, idle =
        // gentle, sleepy/sick/critical/dead = dim.
        var lantern = condition switch
        {
            PetCondition.Dead => 0.08,
            PetCondition.Critical => 0.18,
            PetCondition.Sick => 0.32,
            PetCondition.Hungry => 0.50,
            _ when sleepy => 0.35,
            _ when working => 0.95,
            _ => 0.65,
        };
        // A fresh celebration event (commit/build/focus) flares the
        // lanterns even between work sessions.
        if (context.Sparkle is LuxSparkleEvent.Commit
                or LuxSparkleEvent.BuildSuccess or LuxSparkleEvent.Focus
            && condition is PetCondition.Happy or PetCondition.Hungry)
            lantern = Math.Max(lantern, 0.92);
        state.LuxLanternLevel = lantern;
        state.LuxLanternPulse = working && condition == PetCondition.Happy;

        // 2) Magic sparkles: only on the named events, never ambient.
        if (context.Sparkle != LuxSparkleEvent.None && !state.IsDead)
        {
            var (seconds, intensity) = SparkleSpec(context.Sparkle);
            state.LuxSparkleUntilUnix =
                now.ToUnixTimeMilliseconds() / 1000.0 + seconds;
            state.LuxSparkleIntensity = intensity;
        }
        else if (now.ToUnixTimeMilliseconds() / 1000.0 >=
                 state.LuxSparkleUntilUnix)
        {
            state.LuxSparkleIntensity = 0;
        }

        // 3) Hat magic: droops sleepy/sick, still+serious while
        // working, joyful hop on celebration / high happiness.
        state.LuxHatMood =
            condition is PetCondition.Dead or PetCondition.Critical
                or PetCondition.Sick || sleepy ? "droop" :
            working ? "focused" :
            context.Sparkle is LuxSparkleEvent.Commit
                    or LuxSparkleEvent.BuildSuccess
                    or LuxSparkleEvent.Whistle
                || state.Happiness >= 85 ? "joyful" :
            "calm";

        // 4) Sovereign lock: only Lux, only a distraction lock.
        // Work naps and manual locks stay plain for everyone, and
        // switching character mid-lock drops the sovereign seal.
        if (context.LockEnded)
            state.LuxSovereignLock = false;
        else if (context.LockStarted is { } kind)
            state.LuxSovereignLock =
                IsLux(state) && kind == LockKind.DistractionLock;
        else if (!IsLux(state))
            state.LuxSovereignLock = false;

        // 5) Star core: level from XP/level progress, brightness
        // steps up with it and dims with condition; a fresh focus /
        // commit adds a small living boost.
        state.LuxStarCoreLevel = StarCoreLevelFor(state.Xp, state.Level);
        var brightness = 0.25 + 0.15 * state.LuxStarCoreLevel;
        brightness *= condition switch
        {
            PetCondition.Dead => 0.15,
            PetCondition.Critical => 0.35,
            PetCondition.Sick => 0.60,
            PetCondition.Hungry => 0.85,
            _ => 1.0,
        };
        if (context.Sparkle is LuxSparkleEvent.Focus
                or LuxSparkleEvent.Commit
            && condition == PetCondition.Happy)
            brightness = Math.Min(1.0, brightness + 0.10);
        state.LuxStarCoreBrightness = Math.Clamp(brightness, 0.0, 1.0);

        return new LuxAbilitySnapshot(
            state.LuxLanternLevel, state.LuxLanternPulse,
            state.LuxSparkleIntensity, state.LuxHatMood,
            state.LuxSovereignLock, state.LuxStarCoreLevel,
            state.LuxStarCoreBrightness);
    }

    /// <summary>True while a sparkle burst is still alive at
    /// <paramref name="now"/> (the shells' only sparkle question).</summary>
    public static bool SparklesActive(PetState state, DateTimeOffset now) =>
        IsLux(state) && state.LuxSparkleIntensity > 0 &&
        now.ToUnixTimeMilliseconds() / 1000.0 < state.LuxSparkleUntilUnix;
}
