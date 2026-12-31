namespace LifePet.Core;

/// <summary>
/// The generic pet engine. It knows nothing about programming specifically:
/// activity sources report <see cref="ActivityEvent"/>s and the engine turns
/// real activity into food/XP and neglect into a serious penalty ladder.
/// It is also language-neutral: every user-facing output is a localization
/// key + named parameters; the app renders fa/en/... text.
/// All methods take an explicit "now" so behaviour is fully testable.
/// </summary>
public sealed class PetEngine
{
    public const double HungryAfterDays = 1;
    public const double SickAfterDays = 3;
    public const double XpLossAfterDays = 7;
    public const double CriticalAfterDays = 10;
    public const double HardcoreDeathAfterDays = 14;
    public const int CriticalRecoveryMissions = 3;
    public const int EmergencyUnlockXpPenalty = 30;

    /// <summary>Same kind+tag rewards at most once per this window, so ten
    /// empty commits in a row do not mean ten meals.</summary>
    public static readonly TimeSpan RewardCooldown = TimeSpan.FromMinutes(10);

    public PetState State { get; }
    public List<DiaryEntry> DiaryEntries { get; } = new();

    public PetEngine(PetState state) => State = state;

    private static int BaseXp(ActivityEvent e) => e.Tag switch
    {
        "build-success" => 30, // a green build is worth more than a raw commit
        "commit" => 20,
        "patch" => 15,
        "focus-session" => 25,
        _ => e.Kind switch
        {
            ActivityKind.Study => 20,
            ActivityKind.Writing => 20,
            ActivityKind.Exercise => 20,
            ActivityKind.Habit => 10,
            _ => 10,
        },
    };

    public ActivityResult ApplyActivity(ActivityEvent e)
    {
        if (State.IsDead)
            return new ActivityResult(0, false, "msg.dead", Args(), null);

        // Trying counts as showing up, even when the build fails.
        if (e.Timestamp > State.LastActivityAt) State.LastActivityAt = e.Timestamp;
        State.LastPenaltyDayApplied = 0;

        if (e.Outcome == ActivityOutcome.Neutral)
        {
            // Agent session started: the pet wakes and watches, no food yet.
            State.Energy = Clamp(State.Energy + 2);
            // Lux: lanterns flare + pulse while the agent works.
            LuxAbilities.Evaluate(State, e.Timestamp,
                new LuxAbilityContext(AgentWorking: true));
            return new ActivityResult(0, false, "msg.agentWorking",
                Args(("source", e.Source), ("name", State.Name)), null);
        }

        if (e.Outcome == ActivityOutcome.Failure)
        {
            State.Happiness = Clamp(State.Happiness - 6);
            State.Energy = Clamp(State.Energy - 3);
            LuxAbilities.Evaluate(State, e.Timestamp);
            var failDiary = AddDiary(e.Timestamp, "diary.buildFailed.title",
                "diary.buildFailed.text", Args(("source", e.Source), ("name", State.Name)));
            return new ActivityResult(0, false, "msg.buildFailed", Args(), failDiary);
        }

        var key = $"{e.Kind}:{e.Tag}";
        if (!e.IsReturnToStaleProject &&
            State.LastRewardAt.TryGetValue(key, out var last) &&
            e.Timestamp - last < RewardCooldown)
        {
            State.Happiness = Clamp(State.Happiness + 2);
            LuxAbilities.Evaluate(State, e.Timestamp);
            return new ActivityResult(0, true, "msg.cooldown", Args(), null);
        }
        State.LastRewardAt[key] = e.Timestamp;

        var xp = (int)Math.Round(BaseXp(e) * e.Intensity);
        if (e.IsReturnToStaleProject) xp += 15; // reviving slept-on work is the habit we want
        State.Xp += xp;
        // Coins ride the same rewarded path: real activity only,
        // anti-spam cooldown already passed, daily cap in Economy.
        var coins = Economy.EarnCoins(State, e);

        var wasCritical = State.CriticalRecoveryRemaining > 0;
        State.Hunger = Clamp(State.Hunger - 25);
        State.Health = Clamp(State.Health + (wasCritical ? 18 : 10));
        State.Happiness = Clamp(State.Happiness + 12);
        State.Energy = Clamp(State.Energy - 5);

        DiaryEntry? diary = null;
        if (wasCritical)
        {
            State.CriticalRecoveryRemaining--;
            if (State.CriticalRecoveryRemaining == 0)
            {
                State.EvolutionLocked = false;
                diary = AddDiary(e.Timestamp, "diary.rescued.title", "diary.rescued.text",
                    Args(("name", State.Name)));
            }
        }
        else if (State.EvolutionLocked && State.Health >= 60)
        {
            State.EvolutionLocked = false;
        }

        diary ??= AddDiary(e.Timestamp,
            e.Tag is "commit" or "build-success" or "patch" or "focus-session"
                ? $"diary.{e.Tag}.title" : "diary.activity.title",
            e.IsReturnToStaleProject ? "diary.activityStale.text" : "diary.activity.text",
            Args(("description", e.Description), ("source", e.Source),
                 ("name", State.Name), ("xp", xp.ToString())));

        UpdateLevelAndEvolution(e.Timestamp);
        // Lux abilities react to the real event: commit / green build /
        // focus burst sparkles, flare lanterns, lift the hat and feed
        // the star core (levels already updated above).
        var starBefore = State.LuxStarCoreLevel;
        LuxAbilities.Evaluate(State, e.Timestamp, new LuxAbilityContext(
            Sparkle: e.Tag switch
            {
                "commit" => LuxSparkleEvent.Commit,
                "build-success" => LuxSparkleEvent.BuildSuccess,
                "focus-session" => LuxSparkleEvent.Focus,
                _ => LuxSparkleEvent.None,
            }));
        if (LuxAbilities.IsLux(State) && State.LuxStarCoreLevel > starBefore)
            AddDiary(e.Timestamp, "diary.luxStarCore.title",
                "diary.luxStarCore.text",
                Args(("name", State.Name),
                     ("level", State.LuxStarCoreLevel.ToString())));
        return new ActivityResult(xp, false, MessageKeyFor(e),
            Args(("xp", xp.ToString()), ("name", State.Name),
                 ("coins", coins.ToString())), diary, coins);
    }

    /// <summary>
    /// Applies time decay and the penalty ladder up to <paramref name="now"/>:
    /// 1 day hungry, 3 days sick + evolution locked, 7 days XP loss per day,
    /// 10 days critical (needs real recovery missions), and death at 14 days
    /// only in optional Hardcore mode. Normal mode never kills the pet.
    /// Returns diary entries generated by transitions.
    /// </summary>
    public IReadOnlyList<DiaryEntry> Tick(DateTimeOffset now)
    {
        var generated = new List<DiaryEntry>();
        if (State.IsDead)
        {
            State.LastTickAt = now;
            LuxAbilities.Evaluate(State, now);
            return generated;
        }

        var before = State.ConditionAt(State.LastTickAt);
        var elapsedDays = Math.Max(0, (now - State.LastTickAt).TotalDays);
        var neglectDays = Math.Max(0, (now - State.LastActivityAt).TotalDays);

        State.Hunger = Clamp(State.Hunger + 30 * elapsedDays);
        State.Happiness = Clamp(State.Happiness - 10 * elapsedDays);
        State.Energy = Clamp(State.Energy + 15 * elapsedDays); // resting
        State.Health = Clamp(State.Health + (State.Hunger > 80 ? -15 : 2) * elapsedDays);

        if (neglectDays >= SickAfterDays)
        {
            State.EvolutionLocked = true;
            State.Health = Math.Min(State.Health, 50);
        }

        if (neglectDays >= XpLossAfterDays)
        {
            var wholeDays = (int)Math.Floor(neglectDays);
            var lost = 0;
            for (var day = Math.Max((int)XpLossAfterDays, State.LastPenaltyDayApplied + 1);
                 day <= wholeDays; day++)
            {
                lost += Math.Min(20, State.Xp);
                State.Xp = Math.Max(0, State.Xp - 20);
                State.LastPenaltyDayApplied = day;
            }
            if (lost > 0)
            {
                generated.Add(AddDiary(now, "diary.xpPenalty.title", "diary.xpPenalty.text",
                    Args(("days", wholeDays.ToString()), ("lost", lost.ToString()))));
                UpdateLevelAndEvolution(now);
            }
        }

        if (neglectDays >= CriticalAfterDays && State.CriticalRecoveryRemaining == 0)
        {
            State.CriticalRecoveryRemaining = CriticalRecoveryMissions;
            State.Health = Math.Min(State.Health, 25);
            generated.Add(AddDiary(now, "diary.critical.title", "diary.critical.text",
                Args(("name", State.Name),
                     ("missions", CriticalRecoveryMissions.ToString()))));
        }

        if (State.Hardcore && neglectDays >= HardcoreDeathAfterDays)
        {
            State.IsDead = true;
            State.Health = 0;
            generated.Add(AddDiary(now, "diary.death.title", "diary.death.text",
                Args(("name", State.Name),
                     ("days", HardcoreDeathAfterDays.ToString("0")))));
            State.LastTickAt = now;
            return generated;
        }

        if (!State.Hardcore) State.Health = Math.Max(5, State.Health); // normal mode: never dies

        var after = State.ConditionAt(now);
        if (after != before && after == PetCondition.Sick)
            generated.Add(AddDiary(now, "diary.sick.title", "diary.sick.text",
                Args(("name", State.Name))));
        else if (after != before && after == PetCondition.Hungry)
            generated.Add(AddDiary(now, "diary.hungry.title", "diary.hungry.text",
                Args(("name", State.Name))));

        State.LastTickAt = now;
        // Ability levels follow condition/energy as time passes
        // (lanterns dim, hat droops, star core fades when critical).
        LuxAbilities.Evaluate(State, now);
        return generated;
    }

    /// <summary>Emergency unlock from the app-lock overlay: always possible,
    /// always costs XP, so the lock keeps its meaning.</summary>
    public DiaryEntry ApplyEmergencyUnlockPenalty(DateTimeOffset now)
    {
        var lost = Math.Min(EmergencyUnlockXpPenalty, State.Xp);
        State.Xp -= lost;
        LuxAbilities.Evaluate(State, now,
            new LuxAbilityContext(LockEnded: true));
        State.Happiness = Clamp(State.Happiness - 10);
        UpdateLevelAndEvolution(now);
        return AddDiary(now, "diary.emergencyUnlock.title", "diary.emergencyUnlock.text",
            Args(("lost", lost.ToString())));
    }

    /// <summary>Diary entry for falling asleep on an app (lock or nap).</summary>
    public DiaryEntry RecordLockStarted(string appName, LockKind kind, DateTimeOffset now)
    {
        // Sovereign lock: Lux on a distraction app gets the seal;
        // every other character/kind stays the plain lock.
        LuxAbilities.Evaluate(State, now,
            new LuxAbilityContext(LockStarted: kind));
        if (State.LuxSovereignLock)
            return AddDiary(now, "diary.luxSovereign.title",
                "diary.luxSovereign.text",
                Args(("name", State.Name), ("app", appName)));
        return AddDiary(now,
            kind == LockKind.WorkNap ? "diary.nap.title" : "diary.lock.title",
            kind == LockKind.WorkNap ? "diary.nap.text" : "diary.lock.text",
            Args(("name", State.Name), ("app", appName)));
    }

    /// <summary>Diary entry for waking up / unlocking an app. Emergency
    /// unlocks already get their own penalty entry, so they are skipped here.</summary>
    public DiaryEntry? RecordLockEnded(
        string appName, LockKind kind, UnlockTrigger trigger, DateTimeOffset now)
    {
        LuxAbilities.Evaluate(State, now,
            new LuxAbilityContext(LockEnded: true));
        if (trigger == UnlockTrigger.Emergency) return null;
        var textKey = trigger switch
        {
            UnlockTrigger.NewCommit => "diary.unlockCommit.text",
            UnlockTrigger.ShortFocusCompleted => "diary.unlockFocus.text",
            _ => "diary.unlockWhistle.text",
        };
        return AddDiary(now, "diary.unlock.title", textKey,
            Args(("name", State.Name), ("app", appName)));
    }

    /// <summary>Diary entry for a mischief act (stage 2).</summary>
    public DiaryEntry RecordMischief(
        MischiefAction action, string detail, DateTimeOffset now)
    {
        // Mischief bursts Lux's sparkles (Core-timed, not ambient).
        LuxAbilities.Evaluate(State, now,
            new LuxAbilityContext(Sparkle: LuxSparkleEvent.Mischief));
        var textKey = action switch
        {
            MischiefAction.OpenStaleProject => "diary.mischiefProject.text",
            MischiefAction.OpenDiary => "diary.mischiefDiary.text",
            _ => "diary.mischiefKey.text",
        };
        return AddDiary(now, "diary.mischief.title", textKey,
            Args(("name", State.Name), ("detail", detail)));
    }

    /// <summary>A whistle reached the pet: Lux answers with a sparkle
    /// burst and a joyful hat. No diary spam for a whistle.</summary>
    public void RecordWhistle(DateTimeOffset now) =>
        LuxAbilities.Evaluate(State, now,
            new LuxAbilityContext(Sparkle: LuxSparkleEvent.Whistle));

    /// <summary>Focus session started/stopped in a shell: lanterns and
    /// hat follow the real focus state immediately.</summary>
    public void RefreshFocusState(bool focusActive, DateTimeOffset now) =>
        LuxAbilities.Evaluate(State, now,
            new LuxAbilityContext(FocusActive: focusActive));

    public static EvolutionStage StageForLevel(int level) => level switch
    {
        >= 20 => EvolutionStage.Legend,
        >= 10 => EvolutionStage.Adult,
        >= 5 => EvolutionStage.Teen,
        >= 2 => EvolutionStage.Baby,
        _ => EvolutionStage.Egg,
    };

    /// <summary>Localization key for a stage name, e.g. "stage.baby".</summary>
    public static string StageKey(EvolutionStage stage) =>
        "stage." + stage.ToString().ToLowerInvariant();

    private void UpdateLevelAndEvolution(DateTimeOffset now)
    {
        State.Level = 1 + State.Xp / 100;
        if (State.EvolutionLocked || State.IsDead) return;
        var stage = StageForLevel(State.Level);
        if (stage > State.EvolutionStage)
        {
            State.EvolutionStage = stage;
            AddDiary(now, "diary.evolution.title", "diary.evolution.text",
                Args(("name", State.Name),
                     ("stage", CharacterRegistry.Find(State.CharacterId)
                         .EvolutionStageNameKeys[(int)stage]),
                     ("level", State.Level.ToString())));
        }
    }

    private DiaryEntry AddDiary(DateTimeOffset at, string titleKey, string textKey,
        IReadOnlyDictionary<string, string> args)
    {
        var entry = new DiaryEntry(at, titleKey, textKey, args);
        DiaryEntries.Add(entry);
        return entry;
    }

    private static string MessageKeyFor(ActivityEvent e) => e.Tag switch
    {
        "build-success" => "msg.buildSuccess",
        "commit" => "msg.commit",
        "patch" => "msg.patch",
        "focus-session" => "msg.focus",
        _ => "msg.activity",
    };

    private static IReadOnlyDictionary<string, string> Args(
        params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    private static double Clamp(double v) => Math.Clamp(v, 0, 100);
}
