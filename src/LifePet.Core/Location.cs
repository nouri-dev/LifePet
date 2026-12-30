namespace LifePet.Core;

/// <summary>Outcome of whistling the pet home from the game world.</summary>
public enum WhistleHomeOutcome
{
    /// <summary>Pet comes home through the door.</summary>
    ComesHome,

    /// <summary>Pet is already home.</summary>
    AlreadyHome,

    /// <summary>Pet refuses: unhappy or starving. Feed / do real activity
    /// first, or go search for it (later stage).</summary>
    RefusesMood,

    /// <summary>Pet refuses: too tired to come home right now.</summary>
    RefusesTired,

    /// <summary>Dead pets do not come when whistled (hardcore).</summary>
    Dead,
}

/// <summary>
/// Deterministic location / whistle rules shared by every shell
/// (WPF desktop, Godot game world, future Android companion).
/// No randomness: the same state always gives the same answer, so the
/// user can learn what makes the pet come home.
/// </summary>
public static class LocationRules
{
    /// <summary>At or above this happiness the pet happily comes home.</summary>
    public const double HappyEnough = 40;

    /// <summary>Below this happiness the pet is sulking and refuses.</summary>
    public const double SulkingBelow = 25;

    /// <summary>At or above this hunger level the pet is too hungry to
    /// bother coming home; it wants food / real activity first.</summary>
    public const double StarvingAt = 90;

    /// <summary>Below this energy (and not happy enough) the pet is too
    /// tired to walk home.</summary>
    public const double TiredBelow = 20;

    public static WhistleHomeOutcome WhistleHome(PetState state)
    {
        if (state.IsDead) return WhistleHomeOutcome.Dead;
        if (state.Location == PetLocation.Home) return WhistleHomeOutcome.AlreadyHome;
        if (state.Happiness < SulkingBelow || state.Hunger >= StarvingAt)
            return WhistleHomeOutcome.RefusesMood;
        if (state.Happiness >= HappyEnough && state.Hunger < 80)
            return WhistleHomeOutcome.ComesHome;
        if (state.Energy < TiredBelow) return WhistleHomeOutcome.RefusesTired;
        return WhistleHomeOutcome.ComesHome;
    }

    /// <summary>Message key for a whistle outcome; shells localize it.</summary>
    public static string MessageKey(WhistleHomeOutcome outcome) => outcome switch
    {
        WhistleHomeOutcome.ComesHome => "game.whistle.comesHome",
        WhistleHomeOutcome.AlreadyHome => "game.whistle.alreadyHome",
        WhistleHomeOutcome.RefusesMood => "game.whistle.refusesMood",
        WhistleHomeOutcome.RefusesTired => "game.whistle.refusesTired",
        _ => "game.whistle.dead",
    };
}
