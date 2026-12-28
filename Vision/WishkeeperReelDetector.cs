using OpenCvSharp;

namespace FischMacroCS.Vision;

// Santa's Wishkeeper draws its control bar as a red capsule, sometimes
// tinted magenta with a light-blue lower edge, under a snow cap, gifts and
// a rope. The ordinary white-bar mask never matches it. The fish marker is
// the ordinary opaque slate capsule.
internal static class WishkeeperReelDetector
{
    internal readonly record struct Observation(Rect Body, Rect? Marker);

    // markerHint is the last marker seen, in crop coordinates. When a gold
    // burst or fire hides the marker, the bar is still read in its rows.
    internal static Observation? Find(Mat crop, int offsetY, double height, Rect? markerHint = null)
    {
        int top = Math.Max(0, (int)(height * .80) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * .94) - offsetY);
        if (bottom <= top || height < 200) return null;
        using var band = crop.RowRange(top, bottom);

        // The marker interior is an opaque, exact slate fill. A tight color
        // range keeps similar wood planks from forming marker-sized columns.
        using var fill = new Mat();
        Cv2.InRange(band, new Scalar(86, 70, 62), new Scalar(96, 80, 72), fill);
        using var stem = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(1, (int)(height * .05) | 1));
        Cv2.MorphologyEx(fill, fill, MorphTypes.Open, stem);
        Cv2.FindContours(fill, out Point[][] stems, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var markers = stems.Select(Cv2.BoundingRect).Where(r =>
            r.Height >= height * .06 && r.Height <= height * .095 &&
            r.Width >= height * .008 && r.Width <= height * .017).ToArray();
        bool markerSeen = markers.Length == 1;
        Rect marker;
        if (markerSeen) marker = markers[0];
        else if (markerHint is Rect hint && hint.Y - top >= 0 && hint.Y - top + hint.Height <= band.Height)
            marker = hint with { Y = hint.Y - top };
        else return null;

        // The body lies within the marker's vertical span. Each body column
        // has red pixels, with either the light-blue edge or the dark rim.
        using var rows = new Mat(band, new Rect(0, marker.Y, band.Width, marker.Height));
        using var hsv = new Mat();
        Cv2.CvtColor(rows, hsv, ColorConversionCodes.BGR2HSV);
        using var red = new Mat();
        using var part = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 90, 120), new Scalar(10, 255, 255), red);
        Cv2.InRange(hsv, new Scalar(145, 90, 120), new Scalar(179, 255, 255), part);
        Cv2.BitwiseOr(red, part, red);
        using var blue = new Mat();
        Cv2.InRange(hsv, new Scalar(95, 90, 195), new Scalar(120, 175, 255), blue);
        // Without the blue tint the bar is a saturated red gradient over a
        // dark red rim. Plain red bars of other rods are flat and have no rim.
        using var strong = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 170, 120), new Scalar(10, 255, 255), strong);
        Cv2.InRange(hsv, new Scalar(165, 170, 120), new Scalar(179, 255, 255), part);
        Cv2.BitwiseOr(strong, part, strong);
        using var rim = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 180, 80), new Scalar(10, 255, 135), rim);
        Cv2.InRange(hsv, new Scalar(165, 180, 80), new Scalar(179, 255, 135), part);
        Cv2.BitwiseOr(rim, part, rim);
        using var redColumns = new Mat();
        using var blueColumns = new Mat();
        using var strongColumns = new Mat();
        using var rimColumns = new Mat();
        Cv2.Reduce(red, redColumns, ReduceDimension.Row, ReduceTypes.Sum, MatType.CV_32S);
        Cv2.Reduce(blue, blueColumns, ReduceDimension.Row, ReduceTypes.Sum, MatType.CV_32S);
        Cv2.Reduce(strong, strongColumns, ReduceDimension.Row, ReduceTypes.Sum, MatType.CV_32S);
        Cv2.Reduce(rim, rimColumns, ReduceDimension.Row, ReduceTypes.Sum, MatType.CV_32S);

        // Masks are 0/255, so the column sums count pixels times 255.
        int minRed = 255 * Math.Max(3, (int)(height * .01));
        int minBlue = 255 * Math.Max(2, (int)(height * .003));
        int minRim = 255 * Math.Max(1, (int)(height * .002));
        // The marker and the decoration can hide a few columns; bridge
        // gaps up to the marker's own width.
        double gap = marker.Width + height * .02;
        Rect? best = null;
        int start = -1, last = -1, redCount = 0, blueCount = 0, strongCount = 0, rimCount = 0;
        void Close()
        {
            if (start < 0) return;
            int width = last - start + 1;
            bool tinted = blueCount >= width * .5;
            bool plain = width >= height * .25 && strongCount >= width * .8 && rimCount >= width * .5;
            // A hidden marker gives no position check, so take only a bar at
            // least half its usual width; small red or pink shapes stay out.
            double minWidth = markerSeen ? height * .07 : height * .25;
            if (width >= minWidth && width <= height * 1.03 &&
                redCount >= width * .6 && (tinted || plain) &&
                (best is not Rect b || width > b.Width))
                best = new Rect(start, marker.Y + top, width, marker.Height);
        }
        int columns = band.Width;
        for (int x = 0; x < columns; x++)
        {
            if (redColumns.At<int>(0, x) < minRed) continue;
            if (start >= 0 && x - last > gap) { Close(); start = -1; }
            if (start < 0) { start = x; redCount = blueCount = strongCount = rimCount = 0; }
            last = x;
            redCount++;
            if (blueColumns.At<int>(0, x) >= minBlue) blueCount++;
            if (strongColumns.At<int>(0, x) >= minRed) strongCount++;
            if (rimColumns.At<int>(0, x) >= minRim) rimCount++;
        }
        Close();
        return best is Rect body ? new(body, markerSeen ? marker with { Y = marker.Y + top } : null) : null;
    }
}
