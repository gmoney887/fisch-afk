namespace FischMacroCS.Core;

public enum ReelHazardKind
{
    /// <summary>Translucent violet column; a magenta beam strikes it about a second later.</summary>
    VioletWarning,
    /// <summary>The magenta beam strike itself.</summary>
    VioletBeam,
    /// <summary>Orange block falling onto the rail (announced by a harp and "DODGE!").</summary>
    SunBlock,
    /// <summary>Blue "!" on the rail; lightning strikes that spot shortly after it fades.</summary>
    LightningMark,
}

public readonly record struct ReelHazard(int Left, int Right, ReelHazardKind Kind);

/// <summary>
/// Keeps the whole control bar out of every telegraphed hazard while still
/// following the fish inside the chosen clear lane. Each hazard is held for a
/// short, bounded time after it was last seen so that the strike that follows
/// a fading warning is still dodged.
/// </summary>
public sealed class ReelHazardAvoidance
{
    private readonly List<(ReelHazard Zone, double Until)> _active = [];
    private double? _lane;

    public static double HoldMs(ReelHazardKind kind) => kind switch
    {
        ReelHazardKind.VioletWarning => 500,
        ReelHazardKind.VioletBeam => 350,
        ReelHazardKind.SunBlock => 600,
        ReelHazardKind.LightningMark => 600,
        _ => 300,
    };

    public bool IsActive => _active.Count > 0;

    public void Reset()
    {
        _active.Clear();
        _lane = null;
    }

    public bool Overlaps(double center, double width) => _active.Any(a =>
        center + width / 2 > a.Zone.Left && center - width / 2 < a.Zone.Right);

    public string Describe() => string.Join("+", _active.Select(a => a.Zone.Kind).Distinct());

    public bool TryTarget(double nowMs, IReadOnlyList<ReelHazard>? seen, double bar, double width,
        double fish, double captureLeft, double captureRight, out double target)
    {
        target = fish;
        if (!double.IsFinite(nowMs + bar + width + fish + captureLeft + captureRight) || width <= 0)
        { Reset(); return false; }
        _active.RemoveAll(a => nowMs > a.Until);
        foreach (var zone in seen ?? [])
        {
            if (zone.Right <= zone.Left) continue;
            int same = _active.FindIndex(a => a.Zone.Kind == zone.Kind &&
                Math.Abs((a.Zone.Left + a.Zone.Right) - (zone.Left + zone.Right)) / 2.0 <= width / 2);
            var entry = (zone, nowMs + HoldMs(zone.Kind));
            if (same >= 0) _active[same] = entry; else _active.Add(entry);
        }
        if (_active.Count == 0) { _lane = null; return false; }

        double half = width / 2, margin = Math.Max(8, width * .1);
        // Same playable-rail inset as the laser escape: scenery padding at
        // either end of the capture is not a lane the bar can reach.
        double inset = (captureRight - captureLeft) * .041;
        double minimum = captureLeft + inset + half, maximum = captureRight - inset - half;
        if (maximum < minimum) { Reset(); return false; }

        var blocked = _active.Select(a => (Lo: a.Zone.Left - half - margin, Hi: a.Zone.Right + half + margin))
            .OrderBy(b => b.Lo).ToList();
        var lanes = new List<(double Lo, double Hi)>();
        double cursor = minimum;
        foreach (var (lo, hi) in blocked)
        {
            if (lo > cursor) lanes.Add((cursor, Math.Min(lo, maximum)));
            cursor = Math.Max(cursor, hi);
            if (cursor >= maximum) break;
        }
        if (cursor < maximum) lanes.Add((cursor, maximum));
        lanes.RemoveAll(l => l.Hi < l.Lo);
        // Nothing fits: dodging is impossible, so keep following the fish.
        if (lanes.Count == 0) { _lane = null; return false; }

        // Keep the lane chosen for this hazard while it still exists, so a
        // flickering warning cannot make the bar switch sides mid-escape.
        // Otherwise take the lane the bar can reach soonest.
        (double Lo, double Hi) lane = lanes.MinBy(l => Distance(bar, l));
        int kept = _lane is { } previous ? lanes.FindIndex(l => previous >= l.Lo && previous <= l.Hi) : -1;
        if (kept >= 0) lane = lanes[kept];
        target = Math.Clamp(fish, lane.Lo, lane.Hi);
        _lane = target;
        // A zone that neither touches the bar nor pushes the fish target needs
        // no dodge: normal tracking keeps control until one of the two happens.
        bool barNearZone = _active.Any(a => bar + half + margin > a.Zone.Left && bar - half - margin < a.Zone.Right);
        return barNearZone || Math.Abs(target - fish) > .5;
    }

    private static double Distance(double x, (double Lo, double Hi) lane) =>
        x < lane.Lo ? lane.Lo - x : x > lane.Hi ? x - lane.Hi : 0;
}
