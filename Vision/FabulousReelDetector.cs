using OpenCvSharp;

namespace FischMacroCS.Vision;

// The Fabulous Rod draws flat art: a pink needle, and a control bar that fades
// from pink (top) to pale cyan (bottom). Whenever the needle is outside the bar,
// the bar turns into a see-through brown or red panel instead.
internal static class FabulousReelDetector
{
    // Height of the rail's center line, as a share of the viewport height.
    private const double Center = .8524;

    internal readonly record struct Observation(Rect Body, Rect Marker);

    internal static Observation? Find(Mat crop, int offsetY, double height)
    {
        if (height < 200 || crop.Type() != MatType.CV_8UC3) return null;
        int center = (int)Math.Round(height * Center) - offsetY, reach = (int)Math.Round(height * .037);
        if (center - reach < 0 || center + reach > crop.Height) return null;

        // The needle is one exact color over its whole height, so this also
        // rules out nearly every other reel at little cost.
        using var needleRows = crop.RowRange(center - reach, center + reach);
        int[] needle = Columns(needleRows, new Scalar(203, 187, 226), new Scalar(215, 199, 238));
        // A dark slash effect can cover about half of the needle.
        int first = -1, last = -1;
        for (int x = 0; x < needle.Length; x++)
        {
            if (needle[x] < reach * 2 * .2) continue;
            if (first < 0) first = x;
            last = x;
        }
        int thickness = last - first + 1;
        if (first < 0 || thickness < height * .006 || thickness > height * .016) return null;
        var marker = new Rect(first, center - reach, thickness, reach * 2);

        return FindBody(crop, center, marker, height) is Rect body ? new(body, marker) : null;
    }

    /// <summary>Length of the pink-to-cyan meter fill in viewport heights.</summary>
    internal static double? MeasureFill(Mat crop, int offsetY, double height)
    {
        int top = (int)Math.Round(height * .925) - offsetY, bottom = (int)Math.Round(height * .932) - offsetY;
        int left = (int)Math.Round(crop.Width / 2.0 - height * .274), right = Math.Min(crop.Width, left + (int)(height * .55));
        if (height < 200 || left < 0 || top < 0 || bottom > crop.Height || crop.Type() != MatType.CV_8UC3) return null;
        using var rows = new Mat(crop, new Rect(left, top, right - left, bottom - top));
        int full = bottom - top;
        // The fill always starts in pink. The empty rest is a dark gray panel.
        int[] pink = Columns(rows, new Scalar(225, 190, 235), new Scalar(250, 222, 255));
        int[] bright = Columns(rows, new Scalar(190, 60, 120), new Scalar(255, 255, 255));
        int inset = Math.Max(2, (int)Math.Round(height * .004));
        var origin = pink.Skip(inset).Take(Math.Max(5, (int)Math.Round(height * .022))).ToArray();
        if (origin.Count(count => count >= full * .8) < origin.Length * .45) return null;
        // The slash effect cuts the fill for a few columns.
        int end = 0, gap = (int)Math.Round(height * .035);
        for (int x = 0; x < bright.Length && x - end <= gap; x++)
            if (bright[x] >= full * .5) end = x + 1;
        return end / height;
    }

    private static Rect? FindBody(Mat crop, int center, Rect marker, double height)
    {
        int half = (int)Math.Round(height * .026);
        using var upper = crop.RowRange(center - half, center);
        using var lower = crop.RowRange(center, center + half);
        int[] pink = Columns(upper, new Scalar(238, 220, 246), new Scalar(255, 238, 255));
        int[] cyan = Columns(lower, new Scalar(244, 236, 214), new Scalar(255, 254, 240));
        var lit = Longest(x => pink[x] >= half * .45 && cyan[x] >= half * .35);
        if (lit is not null) return lit;

        // The see-through panel is far more saturated than the gray rail. Its
        // arrows cover the middle rows only.
        int rail = (int)Math.Round(height * .017);
        using var rows = crop.RowRange(center - rail, center + rail);
        using var hsv = new Mat();
        Cv2.CvtColor(rows, hsv, ColorConversionCodes.BGR2HSV);
        int[] warm = Columns(hsv, new Scalar(0, 72, 45), new Scalar(35, 255, 190));
        int[] red = Columns(hsv, new Scalar(168, 72, 45), new Scalar(179, 255, 190));
        return Longest(x => warm[x] + red[x] >= rail * 2 * .5);

        Rect? Longest(Func<int, bool> covered)
        {
            // Small triangles in the panel's color point at both ends of the rail.
            int railLeft = Math.Max(0, (int)Math.Round(crop.Width / 2.0 - height * .512));
            int railRight = Math.Min(crop.Width, (int)Math.Round(crop.Width / 2.0 + height * .512));
            // The needle and the slash effect hide a few columns of the bar.
            int gap = (int)Math.Round(height * .03), start = -1, last = -1, count = 0;
            Rect? best = null;
            for (int x = railLeft; x <= railRight; x++)
            {
                bool hit = x < railRight && covered(x) && (Next(x, 1) || Next(x, -1));
                if (start >= 0 && (x == railRight || hit && x - last > gap))
                {
                    int width = last - start + 1;
                    if (width >= height * .07 && width <= height * 1.03 && count >= width * .7 && width > (best?.Width ?? 0))
                        best = new Rect(start, center - half, width, half * 2);
                    start = -1;
                }
                if (!hit) continue;
                if (start < 0) { start = x; count = 0; }
                last = x;
                count++;
            }
            // The rail's outline is a single column in the panel's color.
            bool Next(int x, int step) => x + step >= railLeft && x + step * 2 >= railLeft && x + step < railRight
                && x + step * 2 < railRight && covered(x + step) && covered(x + step * 2);
            // At the edge of the bar the needle itself hides where it ends.
            if (best is Rect body)
            {
                int middle = marker.X + marker.Width / 2, near = marker.Width;
                if (middle > body.Right && marker.Left - body.Right <= near / 2) best = new Rect(body.X, body.Y, middle - body.X, body.Height);
                else if (middle < body.Left && body.Left - marker.Right <= near / 2) best = new Rect(middle, body.Y, body.Right - middle, body.Height);
            }
            return best;
        }
    }

    private static int[] Columns(Mat rows, Scalar low, Scalar high) => ReelColumns.Count(rows, low, high);
}

internal static class ReelColumns
{
    /// <summary>For each column, the number of pixels between the two colors.</summary>
    internal static int[] Count(Mat rows, Scalar low, Scalar high)
    {
        using var mask = new Mat();
        using var sums = new Mat();
        Cv2.InRange(rows, low, high, mask);
        Cv2.Reduce(mask, sums, ReduceDimension.Row, ReduceTypes.Sum, MatType.CV_32S);
        sums.GetArray(out int[] counts);
        for (int x = 0; x < counts.Length; x++) counts[x] /= 255;
        return counts;
    }
}
