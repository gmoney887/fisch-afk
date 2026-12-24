using System;
using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>One reading of the cast power meter, in the coordinates of the supplied pixels.</summary>
/// <param name="Bounds">Outer edge of the meter, from the top of the green zone to the bottom border.</param>
/// <param name="FillPercent">Height of the white fill, 100 at the very top of the green zone.</param>
public readonly record struct CastMeterReading(Rect Bounds, double FillPercent);

/// <summary>
/// Reads the cast power meter from its structure instead of its size: a bright neutral fill standing
/// between two dark one-pixel borders, directly below a green cap of the same width. The borders stay one
/// pixel wide however far the camera is zoomed out, so a 20-pixel meter reads the same way as a 290-pixel one.
/// </summary>
public sealed class CastMeterReader
{
    private const int MinHeight = 18;
    private Rect _last;
    private int _misses;

    public CastMeterReading? Read(Mat bgr)
    {
        if (bgr.Empty() || bgr.Type() != MatType.CV_8UC3) return null;
        // The meter follows the character and only drifts a few pixels between frames.
        if (_last.Height > 0)
        {
            int margin = Math.Max(8, _last.Height / 6);
            var near = new Rect(_last.X - margin, _last.Y - margin, _last.Width + 2 * margin, _last.Height + 2 * margin)
                & new Rect(0, 0, bgr.Width, bgr.Height);
            if (Search(bgr, near) is { } tracked && Math.Abs(tracked.Bounds.Height - _last.Height) <= Math.Max(3, _last.Height / 8))
            {
                _last = tracked.Bounds;
                _misses = 0;
                return tracked;
            }
        }
        var found = Search(bgr, new Rect(0, 0, bgr.Width, bgr.Height));
        // Another object must not take over a meter that is being timed, unless that meter has been gone a while.
        if (_last.Height > 0 && ++_misses <= 5 && found is { } other &&
            (Math.Abs(other.Bounds.X - _last.X) > Math.Max(12, _last.Height / 4) ||
             Math.Abs(other.Bounds.Height - _last.Height) > Math.Max(4, _last.Height / 5))) return null;
        if (found != null) _misses = 0;
        if (found is { } first) _last = first.Bounds;
        return found;
    }

    private static CastMeterReading? Search(Mat bgr, Rect area)
    {
        if (area.Width < 3 || area.Height < MinHeight) return null;
        using var region = new Mat(bgr, area);
        using var hsv = new Mat();
        Cv2.CvtColor(region, hsv, ColorConversionCodes.BGR2HSV);
        using var green = new Mat();
        Cv2.InRange(hsv, new Scalar(38, 70, 55), new Scalar(80, 255, 255), green);
        using var labels = new Mat();
        using var stats = new Mat();
        using var centers = new Mat();
        int count = Cv2.ConnectedComponentsWithStats(green, labels, stats, centers);
        CastMeterReading? best = null;
        double bestScore = 0;
        for (int i = 1; i < count; i++)
        {
            int x = stats.At<int>(i, 0), y = stats.At<int>(i, 1), w = stats.At<int>(i, 2), h = stats.At<int>(i, 3);
            if (w < 1 || w > 40 || h > 60) continue;
            // Scenery behind the cap can widen it by a few pixels, so try each nearby pair of borders.
            for (int left = Math.Max(0, x - 2); left <= x + Math.Max(2, w - 3); left++)
                for (int outer = Math.Max(3, w - 3); outer <= w + 2 && left + outer <= region.Width; outer++)
                    if (Measure(region, left, outer, y) is { } hit && hit.Score > bestScore)
                    {
                        bestScore = hit.Score;
                        best = new CastMeterReading(new Rect(area.X + left, area.Y + y, outer, hit.Height), hit.Fill);
                    }
        }
        return best;
    }

    private static (double Score, int Height, double Fill)? Measure(Mat bgr, int left, int outer, int top)
    {
        int inner = outer - 2;
        // Borders add two pixels to a body about 27 times as tall as it is wide.
        int minHeight = Math.Max(MinHeight, inner * 15);
        int maxHeight = Math.Min(bgr.Height - top, inner * 38 + 14);
        if (maxHeight < minHeight) return null;

        // The fill always starts at the bottom, so its lowest row is the bottom of the meter.
        int bottom = -1, run = 0;
        for (int offset = maxHeight - 1; offset >= minHeight - 3; offset--)
        {
            run = FillLevel(bgr, left, outer, top + offset) >= 110 ? run + 1 : 0;
            if (run == 3) { bottom = offset + 3; break; }
        }
        if (bottom < minHeight) return null;

        int fillTop = bottom, fillRows = 0, covered = 0, emptyRun = 0;
        double level = FillLevel(bgr, left, outer, top + bottom - 1);
        for (int offset = bottom - 1; offset >= 0; offset--)
        {
            // A shadow across the meter dims the fill gradually. The end of the fill is an abrupt drop,
            // because the empty part only shows a darkened view of what is behind it.
            int y = top + offset, current = FillLevel(bgr, left, outer, y);
            if (current >= 60 && current >= level * Math.Max(0.6, 0.78 - 0.02 * covered))
            {
                fillTop = offset; fillRows++; covered = 0; emptyRun = 0; level = current;
            }
            else if (Bordered(bgr, left, outer, y))
            {
                if (++emptyRun >= Math.Max(3, bottom / 25)) break;
            }
            // Chat bubbles and name tags cross the meter, borders included.
            else if (++covered > Math.Max(3, bottom / 8)) break;
        }
        int fill = bottom - fillTop;
        if (fillRows < fill * 0.6) return null;

        int bordered = 0, empty = 0;
        for (int offset = Math.Max(2, bottom / 12); offset < fillTop; offset++, empty++)
            if (Bordered(bgr, left, outer, top + offset)) bordered++;
        if (empty > 0 && bordered < empty * 0.6) return null;
        double percent = Math.Clamp(100.0 * fill / bottom, 0, 100);
        return (fillRows + bordered - 0.5 * Math.Abs(bottom - inner * 27), bottom + 1, percent);
    }

    /// <summary>Brightness of the darkest fill pixel in this row, or 0 when it is not fill between dark borders.</summary>
    private static int FillLevel(Mat bgr, int left, int outer, int y)
    {
        // The green zone fades from solid (76, 175, 99) at the top to nothing. The black border shows how strong
        // it is in this row; the body fades out sooner than the border (measured on recorded meters).
        Vec3b edge = bgr.At<Vec3b>(y, left), other = bgr.At<Vec3b>(y, left + outer - 1);
        if (!Bordered(bgr, left, outer, y)) return 0;
        double alpha = IsGreen(edge) && IsGreen(other)
            ? Math.Max(0, (Math.Min(edge.Item1, other.Item1) / 175.0 - 0.63) / 0.36) : 0;
        if (alpha > 0.85) return 0;
        double level = 255;
        for (int x = left + 1; x < left + outer - 1; x++)
        {
            Vec3b p = bgr.At<Vec3b>(y, x);
            double b = (p.Item0 - alpha * 76) / (1 - alpha), g = (p.Item1 - alpha * 175) / (1 - alpha), r = (p.Item2 - alpha * 99) / (1 - alpha);
            double low = Math.Min(b, Math.Min(g, r));
            // Removing a strong tint magnifies rounding, so allow it more color.
            if (Math.Max(b, Math.Max(g, r)) - low > 32 + 60 * alpha) return 0;
            level = Math.Min(level, low);
        }
        return (int)Math.Max(0, level);
    }

    private static bool IsGreen(Vec3b p) => p.Item1 >= 12 && p.Item1 > p.Item0 * 1.4 && p.Item1 > p.Item2 * 1.3;

    private static bool Bordered(Mat bgr, int left, int outer, int y)
    {
        Vec3b a = bgr.At<Vec3b>(y, left), b = bgr.At<Vec3b>(y, left + outer - 1);
        return Brightest(bgr, y, left) <= 45 && Brightest(bgr, y, left + outer - 1) <= 45 || IsGreen(a) && IsGreen(b);
    }

    private static int Brightest(Mat bgr, int y, int x)
    {
        Vec3b p = bgr.At<Vec3b>(y, x);
        return Math.Max(p.Item0, Math.Max(p.Item1, p.Item2));
    }
}
