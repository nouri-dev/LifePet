using LifePet.Core;
using Xunit;

namespace LifePet.Core.Tests;

public class PetEngineTests
{
    private static readonly DateTimeOffset T0 =
        new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static (PetEngine Engine, PetState State) NewPet(bool hardcore = false)
    {
        var state = new PetState
        {
            Hardcore = hardcore,
            CreatedAt = T0,
            LastActivityAt = T0,
            LastTickAt = T0,
        };
        return (new PetEngine(state), state);
    }

    [Fact]
    public void CommitRewardsXpAndFood()
    {
        var (engine, state) = NewPet();
        var hungerBefore = state.Hunger;
        var result = engine.ApplyActivity(
            ActivityEvent.Commit("AmirPortfolio", "fix seo", T0.AddHours(1)));
        Assert.Equal(20, result.XpGained);
        Assert.Equal(20, state.Xp);
        Assert.True(state.Hunger < hungerBefore);
        Assert.NotNull(result.Diary);
        Assert.Equal("msg.commit", result.MessageKey);
    }

    [Fact]
    public void BuildSuccessIsWorthMoreThanCommit()
    {
        var (engine, _) = NewPet();
        var commit = engine.ApplyActivity(ActivityEvent.Commit("p", "m", T0.AddHours(1)));
        var build = engine.ApplyActivity(ActivityEvent.BuildSucceeded("p", T0.AddHours(2)));
        Assert.True(build.XpGained > commit.XpGained);
    }

    [Fact]
    public void CommitSpamIsBlockedByCooldown()
    {
        var (engine, state) = NewPet();
        engine.ApplyActivity(ActivityEvent.Commit("p", "a", T0.AddHours(1)));
        var spam = engine.ApplyActivity(ActivityEvent.Commit("p", "b", T0.AddHours(1).AddMinutes(2)));
        Assert.True(spam.BlockedByCooldown);
        Assert.Equal(0, spam.XpGained);
        Assert.Equal(20, state.Xp);
        // After the cooldown, a new commit feeds again.
        var later = engine.ApplyActivity(ActivityEvent.Commit("p", "c", T0.AddHours(2)));
        Assert.Equal(20, later.XpGained);
    }

    [Fact]
    public void ReturnToStaleProjectEarnsBonusAndSkipsCooldown()
    {
        var (engine, _) = NewPet();
        engine.ApplyActivity(ActivityEvent.Commit("p", "a", T0.AddHours(1)));
        var revival = engine.ApplyActivity(ActivityEvent.Commit(
            "old-project", "back again", T0.AddHours(1).AddMinutes(1), returnToStale: true));
        Assert.Equal(35, revival.XpGained); // 20 + 15 bonus
    }

    [Fact]
    public void FailedBuildGivesNoXpButCountsAsShowingUp()
    {
        var (engine, state) = NewPet();
        var result = engine.ApplyActivity(ActivityEvent.BuildFailed("p", T0.AddDays(2)));
        Assert.Equal(0, result.XpGained);
        Assert.Equal(T0.AddDays(2), state.LastActivityAt);
    }

    [Fact]
    public void OneDayNeglectMakesPetHungry()
    {
        var (engine, state) = NewPet();
        engine.Tick(T0.AddDays(1));
        Assert.Equal(PetCondition.Hungry, state.ConditionAt(T0.AddDays(1)));
    }

    [Fact]
    public void ThreeDaysNeglectMakesPetSickAndLocksEvolution()
    {
        var (engine, state) = NewPet();
        engine.Tick(T0.AddDays(3));
        Assert.Equal(PetCondition.Sick, state.ConditionAt(T0.AddDays(3)));
        Assert.True(state.EvolutionLocked);
        Assert.True(state.Health <= 50);
    }

    [Fact]
    public void SevenDaysNeglectCostsXpOncePerDay()
    {
        var (engine, state) = NewPet();
        state.Xp = 100;
        engine.Tick(T0.AddDays(7));
        Assert.Equal(80, state.Xp);
        engine.Tick(T0.AddDays(7).AddHours(3)); // same day: no double drain
        Assert.Equal(80, state.Xp);
        engine.Tick(T0.AddDays(8));
        Assert.Equal(60, state.Xp);
    }

    [Fact]
    public void TenDaysNeglectIsCriticalAndNeedsRecoveryMissions()
    {
        var (engine, state) = NewPet();
        engine.Tick(T0.AddDays(10));
        Assert.Equal(PetCondition.Critical, state.ConditionAt(T0.AddDays(10)));
        Assert.Equal(PetEngine.CriticalRecoveryMissions, state.CriticalRecoveryRemaining);

        // One activity is not enough to leave the critical state.
        engine.ApplyActivity(ActivityEvent.Commit("p", "rescue 1", T0.AddDays(10).AddHours(1)));
        Assert.Equal(PetCondition.Critical, state.ConditionAt(T0.AddDays(10).AddHours(1)));

        engine.ApplyActivity(ActivityEvent.BuildSucceeded("p", T0.AddDays(10).AddHours(2)));
        engine.ApplyActivity(ActivityEvent.FocusSession(25, T0.AddDays(10).AddHours(3)));
        Assert.Equal(0, state.CriticalRecoveryRemaining);
        Assert.NotEqual(PetCondition.Critical, state.ConditionAt(T0.AddDays(10).AddHours(3)));
    }

    [Fact]
    public void NormalModeNeverDiesEvenAfterLongNeglect()
    {
        var (engine, state) = NewPet(hardcore: false);
        engine.Tick(T0.AddDays(60));
        Assert.False(state.IsDead);
        Assert.True(state.Health >= 5);
    }

    [Fact]
    public void HardcoreModeDiesAfterLongNeglect()
    {
        var (engine, state) = NewPet(hardcore: true);
        engine.Tick(T0.AddDays(13));
        Assert.False(state.IsDead);
        engine.Tick(T0.AddDays(14));
        Assert.True(state.IsDead);
        Assert.Equal(PetCondition.Dead, state.ConditionAt(T0.AddDays(14)));
        // Dead pets gain nothing.
        var result = engine.ApplyActivity(ActivityEvent.Commit("p", "too late", T0.AddDays(15)));
        Assert.Equal(0, result.XpGained);
    }

    [Fact]
    public void RecoveryFromSicknessUnlocksEvolution()
    {
        var (engine, state) = NewPet();
        engine.Tick(T0.AddDays(3));
        Assert.True(state.EvolutionLocked);
        for (var i = 0; i < 4; i++)
            engine.ApplyActivity(ActivityEvent.BuildSucceeded("p", T0.AddDays(3).AddHours(i + 1)));
        Assert.False(state.EvolutionLocked);
        Assert.Equal(PetCondition.Happy, state.ConditionAt(T0.AddDays(3).AddHours(5)));
    }

    [Fact]
    public void LevelAndEvolutionGrowWithXp()
    {
        var (engine, state) = NewPet();
        for (var i = 0; i < 5; i++) // 5 green builds = 150 XP -> level 2, Baby
            engine.ApplyActivity(ActivityEvent.BuildSucceeded("p", T0.AddHours(i + 1)));
        Assert.Equal(150, state.Xp);
        Assert.Equal(2, state.Level);
        Assert.Equal(EvolutionStage.Baby, state.EvolutionStage);
        Assert.Contains(engine.DiaryEntries, d => d.TitleKey == "diary.evolution.title");
    }

    [Fact]
    public void EmergencyUnlockCostsXp()
    {
        var (engine, state) = NewPet();
        state.Xp = 50;
        engine.ApplyEmergencyUnlockPenalty(T0.AddHours(1));
        Assert.Equal(20, state.Xp);
        state.Xp = 10; // never below zero
        engine.ApplyEmergencyUnlockPenalty(T0.AddHours(2));
        Assert.Equal(0, state.Xp);
    }

    [Fact]
    public void FutureActivityKindsPlugIntoSameEngine()
    {
        var (engine, state) = NewPet();
        var study = engine.ApplyActivity(new ActivityEvent(
            ActivityKind.Study, "study-session", "معادلات دیفرانسیل", "فصل ۱", T0.AddHours(1)));
        var exercise = engine.ApplyActivity(new ActivityEvent(
            ActivityKind.Exercise, "workout", "ورزش", "پیاده‌روی", T0.AddHours(2)));
        Assert.True(study.XpGained > 0);
        Assert.True(exercise.XpGained > 0);
        Assert.Equal(study.XpGained + exercise.XpGained, state.Xp);
    }

    [Fact]
    public void DiaryIsGeneratedFromEvents()
    {
        var (engine, _) = NewPet();
        engine.ApplyActivity(ActivityEvent.Commit("AmirPortfolio", "seo batch", T0.AddHours(1)));
        engine.Tick(T0.AddDays(4));
        // Core emits keys + parameters only; the app localizes fa/en.
        Assert.Contains(engine.DiaryEntries,
            d => d.Args.TryGetValue("description", out var v) && v.Contains("seo batch"));
        Assert.Contains(engine.DiaryEntries, d => d.TitleKey == "diary.sick.title");
        Assert.All(engine.DiaryEntries, d => Assert.StartsWith("diary.", d.TitleKey));
    }
}
