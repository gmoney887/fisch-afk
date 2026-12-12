using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>
/// Reads the telegraphed attacks of the Olympian Devil reel (Dec 12 recordings).
/// Each hazard is reported as the horizontal span that the control bar must leave.
/// The scanned band is the same .74-.94 viewport band as the Hammerhead laser.
/// </summary>
public static class OlympianHazardDetector
{
    public static unsafe IReadOnlyList<ReelHazard> Find(Mat pixels, int offsetX, int offsetY, double viewportHeight)
    {
        var hazards = new List<ReelHazard>();
        if (pixels.Empty() || pixels.Type() != MatType.CV_8UC3 || viewportHeight <= 0) return hazards;
        int top = Math.Max(0, (int)(viewportHeight * .74) - offsetY);
        int bottom = Math.Min(pixels.Height, (int)(viewportHeight * .94) - offsetY);
        if (bottom - top < viewportHeight * .12) return hazards;
        if (VioletColumn(pixels, top, bottom, viewportHeight) is { } column)
            hazards.Add(new(offsetX + column.Left, offsetX + column.Right, ReelHazardKind.VioletWarning));
        if (TallRun(pixels, top, bottom, viewportHeight, Beam, .5, .04, .2) is { } beam)
            hazards.Add(new(offsetX + beam.Left, offsetX + beam.Right, ReelHazardKind.VioletBeam));
        if (TallRun(pixels, top, bottom, viewportHeight, Sun, .3, .04, .14) is { } sun)
            hazards.Add(new(offsetX + sun.Left, offsetX + sun.Right, ReelHazardKind.SunBlock));
        double radius = viewportHeight * .045;
        foreach (double x in LightningMarks(pixels, top, bottom, viewportHeight))
            hazards.Add(new((int)Math.Round(offsetX + x - radius), (int)Math.Round(offsetX + x + radius), ReelHazardKind.LightningMark));
        return hazards;
    }

    // The warning column is a translucent violet tint over the whole band:
    // blue and red rise together at its left edge while green barely moves.
    private static unsafe (int Left, int Right)? VioletColumn(Mat pixels, int top, int bottom, double viewportHeight)
    {
        int radius = Math.Max(1, (int)Math.Round(viewportHeight / 1080 * 2));
        int step = Math.Max(1, (int)Math.Round(viewportHeight / 1080 * 4));
        int width = pixels.Width;
        byte* data = (byte*)pixels.Data;
        long stride = pixels.Step();
        var rises = new List<int>();
        var falls = new List<int>();
        for (int x = radius; x < width - radius; x++)
        {
            int rising = 0, falling = 0, count = 0;
            for (int y = top; y < bottom; y += step)
            {
                byte* row = data + y * stride;
                byte* a = row + (x - radius) * 3;
                byte* b = row + (x + radius) * 3;
                int blue = b[0] - a[0], green = Math.Abs(b[1] - a[1]), red = b[2] - a[2];
                if (blue > 8 && blue > green * 2 + 4 && red > green) rising++;
                if (-blue > 8 && -blue > green * 2 + 4 && -red > green) falling++;
                count++;
            }
            if (rising >= count * .6) rises.Add(x);
            if (falling >= count * .6) falls.Add(x);
        }
        foreach (int left in Centers(rises))
            foreach (int right in Centers(falls))
                if (right - left >= viewportHeight * .09 && right - left <= viewportHeight * .2)
                    return (left, right);
        return null;
    }

    private static unsafe bool Beam(byte* p) => p[2] > 170 && p[0] > 170 && p[1] < p[2] - 50 && p[1] < p[0] - 50;
    private static unsafe bool Sun(byte* p) => p[2] > 180 && p[1] > 100 && p[1] < p[2] - 40 && p[0] < p[1] - 40;

    private unsafe delegate bool PixelTest(byte* bgr);

    // Bright strikes are opaque: count the columns that hold the colour in
    // a large share of the band and keep the widest contiguous run.
    private static unsafe (int Left, int Right)? TallRun(Mat pixels, int top, int bottom, double viewportHeight,
        PixelTest test, double share, double minWidth, double maxWidth)
    {
        int step = Math.Max(1, (int)Math.Round(viewportHeight / 1080 * 4));
        byte* data = (byte*)pixels.Data;
        long stride = pixels.Step();
        int bestLeft = -1, bestRight = -1, runLeft = -1, last = -100, width = pixels.Width;
        for (int x = 0; x < width; x++)
        {
            int hits = 0, count = 0;
            for (int y = top; y < bottom; y += step)
            {
                if (test(data + y * stride + x * 3)) hits++;
                count++;
            }
            if (hits < count * share) continue;
            if (x > last + 4) runLeft = x;
            last = x;
            if (last - runLeft > bestRight - bestLeft) { bestLeft = runLeft; bestRight = last + 1; }
        }
        if (bestLeft < 0) return null;
        int span = bestRight - bestLeft;
        return span >= viewportHeight * minWidth && span <= viewportHeight * maxWidth ? (bestLeft, bestRight) : null;
    }

    // The lightning telegraph is a small blue "!" glyph: a solid stem with a
    // separate dot directly below it.
    private static IEnumerable<double> LightningMarks(Mat pixels, int top, int bottom, double viewportHeight)
    {
        using var band = new Mat(pixels, new Rect(0, top, pixels.Width, bottom - top));
        using var mask = new Mat(band.Size(), MatType.CV_8UC1, Scalar.All(0));
        unsafe
        {
            int height = band.Height, width = band.Width;
            for (int y = 0; y < height; y++)
            {
                byte* row = (byte*)band.Ptr(y);
                byte* outRow = (byte*)mask.Ptr(y);
                for (int x = 0; x < width; x++)
                {
                    byte* p = row + x * 3;
                    if (p[0] > 200 && p[2] < 110 && p[1] > 90 && p[1] < p[0] - 40) outRow[x] = 255;
                }
            }
        }
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        int n = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids, PixelConnectivity.Connectivity8);
        double s = viewportHeight / 1369;
        var stems = new List<Rect>();
        var dots = new List<Rect>();
        for (int i = 1; i < n; i++)
        {
            var r = new Rect(stats.At<int>(i, 0), stats.At<int>(i, 1), stats.At<int>(i, 2), stats.At<int>(i, 3));
            int area = stats.At<int>(i, 4);
            bool glyphWidth = r.Width >= 7 * s && r.Width <= 17 * s;
            if (glyphWidth && r.Height >= 14 * s && r.Height <= 28 * s && area >= r.Width * r.Height * .6) stems.Add(r);
            if (glyphWidth && r.Height >= 6 * s && r.Height <= 15 * s) dots.Add(r);
        }
        foreach (var stem in stems)
            foreach (var dot in dots)
            {
                double gap = dot.Y - (stem.Y + stem.Height);
                if (Math.Abs(dot.X + dot.Width / 2.0 - (stem.X + stem.Width / 2.0)) <= 4 * s && gap >= 0 && gap <= 6 * s)
                {
                    yield return stem.X + stem.Width / 2.0;
                    break;
                }
            }
    }

    private static IEnumerable<int> Centers(List<int> edges)
    {
        for (int i = 0; i < edges.Count; i++)
        {
            int start = edges[i], end = start;
            while (i + 1 < edges.Count && edges[i + 1] <= end + 1) end = edges[++i];
            yield return (start + end + 1) / 2;
        }
    }
}
