namespace FischMacroCS.Core;

/// <summary>
/// Steers the bar of the Pinion's Aria. The bar can cross most of the rail while
/// one note falls, but only at full force and only if it does not brake early. So
/// each decision tries many ways to press and release over the next second with the
/// bar's measured motion, and takes the best: every known note first, then the fish,
/// then a place from which the next, still unseen note can be reached.
/// Positions are pixels, times milliseconds.
/// </summary>
public sealed class AriaPlanner
{
    // Fitted to the decisions of 49 live reels: px/s^2 per pixel of track, and the delay of an input.
    private const double PullPerTrack = 1.47, FallPerTrack = 1.39, LagMs = 50;
    // Notes land up to this far from the middle of the rail.
    private const double NoteReach = .39;
    private const double StepMs = 20;
    // Part of a note's fall that passes before the bar moves, and how long the bar's speed counts until then.
    private const double ReactSeconds = .12, ReadyLead = .5;
    // Landing times are good to a few hundredths of a second.
    private const double NoteWindowMs = 40;
    // Costs of 20 ms without the fish, of a missed note, and of 20 ms half an ordinary bar out of reach of the next note.
    private const double FishCost = 1, MissCost = 200, ReadyCost = 6;
    // A note that seems out of reach still gets the whole effort, since the bar catches a little beyond its ends.
    private const double ShortfallCost = 800;
    private static readonly int[] Lengths = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20, 22, 24, 26, 28, 30, 33, 36, 39, 42, 46];

    private readonly List<(double At, bool Held)> _inputs = new();
    private double _at = double.NaN, _bar, _velocity, _width, _left, _right;
    private readonly List<(double At, double Width)> _widths = new();
    private double _shrinksSince = double.NaN;

    /// <summary>
    /// After seven notes in a row the fish follows the bar by itself, until a note is
    /// missed. The bar shrinks slowly and evenly all that time, which nothing else does.
    /// </summary>
    public bool FishFollows { get; private set; }

    public bool Ready(double nowMs) => nowMs - _at <= 250;
    public double Velocity => _velocity;

    public void Reset()
    {
        _at = _shrinksSince = double.NaN;
        _velocity = 0;
        _widths.Clear();
        FishFollows = false;
    }

    /// <summary>An actual press or release.</summary>
    public void Input(double nowMs, bool held)
    {
        if (_inputs.Count > 0 && _inputs[^1].Held == held) return;
        _inputs.Add((nowMs, held));
        // The oldest entry stands for everything before it.
        while (_inputs.Count > 1 && _inputs[1].At < nowMs - 1000) _inputs.RemoveAt(0);
    }

    /// <summary>A bar that was read in a frame taken at that time.</summary>
    /// <param name="fish">The marker in the same frame, which can hide an end of the bar.</param>
    public void Observe(double atMs, double left, double right, double railLeft, double railRight, double? fish = null)
    {
        double width = right - left, center = (left + right) / 2;
        if (!(width > 0) || !double.IsFinite(atMs + center + width + railLeft + railRight)) return;
        // The bar goes on behind the marker, so its width is the one read before.
        if (fish is double marker && atMs - _at is >= 0 and <= 250 && width < _width && width > _width * .8)
        {
            double near = (railRight - railLeft) * .008;
            if (Math.Abs(right - marker) <= near) { center = left + _width / 2; width = _width; }
            else if (Math.Abs(left - marker) <= near) { center = right - _width / 2; width = _width; }
        }
        double dt = atMs - _at;
        if (dt != 0) WatchWidth(atMs, width, railRight - railLeft);
        _width = width; _left = railLeft; _right = railRight;
        if (!(dt >= 0 && dt <= 250)) { _at = atMs; _bar = center; _velocity = 0; return; }
        if (dt == 0) return;
        (_bar, _velocity) = Predict(atMs);
        _at = atMs;
        double off = center - _bar;
        if (Math.Abs(off) > width * .4) { _bar = center; return; }
        _bar += off * .6;
        _velocity += off * 5;
    }

    private void WatchWidth(double nowMs, double width, double track)
    {
        _widths.RemoveAll(w => w.At < nowMs - 1400 || w.At > nowMs);
        _widths.Add((nowMs, width));
        double? Typical(double from, double to)
        {
            var some = _widths.Where(w => w.At > nowMs - from && w.At <= nowMs - to).Select(w => w.Width).Order().ToArray();
            return some.Length < 3 ? null : some[some.Length / 2];
        }
        if (Typical(110, -1) is not { } now) return;
        if (FishFollows)
        {
            // A missed note ends it, and the bar gets its first width back: a jump, mostly to a wider
            // bar, or at least the end of the shrinking. A bar that is already narrow stops shrinking too,
            double? before = Typical(450, 250);
            bool jump = now - before > track * .035 || before - now > track * .08;
            bool still = now > track * .2 && Typical(1350, 1100) is { } old && old - now < track * .0145;
            if (jump || still) { FishFollows = false; _shrinksSince = double.NaN; }
            return;
        }
        // Measured: .054 of the track per second.
        bool Slowly(double? first, double? second) => (first - second) / track is > .25 * .054 * .4 and < .25 * .054 * 1.7;
        double? early = Typical(750, 500), middle = Typical(500, 250), late = Typical(250, -1);
        if (!Slowly(early, middle) || !Slowly(middle, late)) { _shrinksSince = double.NaN; return; }
        if (double.IsNaN(_shrinksSince)) _shrinksSince = nowMs;
        FishFollows = nowMs - _shrinksSince >= 100;
    }

    private (double Bar, double Velocity) Predict(double untilMs)
    {
        double bar = _bar, velocity = _velocity, track = (_right - _left);
        int next = 0;
        bool held = _inputs.Count > 0 && _inputs[0].Held;
        for (double t = _at; t < untilMs;)
        {
            while (next < _inputs.Count && _inputs[next].At + LagMs <= t) held = _inputs[next++].Held;
            double end = next < _inputs.Count ? Math.Min(untilMs, _inputs[next].At + LagMs) : untilMs;
            Move(ref bar, ref velocity, held ? track * PullPerTrack : -track * FallPerTrack, (end - t) / 1000, _left + _width / 2, _right - _width / 2);
            t = end;
        }
        return (bar, velocity);
    }

    private static void Move(ref double bar, ref double velocity, double acceleration, double seconds, double low, double high)
    {
        bar += velocity * seconds + acceleration * seconds * seconds / 2;
        velocity += acceleration * seconds;
        if (bar < low) { bar = low; if (velocity < 0) velocity = 0; }
        else if (bar > high) { bar = high; if (velocity > 0) velocity = 0; }
    }

    /// <summary>Whether to press now.</summary>
    /// <param name="nextNoteMs">From when a new note may come into view.</param>
    /// <param name="notes">Landing spot and time of every note in sight.</param>
    /// <param name="noticeMs">How long a note is in view before it lands.</param>
    public bool Decide(double nowMs, double fish, double fishVelocity, IReadOnlyList<(double X, double LandsMs)> notes, double nextNoteMs, double noticeMs = 900)
    {
        double start = nowMs + LagMs, half = _width / 2, track = _right - _left, middle = (_left + _right) / 2;
        var (bar0, velocity0) = Predict(start);
        double pull = track * PullPerTrack, fall = track * FallPerTrack, low = _left + half, high = _right - half, step = StepMs / 1000;
        // Without the fish to think of, the bar can go well over the note.
        double slack = FishFollows ? half * .6 : Math.Max(_width * .07, track * .008), lastNote = 0;
        int steps = 45;
        foreach (var note in notes) { lastNote = Math.Max(lastNote, note.LandsMs - start); }
        steps = Math.Max(steps, (int)Math.Min(75, Math.Ceiling(lastNote / StepMs) + 5));
        Span<double> fishAt = stackalloc double[steps + 1];
        for (int i = 0; i <= steps; i++)
            fishAt[i] = Math.Clamp(fish + fishVelocity * Math.Min(.2, (i * StepMs + LagMs) / 1000), _left, _right);
        // From here the farthest unseen note can still be reached.
        // Half of a bar of ordinary width; the bar itself can be much narrower.
        double unit = track * .16;
        double reach = noticeMs / 1000 - ReactSeconds;
        double ready = Math.Max(0, .5 * fall * reach * reach + half - slack - track * NoteReach);
        Span<double> miss = stackalloc double[Math.Max(1, notes.Count)];

        double best = double.PositiveInfinity;
        bool press = false;
        foreach (bool first in (ReadOnlySpan<bool>)[false, true])
            foreach (int one in Lengths)
            {
                if (one == 0) continue; // The other start covers it.
                foreach (int two in Lengths)
                {
                    double bar = bar0, velocity = velocity0, cost = 0;
                    miss.Clear();
                    for (int i = 1; i <= steps && cost < best; i++)
                    {
                        if (i <= one) Move(ref bar, ref velocity, first ? pull : -fall, step, low, high);
                        else if (i <= one + two) Move(ref bar, ref velocity, first ? -fall : pull, step, low, high);
                        else
                        {
                            // Come to rest.
                            double a = velocity > 0 ? -Math.Min(fall, velocity / step) : Math.Min(pull, -velocity / step);
                            Move(ref bar, ref velocity, a, step, low, high);
                        }
                        double at = i * StepMs, away = Math.Abs(bar - fishAt[i]) / half;
                        if (FishFollows) cost += Math.Abs(bar - middle) / track * .1;
                        else cost += (away > 1 ? FishCost + away : away > .75 ? (away - .75) * 2 : 0) + away * away * .06;
                        for (int n = 0; n < notes.Count; n++)
                            if (Math.Abs(start + at - notes[n].LandsMs) <= NoteWindowMs)
                            {
                                double by = Math.Abs(bar - notes[n].X) - (half - slack);
                                // Well inside is best, but one that can only just be reached is still worth it.
                                if (by > miss[n]) { cost += (miss[n] <= slack && by > slack ? MissCost : 0) + (by - miss[n]) / unit * ShortfallCost; miss[n] = by; }
                            }
                        if (at > lastNote && start + at >= nextNoteMs)
                        {
                            double outside = Math.Abs(bar + velocity * ReadyLead - middle) - ready;
                            if (outside > 0) cost += (Math.Min(1, outside / unit) + Math.Max(0, outside / unit - 1) * .3) * ReadyCost;
                        }
                    }
                    if (cost < best) { best = cost; press = first; }
                }
            }
        return press;
    }
}
