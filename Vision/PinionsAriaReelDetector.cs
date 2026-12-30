using OpenCvSharp;

namespace FischMacroCS.Vision;

// Pinion's Aria draws a pale pastel rail with a taller capsule as the control bar.
// The capsule is cyan and violet with the fish inside, greyed out without it, and
// flashes red or white when a music note is missed or caught. Its thin outline is
// there in every state. The fish marker is a stem that fades from cyan to violet,
// with a bird on top. Music notes fall onto the rail and belong inside the bar.
internal static class PinionsAriaReelDetector
{
    /// <summary>Marker is null while something hides the stem.</summary>
    internal readonly record struct Observation(Rect Body, Rect? Marker);

    // Measured at 3440x1369, as shares of the viewport height.
    private const double Axis = .852, StemAbove = .0405, StemBelow = .0405, BarHalf = .028, CornerInset = .0082, RailContrast = 60, RailShareNeeded = .5;

    /// <param name="axisHint">Crop row of the rail's middle at the last marker, for frames that hide it.</param>
    internal static Observation? Find(Mat crop, int offsetY, double height, double? axisHint = null)
    {
        if (height < 200 || crop.Type() != MatType.CV_8UC3) return null;
        var marker = FindMarker(crop, offsetY, height);
        double axis = marker is { } m ? m.Y + m.Height / 2.0 : axisHint ?? height * Axis - offsetY;
        return FindBar(crop, axis, height, marker) is Rect body ? new(body, marker) : null;
    }

    // The stem is opaque and always has the same colors: its ends reach above and
    // below the bar, where nothing else has that cyan over that violet.
    private static Rect? FindMarker(Mat crop, int offsetY, double height)
    {
        int stem = (int)Math.Round(height * (StemAbove + StemBelow));
        int top = Math.Max(0, (int)(height * (Axis - StemAbove - .02)) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * (Axis - StemAbove + .035)) - offsetY);
        if (bottom - top < height * .02) return null;
        using var band = crop.RowRange(top, bottom);
        using var cyan = new Mat();
        Cv2.InRange(band, new Scalar(236, 215, 58), new Scalar(255, 253, 124), cyan);
        Cv2.FindContours(cyan, out Point[][] shapes, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        Rect? best = null;
        foreach (var shape in shapes)
        {
            var r = Cv2.BoundingRect(shape);
            if (r.Width < height * .005 || r.Width > height * .0135 || r.Height < height * .008 || r.Height > height * .022) continue;
            int footTop = top + r.Y + stem - (int)Math.Round(height * .012), footHeight = Math.Max(2, (int)Math.Round(height * .007));
            if (footTop + footHeight > crop.Height) continue;
            int inset = Math.Max(1, r.Width / 4);
            using var foot = new Mat(crop, new Rect(r.X + inset, footTop, Math.Max(1, r.Width - 2 * inset), footHeight));
            using var violet = new Mat();
            Cv2.InRange(foot, new Scalar(236, 128, 186), new Scalar(255, 172, 216), violet);
            if (Cv2.CountNonZero(violet) < violet.Total() * .7) continue;
            // Two stems would mean that at least one of them is something else.
            if (best.HasValue) return null;
            best = new Rect(r.X, top + r.Y, r.Width, stem);
        }
        return best;
    }

    // The capsule reaches above and below the rail and has the same color there as
    // in front of it, while the rail is much brighter than its dim glow. The outline
    // along the lower edge is brighter than the capsule in all of its colors.
    private static Rect? FindBar(Mat crop, double axis, double height, Rect? marker)
    {
        int Row(double share) => (int)Math.Round(axis + height * share);
        if (Row(-.0275) < 0 || Row(.0325) > crop.Height) return null;
        using var above = Average(-.0252, -.0212);
        using var middle = Average(-.013, .013);
        using var below = Average(.0218, .0238);
        using var edge = Reduce(.0238, .0298, ReduceTypes.Max);
        using var level = Same(above, middle, 130);
        using var levelBelow = Same(below, middle, 130);
        Cv2.BitwiseAnd(level, levelBelow, level);
        using var rise = new Mat();
        Cv2.Subtract(edge, below, rise);
        using var green = new Mat();
        Cv2.ExtractChannel(rise, green, 1);
        using var lined = new Mat();
        Cv2.InRange(green, new Scalar(12), new Scalar(255), lined);
        Cv2.BitwiseAnd(level, lined, level);

        // The stem and notes hide a part of the bar.
        using var cut = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(3, (int)(height * .006)) | 1, 1));
        Cv2.MorphologyEx(level, level, MorphTypes.Open, cut);
        using var copy = level.Clone();
        Cv2.FindContours(copy, out Point[][] pieces, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var runs = pieces.Select(Cv2.BoundingRect).OrderBy(r => r.X).ToArray();
        (int Left, int Right, int Seen)? best = null;
        for (int i = 0; i < runs.Length; i++)
        {
            int left = runs[i].Left, right = runs[i].Right, seen = runs[i].Width;
            while (i + 1 < runs.Length && runs[i + 1].Left - right <= height * .092) { right = runs[++i].Right; seen += runs[i].Width; }
            if (best is not { } b || seen > b.Seen) best = (left, right, seen);
        }
        if (best is not { } bar || bar.Seen < (bar.Right - bar.Left) * .55) return null;
        int inset = (int)Math.Round(height * CornerInset);
        int from = bar.Left - inset, to = bar.Right + inset;
        // The stem can hide an end of the bar.
        if (marker is Rect stem)
        {
            if (stem.Left < from && from - stem.Right <= inset) from = stem.X + stem.Width / 2;
            if (stem.Right > to && stem.Left - to <= inset) to = stem.X + stem.Width / 2;
        }
        from = Math.Max(0, from);
        to = Math.Min(crop.Width, to);
        if (to - from < height * .07 || to - from > height * 1.05) return null;
        if (marker is null && RailShare(above, middle, from, to, crop.Width / 2.0, height) < RailShareNeeded) return null;
        return new Rect(from, Row(-BarHalf), to - from, Row(BarHalf) - Row(-BarHalf));

        Mat Average(double start, double end) => Reduce(start, end, ReduceTypes.Avg);

        Mat Reduce(double start, double end, ReduceTypes how)
        {
            // Rounded towards the rail: in small windows the outline is a single row.
            int first = (int)Math.Floor(axis + height * start);
            if (start < 0) first = Row(start);
            using var rows = crop.RowRange(first, Math.Max(first + 1, start > 0 && how == ReduceTypes.Avg ? (int)Math.Floor(axis + height * end) : Row(end)));
            var result = new Mat();
            Cv2.Reduce(rows, result, ReduceDimension.Row, how, -1);
            return result;
        }
    }

    // Share of the rail beside the bar that stands out from what is above it. The name
    // of a caught fish has the bar's colors at the same place, but no rail beside it.
    internal static double RailShare(Mat above, Mat middle, int from, int to, double center, double height)
    {
        using var same = Same(above, middle, RailContrast);
        int margin = (int)(height * .02), start = Math.Max(0, (int)(center - height * .49)), end = Math.Min(same.Width, (int)(center + height * .49));
        int seen = 0, all = 0;
        foreach (var (a, b) in new[] { (start, from - margin), (to + margin, end) })
        {
            if (b - a < 2) continue;
            using var part = same.ColRange(a, b);
            all += b - a;
            seen += b - a - Cv2.CountNonZero(part);
        }
        return all < height * .05 ? 1 : seen / (double)all;
    }

    private static Mat Same(Mat first, Mat second, double limit)
    {
        using var difference = new Mat();
        Cv2.Absdiff(first, second, difference);
        using var sum = new Mat();
        using var weights = new Mat(1, 3, MatType.CV_32F, Scalar.All(1));
        Cv2.Transform(difference, sum, weights);
        var same = new Mat();
        Cv2.InRange(sum, new Scalar(0), new Scalar(limit), same);
        return same;
    }

    /// <summary>
    /// Length of the meter fill in viewport heights. The fill can be white, burning,
    /// red or pink, but the empty part is always the same flat blue violet.
    /// </summary>
    internal static double? MeasureFill(Mat crop, int offsetY, double height)
    {
        double axis = height * Axis - offsetY;
        int top = (int)Math.Round(axis + height * .0745), bottom = (int)Math.Round(axis + height * .0795);
        int left = (int)Math.Round(crop.Width / 2.0 - height * .274), right = (int)Math.Round(crop.Width / 2.0 + height * .2725);
        if (height < 200 || top < 0 || bottom <= top || bottom > crop.Height || left < 0 || right > crop.Width || crop.Type() != MatType.CV_8UC3) return null;
        using var strip = new Mat(crop, new Rect(left, top, right - left, bottom - top));
        using var line = new Mat();
        Cv2.Reduce(strip, line, ReduceDimension.Row, ReduceTypes.Avg, -1);
        using var empty = new Mat();
        Cv2.InRange(line, new Scalar(212, 100, 122), new Scalar(243, 176, 176), empty);
        Cv2.FindContours(empty, out Point[][] pieces, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        // The empty part reaches the right end, unless the meter is nearly full.
        var last = pieces.Select(Cv2.BoundingRect).OrderByDescending(r => r.Right).FirstOrDefault();
        if (last.Width < height * .012 || last.Right < line.Width - height * .016) return null;
        return last.Left / height;
    }

    /// <summary>Window area in which the falling notes can be seen, from the top of the window to just above the bar.</summary>
    internal static Rect NoteRegion(ReelLayout layout)
    {
        double height = layout.ReelHeight;
        int axis = layout.ToWindowY((int)Math.Round(height * Axis)), half = (int)Math.Round(height * .512);
        int bottom = axis - (int)Math.Round(height * .03);
        return new Rect(layout.Width / 2 - half, 0, half * 2, bottom) & new Rect(0, 0, layout.Width, layout.Height);
    }

    /// <summary>Window row of the middle of the rail.</summary>
    internal static double RailY(ReelLayout layout) => layout.ToWindowY((int)Math.Round(layout.ReelHeight * Axis));

    /// <summary>
    /// Shapes with the size and the color of a note, as boxes in the region. Scenery
    /// can look the same, so only one that falls is a note. A note that is still coming
    /// into view at the top gets its full height, so its box starts above the region.
    /// </summary>
    internal static List<Rect> FindNotes(Mat region, double height)
    {
        var found = new List<Rect>();
        if (region.Empty() || height < 200) return found;
        using var converted = new Mat();
        if (region.Type() == MatType.CV_8UC4) Cv2.CvtColor(region, converted, ColorConversionCodes.BGRA2BGR);
        var picture = region.Type() == MatType.CV_8UC4 ? converted : region;
        using var hsv = new Mat();
        using var pale = new Mat();
        Cv2.CvtColor(picture, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(100, 42, 205), new Scalar(131, 92, 255), pale);
        Cv2.FindContours(pale, out Point[][] shapes, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        Rect? entering = null;
        foreach (var shape in shapes)
        {
            var r = Cv2.BoundingRect(shape);
            if (r.Y == 0)
            {
                // The round heads come first, one or two of them.
                if (r.Height < height * .018 || r.Height > height * .085 || r.Width < height * .022 || r.Width > height * .1 ||
                    Cv2.ContourArea(shape) < r.Width * (double)r.Height * .2) continue;
                var whole = new Rect(r.X, r.Bottom - (int)Math.Round(height * .08), r.Width, (int)Math.Round(height * .08));
                if (entering is Rect other && (other | whole).Width <= height * .1) entering = other | whole;
                else { if (entering is Rect done) found.Add(done); entering = whole; }
                continue;
            }
            if (r.Height < height * .066 || r.Height > height * .1 || r.Width < height * .03 || r.Width > height * .1) continue;
            double solid = Cv2.ContourArea(shape) / (r.Width * (double)r.Height);
            if (solid is >= .18 and <= .66) found.Add(r);
        }
        if (entering is Rect last) found.Add(last);
        return found;
    }
}
