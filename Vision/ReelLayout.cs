using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>
/// Where Fisch draws the reel in a window of any shape.
/// The reel (rail, control bar, fish marker, progress meter) is sized from the
/// window's WIDTH: the rail spans .404 of it at 1920x1009, 2254x1353 and
/// 3440x1369. Only its vertical position follows the height. The detectors
/// measure everything against a viewport height and were tuned at 3440x1369,
/// so a 16:9 window offered them a reel about 30% smaller than they accept.
/// This maps a window onto the equivalent 3440x1369-shaped viewport.
/// </summary>
public readonly record struct ReelLayout
{
    private const double ReferenceAspect = 3440 / 1369.0;
    private const double RailCenter = .8524;

    public int Width { get; }
    public int Height { get; }
    /// <summary>Viewport height at which the detectors expect a reel of this window's size.</summary>
    public double ReelHeight { get; }
    /// <summary>Measured offset of the rail from its usual position, as a share of window height.</summary>
    public double Shift { get; }

    public ReelLayout(int width, int height, double shift = 0)
    {
        Width = width;
        Height = height;
        double fromWidth = width / ReferenceAspect;
        // No capture wider than the reference exists, so wider windows keep
        // the height-based geometry they have always used.
        ReelHeight = fromWidth >= height * .995 ? height : fromWidth;
        Shift = ReelHeight == height ? 0 : shift;
    }

    /// <summary>The window already has the shape the detectors were tuned for.</summary>
    public bool IsReference => ReelHeight == Height;

    private int Delta => IsReference ? 0
        : (int)Math.Round(ReelHeight * RailCenter) - (int)Math.Round(Height * (RailCenter + Shift));
    public int ToReelY(int windowY) => windowY + Delta;
    public int ToWindowY(int reelY) => reelY - Delta;

    /// <summary>The region captured for the reel and the catch banner, in window coordinates.</summary>
    public Rect CaptureRegion
    {
        get
        {
            // Clamped so ultrawide monitors do not balloon the crop.
            int half = (int)Math.Min(Width * .45, Math.Max(Height * .55, 450));
            half = Math.Min(half, (int)(Height * .65));
            int left = Math.Max(0, Width / 2 - half), right = Math.Min(Width, Width / 2 + half);
            int top = (int)(Height * .74), bottom = (int)(Height * .94);
            return new Rect(left, top, right - left, bottom - top);
        }
    }

    /// <summary>The reel's own part of that region, in window coordinates.</summary>
    public Rect ReelRegion
    {
        get
        {
            if (IsReference) return CaptureRegion;
            int half = Math.Min(Width / 2, (int)(ReelHeight * .55));
            int top = ToWindowY((int)(ReelHeight * .74)), bottom = ToWindowY((int)(ReelHeight * .94));
            return new Rect(Width / 2 - half, top, half * 2, bottom - top) & new Rect(0, 0, Width, Height);
        }
    }
}
