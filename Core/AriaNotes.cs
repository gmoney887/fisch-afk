namespace FischMacroCS.Core;

/// <summary>
/// Follows the music notes that fall onto the rail of the Pinion's Aria. A note
/// inside the bar when it lands adds progress and widens the bar; one beside it
/// costs progress and shrinks the bar. Several can fall at once. Only something
/// that falls straight down counts, so scenery in the color of a note is ignored.
/// Positions are window pixels.
/// </summary>
public sealed class AriaNotes
{
    // Notes speed up while they fall. In reel heights: speed at the rail, and acceleration.
    private const double RailSpeed = 1.126, Gravity = .475;
    // A note is in view about this long before it lands at first, and two land at least this far apart.
    private const double InViewMs = 900, ShortestGapMs = 800;
    private const double LandedMs = 40, ForgetMs = 300, UnconfirmedMs = 170;

    private sealed class Track
    {
        public double X, Width, FirstAt, FirstFall, At, Y, LandsMs;
        public bool Confirmed, Measured;
        public double GuessUntilMs = double.NegativeInfinity;
    }

    private readonly List<Track> _tracks = new();
    private double _pace = 1, _lookedMs = double.NegativeInfinity, _lastLanding = double.NaN, _gapMs = 1500;

    public void Reset()
    {
        _tracks.Clear();
        _pace = 1;
        _gapMs = 1500;
        _lookedMs = double.NegativeInfinity;
        _lastLanding = double.NaN;
        Undecided = false;
    }

    /// <summary>Something has just appeared that may be a note; the next look tells.</summary>
    public bool Undecided { get; private set; }

    /// <summary>How long a note is in view before it lands. They fall faster later in a reel.</summary>
    public double NoticeMs => InViewMs * Math.Clamp(_pace, .6, 1.1);

    /// <summary>From when another note may come into view.</summary>
    public double NextNoteMs => double.IsNaN(_lastLanding) ? 0 : _lastLanding + Math.Max(ShortestGapMs, _gapMs * .7) - NoticeMs;

    /// <summary>Whether a look can tell anything new.</summary>
    public bool ShouldLook(double nowMs) =>
        nowMs >= NextNoteMs - 80 || _tracks.Exists(t => t.Confirmed ? !t.Measured && nowMs < t.LandsMs - 100 : nowMs <= t.GuessUntilMs);

    /// <summary>Landing spot and time of every note in sight.</summary>
    public (double X, double LandsMs)[] Falling(double nowMs) => _tracks
        .Where(t => nowMs <= t.LandsMs + LandedMs && (t.Confirmed || nowMs <= t.GuessUntilMs))
        .Select(t => (t.X, t.LandsMs)).ToArray();

    // Milliseconds from a height above the rail down to the rail.
    private static double FallMs(double height) =>
        height <= 0 ? 0 : (RailSpeed - Math.Sqrt(Math.Max(.1, RailSpeed * RailSpeed - 2 * Gravity * height))) / Gravity * 1000;

    /// <param name="notes">Center and width of everything that looks like a note.</param>
    /// <param name="railY">Row of the middle of the rail.</param>
    /// <param name="height">Height the reel is scaled to.</param>
    /// <returns>A note that has just been recognized as falling, if any.</returns>
    public (double X, double Width, double LandsMs)? Observe(double nowMs, IEnumerable<(double X, double Y, double Width)> notes, double railY, double height)
    {
        _tracks.RemoveAll(t => nowMs < t.At || (t.Confirmed ? nowMs > t.LandsMs + LandedMs : nowMs - t.At > ForgetMs));
        (double X, double Width, double LandsMs)? recognized = null;
        Undecided = false;
        foreach (var note in notes)
        {
            double fall = FallMs((railY - note.Y) / height);
            var track = _tracks.Find(t => t.At < nowMs && Math.Abs(t.X - note.X) <= height * .012 && note.Y >= t.Y - height * .01);
            if (track is null)
            {
                track = new Track { X = note.X, Width = note.Width, FirstAt = nowMs, FirstFall = fall, LandsMs = nowMs + fall * _pace };
                // It has just come into view at the top: go there at once, and confirm it with the next look.
                if (nowMs - _lookedMs <= 200 && railY - note.Y >= height * .5) { track.GuessUntilMs = nowMs + UnconfirmedMs; Undecided = true; }
                _tracks.Add(track);
            }
            else
            {
                double elapsed = nowMs - track.FirstAt, fallen = track.FirstFall - fall;
                double pace = fallen > 0 ? elapsed / fallen : double.PositiveInfinity;
                if (elapsed > 20 && pace is >= .5 and <= 2)
                {
                    if (elapsed >= 150) { _pace += (pace - _pace) * .5; track.Measured = elapsed >= 250; }
                    track.LandsMs = nowMs + fall * _pace;
                    if (!track.Confirmed) { track.Confirmed = true; recognized = (track.X, track.Width, track.LandsMs); }
                }
                else if (elapsed > 20 && !track.Confirmed)
                {
                    // It stands still, or was something else.
                    track.GuessUntilMs = double.NegativeInfinity;
                    track.FirstAt = nowMs;
                    track.FirstFall = fall;
                }
            }
            track.At = nowMs;
            track.Y = note.Y;
            if (track.Confirmed && !(Math.Abs(track.LandsMs - _lastLanding) < 300))
            {
                double gap = track.LandsMs - _lastLanding;
                if (gap is >= 300 and <= 4000) _gapMs = gap;
                if (!(gap < 0)) _lastLanding = track.LandsMs;
            }
        }
        _lookedMs = nowMs;
        return recognized;
    }
}
