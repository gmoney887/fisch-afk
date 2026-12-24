using OpenCvSharp;

namespace FischMacroCS.Vision;

// The Oppressor draws its reel as a guitar neck. The control bar is a steel-blue
// gradient, the fish marker is a pale steel blade that sticks out above and below
// the neck, and the neck's fixed frets look like ordinary fish needles. Bar, blade
// and frets share one hue; the bar alone is slightly more saturated, and only the
// blade continues outside the neck.
internal static class OppressorReelDetector
{
    internal readonly record struct Observation(Rect Body, Rect? Blade);

    internal static Observation? Find(Mat crop, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .76) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * .94) - offsetY);
        if (height < 200 || bottom - top < height * .06) return null;
        using var band = crop.RowRange(top, bottom);
        using var hsv = new Mat();
        Cv2.CvtColor(band, hsv, ColorConversionCodes.BGR2HSV);
        if (FindBody(hsv, height) is not Rect body) return null;
        Rect? blade = FindBlade(hsv, body, height);
        return new(body with { Y = body.Y + top }, blade is Rect b ? b with { Y = b.Y + top } : null);
    }

    private static Rect? FindBody(Mat hsv, double height)
    {
        // Every bar column holds one unbroken run of this steel blue. The parry
        // reticle's tint stays inside the range.
        using var steel = new Mat();
        Cv2.InRange(hsv, new Scalar(99, 53, 78), new Scalar(113, 74, 172), steel);
        using var run = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(1, Math.Max(5, (int)(height * .026))));
        Cv2.MorphologyEx(steel, steel, MorphTypes.Open, run);
        Cv2.FindContours(steel, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var parts = contours.Select(Cv2.BoundingRect).Where(r => r.Height <= height * .05).OrderBy(r => r.X).ToArray();
        if (parts.Length == 0) return null;
        var main = parts.MaxBy(r => r.Width);
        if (main.Width < height * .05) return null;

        // The blade, reticle, slashes and the spiked ball split the bar. Join
        // pieces on the same rows across at most the width of the ball.
        double gap = height * .20;
        int left = main.Left, right = main.Right, covered = main.Width;
        var level = parts.Where(r => r != main && Math.Abs(r.Y - main.Y) <= height * .008 &&
            Math.Abs(r.Bottom - main.Bottom) <= height * .008).ToArray();
        foreach (var part in level.Where(r => r.Left >= main.Right))
            if (part.Left - right <= gap) { right = part.Right; covered += part.Width; }
        foreach (var part in level.Where(r => r.Right <= main.Left).Reverse())
            if (left - part.Right <= gap) { left = part.Left; covered += part.Width; }
        int width = right - left;
        return width >= height * .12 && width <= height * .65 && covered >= width * .45
            ? new Rect(left, main.Y, width, main.Height) : null;
    }

    private static Rect? FindBlade(Mat hsv, Rect body, double height)
    {
        using var pale = new Mat();
        Cv2.InRange(hsv, new Scalar(99, 38, 60), new Scalar(113, 58, 235), pale);
        // Leave out the neck itself, where the frets are.
        int neckTop = body.Y - (int)(height * .005), neckBottom = body.Bottom + (int)(height * .018);
        var above = Runs(pale, neckTop - (int)(height * .042), neckTop, height);
        var below = Runs(pale, neckBottom, neckBottom + (int)(height * .042), height);
        double tolerance = height * .008;
        var pairs = above.SelectMany(a => below, (a, b) => (A: a, B: b))
            .Where(p => Math.Abs(Center(p.A) - Center(p.B)) <= tolerance).ToArray();
        if (pairs.Length == 1) return pairs[0].A | pairs[0].B;
        if (pairs.Length > 1) return null;
        // One end can be hidden by an effect or by the edge of the capture.
        if (above.Length == 1) return above[0];
        return above.Length == 0 && below.Length == 1 ? below[0] : null;
    }

    private static Rect[] Runs(Mat pale, int top, int bottom, double height)
    {
        top = Math.Max(0, top);
        bottom = Math.Min(pale.Height, bottom);
        int length = Math.Max(4, (int)(height * .022));
        if (bottom - top < length) return [];
        using var rows = pale.RowRange(top, bottom);
        using var strip = rows.Clone();
        using var stem = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(1, length));
        Cv2.MorphologyEx(strip, strip, MorphTypes.Open, stem);
        Cv2.FindContours(strip, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        return contours.Select(Cv2.BoundingRect)
            .Where(r => r.Width >= height * .005 && r.Width <= height * .032)
            .Select(r => r with { Y = r.Y + top }).ToArray();
    }

    private static double Center(Rect r) => r.X + r.Width / 2.0;

    /// <summary>
    /// A missed parry floods the whole reel red and tilts it while the bar is
    /// stunned. The bar cannot be steered then, but the reel is still running.
    /// </summary>
    internal static bool IsStunned(Mat crop, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .80) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * .91) - offsetY);
        int half = Math.Min(crop.Width / 2, (int)(height * .45));
        if (height < 200 || bottom - top < height * .06) return false;
        using var neck = new Mat(crop, new Rect(crop.Width / 2 - half, top, half * 2, bottom - top));
        using var hsv = new Mat();
        using var red = new Mat();
        using var columns = new Mat();
        Cv2.CvtColor(neck, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(0, 120, 90), new Scalar(8, 235, 240), red);
        using var run = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(1, Math.Max(3, (int)(height * .012))));
        Cv2.MorphologyEx(red, red, MorphTypes.Open, run);
        Cv2.Reduce(red, columns, ReduceDimension.Row, ReduceTypes.Max, -1);
        return Cv2.CountNonZero(columns) >= columns.Width * .45;
    }

    /// <summary>Progress fill width per viewport height, including slash and fire highlights on it.</summary>
    internal static double? MeasureFill(Mat crop, int offsetY, double height)
    {
        int top = (int)(height * .9238) - offsetY, bottom = (int)Math.Ceiling(height * .9312) - offsetY;
        int left = (int)Math.Round(crop.Width / 2.0 - height * .274);
        int limit = Math.Min(crop.Width, left + (int)(height * .555));
        if (height < 200 || top < 0 || bottom > crop.Height || left < 0 || limit <= left) return null;
        using var meter = new Mat(crop, new Rect(left, top, limit - left, bottom - top));
        using var hsv = new Mat();
        using var fill = new Mat();
        using var effect = new Mat();
        Cv2.CvtColor(meter, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(98, 28, 105), new Scalar(114, 180, 255), fill);
        Cv2.InRange(hsv, new Scalar(2, 40, 150), new Scalar(18, 255, 255), effect);
        Cv2.BitwiseOr(fill, effect, fill);
        using var counts = new Mat();
        Cv2.Reduce(fill, counts, ReduceDimension.Row, ReduceTypes.Sum, MatType.CV_32S);
        int needed = 255 * Math.Max(2, (int)(height * .0028));
        using var filled = new Mat();
        Cv2.InRange(counts, new Scalar(needed), new Scalar(int.MaxValue), filled);
        using var bridge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(3, (int)(height * .045) | 1), 1));
        Cv2.MorphologyEx(filled, filled, MorphTypes.Close, bridge);
        Cv2.FindContours(filled, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        foreach (var run in contours.Select(Cv2.BoundingRect))
            if (run.Left <= height * .008 && run.Width >= height * .008) return run.Right / height;
        return null;
    }
}
