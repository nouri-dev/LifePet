using LifePet.Core;
using Xunit;

namespace LifePet.Core.Tests;

public class LockPolicyTests
{
    private static readonly DateTimeOffset T0 =
        new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static LifePetSettings Settings() => new()
    {
        DistractionThresholdMinutes = 10,
        WorkNapIdleMinutes = 10,
        ShortFocusMinutes = 10,
        LockCooldownMinutes = 15,
    };

    private static LockContext Context(
        AppCategory category = AppCategory.Distraction,
        double foregroundMinutes = 15,
        double idleMinutes = 0,
        double? staleDays = null,
        bool focusActive = false,
        PetCondition condition = PetCondition.Happy,
        bool recentProjectActivity = false,
        double? minutesSinceUnlock = null) => new(
            category,
            TimeSpan.FromMinutes(foregroundMinutes),
            TimeSpan.FromMinutes(idleMinutes),
            staleDays,
            focusActive,
            condition,
            recentProjectActivity,
            minutesSinceUnlock is { } m ? TimeSpan.FromMinutes(m) : null);

    // --- Distraction lock -------------------------------------------------

    [Fact]
    public void DistractionLocksWhenProjectStalePastThreshold()
    {
        var decision = LockPolicy.Decide(Context(staleDays: 3), Settings());
        Assert.Equal(LockAction.LockDistractionApp, decision.Action);
        Assert.Equal("lock.reason.staleProject", decision.ReasonKey);
    }

    [Fact]
    public void DistractionLocksDuringFocusSession()
    {
        var decision = LockPolicy.Decide(Context(focusActive: true), Settings());
        Assert.Equal(LockAction.LockDistractionApp, decision.Action);
        Assert.Equal("lock.reason.focus", decision.ReasonKey);
    }

    [Theory]
    [InlineData(PetCondition.Hungry)]
    [InlineData(PetCondition.Sick)]
    [InlineData(PetCondition.Critical)]
    public void DistractionLocksWhenPetNeedsYou(PetCondition condition)
    {
        var decision = LockPolicy.Decide(Context(condition: condition), Settings());
        Assert.Equal(LockAction.LockDistractionApp, decision.Action);
        Assert.Equal("lock.reason.petNeedsYou", decision.ReasonKey);
    }

    [Fact]
    public void DistractionNeedsThresholdAndAReason()
    {
        // Past threshold but no reason: no lock, pet is not a nuisance.
        Assert.Equal(LockAction.None,
            LockPolicy.Decide(Context(staleDays: 0.5), Settings()).Action);
        // Reason exists but threshold not reached yet: no lock.
        Assert.Equal(LockAction.None,
            LockPolicy.Decide(Context(foregroundMinutes: 5, staleDays: 3), Settings()).Action);
    }

    // --- Work nap -----------------------------------------------------------

    [Fact]
    public void WorkNapOnlyWhenIdle()
    {
        var nap = LockPolicy.Decide(
            Context(AppCategory.Work, idleMinutes: 20), Settings());
        Assert.Equal(LockAction.NapOnWorkApp, nap.Action);

        // User is actively coding (low idle): never nap.
        Assert.Equal(LockAction.None, LockPolicy.Decide(
            Context(AppCategory.Work, idleMinutes: 1), Settings()).Action);
        // Recent project activity (build/agent) blocks the nap even if idle.
        Assert.Equal(LockAction.None, LockPolicy.Decide(
            Context(AppCategory.Work, idleMinutes: 20, recentProjectActivity: true),
            Settings()).Action);
        // An active focus session blocks the nap.
        Assert.Equal(LockAction.None, LockPolicy.Decide(
            Context(AppCategory.Work, idleMinutes: 20, focusActive: true),
            Settings()).Action);
    }

    // --- Essential / unclassified / dead ------------------------------------

    [Theory]
    [InlineData(AppCategory.Essential)]
    [InlineData(AppCategory.Unclassified)]
    public void EssentialAndUnclassifiedNeverSleptOn(AppCategory category)
    {
        var decision = LockPolicy.Decide(
            Context(category, foregroundMinutes: 600, idleMinutes: 600,
                staleDays: 30, focusActive: true, condition: PetCondition.Sick),
            Settings());
        Assert.Equal(LockAction.None, decision.Action);
    }

    [Fact]
    public void DeadPetLocksNothing()
    {
        var decision = LockPolicy.Decide(
            Context(staleDays: 30, condition: PetCondition.Dead), Settings());
        Assert.Equal(LockAction.None, decision.Action);
    }

    // --- Cooldown -------------------------------------------------------------

    [Fact]
    public void CooldownPreventsInstantRelock()
    {
        var during = LockPolicy.Decide(
            Context(staleDays: 3, minutesSinceUnlock: 5), Settings());
        Assert.Equal(LockAction.None, during.Action);
        Assert.Equal("lock.reason.cooldown", during.ReasonKey);

        var after = LockPolicy.Decide(
            Context(staleDays: 3, minutesSinceUnlock: 16), Settings());
        Assert.Equal(LockAction.LockDistractionApp, after.Action);
    }

    // --- Unlock rules -----------------------------------------------------------

    [Fact]
    public void WhistleDoesNotUnlockDistractionButWakesNap()
    {
        Assert.False(LockPolicy.CanUnlock(LockKind.DistractionLock, UnlockTrigger.Whistle));
        Assert.True(LockPolicy.CanUnlock(LockKind.WorkNap, UnlockTrigger.Whistle));
        Assert.True(LockPolicy.CanUnlock(LockKind.ManualLock, UnlockTrigger.Whistle));
    }

    [Fact]
    public void RealActivityAndEmergencyUnlockDistraction()
    {
        Assert.True(LockPolicy.CanUnlock(
            LockKind.DistractionLock, UnlockTrigger.ShortFocusCompleted));
        Assert.True(LockPolicy.CanUnlock(
            LockKind.DistractionLock, UnlockTrigger.NewCommit));
        Assert.True(LockPolicy.CanUnlock(
            LockKind.DistractionLock, UnlockTrigger.Emergency));
    }

    [Fact]
    public void EmergencyUnlockCostsXp()
    {
        var state = new PetState { Xp = 100, LastActivityAt = T0, LastTickAt = T0 };
        var engine = new PetEngine(state);
        var diary = engine.ApplyEmergencyUnlockPenalty(T0);
        Assert.Equal(100 - PetEngine.EmergencyUnlockXpPenalty, state.Xp);
        Assert.Equal("diary.emergencyUnlock.title", diary.TitleKey);

        // Penalty never takes XP below zero.
        var poor = new PetState { Xp = 5, LastActivityAt = T0, LastTickAt = T0 };
        new PetEngine(poor).ApplyEmergencyUnlockPenalty(T0);
        Assert.Equal(0, poor.Xp);
    }

    // --- Categorization -----------------------------------------------------------

    [Fact]
    public void CategorizationPersistsInExactlyOneList()
    {
        var settings = Settings();
        settings.SetAppCategory("chrome.exe", AppCategory.Distraction);
        Assert.Equal(AppCategory.Distraction, settings.GetAppCategory("chrome"));
        Assert.Equal(AppCategory.Distraction, settings.GetAppCategory("Chrome.EXE"));

        settings.SetAppCategory("chrome", AppCategory.Work);
        Assert.Equal(AppCategory.Work, settings.GetAppCategory("chrome"));
        Assert.DoesNotContain("chrome", settings.DistractionApps);

        settings.SetAppCategory("chrome", AppCategory.Unclassified);
        Assert.Equal(AppCategory.Unclassified, settings.GetAppCategory("chrome"));
    }

    [Fact]
    public void BuiltInEssentialAlwaysWins()
    {
        var settings = Settings();
        settings.SetAppCategory("explorer", AppCategory.Distraction);
        Assert.Equal(AppCategory.Essential, settings.GetAppCategory("explorer"));
        Assert.Equal(AppCategory.Essential, settings.GetAppCategory("taskmgr"));
        Assert.Equal(AppCategory.Essential, settings.GetAppCategory("LifePet.App"));
    }

    [Fact]
    public void LockDiaryEntriesUseMessageKeys()
    {
        var state = new PetState { LastActivityAt = T0, LastTickAt = T0 };
        var engine = new PetEngine(state);
        var started = engine.RecordLockStarted("chrome", LockKind.DistractionLock, T0);
        Assert.Equal("diary.lock.title", started.TitleKey);
        var nap = engine.RecordLockStarted("devenv", LockKind.WorkNap, T0);
        Assert.Equal("diary.nap.title", nap.TitleKey);
        var ended = engine.RecordLockEnded(
            "chrome", LockKind.DistractionLock, UnlockTrigger.NewCommit, T0);
        Assert.Equal("diary.unlockCommit.text", ended!.TextKey);
        Assert.Null(engine.RecordLockEnded(
            "chrome", LockKind.DistractionLock, UnlockTrigger.Emergency, T0));
    }
}
