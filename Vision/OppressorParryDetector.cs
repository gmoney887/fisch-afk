using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>Where the Oppressor's spiked ball will land, in client pixels.</summary>
public readonly record struct ParryMark(int Left, int Right, bool Glowing)
{
    public double Center => (Left + Right) / 2.0;
}

// The landing spot is a white four-corner reticle on the neck that closes in on a
// black "!" diamond. When it is closed its inside lights up pale blue: that is the
// moment to press the special action button.
internal static class OppressorParryDetector
{
    internal static ParryMark? Find(Mat crop, int offsetX, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .79) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * .92) - offsetY);
        if (height < 200 || bottom - top < height * .075) return null;
        using var band = crop.RowRange(top, bottom);
        using var white = new Mat();
        using var hsv = new Mat();
        Cv2.CvtColor(band, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(0, 0, 245), new Scalar(179, 10, 255), white);
        using var edge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(5, (int)(height * .020)), Math.Max(2, (int)(height * .004))));
        Cv2.MorphologyEx(white, white, MorphTypes.Open, edge);
        Cv2.FindContours(white, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var bars = contours.Select(Cv2.BoundingRect)
            .Where(r => r.Height <= height * .011 && r.Width <= height * .09).ToArray();
        double same = Math.Max(2, height * .003);
        foreach (var upper in bars.OrderBy(r => r.X))
        {
            var upperRow = bars.Where(r => Math.Abs(r.Y - upper.Y) <= same).ToArray();
            var lowerRow = bars.Where(r => r.Y - upper.Y >= height * .056 && r.Y - upper.Y <= height * .070).ToArray();
            if (lowerRow.Length == 0) continue;
            int left = upperRow.Min(r => r.Left), right = upperRow.Max(r => r.Right);
            if (Math.Abs(lowerRow.Min(r => r.Left) - left) > same || Math.Abs(lowerRow.Max(r => r.Right) - right) > same) continue;
            int width = right - left;
            if (width < height * .055 || width > height * .30) continue;
            var inside = new Rect(left, upper.Bottom, width, lowerRow[0].Top - upper.Bottom);
            return new ParryMark(offsetX + left, offsetX + right, IsGlowing(hsv, inside, height));
        }
        return null;
    }

    private static bool IsGlowing(Mat hsv, Rect inside, double height)
    {
        // Only the closed reticle lights up. The ball's pale trail can brighten a
        // part of an open one, so most of the area beside the diamond must match.
        if (inside.Width > height * .085) return false;
        int post = (int)Math.Ceiling(height * .009);
        var area = new Rect(inside.X + post, inside.Y + (int)(inside.Height * .12), inside.Width - post * 2, (int)(inside.Height * .30));
        if (area.Width < 4 || area.Height < 3) return false;
        using var upper = new Mat(hsv, area);
        using var lit = new Mat();
        using var visible = new Mat();
        Cv2.InRange(upper, new Scalar(98, 30, 190), new Scalar(114, 95, 255), lit);
        Cv2.InRange(upper, new Scalar(0, 0, 40), new Scalar(179, 255, 255), visible);
        return Cv2.CountNonZero(lit) >= Math.Max(4, Cv2.CountNonZero(visible) * .6);
    }
}
