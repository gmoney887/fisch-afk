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
        var (beam, sun) = OpaqueStrikes(pixels, top, bottom, viewportHeight);
        if (beam is { } b) hazards.Add(new(offsetX + b.Left, offsetX + b.Right, ReelHazardKind.VioletBeam));
        if (sun is { } o) hazards.Add(new(offsetX + o.Left, offsetX + o.Right, ReelHazardKind.SunBlock));
        double radius = viewportHeight * .045;
        int railTop = Math.Max(top, (int)(viewportHeight * .80) - offsetY);
        int railBottom = Math.Min(bottom, (int)(viewportHeight * .88) - offsetY);
        if (railBottom > railTop)
            foreach (double x in LightningMarks(pixels, railTop, railBottom, viewportHeight))
                hazards.Add(new((int)Math.Round(offsetX + x - radius), (int)Math.Round(offsetX + x + radius), ReelHazardKind.LightningMark));
        return hazards;
    }

    // The warning column is a translucent violet tint over the whole band:
    // blue and red rise together at its left edge while green barely moves.
    private static unsafe (int Left, int Right)? VioletColumn(Mat pixels, int top, int bottom, double viewportHeight)
    {
        int radius = Math.Max(1, (int)Math.Round(viewportHeight / 1080 * 2));
        int step = Math.Max(1, (int)Math.Round(viewportHeight / 1080 * 8));
        int width = pixels.Width;
        byte* data = (byte*)pixels.Data;
        long stride = pixels.Step();
        var rises = new List<int>();
        var falls = new List<int>();
        // Every second column: the edges are several pixels wide, and the
        // span tolerance below is far wider than the 2px resolution lost.
        for (int x = radius; x < width - radius; x += 2)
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
        foreach (int left in Centers(rises, 2))
            foreach (int right in Centers(falls, 2))
                if (right - left >= viewportHeight * .09 && right - left <= viewportHeight * .2)
                    return (left, right);
        return null;
    }

    // Bright strikes are opaque: count, per column, the sampled rows that hold
    // the magenta beam or orange block colour, and keep the widest run of
    // columns where that share is large. One pass serves both colours.
    private static unsafe ((int Left, int Right)? Beam, (int Left, int Right)? Sun) OpaqueStrikes(
        Mat pixels, int top, int bottom, double viewportHeight)
    {
        int step = Math.Max(1, (int)Math.Round(viewportHeight / 1080 * 8));
        byte* data = (byte*)pixels.Data;
        long stride = pixels.Step();
        int width = pixels.Width, rows = 0;
        for (int y = top; y < bottom; y += step) rows++;
        var beam = new Run(); var sun = new Run();
        for (int x = 0; x < width; x++)
        {
            int beamHits = 0, sunHits = 0;
            byte* p = data + top * stride + x * 3;
            for (int y = top; y < bottom; y += step, p += step * stride)
            {
                int blue = p[0], green = p[1], red = p[2];
                if (red > 170 && blue > 170 && green < red - 50 && green < blue - 50) beamHits++;
                else if (red > 180 && green > 100 && green < red - 40 && blue < green - 40) sunHits++;
            }
            beam.Add(x, beamHits >= rows * .5);
            sun.Add(x, sunHits >= rows * .3);
        }
        return (beam.Best(viewportHeight * .04, viewportHeight * .2), sun.Best(viewportHeight * .04, viewportHeight * .14));
    }

    private struct Run
    {
        private int _bestLeft, _bestRight, _runLeft, _last;
        private bool _started;
        public void Add(int x, bool hit)
        {
            if (!hit) return;
            if (!_started || x > _last + 4) { _runLeft = x; if (!_started) _bestLeft = _bestRight = -1; _started = true; }
            _last = x;
            if (_last + 1 - _runLeft > _bestRight - _bestLeft) { _bestLeft = _runLeft; _bestRight = _last + 1; }
        }
        public readonly (int Left, int Right)? Best(double minWidth, double maxWidth)
        {
            if (!_started || _bestLeft < 0) return null;
            int span = _bestRight - _bestLeft;
            return span >= minWidth && span <= maxWidth ? (_bestLeft, _bestRight) : null;
        }
    }

    // The lightning telegraph is a small blue "!" glyph: a solid stem with a
    // separate dot directly below it.
    private static unsafe bool IsMarkBlue(byte* p) => p[0] > 200 && p[2] < 110 && p[1] > 90 && p[1] < p[0] - 40;

    // Cheap sparse pass: the columns that hold any mark-blue pixel at all.
    private static unsafe (int Left, int Right)? BlueColumns(Mat pixels, int top, int bottom)
    {
        byte* data = (byte*)pixels.Data;
        long stride = pixels.Step();
        int width = pixels.Width, left = int.MaxValue, right = -1;
        for (int y = top; y < bottom; y += 2)
        {
            byte* row = data + y * stride;
            for (int x = 0; x < width; x += 2)
                if (IsMarkBlue(row + x * 3)) { left = Math.Min(left, x); right = Math.Max(right, x); }
        }
        return right < 0 ? null : (left, right);
    }

    private static IEnumerable<double> LightningMarks(Mat pixels, int top, int bottom, double viewportHeight)
    {
        if (BlueColumns(pixels, top, bottom) is not { } columns) yield break;
        int x0 = Math.Max(0, columns.Left - 24), x1 = Math.Min(pixels.Width, columns.Right + 24);
        using var band = new Mat(pixels, new Rect(x0, top, x1 - x0, bottom - top));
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
                    if (IsMarkBlue(row + x * 3)) outRow[x] = 255;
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
                    yield return x0 + stem.X + stem.Width / 2.0;
                    break;
                }
            }
    }

    private static IEnumerable<int> Centers(List<int> edges, int gap)
    {
        for (int i = 0; i < edges.Count; i++)
        {
            int start = edges[i], end = start;
            while (i + 1 < edges.Count && edges[i + 1] <= end + gap) end = edges[++i];
            yield return (start + end + 1) / 2;
        }
    }
}
