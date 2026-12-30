namespace FischMacroCS.Core;

/// <summary>
/// Follows the music notes that fall onto the rail of the Pinion's Aria. A note
/// inside the bar when it lands adds progress and widens the bar; one beside it
/// shrinks the bar. Only something that falls straight down counts, so scenery in
/// the color of a note is ignored. Positions are window pixels.
/// </summary>
public sealed class AriaNotes
{
    // A note is gone a moment after it lands; the bar stays on its spot until then.
    private const double HoldMs = 120, MemoryMs = 300;
    private readonly List<(double At, double X, double Y)> _seen = new();
    private (double X, double Width)? _note;
    private double _landsMs;

    public void Reset() { _seen.Clear(); _note = null; }

    /// <summary>A note is on its way, so there is no need to look for one.</summary>
    public bool Falling(double nowMs) => _note.HasValue && nowMs <= _landsMs + HoldMs;

    /// <summary>When the current note reaches the rail.</summary>
    public double LandsMs => _landsMs;

    /// <summary>The spot on the rail that the falling note will hit.</summary>
    public (double Left, double Right)? Mark(double nowMs) =>
        Falling(nowMs) && _note is { } note ? (note.X - note.Width / 2, note.X + note.Width / 2) : null;

    /// <param name="notes">Center and width of everything that looks like a note.</param>
    /// <param name="height">Height the reel is scaled to.</param>
    /// <returns>True when a falling note has just been recognized.</returns>
    public bool Observe(double nowMs, IEnumerable<(double X, double Y, double Width)> notes, double railY, double height)
    {
        if (Falling(nowMs)) return false;
        _note = null;
        _seen.RemoveAll(s => nowMs - s.At > MemoryMs || nowMs < s.At);
        var current = notes.ToArray();
        foreach (var note in current)
            foreach (var before in _seen)
            {
                double seconds = (nowMs - before.At) / 1000, speed = seconds > .02 ? (note.Y - before.Y) / seconds : 0;
                if (Math.Abs(note.X - before.X) > height * .012 || speed < height * .5 || speed > height * 3) continue;
                double lands = nowMs + Math.Max(0, railY - note.Y) / speed * 1000;
                // The lowest note comes first.
                if (_note.HasValue && lands >= _landsMs) continue;
                _note = (note.X, note.Width);
                _landsMs = lands;
            }
        if (_note.HasValue) { _seen.Clear(); return true; }
        foreach (var note in current) _seen.Add((nowMs, note.X, note.Y));
        return false;
    }
}
