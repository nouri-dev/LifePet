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

    /// <summary>The desktop body is visible everywhere except inside
    /// the house (there only the tray icon stays). Whistling must
    /// never leave the pet invisible on the desktop (v0.0.10 bug:
    /// after a whistle only two eyes remained).</summary>
    public static bool IsDesktopBodyVisible(PetLocation location) =>
        location != PetLocation.Home;

    /// <summary>Desktop whistle: from home it calls the pet outside
    /// (body becomes visible); outside / sleeping on an app the pet
    /// stays where it is and stays fully visible. The returned body
    /// visibility is what the shell must show after the whistle.</summary>
    public static (PetLocation Location, bool BodyVisible) WhistleDesktop(
        PetLocation location)
    {
        var next = location == PetLocation.Home
            ? PetLocation.OutsideDesktop
            : location;
        return (next, IsDesktopBodyVisible(next));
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
