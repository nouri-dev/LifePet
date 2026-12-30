using LifePet.Core;
using Xunit;

namespace LifePet.Core.Tests;

public class ReactionAndMischiefTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 12, 30, 18, 0, 0, TimeSpan.Zero);

    private static MischiefContext Context(
        bool enabled = true,
        DateTimeOffset? last = null,
        double idleMinutes = 0,
        PetCondition condition = PetCondition.Happy,
        double? staleDays = null,
        bool focus = false,
        bool locked = false) => new(
        Enabled: enabled,
        Now: Now,
        LastMischiefAt: last,
        IdleTime: TimeSpan.FromMinutes(idleMinutes),
        Condition: condition,
        MostStaleProjectDays: staleDays,
        HasStaleProject: staleDays is not null,
        FocusSessionActive: focus,
        LockActive: locked);

    [Fact]
    public void ReactionMapping_BuildAndCommitJump_FailureShakes()
    {
        Assert.Equal(PetReaction.Jump,
            ReactionMapper.ForActivity(ActivityEvent.BuildSucceeded("p", Now)));
        Assert.Equal(PetReaction.Jump,
            ReactionMapper.ForActivity(ActivityEvent.Commit("p", "m", Now)));
        Assert.Equal(PetReaction.Shake,
            ReactionMapper.ForActivity(ActivityEvent.BuildFailed("p", Now)));
        Assert.Equal(PetReaction.Hop,
            ReactionMapper.ForActivity(ActivityEvent.PatchApplied("p", Now)));
        Assert.Equal(PetReaction.Hop,
            ReactionMapper.ForActivity(ActivityEvent.SessionStarted("p", Now)));
    }

    [Fact]
    public void VisualState_WorkingWhenAgentRecent_SleepyWhenIdleLong()
    {
        Assert.Equal(PetVisualState.Working, ReactionMapper.VisualState(
            PetCondition.Happy, Now.AddMinutes(-1), TimeSpan.Zero, Now));
        Assert.Equal(PetVisualState.Sleepy, ReactionMapper.VisualState(
            PetCondition.Happy, null, TimeSpan.FromMinutes(15), Now));
        Assert.Equal(PetVisualState.Normal, ReactionMapper.VisualState(
            PetCondition.Happy, Now.AddMinutes(-30), TimeSpan.Zero, Now));
        // Health wins: a sick pet never looks like it is working.
        Assert.Equal(PetVisualState.Normal, ReactionMapper.VisualState(
            PetCondition.Sick, Now, TimeSpan.Zero, Now));
    }

    [Fact]
    public void SessionStart_IsNeutral_NoXpButCountsAsShowingUp()
    {
        var state = new PetState { LastActivityAt = Now.AddDays(-2) };
        var engine = new PetEngine(state);
        var result = engine.ApplyActivity(
            ActivityEvent.SessionStarted("AmirPortfolio", Now));
        Assert.Equal(0, result.XpGained);
        Assert.Equal("msg.agentWorking", result.MessageKey);
        Assert.Equal(Now, state.LastActivityAt);
    }

    [Fact]
    public void BridgeReader_ParsesSessionStartEvent()
    {
        var events = BridgeEventReader.ParseLines(
            ["{\"type\":\"session-start\",\"status\":\"started\"," +
             "\"timestamp\":\"2026-12-30T18:00:00+03:30\",\"project\":\"AmirPortfolio\"}"],
            "AmirPortfolio");
        var e = Assert.Single(events);
        Assert.Equal("session-start", e.Tag);
        Assert.Equal(ActivityOutcome.Neutral, e.Outcome);
    }

    [Fact]
    public void Mischief_StaleProjectOpensIt()
    {
        var decision = MischiefPolicy.Decide(
            Context(staleDays: 4), new LifePetSettings());
        Assert.Equal(MischiefAction.OpenStaleProject, decision.Action);
    }

    [Fact]
    public void Mischief_LongIdleOpensDiary_ShortIdleFakesKey()
    {
        Assert.Equal(MischiefAction.OpenDiary, MischiefPolicy.Decide(
            Context(idleMinutes: 12), new LifePetSettings()).Action);
        Assert.Equal(MischiefAction.FakeKeyPress, MischiefPolicy.Decide(
            Context(idleMinutes: 6), new LifePetSettings()).Action);
        Assert.Equal(MischiefAction.FakeKeyPress, MischiefPolicy.Decide(
            Context(condition: PetCondition.Hungry),
            new LifePetSettings()).Action);
    }

    [Fact]
    public void Mischief_NeverDuringFocusLockOrSickness()
    {
        var settings = new LifePetSettings();
        Assert.Equal(MischiefAction.None, MischiefPolicy.Decide(
            Context(staleDays: 5, focus: true), settings).Action);
        Assert.Equal(MischiefAction.None, MischiefPolicy.Decide(
            Context(staleDays: 5, locked: true), settings).Action);
        Assert.Equal(MischiefAction.None, MischiefPolicy.Decide(
            Context(staleDays: 5, condition: PetCondition.Sick),
            settings).Action);
        Assert.Equal(MischiefAction.None, MischiefPolicy.Decide(
            Context(staleDays: 5, enabled: false), settings).Action);
        Assert.Equal(MischiefAction.None, MischiefPolicy.Decide(
            Context(staleDays: 5),
            new LifePetSettings { MischiefEnabled = false }).Action);
    }

    [Fact]
    public void Mischief_CooldownAndNoReasonMeanNone()
    {
        var settings = new LifePetSettings();
        Assert.Equal(MischiefAction.None, MischiefPolicy.Decide(
            Context(staleDays: 5, last: Now.AddMinutes(-10)),
            settings).Action);
        Assert.Equal(MischiefAction.OpenStaleProject, MischiefPolicy.Decide(
            Context(staleDays: 5, last: Now.AddMinutes(-31)),
            settings).Action);
        // Busy user, fed pet, fresh projects: no mischief.
        Assert.Equal(MischiefAction.None, MischiefPolicy.Decide(
            Context(idleMinutes: 1, staleDays: 1), settings).Action);
    }
}
