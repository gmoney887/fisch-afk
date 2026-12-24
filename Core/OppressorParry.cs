using FischMacroCS.Vision;

namespace FischMacroCS.Core;

/// <summary>
/// Keeps the control bar over the Oppressor's landing spot and asks for one
/// press when the spot lights up. A missed parry stuns the bar for two seconds,
/// so covering the spot comes before centring on the fish.
/// </summary>
public sealed class OppressorParry
{
    public const double HoldMs = 250, RearmMs = 150;
    private ParryMark? _mark;
    private double _seenMs;
    private int _narrowest;
    private bool _pressed;
    private double _pressedMs = double.NegativeInfinity;

    public void Reset() { _mark = null; _seenMs = 0; _narrowest = 0; _pressed = false; _pressedMs = double.NegativeInfinity; }

    /// <summary>The ball is in the air: the reel shakes, and it comes back within about two seconds.</summary>
    public bool AwaitingReturn(double nowMs) => nowMs - _pressedMs <= 2500;

    /// <summary>Returns true when the special action must be pressed now.</summary>
    public bool Observe(double nowMs, ParryMark? seen, double barLeft, double barRight, bool barKnown = true)
    {
        if (seen is not { } mark)
        {
            if (_mark is not null && nowMs - _seenMs > HoldMs) { _mark = null; _seenMs = 0; _narrowest = 0; _pressed = false; }
            return false;
        }
        int width = mark.Right - mark.Left;
        // The deflected ball comes back with a new, wide reticle.
        bool fresh = _mark is not { } last || nowMs - _seenMs > RearmMs ||
            width > _narrowest * 1.35 || Math.Abs(mark.Center - last.Center) > width;
        if (fresh) { _pressed = false; _narrowest = width; }
        _narrowest = Math.Min(_narrowest, width);
        _mark = mark;
        _seenMs = nowMs;
        if (_pressed || !mark.Glowing || barKnown && (mark.Center <= barLeft || mark.Center >= barRight)) return false;
        _pressed = true;
        _pressedMs = nowMs;
        return true;
    }

    /// <summary>The bar centre nearest the fish that still covers the landing spot.</summary>
    public bool TryTarget(double nowMs, double barWidth, double fish, out double target)
    {
        target = fish;
        if (_mark is not { } mark || _pressed || barWidth <= 0 || nowMs - _seenMs > HoldMs) return false;
        // The closed reticle is a sixth of the bar; keep all of it on the bar, and as
        // much of the remaining reach as possible for the fish.
        double reach = barWidth * .39;
        target = Math.Clamp(fish, mark.Center - reach, mark.Center + reach);
        return Math.Abs(target - fish) > .5;
    }
}
