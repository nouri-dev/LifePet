namespace LifePet.Core;

/// <summary>A point in desktop coordinates (DIPs, as the shell uses).</summary>
public readonly record struct PetPoint(double X, double Y);

/// <summary>The usable desktop rectangle (work area, taskbar excluded).</summary>
public readonly record struct PetRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

/// <summary>
/// One roaming trip planned by Core: a curved path (quadratic Bézier through
/// <see cref="Control"/>) to <see cref="Target"/>, how long it takes, how
/// long the pet then pauses and looks around, which way it faces while
/// looking, and an optional small hop along the way. The shell only
/// executes the plan; it never invents destinations itself.
/// </summary>
public sealed record RoamPlan(
    PetPoint Target,
    PetPoint Control,
    double DurationSeconds,
    double PauseSeconds,
    int LookDirection,
    double HopHeight);

/// <summary>Everything Core needs to decide whether roaming may happen.</summary>
public sealed record RoamContext(
    bool MovementEnabled,
    bool IsDragging,
    bool LockActive,
    PetVisualState VisualState,
    PetCondition Condition,
    PetLocation Location);

/// <summary>
/// Desktop roaming brain (v0.0.9): instead of sliding back and forth along
/// the bottom edge, the pet picks varied destinations across the whole
/// work area (top/middle/bottom bands), travels a curved path with
/// variable speed, sometimes hops, then pauses and looks around before
/// the next trip. Seedable so tests are deterministic.
/// </summary>
public sealed class RoamPlanner
{
    private readonly Random _random;

    /// <param name="seed">Fixed seed = deterministic plans (tests);
    /// null = different every run (the real desktop).</param>
    public RoamPlanner(int? seed = null) =>
        _random = seed is { } s ? new Random(s) : new Random();

    /// <summary>Roaming stops while dragging, locked/sleeping on an app,
    /// sleepy, sick/critical/dead, at home, or when movement is off.
    /// Hungry pets still roam (looking for food is the point).</summary>
    public static bool CanRoam(RoamContext context) =>
        context.MovementEnabled
        && !context.IsDragging
        && !context.LockActive
        && context.VisualState != PetVisualState.Sleepy
        && context.Condition is PetCondition.Happy or PetCondition.Hungry
        && context.Location == PetLocation.OutsideDesktop;

    /// <summary>Plan the next trip from <paramref name="current"/>
    /// (window top-left) inside <paramref name="area"/>, keeping the whole
    /// window (<paramref name="petWidth"/>×<paramref name="petHeight"/>)
    /// inside the work area at every point of the curve.</summary>
    public RoamPlan NextPlan(
        PetPoint current, PetRect area, double petWidth, double petHeight)
    {
        const double margin = 8;
        var minX = area.Left + margin;
        var maxX = Math.Max(minX, area.Right - petWidth - margin);
        var minY = area.Top + margin;
        var maxY = Math.Max(minY, area.Bottom - petHeight - margin);

        // Pick a destination in a random vertical band (top / middle /
        // bottom third) so trips change height, and prefer somewhere
        // meaningfully far from the current spot.
        var target = current;
        var bestDistance = -1.0;
        for (var attempt = 0; attempt < 12; attempt++)
        {
            var band = _random.Next(3);
            var bandTop = minY + (maxY - minY) * band / 3.0;
            var bandBottom = minY + (maxY - minY) * (band + 1) / 3.0;
            var candidate = new PetPoint(
                minX + _random.NextDouble() * (maxX - minX),
                bandTop + _random.NextDouble() * Math.Max(0, bandBottom - bandTop));
            var distance = Distance(current, candidate);
            if (distance > bestDistance)
            {
                bestDistance = distance;
                target = candidate;
            }
            if (distance >= 220) break;
        }
        target = Clamp(target, minX, maxX, minY, maxY);

        // Curved path: control point offset perpendicular to the trip,
        // clamped inside the area so the Bézier never leaves it.
        var dx = target.X - current.X;
        var dy = target.Y - current.Y;
        var length = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
        var bend = (_random.NextDouble() * 0.5 - 0.25) * length;
        var control = Clamp(new PetPoint(
            (current.X + target.X) / 2 - dy / length * bend,
            (current.Y + target.Y) / 2 + dx / length * bend),
            minX, maxX, minY, maxY);

        // Variable speed: sometimes a stroll, sometimes a dash.
        var speed = 60 + _random.NextDouble() * 80; // px per second
        var duration = Math.Clamp(length / speed, 1.2, 9.0);
        var pause = 2 + _random.NextDouble() * 7;   // look around 2–9s
        var hop = _random.NextDouble() < 0.3
            ? 14 + _random.NextDouble() * 20        // small hop 14–34px
            : 0;
        var look = Math.Abs(dx) > 24
            ? Math.Sign(dx)
            : (_random.Next(2) == 0 ? -1 : 1);
        return new RoamPlan(target, control, duration, pause, look, hop);
    }

    /// <summary>Position along the curved path at t in [0,1], eased so the
    /// pet starts and stops gently instead of sliding at constant speed.</summary>
    public static PetPoint Sample(PetPoint from, RoamPlan plan, double t)
    {
        t = Math.Clamp(t, 0, 1);
        var e = t * t * (3 - 2 * t); // smoothstep
        var u = 1 - e;
        return new PetPoint(
            u * u * from.X + 2 * u * e * plan.Control.X + e * e * plan.Target.X,
            u * u * from.Y + 2 * u * e * plan.Control.Y + e * e * plan.Target.Y);
    }

    /// <summary>Horizontal facing (+1 right / -1 left) at t along the path,
    /// from the curve's derivative; falls back to the plan's look
    /// direction when moving almost straight up/down.</summary>
    public static int FacingAt(PetPoint from, RoamPlan plan, double t)
    {
        t = Math.Clamp(t, 0, 1);
        var derivativeX = 2 * (1 - t) * (plan.Control.X - from.X)
                          + 2 * t * (plan.Target.X - plan.Control.X);
        return Math.Abs(derivativeX) < 1
            ? plan.LookDirection
            : Math.Sign(derivativeX);
    }

    /// <summary>Clamp a window top-left so the window stays in the area.</summary>
    public static PetPoint ClampToArea(
        PetPoint point, PetRect area, double petWidth, double petHeight) =>
        Clamp(point, area.Left, Math.Max(area.Left, area.Right - petWidth),
            area.Top, Math.Max(area.Top, area.Bottom - petHeight));

    private static PetPoint Clamp(
        PetPoint p, double minX, double maxX, double minY, double maxY) =>
        new(Math.Clamp(p.X, minX, maxX), Math.Clamp(p.Y, minY, maxY));

    private static double Distance(PetPoint a, PetPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
