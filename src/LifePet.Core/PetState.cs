namespace LifePet.Core;

public enum EvolutionStage
{
    Egg,
    Baby,
    Teen,
    Adult,
    Legend,
}

/// <summary>Where the pet physically is. Shared contract between the WPF
/// desktop shell and the Godot game world: both read/write this value in
/// the same state.json. The house inside the game is the pet's main home;
/// the desktop is "outside".</summary>
public enum PetLocation
{
    /// <summary>Inside the house in the Godot game world.</summary>
    Home,

    /// <summary>Outside, living on the Windows desktop (WPF character).</summary>
    OutsideDesktop,

    /// <summary>Asleep on top of another app, locking it.</summary>
    SleepingOnApp,
}

/// <summary>Derived health condition, from neglect time and stats.</summary>
public enum PetCondition
{
    Happy,
    Hungry,
    Sick,
    Critical,
    Dead,
}

/// <summary>
/// The pet's persistent state. Stats are 0..100.
/// Hunger is a hunger level: 0 = full, 100 = starving.
/// </summary>
public sealed class PetState
{
    public string Name { get; set; } = "پیکسل";

    /// <summary>Selected character pack id (see CharacterRegistry).
    /// Presentation/flavor only: switching preserves every stat.
    /// Unknown ids fall back to the default character.</summary>
    public string CharacterId { get; set; } = CharacterRegistry.DefaultId;

    /// <summary>False until the user has picked a character on the
    /// first-run card picker (existing installs without a choice are
    /// asked once; after choosing, never asked again).</summary>
    public bool CharacterChosen { get; set; }
    public double Health { get; set; } = 80;
    public double Hunger { get; set; } = 30;
    public double Happiness { get; set; } = 70;
    public double Energy { get; set; } = 80;
    public int Xp { get; set; }
    public int Level { get; set; } = 1;
    public EvolutionStage EvolutionStage { get; set; } = EvolutionStage.Egg;

    /// <summary>Optional hardcore mode: long neglect really kills the pet.
    /// Off by default; normal mode never deletes progress.</summary>
    /// <summary>Current location (home / outside on desktop / sleeping on
    /// an app). Written by whichever shell currently hosts the pet.</summary>
    public PetLocation Location { get; set; } = PetLocation.OutsideDesktop;

    public bool Hardcore { get; set; }
    public bool IsDead { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset LastActivityAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset LastTickAt { get; set; } = DateTimeOffset.Now;

    /// <summary>While sick, evolution is locked until the pet recovers.</summary>
    public bool EvolutionLocked { get; set; }

    /// <summary>Real activities still needed to leave the critical state.</summary>
    public int CriticalRecoveryRemaining { get; set; }

    /// <summary>Last neglect-day for which the XP penalty was already applied,
    /// so ticking repeatedly does not drain XP more than once per day.</summary>
    public int LastPenaltyDayApplied { get; set; }

    /// <summary>Last rewarded time per "Kind:Tag", for anti-spam cooldowns.</summary>
    public Dictionary<string, DateTimeOffset> LastRewardAt { get; set; } = new();

    /// <summary>Coin balance. Coins come only from real activity
    /// (see Economy); the starting balance is a one-time test allowance.
    /// Existing installs saved before v0.1.0 load with this default.</summary>
    public int Coins { get; set; } = Economy.StartingCoins;

    /// <summary>Coins earned on <see cref="CoinsEarnedDay"/> (daily cap).</summary>
    public int CoinsEarnedToday { get; set; }
    public string CoinsEarnedDay { get; set; } = "";

    /// <summary>Consumables (count) and permanent toys (1), by item id.</summary>
    public Dictionary<string, int> Inventory { get; set; } = new();

    /// <summary>Owned decoration item ids, shown in the house.</summary>
    public List<string> OwnedDecorations { get; set; } = new();

    /// <summary>Last use per permanent item id (toy cooldown).</summary>
    public Dictionary<string, DateTimeOffset> LastItemUseAt { get; set; } = new();

    /// <summary>Last play per playground activity id (cooldowns).</summary>
    public Dictionary<string, DateTimeOffset> LastPlaygroundAt { get; set; } = new();

    /// <summary>Plays on <see cref="PlaygroundDay"/> (daily cap).</summary>
    public int PlaygroundCountToday { get; set; }
    public string PlaygroundDay { get; set; } = "";

    // ---- Lux's five exclusive abilities (v0.3.2) -------------------
    // Core computes these levels (see LuxAbilities) and persists them
    // in state.json; both shells (WPF desktop, Godot house) only
    // render them. Defaults are the calm idle presentation, so old
    // state files load with a sane Lux.

    /// <summary>Lantern-glow brightness 0..1 (agent work / green build /
    /// focus = bright, idle = gentle, sleepy/critical = dim).</summary>
    public double LuxLanternLevel { get; set; } = 0.65;

    /// <summary>True while the lanterns pulse (real work in progress).</summary>
    public bool LuxLanternPulse { get; set; }

    /// <summary>Magic-sparkles burst end (unix seconds, fractional).
    /// Shells show star particles while now &lt; this instant; Core sets
    /// it on whistle/commit/build-success/mischief/focus only, so the
    /// sparkles are never a permanent decoration.</summary>
    public double LuxSparkleUntilUnix { get; set; }

    /// <summary>Sparkle burst intensity 0..1 chosen by Core per event.</summary>
    public double LuxSparkleIntensity { get; set; }

    /// <summary>Hat-magic mood: "calm" | "focused" | "joyful" | "droop".
    /// Shells animate the bent hat + star charms from this word only.</summary>
    public string LuxHatMood { get; set; } = "calm";

    /// <summary>Sovereign-lock presentation: true only while Lux holds
    /// a distraction lock. Whistle never opens it (LockPolicy); real
    /// activity (focus/commit) or the emergency button ends it.</summary>
    public bool LuxSovereignLock { get; set; }

    /// <summary>Star-core level 0..5 from real progress (XP/level).</summary>
    public int LuxStarCoreLevel { get; set; }

    /// <summary>Star-core crescent-clasp brightness 0..1: rises with
    /// <see cref="LuxStarCoreLevel"/>, dims when sick/critical/dead.</summary>
    public double LuxStarCoreBrightness { get; set; } = 0.25;


    public PetCondition ConditionAt(DateTimeOffset now)
    {
        if (IsDead) return PetCondition.Dead;
        if (CriticalRecoveryRemaining > 0) return PetCondition.Critical;
        var neglectDays = (now - LastActivityAt).TotalDays;
        if (neglectDays >= PetEngine.CriticalAfterDays) return PetCondition.Critical;
        if (neglectDays >= PetEngine.SickAfterDays) return PetCondition.Sick;
        if (neglectDays >= PetEngine.HungryAfterDays || Hunger >= 70) return PetCondition.Hungry;
        return PetCondition.Happy;
    }
}

/// <summary>User settings, persisted next to the pet state.</summary>
public sealed class LifePetSettings
{
    /// <summary>UI/diary language code: "fa" (RTL) or "en" (LTR) in v0.1.
    /// Adding a language later = adding one resource file in the app.</summary>
    public string Language { get; set; } = "fa";
    public bool SoundEnabled { get; set; } = true;
    public int FocusMinutes { get; set; } = 25;

    /// <summary>Local project folders the user added. Read-only probing only.</summary>
    public List<string> ProjectFolders { get; set; } = new();

    /// <summary>Process names (without .exe) the pet may sleep on to lock.</summary>
    public List<string> DistractionApps { get; set; } = new();

    /// <summary>Work apps: only a short nap, whistle wakes instantly.</summary>
    public List<string> WorkApps { get; set; } = new() { "devenv", "Code" };

    /// <summary>User-marked essential apps: never slept on (in addition to
    /// the built-in system denylist).</summary>
    public List<string> EssentialApps { get; set; } = new();

    /// <summary>Minutes a distraction app may stay in the foreground before
    /// the pet locks it (when a lock reason exists).</summary>
    public int DistractionThresholdMinutes { get; set; } = 10;

    /// <summary>Minutes of user idle time before the pet naps on a work app.</summary>
    public int WorkNapIdleMinutes { get; set; } = 10;

    /// <summary>Short focus session (minutes) that unlocks a distraction lock.</summary>
    public int ShortFocusMinutes { get; set; } = 10;

    /// <summary>After any unlock, wait this long before locking/napping again.</summary>
    public int LockCooldownMinutes { get; set; } = 15;

    /// <summary>Pet may walk/jump around the desktop (stage 2).</summary>
    public bool MovementEnabled { get; set; } = true;

    /// <summary>Pet may occasionally do harmless mischief (stage 2):
    /// open the stale project folder or its diary, fake a key press.</summary>
    public bool MischiefEnabled { get; set; } = true;

    /// <summary>Minimum minutes between two mischief acts.</summary>
    public int MischiefCooldownMinutes { get; set; } = 30;

    /// <summary>Path to the Godot game world executable (exported game or
    /// Godot editor). Empty = auto-detect next to the app / in the repo
    /// under apps/game-godot.</summary>
    public string GameExecutablePath { get; set; } = "";

    /// <summary>Category of a process name. Built-in essential processes
    /// always win; then the user's own lists.</summary>
    public AppCategory GetAppCategory(string processName)
    {
        var name = LockPolicy.NormalizeProcessName(processName);
        if (name.Length == 0) return AppCategory.Unclassified;
        if (LockPolicy.IsBuiltInEssential(name)) return AppCategory.Essential;
        if (Contains(EssentialApps, name)) return AppCategory.Essential;
        if (Contains(DistractionApps, name)) return AppCategory.Distraction;
        if (Contains(WorkApps, name)) return AppCategory.Work;
        return AppCategory.Unclassified;
    }

    /// <summary>Sets (or clears, with Unclassified) an app's category.
    /// A process lives in exactly one list. Built-in essential processes
    /// cannot be re-categorized.</summary>
    public void SetAppCategory(string processName, AppCategory category)
    {
        var name = LockPolicy.NormalizeProcessName(processName);
        if (name.Length == 0 || LockPolicy.IsBuiltInEssential(name)) return;
        RemoveAll(DistractionApps, name);
        RemoveAll(WorkApps, name);
        RemoveAll(EssentialApps, name);
        switch (category)
        {
            case AppCategory.Distraction: DistractionApps.Add(name); break;
            case AppCategory.Work: WorkApps.Add(name); break;
            case AppCategory.Essential: EssentialApps.Add(name); break;
        }
    }

    private static bool Contains(List<string> list, string name) =>
        list.Any(p => string.Equals(
            LockPolicy.NormalizeProcessName(p), name, StringComparison.OrdinalIgnoreCase));

    private static void RemoveAll(List<string> list, string name) =>
        list.RemoveAll(p => string.Equals(
            LockPolicy.NormalizeProcessName(p), name, StringComparison.OrdinalIgnoreCase));
}
