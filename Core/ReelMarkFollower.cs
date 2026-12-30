namespace FischMacroCS.Core;

/// <summary>
/// Keeps the Halibut Harpoon's "!" inside the control bar together with the fish.
/// Its harpoons land there just after the mark fades, so the spot is held for a
/// short, bounded time after it was last seen. The fish always comes first: a mark
/// too far away to share the bar with it is ignored.
/// </summary>
public sealed class ReelMarkFollower
{
    private const double HoldMs = 700;
    private (double Left, double Right)? _mark;
    private double _until;

    public void Reset() => _mark = null;

    /// <param name="fishMargin">Room the fish keeps to either end of the bar.</param>
    /// <param name="holdMs">How long the spot is held after it was last seen.</param>
    /// <param name="target">Bar centre closest to the fish that covers both.</param>
    public bool TryTarget(double nowMs, (double Left, double Right)? seen, double width, double fish, double fishMargin,
        double captureLeft, double captureRight, out double target, double holdMs = HoldMs)
    {
        target = fish;
        if (!double.IsFinite(nowMs + width + fish + fishMargin + captureLeft + captureRight) || width <= 0) { Reset(); return false; }
        if (seen is { } next && next.Right > next.Left) { _mark = next; _until = nowMs + holdMs; }
        if (_mark is not { } mark || nowMs > _until) { Reset(); return false; }

        double half = width / 2, slack = width * .03;
        double fishLow = fish - half + fishMargin, fishHigh = fish + half - fishMargin;
        double middle = (mark.Left + mark.Right) / 2, low = 1, high = 0;
        // If not all of it fits beside the fish, settle for its inner half, then for its middle.
        for (double part = 1; part >= 0 && low > high; part -= .5)
        {
            double reach = (mark.Right - mark.Left) / 2 * part;
            low = Math.Max(fishLow, middle + reach - half + slack); high = Math.Min(fishHigh, middle - reach + half - slack);
        }
        // The bar stops at the ends of the rail, where it covers everything beyond.
        double inset = (captureRight - captureLeft) * .041;
        double minimum = captureLeft + inset + half, maximum = captureRight - inset - half;
        if (low > high || maximum < minimum) return false;
        target = Math.Clamp(Math.Clamp(fish, low, high), minimum, maximum);
        return true;
    }
}
