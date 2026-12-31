using LifePet.Core;
using Xunit;

namespace LifePet.Core.Tests;

/// <summary>v0.3.2: Lux's five abilities are Core rules with persisted
/// levels both shells render — lantern glow, magic sparkles, hat
/// magic, sovereign lock, star core.</summary>
public class LuxAbilityTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);

    private static PetState Lux() => new()
    {
        CharacterId = "lux",
        CharacterChosen = true,
        Health = 90, Hunger = 20, Happiness = 70, Energy = 80,
        LastActivityAt = Now, LastTickAt = Now,
    };

    [Fact]
    public void Lantern_BrightAndPulsingWhileAgentWorks_GentleIdle_DimCritical()
    {
        var state = Lux();
        var idle = LuxAbilities.Evaluate(state, Now);
        Assert.Equal(0.65, idle.LanternLevel);
        Assert.False(idle.LanternPulse);

        var working = LuxAbilities.Evaluate(state, Now,
            new LuxAbilityContext(AgentWorking: true));
        Assert.True(working.LanternLevel >= 0.9);
        Assert.True(working.LanternPulse);
        Assert.Equal("focused", working.HatMood);

        var focus = LuxAbilities.Evaluate(state, Now,
            new LuxAbilityContext(FocusActive: true));
        Assert.True(focus.LanternPulse);

        state.CriticalRecoveryRemaining = 2;
        var critical = LuxAbilities.Evaluate(state, Now,
            new LuxAbilityContext(AgentWorking: true));
        Assert.True(critical.LanternLevel < 0.25);
        Assert.False(critical.LanternPulse);
        Assert.Equal("droop", critical.HatMood);
    }

    [Fact]
    public void Lantern_DimsWhenSleepy()
    {
        var state = Lux();
        state.Energy = 10;
        var snap = LuxAbilities.Evaluate(state, Now);
        Assert.True(snap.LanternLevel <= 0.35);
        Assert.Equal("droop", snap.HatMood);
    }

    [Fact]
    public void Sparkles_OnlyOnNamedEvents_AndExpire()
    {
        var state = Lux();
        LuxAbilities.Evaluate(state, Now);
        Assert.False(LuxAbilities.SparklesActive(state, Now));

        LuxAbilities.Evaluate(state, Now,
            new LuxAbilityContext(Sparkle: LuxSparkleEvent.Whistle));
        Assert.True(LuxAbilities.SparklesActive(state, Now));
        Assert.True(LuxAbilities.SparklesActive(
            state, Now.AddSeconds(1.5)));
        Assert.False(LuxAbilities.SparklesActive(
            state, Now.AddSeconds(2.0)));

        // Commit bursts longer and stronger than a whistle.
        var (whistleSec, whistleInt) =
            LuxAbilities.SparkleSpec(LuxSparkleEvent.Whistle);
        var (commitSec, commitInt) =
            LuxAbilities.SparkleSpec(LuxSparkleEvent.Commit);
        Assert.True(commitSec > whistleSec);
        Assert.True(commitInt > whistleInt);
    }

    [Fact]
    public void Engine_CommitAndMischiefAndWhistle_BurstSparkles()
    {
        var state = Lux();
        var engine = new PetEngine(state);
        engine.ApplyActivity(ActivityEvent.Commit("repo", "fix", Now));
        Assert.True(LuxAbilities.SparklesActive(state, Now));
        Assert.True(state.LuxLanternLevel >= 0.9);
        Assert.Equal("joyful", state.LuxHatMood);

        var later = Now.AddMinutes(30);
        state.LastActivityAt = later;
        engine.RecordMischief(MischiefAction.FakeKeyPress, "", later);
        Assert.True(LuxAbilities.SparklesActive(state, later));

        var whistleAt = later.AddMinutes(30);
        engine.RecordWhistle(whistleAt);
        Assert.True(LuxAbilities.SparklesActive(state, whistleAt));
    }

    [Fact]
    public void Hat_JoyfulOnHighHappiness_CalmOtherwise()
    {
        var state = Lux();
        state.Happiness = 95;
        Assert.Equal("joyful", LuxAbilities.Evaluate(state, Now).HatMood);
        state.Happiness = 60;
        Assert.Equal("calm", LuxAbilities.Evaluate(state, Now).HatMood);
    }

    [Fact]
    public void SovereignLock_OnlyLuxDistraction_WhistleCannotOpen_RealActivityCan()
    {
        var state = Lux();
        var engine = new PetEngine(state);
        engine.RecordLockStarted("chrome", LockKind.DistractionLock, Now);
        Assert.True(state.LuxSovereignLock);

        // The existing lock rule is the sovereign rule: whistle stirs,
        // focus/commit/emergency open.
        Assert.False(LockPolicy.CanUnlock(
            LockKind.DistractionLock, UnlockTrigger.Whistle));
        Assert.True(LockPolicy.CanUnlock(
            LockKind.DistractionLock, UnlockTrigger.ShortFocusCompleted));
        Assert.True(LockPolicy.CanUnlock(
            LockKind.DistractionLock, UnlockTrigger.NewCommit));

        engine.RecordLockEnded("chrome", LockKind.DistractionLock,
            UnlockTrigger.NewCommit, Now.AddMinutes(5));
        Assert.False(state.LuxSovereignLock);

        // Work nap / manual lock never get the seal, even for Lux.
        engine.RecordLockStarted("devenv", LockKind.WorkNap, Now);
        Assert.False(state.LuxSovereignLock);
        engine.RecordLockStarted("chrome", LockKind.ManualLock, Now);
        Assert.False(state.LuxSovereignLock);
    }

    [Fact]
    public void SovereignLock_OtherCharactersKeepPlainLock()
    {
        foreach (var id in new[] { "pixel", "bolt", "ember" })
        {
            var state = Lux();
            state.CharacterId = id;
            var engine = new PetEngine(state);
            engine.RecordLockStarted("chrome", LockKind.DistractionLock, Now);
            Assert.False(state.LuxSovereignLock);
        }
    }

    [Fact]
    public void StarCore_LevelFromProgress_BrightnessStepsAndDims()
    {
        Assert.Equal(0, LuxAbilities.StarCoreLevelFor(0, 1));
        Assert.Equal(1, LuxAbilities.StarCoreLevelFor(50, 1));
        Assert.Equal(2, LuxAbilities.StarCoreLevelFor(100, 2));
        Assert.Equal(3, LuxAbilities.StarCoreLevelFor(400, 5));
        Assert.Equal(5, LuxAbilities.StarCoreLevelFor(1900, 20));

        var state = Lux();
        var low = LuxAbilities.Evaluate(state, Now);
        state.Xp = 900;
        state.Level = 10;
        var high = LuxAbilities.Evaluate(state, Now);
        Assert.True(high.StarCoreLevel > low.StarCoreLevel);
        Assert.True(high.StarCoreBrightness > low.StarCoreBrightness);

        state.CriticalRecoveryRemaining = 1;
        var dim = LuxAbilities.Evaluate(state, Now);
        Assert.True(dim.StarCoreBrightness < high.StarCoreBrightness * 0.5);
    }

    [Fact]
    public void Tick_UpdatesAbilityLevelsAsConditionDecays()
    {
        var state = Lux();
        var engine = new PetEngine(state);
        engine.Tick(Now.AddDays(11)); // critical by neglect
        Assert.True(state.LuxLanternLevel < 0.25);
        Assert.Equal("droop", state.LuxHatMood);
    }
}
