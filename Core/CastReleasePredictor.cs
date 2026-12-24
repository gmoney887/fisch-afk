using System;
using System.Collections.Generic;
using System.Linq;

namespace FischMacroCS.Core;

/// <summary>
/// Times the mouse release of one cast. The meter climbs at a steady speed that differs from cast to cast,
/// then turns around at the top, so a line through the recent readings says when it will get there.
/// All times are milliseconds since the cast began.
/// </summary>
public sealed class CastReleasePredictor
{
    /// <summary>Just before the turn-around, which leaves room for error on both sides of the Perfect zone.</summary>
    public const double AimPercent = 99;
    /// <summary>Time from release until the game stops the meter, measured on recorded casts (33 to 60 ms).</summary>
    public const double DefaultLeadMs = 45;
    public const double MaxLeadMs = 140;
    private const double WindowMs = 350;

    private readonly List<(double At, double Fill)> _samples = new();
    private double _highest;

    /// <summary>Percent per millisecond, or 0 until the climb has been measured.</summary>
    public double Rate { get; private set; }
    /// <summary>When the meter reaches <see cref="AimPercent"/>, or null until the climb has been measured.</summary>
    public double? AimAt { get; private set; }

    public void Observe(double at, double fill)
    {
        // Past the top the meter runs back down. Forget the climb and time the next one.
        if (_samples.Count > 0 && _highest - fill > 12 && _samples[^1].Fill > fill)
        {
            _samples.Clear(); _highest = fill; Rate = 0; AimAt = null;
        }
        _highest = Math.Max(_highest, fill);
        _samples.Add((at, fill));
        _samples.RemoveAll(s => at - s.At > WindowMs);
        Fit();
    }

    private void Fit()
    {
        if (_samples.Count < 4 || _samples[^1].At - _samples[0].At < 60) return;
        // Text crossing the meter can spoil single readings, so take medians and then drop outliers.
        var slopes = new List<double>();
        for (int i = 0; i < _samples.Count; i++)
            for (int j = i + 1; j < _samples.Count; j++)
                if (_samples[j].At - _samples[i].At >= 25)
                    slopes.Add((_samples[j].Fill - _samples[i].Fill) / (_samples[j].At - _samples[i].At));
        if (slopes.Count == 0) return;
        double slope = Median(slopes);
        double offset = Median(_samples.Select(s => s.Fill - slope * s.At).ToList());
        var kept = _samples.Where(s => Math.Abs(s.Fill - slope * s.At - offset) <= 6).ToList();
        if (kept.Count >= 4)
        {
            double meanAt = kept.Average(s => s.At), meanFill = kept.Average(s => s.Fill);
            double spread = kept.Sum(s => (s.At - meanAt) * (s.At - meanAt));
            if (spread > 0)
            {
                slope = kept.Sum(s => (s.At - meanAt) * (s.Fill - meanFill)) / spread;
                offset = meanFill - slope * meanAt;
            }
        }
        // A meter that is standing still or running down has no arrival time.
        if (slope is < 0.04 or > 0.8) return;
        Rate = slope;
        AimAt = (AimPercent - offset) / slope;
    }

    private static double Median(List<double> values)
    {
        values.Sort();
        int middle = values.Count / 2;
        return values.Count % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
    }

    /// <summary>
    /// Corrects the lead from where the meter stopped. <paramref name="trimMs"/> is the player's own
    /// adjustment, which must not be learned away.
    /// </summary>
    public static double LearnLead(double leadMs, double trimMs, double rate, double stoppedAt, bool pastTop)
    {
        if (rate <= 0) return leadMs;
        // Positive when the release came too early, negative when the meter had already turned around.
        double early = pastTop ? -(AimPercent - stoppedAt + 2 * (100 - AimPercent)) / rate : (AimPercent - stoppedAt) / rate;
        early -= trimMs;
        // The green zone hides the last few percent; that close to the top there is nothing to correct.
        if (Math.Abs(early) * rate < 1.5) return leadMs;
        return Math.Clamp(leadMs - Math.Clamp(early * 0.4, -12, 12), 0, MaxLeadMs);
    }
}
