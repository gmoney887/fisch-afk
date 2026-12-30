namespace FischMacroCS.Core;

/// <summary>
/// Follows the music notes that fall onto the rail of the Pinion's Aria. A note
/// inside the bar when it lands adds progress and widens the bar; one beside it
/// costs progress and shrinks the bar, and a few of those lose the fight. So the
/// note comes first, and the fish as far as it still fits. Only something that
/// falls straight down counts. Positions are window pixels.
/// </summary>
public sealed class AriaNotes
{
    // Landing times are good to a few hundredths of a second.
    private const double HoldMs = 60, MemoryMs = 300, UnconfirmedMs = 170;
    private readonly List<(double At, double X, double Y)> _seen = new();
    private (double X, double Width)? _note;
    private double _landsMs, _speed, _lookedMs = double.NegativeInfinity, _dropMs;
    private bool _confirmed;

    public void Reset()
    {
        _seen.Clear();
        _note = null;
        _confirmed = false;
        _speed = 0;
        _lookedMs = double.NegativeInfinity;
    }

    /// <summary>A recognized note is on its way, so there is no need to look for one.</summary>
    public bool Falling(double nowMs) => _confirmed && nowMs <= _landsMs + HoldMs;

    /// <summary>When the current note reaches the bar.</summary>
    public double LandsMs => _landsMs;

    /// <summary>Something has just appeared that may be a note; the next look tells.</summary>
    public bool Undecided { get; private set; }

    /// <summary>The spot on the rail that the falling note will hit.</summary>
    public (double Left, double Right)? Mark(double nowMs) =>
        _note is { } note && nowMs <= (_confirmed ? _landsMs + HoldMs : _dropMs) ? (note.X - note.Width / 2, note.X + note.Width / 2) : null;

    /// <param name="notes">Center and width of everything that looks like a note.</param>
    /// <param name="landingY">Row in which the middle of a note reaches the bar.</param>
    /// <param name="height">Height the reel is scaled to.</param>
    /// <returns>True when a falling note has just been recognized.</returns>
    public bool Observe(double nowMs, IEnumerable<(double X, double Y, double Width)> notes, double landingY, double height)
    {
        if (Falling(nowMs)) return false;
        if (_confirmed || nowMs > _dropMs) { _note = null; _confirmed = false; }
        _seen.RemoveAll(s => nowMs - s.At > MemoryMs || nowMs < s.At);
        var current = notes.ToArray();
        double Lands(double y, double speed) => nowMs + Math.Max(0, landingY - y) / speed * 1000;
        foreach (var note in current)
            foreach (var before in _seen)
            {
                double seconds = (nowMs - before.At) / 1000, speed = seconds > .02 ? (note.Y - before.Y) / seconds : 0;
                if (Math.Abs(note.X - before.X) > height * .012 || speed < height * .5 || speed > height * 3) continue;
                double lands = Lands(note.Y, speed);
                // The lowest note comes first.
                if (_confirmed && lands >= _landsMs) continue;
                _note = (note.X, note.Width);
                _landsMs = lands;
                _speed = speed;
                _confirmed = true;
            }
        Undecided = false;
        if (_confirmed) { _seen.Clear(); _lookedMs = nowMs; return true; }
        foreach (var note in current)
        {
            if (_seen.Any(s => Math.Abs(note.X - s.X) <= height * .012)) continue;
            Undecided = true;
            // A note right after it appeared: start at once with the last note's speed, and confirm on the next look.
            if (_note.HasValue || _speed <= 0 || nowMs - _lookedMs > 200 || landingY - note.Y < height * .5) continue;
            _note = (note.X, note.Width);
            _landsMs = Lands(note.Y, _speed);
            _dropMs = nowMs + UnconfirmedMs;
        }
        foreach (var note in current) _seen.Add((nowMs, note.X, note.Y));
        _lookedMs = nowMs;
        return false;
    }

    /// <summary>The bar center for the falling note.</summary>
    /// <param name="fishMargin">Room the fish keeps to either end of the bar.</param>
    /// <param name="withFish">Whether the fish fits in the bar as well.</param>
    public bool TryTarget(double nowMs, double barWidth, double fish, double fishMargin, double railLeft, double railRight,
        out double target, out bool withFish)
    {
        target = fish;
        withFish = true;
        if (Mark(nowMs) is not { } mark || !(barWidth > 0) || !double.IsFinite(fish)) return false;
        double half = barWidth / 2, note = (mark.Left + mark.Right) / 2, slack = barWidth * .06;
        double noteLow = note - half + slack, noteHigh = note + half - slack;
        double low = Math.Max(noteLow, fish - half + fishMargin), high = Math.Min(noteHigh, fish + half - fishMargin);
        withFish = low <= high;
        target = withFish ? Math.Clamp(fish, low, high) : Math.Clamp(fish, noteLow, noteHigh);
        if (railRight - half > railLeft + half) target = Math.Clamp(target, railLeft + half, railRight - half);
        return true;
    }
}
