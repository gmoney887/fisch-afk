using OpenCvSharp;

namespace FischMacroCS.Vision;

// Nate's Blade with the Never After skin. The skin replaces everything the
// ordinary Nate's reader looks for: the bar is a dark plum gradient inside a
// thin black outline, the fish is a white fish shape instead of a gold glyph,
// and the meter fills with plum over opaque black instead of white. A large
// drawing of a sword, webs and wings sits behind them.
// The bar grows during the reel, and a missed slash tints it red.
internal static class NeverAfterReelDetector
{
    internal readonly record struct Observation(Rect Body, Rect? Marker);

    /// <summary>Width of the plum meter fill in viewport heights, or null without this skin's meter.</summary>
    internal static double? MeasureFill(Mat crop, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .905) - offsetY), bottom = Math.Min(crop.Height, (int)(height * .945) - offsetY);
        int left = (int)Math.Round(crop.Width / 2.0 - height * .272), right = (int)Math.Round(crop.Width / 2.0 + height * .272);
        if (height < 200 || bottom - top < height * .012 || left < 0 || right > crop.Width) return null;
        using var strip = new Mat(crop, new Rect(left, top, right - left, bottom - top));
        using var hsv = new Mat();
        using var black = new Mat();
        using var plum = new Mat();
        using var either = new Mat();
        using var rows = new Mat();
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(0, 0, 0), new Scalar(179, 255, 14), black);
        Cv2.InRange(hsv, new Scalar(134, 85, 60), new Scalar(146, 130, 95), plum);
        Cv2.BitwiseOr(black, plum, either);
        Cv2.Reduce(either, rows, ReduceDimension.Column, ReduceTypes.Avg, MatType.CV_32F);
        // Slashes and highlights cross the meter, so a row need not be complete.
        int first = -1, last = -1;
        for (int y = 0; y < rows.Rows; y++)
        {
            if (rows.At<float>(y, 0) < 255 * .75f) { if (first >= 0) break; continue; }
            if (first < 0) first = y;
            last = y;
        }
        int thickness = last - first + 1;
        if (first < 0 || thickness < height * .007 || thickness > height * .018) return null;

        var inner = new Rect(0, first, strip.Width, thickness);
        using var fill = new Mat(plum, inner);
        using var empty = new Mat(black, inner);
        using var fillColumns = new Mat();
        using var emptyColumns = new Mat();
        Cv2.Reduce(fill, fillColumns, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_8U);
        Cv2.Reduce(empty, emptyColumns, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_8U);
        // The fill always starts at the left end. Dark water has no such start.
        int origin = Math.Max(4, (int)Math.Round(height * .008));
        using var start = fillColumns.ColRange(0, origin);
        using var startMask = new Mat();
        Cv2.InRange(start, new Scalar(180), new Scalar(255), startMask);
        if (Cv2.CountNonZero(startMask) < origin / 2) return null;
        // Highlights run over the fill, so its end is where the black begins.
        using var emptyMask = new Mat();
        Cv2.InRange(emptyColumns, new Scalar(180), new Scalar(255), emptyMask);
        var runs = Runs(emptyMask).Where(r => r.Right - r.Left >= Math.Max(3, height * .005)).ToArray();
        return (runs.Length > 0 ? runs[0].Left : strip.Width) / height;
    }

    internal static Observation? Find(Mat crop, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .815) - offsetY), bottom = Math.Min(crop.Height, (int)(height * .895) - offsetY);
        if (height < 200 || bottom - top < height * .06) return null;
        using var band = crop.RowRange(top, bottom);
        using var hsv = new Mat();
        using var black = new Mat();
        using var tinted = new Mat();
        using var lines = new Mat();
        Cv2.CvtColor(band, hsv, ColorConversionCodes.BGR2HSV);
        // The outline is pure black, or a pure dark red while the bar is tinted.
        // It is about one pixel thin in small windows, blended with the plum beside it.
        Cv2.InRange(hsv, new Scalar(0, 0, 0), new Scalar(179, 255, height < 650 ? 34 : 24), black);
        using var wrapped = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 170, 0), new Scalar(5, 255, 80), tinted);
        Cv2.InRange(hsv, new Scalar(170, 170, 0), new Scalar(179, 255, 80), wrapped);
        Cv2.BitwiseOr(tinted, wrapped, tinted);
        Cv2.BitwiseOr(black, tinted, black);
        using var stroke = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(3, (int)(height * .03)), 1));
        Cv2.MorphologyEx(black, lines, MorphTypes.Open, stroke);

        // Top and bottom outline: two black lines one bar thickness apart, not
        // joined by black. The drawing has no such pair.
        using var open = new Mat();
        using var pair = new Mat();
        Cv2.BitwiseNot(black, open);
        int bestCount = (int)(height * .07), upper = -1, lower = -1;
        for (int gap = (int)Math.Round(height * .041); gap <= (int)Math.Round(height * .047); gap++)
            for (int y = 0; y + gap < lines.Rows; y++)
            {
                using var a = lines.Row(y);
                using var b = lines.Row(y + gap);
                using var middle = open.Row(y + gap / 2);
                Cv2.BitwiseAnd(a, b, pair);
                Cv2.BitwiseAnd(pair, middle, pair);
                int count = Cv2.CountNonZero(pair);
                if (count <= bestCount) continue;
                (bestCount, upper, lower) = (count, y, y + gap);
            }
        if (upper < 0) return null;

        // Between the lines every column of the bar is one flat dark color. A thin
        // slash can cross a column, so three fifths of it decide. Sorting puts the
        // slash at the bright or the dark end, or splits it over both.
        int inset = Math.Max(2, (int)Math.Round(height * .006));
        using var interior = hsv.RowRange(upper + inset, lower - inset + 1);
        using var value = new Mat();
        using var sorted = new Mat();
        using var flat = new Mat(1, crop.Width, MatType.CV_8UC1, Scalar.Black);
        Cv2.ExtractChannel(interior, value, 2);
        Cv2.Sort(value, sorted, SortFlags.EveryColumn | SortFlags.Ascending);
        int last = sorted.Rows - 1, share = (int)Math.Ceiling(last * .6);
        foreach (int from in new[] { 0, (last - share) / 2, last - share })
        {
            using var low = sorted.Row(from);
            using var high = sorted.Row(from + share);
            using var spread = new Mat();
            using var even = new Mat();
            using var dark = new Mat();
            Cv2.Subtract(high, low, spread);
            Cv2.InRange(spread, new Scalar(0), new Scalar(6), even);
            Cv2.InRange(high, new Scalar(22), new Scalar(125), dark);
            Cv2.BitwiseAnd(even, dark, even);
            Cv2.BitwiseOr(flat, even, flat);
        }
        // A slash can cut one of the two lines, but not both in the same column.
        using var upperLine = black.Row(upper);
        using var lowerLine = black.Row(lower);
        Cv2.BitwiseOr(upperLine, lowerLine, pair);
        Cv2.BitwiseAnd(flat, pair, flat);

        // The stroke at each end is a black column. Nothing past it is the bar.
        using var strokes = new Mat();
        using var ends = new Mat();
        using var blackInside = new Mat();
        // Stricter than the outline above: the flat part is nearly black at its ends.
        Cv2.InRange(interior, new Scalar(0, 0, 0), new Scalar(179, 255, 24), blackInside);
        using var tintedInside = tinted.RowRange(upper + inset, lower - inset + 1);
        Cv2.BitwiseOr(blackInside, tintedInside, blackInside);
        Cv2.Reduce(blackInside, strokes, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_8U);
        Cv2.InRange(strokes, new Scalar(255 * .6), new Scalar(255), ends);
        flat.SetTo(Scalar.Black, ends);

        // The fish and slashes hide some columns. The outline carries the bar
        // across a long shallow slash; the fish hides both lines for its width.
        (int Left, int Right)? body = null;
        int solid = 0;
        var pieces = Runs(flat).Where(r => r.Right - r.Left >= 3).ToArray();
        for (int i = 0; i < pieces.Length; i++)
        {
            var (l, r) = pieces[i];
            int visible = r - l;
            while (i + 1 < pieces.Length && Joined(r, pieces[i + 1].Left))
            {
                visible += pieces[i + 1].Right - pieces[i + 1].Left;
                r = pieces[++i].Right;
            }
            if (visible > solid) { solid = visible; body = (l, r); }
        }
        if (body is not { } found || found.Right - found.Left < height * .07 || found.Right - found.Left > height * 1.05
            || solid < (found.Right - found.Left) * .45) return null;
        // The end strokes are solid black columns just outside the flat part.
        int edge = (int)Math.Round(height * .003);
        int left = Math.Max(0, found.Left - edge), right = Math.Min(crop.Width, found.Right + edge);
        var bar = new Rect(left, top + upper, right - left, lower - upper + 1);
        return new(bar, FindFish(crop, bar.Y + bar.Height / 2.0, height));

        bool Joined(int from, int to)
        {
            using var stop = ends.ColRange(from, to);
            if (Cv2.CountNonZero(stop) > 0) return false;
            if (to - from <= height * .065) return true;
            using var between = pair.ColRange(from, to);
            return Cv2.CountNonZero(between) >= (to - from) * .8;
        }
    }

    // The fish drawing in viewport heights, relative to its own center.
    private static readonly (double X, double Y)[] FishOutline =
    [
        (-.0020, -.0417), (-.0072, -.0368), (-.0121, -.0254), (-.0151, -.0123), (-.0147, -.0008), (-.0108, .0106),
        (-.0033, .0214), (-.0108, .0270), (-.0131, .0401), (0, .0361), (.0131, .0417), (.0131, .0286),
        (.0039, .0214), (.0105, .0106), (.0144, -.0008), (.0154, -.0139), (.0121, -.0254), (.0056, -.0368)
    ];

    private static Rect? FindFish(Mat crop, double barCenter, double height)
    {
        // White also shows in the sword, the webs and snow behind them, so the
        // whole shape is compared: white inside, and not white right around it.
        int half = (int)Math.Ceiling(height * .026), tall = (int)Math.Ceiling(height * .05);
        var size = new Size(half * 2 + 1, tall * 2 + 1);
        var points = FishOutline.Select(p => new Point((int)Math.Round(half + p.X * height), (int)Math.Round(tall + p.Y * height))).ToArray();
        using var shape = new Mat(size, MatType.CV_8UC1, Scalar.Black);
        Cv2.FillPoly(shape, [points], Scalar.White);
        using var inside = new Mat();
        using var around = new Mat();
        using var near = new Mat();
        int rim = Math.Max(1, (int)Math.Round(height * .002)), ring = Math.Max(3, (int)Math.Round(height * .009));
        using var small = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(rim * 2 + 1, rim * 2 + 1));
        using var large = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(ring * 2 + 1, ring * 2 + 1));
        Cv2.Erode(shape, inside, small);
        Cv2.Dilate(shape, near, small);
        Cv2.Dilate(shape, around, large);
        Cv2.Subtract(around, near, around);
        using var kernel = new Mat(size, MatType.CV_32FC1, Scalar.Black);
        kernel.SetTo(new Scalar(1.0 / Cv2.CountNonZero(inside)), inside);
        kernel.SetTo(new Scalar(-1.0 / Cv2.CountNonZero(around)), around);

        int drift = Math.Max(2, (int)Math.Round(height * .006));
        int top = (int)Math.Round(barCenter - height * .0095) - tall - drift;
        var area = new Rect(0, top, crop.Width, size.Height + drift * 2);
        if (area.Top < 0 || area.Bottom > crop.Height || crop.Width <= size.Width) return null;
        using var strip = new Mat(crop, area);
        using var hsv = new Mat();
        using var white = new Mat();
        using var scene = new Mat();
        using var match = new Mat();
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        // The red tint turns the fish pale pink.
        Cv2.InRange(hsv, new Scalar(0, 0, 215), new Scalar(179, 60, 255), white);
        white.ConvertTo(scene, MatType.CV_32FC1, 1 / 255.0);
        Cv2.MatchTemplate(scene, kernel, match, TemplateMatchModes.CCorr);
        Cv2.MinMaxLoc(match, out _, out double score, out _, out Point at);
        // A slash hides up to about a third of the fish.
        if (score < .42) return null;
        int fishHalf = (int)Math.Round(height * .0155), fishTall = (int)Math.Round(height * .042);
        return new Rect(at.X + half - fishHalf, area.Top + at.Y + tall - fishTall, fishHalf * 2, fishTall * 2);
    }

    // Runs of set columns in a one-row mask, from left to right.
    private static (int Left, int Right)[] Runs(Mat row)
    {
        Cv2.FindContours(row, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        return contours.Select(Cv2.BoundingRect).Select(r => (r.Left, r.Right)).OrderBy(r => r.Left).ToArray();
    }
}
