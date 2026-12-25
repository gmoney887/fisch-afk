using System.IO;
using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Vision;

// The Noiseform draws a see-through control bar, so its colour changes with the
// scenery and with the fish. What stays the same is drawn opaque: the black
// arrows near both ends of the bar, its black right edge, and the dark green
// fish marker in a bright green outline. The bar shrinks to .72x after every
// wrong zone, and the arrows shrink with it.
internal static class NoiseformReelDetector
{
    internal readonly record struct Zone(NoiseformShape Shape, double Left, double Right);
    internal readonly record struct Observation(Rect? Body, bool BothArrows, Rect? Marker, IReadOnlyList<Zone> Zones);

    // Shares of the reel's viewport height, measured at 1920x1009.
    private const double RailCenter = .8535, RailHalf = .5124, BarHalfHeight = .0255;
    // Distance from an end of the bar to the tip of its arrow, as a share of the bar.
    private const double ArrowInset = .0695;
    private const double ZoneHalf = .0605;

    // The same glyph as the Random Rod's.
    private static readonly Lazy<Mat> RightArrow = new(() =>
    {
        using var stream = typeof(NoiseformReelDetector).Assembly
            .GetManifestResourceStream("FischMacroCS.Assets.ReelShapes.random_arrow.png")!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return Cv2.ImDecode(bytes.ToArray(), ImreadModes.Grayscale);
    });
    private static readonly Lazy<Mat> LeftArrow = new(() =>
    {
        var left = new Mat();
        Cv2.Flip(RightArrow.Value, left, FlipMode.Y);
        return left;
    });

    /// <param name="knownWidth">Width of the bar on earlier frames of this reel, or 0.</param>
    internal static Observation? Find(Mat crop, int offsetY, double height, int knownWidth)
    {
        double center = height * RailCenter - offsetY, middle = crop.Width / 2.0;
        int top = (int)(center - height * .046), bottom = (int)(center + height * .042);
        int left = Math.Max(0, (int)(middle - height * RailHalf)), right = Math.Min(crop.Width, (int)(middle + height * RailHalf) + 1);
        if (height < 200 || top < 0 || bottom > crop.Height || right <= left || crop.Type() != MatType.CV_8UC3) return null;
        using var rail = new Mat(crop, new Rect(left, top, right - left, bottom - top));
        using var hsv = new Mat();
        Cv2.CvtColor(rail, hsv, ColorConversionCodes.BGR2HSV);
        double axis = center - top;
        var body = FindBody(hsv, ref axis, height, knownWidth, out bool both);
        var marker = FindMarker(hsv, axis, height);
        if (body is null && marker is null) return null;
        var shift = new Point(left, top);
        return new(body is { } b ? b + shift : null, both, marker is { } m ? m + shift : null, FindZones(hsv, axis, height, left));
    }

    // The arrows sit on the middle of the rail, so they also give its exact height.
    private static Rect? FindBody(Mat hsv, ref double axis, double height, int knownWidth, out bool both)
    {
        both = false;
        int half = (int)Math.Round(height * BarHalfHeight);
        int top = Math.Max(0, (int)Math.Round(axis) - half), bottom = Math.Min(hsv.Height, (int)Math.Round(axis) + half);
        using var band = hsv.RowRange(top, bottom);
        using var black = new Mat();
        // The darker stripes of a zone behind an arrow stay just above this.
        Cv2.InRange(band, Scalar.All(0), new Scalar(179, 255, 12), black);

        double expected = axis;
        double? leftTip = null, rightTip = null;
        using (var joined = new Mat())
        {
            // A passing slash cuts a thin line through an arrow.
            using var bridge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
            Cv2.MorphologyEx(black, joined, MorphTypes.Close, bridge);
            foreach (var picture in new[] { black, joined })
            {
                Cv2.FindContours(picture, out Point[][] shapes, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
                double bestLeft = .62, bestRight = .62;
                foreach (var shape in shapes)
                {
                    var r = Cv2.BoundingRect(shape);
                    if (r.Height < height * .011 || r.Height > height * .044 || r.Width < r.Height * .72 || r.Width > r.Height * 1.25 ||
                        Math.Abs(r.Y + r.Height / 2.0 + top - expected) > height * .009) continue;
                    using var glyph = new Mat(picture, r);
                    double toLeft = Overlap(glyph, LeftArrow.Value), toRight = Overlap(glyph, RightArrow.Value);
                    if (toLeft > toRight && toLeft > bestLeft) { bestLeft = toLeft; leftTip = r.Left; axis = top + r.Y + r.Height / 2.0; }
                    if (toRight > toLeft && toRight > bestRight) { bestRight = toRight; rightTip = r.Right; axis = top + r.Y + r.Height / 2.0; }
                }
                if (leftTip.HasValue && rightTip.HasValue) break;
            }
        }

        double minimum = height * .075, maximum = height * .9;
        double? start = null;
        double width = 0;
        if (leftTip is { } l && rightTip is { } r2 && (r2 - l) / (1 - 2 * ArrowInset) is var span && span >= minimum && span <= maximum)
        {
            both = true;
            width = span;
            start = l - width * ArrowInset;
        }
        else if (knownWidth > 0)
        {
            // The fish marker hides one arrow while it passes over it.
            var edges = FindEdges(black, height);
            if (leftTip is { } only)
            {
                width = edges.Select(e => (e - only) / (1 - ArrowInset)).Where(w => Math.Abs(w - knownWidth) <= knownWidth * .04)
                    .OrderBy(w => Math.Abs(w - knownWidth)).FirstOrDefault(knownWidth);
                start = only - width * ArrowInset;
            }
            else if (rightTip is { } end)
            {
                width = knownWidth;
                start = end + width * ArrowInset - width;
            }
        }
        if (start is not { } x) return null;
        return new Rect((int)Math.Round(x), top, (int)Math.Round(width), bottom - top);
    }

    private static double Overlap(Mat glyph, Mat arrow)
    {
        using var sized = new Mat();
        Cv2.Resize(arrow, sized, glyph.Size(), 0, 0, InterpolationFlags.Area);
        Cv2.Threshold(sized, sized, 127, 255, ThresholdTypes.Binary);
        using var common = new Mat();
        using var either = new Mat();
        Cv2.BitwiseAnd(glyph, sized, common);
        Cv2.BitwiseOr(glyph, sized, either);
        return Cv2.CountNonZero(common) / (double)Math.Max(1, Cv2.CountNonZero(either));
    }

    // The right side of the bar's outline is a black line over its full height.
    private static List<double> FindEdges(Mat black, double height)
    {
        using var columns = new Mat();
        Cv2.Reduce(black, columns, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_8U);
        using var full = new Mat();
        Cv2.Threshold(columns, full, 225, 255, ThresholdTypes.Binary);
        return Runs(full).Where(run => run.Width <= Math.Max(3, height * .006)).Select(run => (double)run.Right).ToList();
    }

    // The marker reaches beyond the rail on both sides, where no zone, arrow or
    // bar can cover it. Slashes that cross it are flat blue or nearly black.
    private static Rect? FindMarker(Mat hsv, double axis, double height)
    {
        using var ink = new Mat();
        using var slash = new Mat();
        Cv2.InRange(hsv, Scalar.All(0), new Scalar(179, 255, 78), ink);
        Cv2.InRange(hsv, new Scalar(98, 105, 150), new Scalar(110, 190, 255), slash);
        Cv2.BitwiseOr(ink, slash, ink);
        using var outline = new Mat();
        Cv2.InRange(hsv, new Scalar(35, 90, 135), new Scalar(92, 255, 255), outline);

        using var above = Rows(ink, axis - height * .0405, axis - height * .029);
        using var below = Rows(ink, axis + height * .029, axis + height * .036);
        using var glow = Rows(outline, axis - height * .038, axis - height * .029);
        using var a = new Mat();
        using var b = new Mat();
        using var g = new Mat();
        Cv2.Reduce(above, a, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_8U);
        Cv2.Reduce(below, b, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_8U);
        Cv2.Reduce(glow, g, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_8U);
        Cv2.Threshold(a, a, 175, 255, ThresholdTypes.Binary);
        Cv2.Threshold(b, b, 165, 255, ThresholdTypes.Binary);
        using var both = new Mat();
        Cv2.BitwiseAnd(a, b, both);
        using var soft = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(2, 1));
        Cv2.MorphologyEx(both, both, MorphTypes.Close, soft);

        int reach = Math.Max(3, (int)Math.Round(height * .004));
        Rect? best = null;
        double bestGlow = 0;
        foreach (var run in Runs(both))
        {
            if (run.Width < height * .0045 || run.Width > height * .0165) continue;
            // Two bright green lines enclose it.
            double sides = Math.Min(Brightest(g, run.Left - reach, run.Left), Brightest(g, run.Right, run.Right + reach));
            if (sides < 140 || sides <= bestGlow) continue;
            bestGlow = sides;
            int half = (int)Math.Round(height * .0405);
            best = new Rect(run.Left, (int)Math.Round(axis) - half, run.Width, half * 2);
        }
        return best;
    }

    // Each zone has a white shape in its middle.
    private static List<Zone> FindZones(Mat hsv, double axis, double height, int offsetX)
    {
        var zones = new List<Zone>();
        using var strip = Rows(hsv, axis - height * .02, axis + height * .02);
        using var white = new Mat();
        Cv2.InRange(strip, new Scalar(0, 0, 215), new Scalar(179, 30, 255), white);
        Cv2.FindContours(white, out Point[][] shapes, out _, RetrievalModes.External, ContourApproximationModes.ApproxNone);
        foreach (var shape in shapes)
        {
            var r = Cv2.BoundingRect(shape);
            if (r.Width < height * .015 || r.Width > height * .032 || r.Height < height * .015 || r.Height > height * .032) continue;
            if (Classify(shape, r) is not { } kind) continue;
            double x = offsetX + r.X + r.Width / 2.0;
            zones.Add(new(kind, x - height * ZoneHalf, x + height * ZoneHalf));
        }
        zones.Sort((p, q) => p.Left.CompareTo(q.Left));
        return zones;
    }

    /// <summary>
    /// The big shape that flashes over the middle of the window before the zones
    /// appear. It names the zone that will be the right one.
    /// </summary>
    internal static NoiseformShape? FindWarning(Mat region, int windowHeight)
    {
        if (region.Empty() || region.Type() != MatType.CV_8UC3) return null;
        using var hsv = new Mat();
        using var white = new Mat();
        Cv2.CvtColor(region, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(0, 0, 200), new Scalar(179, 34, 255), white);
        // Cut it loose from bright scenery and effects that touch it.
        int size = Math.Max(3, windowHeight / 150) | 1;
        using var cut = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(size, size));
        Cv2.MorphologyEx(white, white, MorphTypes.Open, cut);
        Cv2.FindContours(white, out Point[][] shapes, out _, RetrievalModes.External, ContourApproximationModes.ApproxNone);
        NoiseformShape? found = null;
        double largest = 0;
        foreach (var shape in shapes)
        {
            var r = Cv2.BoundingRect(shape);
            if (r.Width < region.Height * .35 || r.Height < region.Height * .35 || r.Width > r.Height * 1.3 || r.Height > r.Width * 1.3 ||
                Math.Abs(r.X + r.Width / 2.0 - region.Width / 2.0) > region.Width * .05 ||
                Math.Abs(r.Y + r.Height / 2.0 - region.Height / 2.0) > region.Height * .09 ||
                r.Width * (double)r.Height <= largest) continue;
            // The "!" in the middle is not white.
            using var mark = new Mat(white, new Rect(r.X + r.Width * 48 / 100, r.Y + r.Height * 36 / 100, Math.Max(1, r.Width / 25), Math.Max(1, r.Height / 7)));
            if (Cv2.CountNonZero(mark) > mark.Total() * .3 || Classify(shape, r) is not { } kind) continue;
            largest = r.Width * (double)r.Height;
            found = kind;
        }
        return found;
    }

    /// <summary>Where the warning flashes: the middle of the window below Roblox's 58 px top bar.</summary>
    internal static Rect WarningRegion(Size window)
    {
        int half = Math.Min((int)(window.Height * .16), window.Width / 2);
        return new Rect(window.Width / 2 - half, (window.Height + 58) / 2 - half, half * 2, half * 2) & new Rect(0, 0, window.Width, window.Height);
    }

    // A rounded square fills its box, a disc .785 of it, a triangle about half.
    private static NoiseformShape? Classify(Point[] shape, Rect box)
    {
        // The hull ignores the "!" and stripes that bite into the edge. Contours
        // run through pixel centres, so half a pixel is added all around.
        var hull = Cv2.ConvexHull(shape);
        double fill = (Cv2.ContourArea(hull) + Cv2.ArcLength(hull, true) / 2 + 1) / (box.Width * (double)box.Height);
        double middle = Cv2.Moments(hull) is { M00: > 0 } m ? (m.M01 / m.M00 + .5 - box.Y) / box.Height : .5;
        if (fill > .87) return NoiseformShape.Square;
        if (middle > .55) return fill is > .45 and < .8 ? NoiseformShape.Triangle : null;
        return fill > .62 && middle > .44 ? NoiseformShape.Circle : null;
    }

    /// <summary>
    /// Length of the pale green progress fill in viewport heights, 0 when it is
    /// empty, or null when the meter is not on screen.
    /// </summary>
    internal static double? MeasureFill(Mat crop, int offsetY, double height)
    {
        double center = height * .9287 - offsetY;
        int top = (int)Math.Round(center - height * .003), bottom = (int)Math.Round(center + height * .001);
        int left = (int)Math.Round(crop.Width / 2.0 - height * .274) + 1, right = (int)Math.Round(crop.Width / 2.0 + height * .273);
        if (height < 200 || top < 0 || bottom <= top || bottom > crop.Height || left < 0 || right > crop.Width || crop.Type() != MatType.CV_8UC3) return null;
        using var strip = new Mat(crop, new Rect(left, top, right - left, bottom - top));
        using var hsv = new Mat();
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        using var fill = new Mat();
        using var empty = new Mat();
        Cv2.InRange(hsv, new Scalar(30, 25, 170), new Scalar(80, 130, 255), fill);
        Cv2.InRange(hsv, new Scalar(0, 0, 40), new Scalar(179, 60, 95), empty);
        using var filled = new Mat();
        using var bare = new Mat();
        Cv2.Reduce(fill, filled, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_8U);
        Cv2.Reduce(empty, bare, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_8U);
        Cv2.Threshold(filled, filled, 127, 255, ThresholdTypes.Binary);
        Cv2.Threshold(bare, bare, 127, 255, ThresholdTypes.Binary);
        // The decoration behind it tints part of the empty meter.
        if (Cv2.CountNonZero(filled) + Cv2.CountNonZero(bare) < strip.Width * .6) return null;
        // Slashes run along the fill in other colours.
        int end = 0;
        foreach (var run in Runs(filled))
        {
            if (run.Left - end > height * .035) break;
            end = run.Right;
        }
        return end / height;
    }

    private static Mat Rows(Mat source, double from, double to)
    {
        int top = Math.Clamp((int)Math.Round(from), 0, source.Height - 1);
        return source.RowRange(top, Math.Clamp((int)Math.Round(to), top + 1, source.Height));
    }

    private static double Brightest(Mat row, int from, int to)
    {
        from = Math.Clamp(from, 0, row.Width); to = Math.Clamp(to, from, row.Width);
        if (to == from) return 0;
        using var part = row.ColRange(from, to);
        Cv2.MinMaxLoc(part, out _, out double value);
        return value;
    }

    /// <summary>Unbroken stretches of a one-row mask, from left to right.</summary>
    private static IEnumerable<Rect> Runs(Mat row)
    {
        using var copy = row.Clone();
        Cv2.FindContours(copy, out Point[][] runs, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        return runs.Select(Cv2.BoundingRect).OrderBy(r => r.X).ToArray();
    }
}
