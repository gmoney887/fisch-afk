namespace FischMacroCS.Core;

public enum NoiseformShape { Triangle, Square, Circle }

/// <summary>One of the Noiseform's striped zones on the rail, in client pixels.</summary>
public readonly record struct NoiseformZone(NoiseformShape Shape, double Left, double Right);

/// <summary>
/// The Noiseform flashes a shape, then puts up to three zones on the rail and
/// strikes them about two seconds later. The bar must be on the zone with the
/// flashed shape: that gives 20% progress, and any other zone shrinks the bar.
/// So covering the right zone comes first, and the fish as far as it still fits.
/// </summary>
public sealed class NoiseformZones
{
    // The strike follows the last sight of a zone within a few frames.
    private const double HoldMs = 250, WarningLifeMs = 4000;
    private readonly int[] _votes = new int[3];
    private double _warnedMs = double.NegativeInfinity, _seenMs = double.NegativeInfinity;
    private NoiseformZone? _target;

    public void Reset()
    {
        Array.Clear(_votes);
        _warnedMs = _seenMs = double.NegativeInfinity;
        _target = null;
    }

    /// <summary>Zones are up, so the warning is over.</summary>
    public bool ZonesUp(double nowMs) => nowMs - _seenMs <= HoldMs;

    /// <summary>The shape seen most often in the current warning.</summary>
    public NoiseformShape? Announced
    {
        get
        {
            int best = Array.IndexOf(_votes, _votes.Max());
            // A tie says nothing.
            return _votes[best] == 0 || _votes.Count(v => v == _votes[best]) > 1 ? null : (NoiseformShape)best;
        }
    }

    public void ObserveWarning(double nowMs, NoiseformShape? shape)
    {
        if (shape is not { } seen) return;
        if (nowMs - _warnedMs > WarningLifeMs / 2) Array.Clear(_votes);
        _votes[(int)seen]++;
        _warnedMs = nowMs;
    }

    /// <returns>True when a new set of zones has just appeared.</returns>
    public bool ObserveZones(double nowMs, IReadOnlyList<NoiseformZone>? zones)
    {
        if (zones is not { Count: > 0 })
        {
            if (_target.HasValue && !ZonesUp(nowMs)) { _target = null; Array.Clear(_votes); }
            return false;
        }
        bool fresh = !ZonesUp(nowMs);
        if (fresh)
        {
            _target = null;
            if (nowMs - _warnedMs > WarningLifeMs) Array.Clear(_votes);
        }
        _seenMs = nowMs;
        if (Announced is { } shape)
            foreach (var zone in zones)
                if (zone.Shape == shape) { _target = zone; break; }
        return fresh;
    }

    /// <summary>The bar centre nearest the fish that covers the right zone.</summary>
    public bool TryTarget(double nowMs, double barWidth, double fish, double railLeft, double railRight, out double target)
    {
        target = fish;
        if (_target is not { } zone || !ZonesUp(nowMs) || !(barWidth > 0)) return false;
        double half = barWidth / 2, slack = barWidth * .04, middle = (zone.Left + zone.Right) / 2;
        double low = Math.Min(zone.Right - half + slack, middle), high = Math.Max(zone.Left + half - slack, middle);
        target = Math.Clamp(fish, low, high);
        if (railRight - half > railLeft + half) target = Math.Clamp(target, railLeft + half, railRight - half);
        return true;
    }
}
