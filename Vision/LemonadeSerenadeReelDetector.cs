using OpenCvSharp;

namespace FischMacroCS.Vision;

// Lemonade Serenade draws everything in yellow and white over a yellow rail, and
// a yellow and white cat covers the middle of the rail. Two things stay unique:
// the bar is a capsule whose round ends have orange outlines, and the marker is
// a tall white capsule inside a double yellow outline.
internal static class LemonadeSerenadeReelDetector
{
    // Height of the rail's center line, as a share of the viewport height.
    private const double Center = .8524;

    internal readonly record struct Observation(Rect Body, Rect Marker);

    internal static Observation? Find(Mat crop, int offsetY, double height)
    {
        if (height < 200 || crop.Type() != MatType.CV_8UC3) return null;
        int center = (int)Math.Round(height * Center) - offsetY, reach = (int)Math.Round(height * .026);
        if (center - reach < 0 || center + reach > crop.Height) return null;

        // The outlines run straight down only near the center line.
        int middle = Math.Max(3, (int)Math.Round(height * .008));
        using var middleRows = crop.RowRange(center - middle, center + middle);
        using var middleHsv = new Mat();
        Cv2.CvtColor(middleRows, middleHsv, ColorConversionCodes.BGR2HSV);
        int[] orange = ReelColumns.Count(middleHsv, new Scalar(17, 100, 235), new Scalar(24, 255, 255));
        var lines = new List<int>();
        for (int x = 0; x < orange.Length; x++)
            if (orange[x] >= middle * 2 * .8) lines.Add(x);
        if (lines.Count == 0) return null;

        using var rows = crop.RowRange(center - reach, center + reach);
        if (FindMarker(rows, height) is not { } marker) return null;

        int left = lines[0], right = lines[^1] + 1;
        // The marker can cover one end of the bar, which then ends under it.
        int at = (marker.Left + marker.Right) / 2;
        bool oneEnd = right - left <= height * .04;
        if (at < left && (oneEnd || marker.Right >= left)) left = at;
        else if (at > right && (oneEnd || marker.Left <= right)) right = at;
        if (right - left < height * .07 || right - left > height * 1.03) return null;
        // From end to end the bar holds nothing but bright yellow and white.
        int[] bright = ReelColumns.Count(middleHsv, new Scalar(0, 0, 235), new Scalar(179, 28, 255));
        int[] yellow = ReelColumns.Count(middleHsv, new Scalar(17, 28, 235), new Scalar(33, 255, 255));
        int filled = 0;
        for (int x = left; x < right; x++) if (bright[x] + yellow[x] >= middle * 2 * .8) filled++;
        if (filled < (right - left) * .85) return null;
        return new(new Rect(left, center - reach, right - left, reach * 2),
            new Rect(marker.Left, center - reach, marker.Right - marker.Left, reach * 2));
    }

    /// <summary>Length of the yellow meter fill in viewport heights.</summary>
    internal static double? MeasureFill(Mat crop, int offsetY, double height)
    {
        int top = (int)Math.Round(height * .925) - offsetY, bottom = (int)Math.Round(height * .932) - offsetY;
        int left = (int)Math.Round(crop.Width / 2.0 - height * .274), right = Math.Min(crop.Width, left + (int)(height * .543));
        if (height < 200 || left < 0 || top < 0 || bottom > crop.Height || crop.Type() != MatType.CV_8UC3) return null;
        using var rows = new Mat(crop, new Rect(left, top, right - left, bottom - top));
        using var hsv = new Mat();
        Cv2.CvtColor(rows, hsv, ColorConversionCodes.BGR2HSV);
        // The fill fades to white halfway, but both of its ends are deep yellow.
        // The empty rest is pale yellow.
        int[] yellow = ReelColumns.Count(hsv, new Scalar(20, 105, 220), new Scalar(31, 255, 255));
        int full = bottom - top, inset = Math.Max(2, (int)Math.Round(height * .004));
        if (yellow.Skip(inset).Take(inset).Any(count => count < full * .8)) return null;
        int end = yellow.Length;
        while (yellow[end - 1] < full * .8) end--;
        return end / height;
    }

    private static (int Left, int Right)? FindMarker(Mat rows, double height)
    {
                // A dark slash effect can hide the core of the marker.
        int[] dark = ReelColumns.Count(rows, Scalar.All(0), Scalar.All(130));
        using var hsv = new Mat();
        Cv2.CvtColor(rows, hsv, ColorConversionCodes.BGR2HSV);
        // In small windows the thin lines blend with the white next to them.
        int[] white = ReelColumns.Count(hsv, new Scalar(0, 0, 240), new Scalar(179, 42, 255));
        int[] yellow = ReelColumns.Count(hsv, new Scalar(20, 45, 235), new Scalar(32, 255, 255));
        int need = (int)(rows.Rows * .85);

        // Offsets from the marker's center: core, inner line, ring, outer line.
        double inner = height * .0063, ring = height * .0103, outer = height * .0144;
        int spread = Math.Max(1, (int)Math.Round(height * .0016)), margin = (int)Math.Ceiling(outer) + spread + 1;
        double best = 0;
        int from = -1, to = -1;
        for (int x = margin; x < rows.Cols - margin; x++)
        {
            if (white[x] + dark[x] < need || !Pair(yellow, x, inner) || !Pair(white, x, ring) || !Pair(yellow, x, outer)) continue;
            // Several neighbouring centers can fit. The most even one wins.
            double score = 1.0 / (1 + Math.Abs(Weight(x, -1) - Weight(x, 1)));
            if (score > best) { best = score; from = to = x; }
            else if (score == best && x == to + 1) to = x;
        }
        if (from < 0) return null;
        double center = (from + to + 1) / 2.0;
        return ((int)Math.Round(center - outer), (int)Math.Round(center + outer));

        bool Is(int[] counts, int x, int near)
        {
            for (int i = x - near; i <= x + near; i++)
                if (counts[i] + dark[i] >= need && counts[i] >= need * .45) return true;
            return false;
        }
        bool Pair(int[] counts, int x, double offset) =>
            Is(counts, x - (int)Math.Round(offset), spread) && Is(counts, x + (int)Math.Round(offset), spread);
        int Weight(int x, int side)
        {
            int sum = 0;
            for (int i = 1; i <= margin; i++) sum += yellow[x + side * i] * i;
            return sum;
        }
    }
}
