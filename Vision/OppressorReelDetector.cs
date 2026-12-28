using OpenCvSharp;

namespace FischMacroCS.Vision;

// The Oppressor draws its reel as a guitar neck. The control bar is a steel-blue
// gradient, the fish marker is a pale steel blade that sticks out above and below
// the neck, and the neck's fixed frets look like ordinary fish needles. Bar, blade
// and frets share one hue; the bar alone is slightly more saturated, and only the
// blade continues outside the neck.
internal static class OppressorReelDetector
{
    /// <param name="Altered">Chains or the red "!" warning lie over the bar, and it was read through them.</param>
    internal readonly record struct Observation(Rect Body, Rect? Blade, bool Altered = false);

    /// <param name="fullWidth">The last bar width read with both ends visible, or 0.</param>
    internal static Observation? Find(Mat crop, int offsetY, double height, bool tracking = false, int fullWidth = 0)
        => Find(crop, offsetY, height, tracking, fullWidth, null, out _, out _);

    /// <param name="spot">The landing spot in this frame, in crop pixels. It hides the end of the bar it lies on.</param>
    internal static Observation? Find(Mat crop, int offsetY, double height, bool tracking, int fullWidth, (int Left, int Right)? spot, out bool wholeBar, out bool neck)
    {
        neck = false;
        var settled = Read(crop, offsetY, height, tracking, false, fullWidth, spot, out wholeBar);
        if (settled.HasValue || !tracking) return settled;
        using var level = Straighten(crop, offsetY, height, out _, out _, out _);
        if (level is null) return null;
        neck = true;
        return Read(level, offsetY, height, true, true, fullWidth, null, out wholeBar);
    }

    private static Observation? Read(Mat crop, int offsetY, double height, bool tracking, bool flashing, int fullWidth, (int Left, int Right)? spot, out bool wholeBar)
    {
        wholeBar = false;
        int top = Math.Max(0, (int)(height * .76) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * .94) - offsetY);
        if (height < 200 || bottom - top < height * .06) return null;
        using var band = crop.RowRange(top, bottom);
        using var hsv = new Mat();
        Cv2.CvtColor(band, hsv, ColorConversionCodes.BGR2HSV);
        if (tracking && !flashing && ShowsFrame(crop, offsetY, height) && FindChainedBody(hsv, offsetY + top, height) is Rect chained)
        {
            Rect? marker = FindBlade(hsv, chained, height);
            return new(chained with { Y = chained.Y + top }, marker is Rect m ? m with { Y = m.Y + top } : null, true);
        }
        if ((FindBody(hsv, height, flashing ? (int)(height * SettledLine) - offsetY - top : null, out bool warned) ?? (tracking ? FindDimmedBody(hsv, offsetY + top, height) : null)) is not Rect body) return null;
        body = RestoreHiddenEnd(hsv, body, height, fullWidth, spot, out wholeBar);
        Rect? blade = FindBlade(hsv, body, height);
        return new(body with { Y = body.Y + top }, blade is Rect b ? b with { Y = b.Y + top } : null, warned);
    }

    /// <summary>
    /// The ball's impact shakes and tilts the whole neck. Finds the pale frame line
    /// along the top of the black fretboard and returns the crop turned back so the
    /// line lies where the settled neck has it.
    /// </summary>
    internal static Mat? Straighten(Mat crop, int offsetY, double height, out double slope, out double line, out double score)
    {
        slope = line = score = 0;
        int top = Math.Max(0, (int)(height * .775) - offsetY), bottom = Math.Min(crop.Height, (int)(height * .92) - offsetY);
        if (height < 200 || bottom - top < height * .08) return null;
        using var band = crop.RowRange(top, bottom);
        using var hsv = new Mat(); using var pale = new Mat(); using var black = new Mat();
        Cv2.CvtColor(band, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(100, 35, 85), new Scalar(107, 80, 255), pale);
        Cv2.InRange(hsv, new Scalar(0, 0, 0), new Scalar(179, 255, 30), black);
        // Average over blocks across the reel; rows keep their resolution.
        var size = new Size(Math.Max(1, crop.Width / 16), band.Height);
        Cv2.Resize(pale, pale, size, 0, 0, InterpolationFlags.Area);
        Cv2.Resize(black, black, size, 0, 0, InterpolationFlags.Area);
        int below = Math.Max(3, (int)(height * .008)), thick = Math.Max(1, (int)(height * .010));
        using var sheared = new Mat(); using var edge = new Mat(); using var rows = new Mat();
        // A block counts where the line has black right under it.
        using var smooth = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(1, below));
        Cv2.Erode(black, black, smooth, new Point(0, 0), 1, BorderTypes.Constant, Scalar.All(0));
        using var shift = new Mat(2, 3, MatType.CV_64F, Scalar.All(0));
        shift.Set(0, 0, 1.0); shift.Set(1, 1, 1.0); shift.Set(0, 2, 0.0); shift.Set(1, 2, (double)-thick);
        using var under = new Mat();
        Cv2.WarpAffine(black, under, shift, size, InterpolationFlags.Nearest);
        Cv2.Min(pale, under, edge);
        for (int step = -10; step <= 10; step++)
        {
            double s = step * .005;
            using var m = new Mat(2, 3, MatType.CV_64F, Scalar.All(0));
            m.Set(0, 0, 1.0); m.Set(1, 1, 1.0); m.Set(1, 0, -s * crop.Width / size.Width); m.Set(1, 2, s * crop.Width / 2.0);
            Cv2.WarpAffine(edge, sheared, m, size, InterpolationFlags.Linear);
            Cv2.Reduce(sheared, rows, ReduceDimension.Column, ReduceTypes.Avg, MatType.CV_32F);
            Cv2.MinMaxLoc(rows, out _, out double best, out _, out var at);
            if (best > score) { score = best; slope = s; line = at.Y + top + offsetY; }
        }
        score /= 255;
        if (score < .12) return null;
        double drop = height * SettledLine - line;
        using var turn = new Mat(2, 3, MatType.CV_64F, Scalar.All(0));
        turn.Set(0, 0, 1.0); turn.Set(1, 1, 1.0); turn.Set(1, 0, -slope); turn.Set(1, 2, slope * crop.Width / 2.0 + drop);
        var level = new Mat();
        Cv2.WarpAffine(crop, level, turn, crop.Size(), InterpolationFlags.Linear);
        return level;
    }

    private const double SettledLine = .8262;

    // The reticle and the ball can cover one end of the bar. The end with black
    // fretboard beside it is real, so measure the known width from that one.
    private static Rect RestoreHiddenEnd(Mat hsv, Rect body, double height, int fullWidth, (int Left, int Right)? spot, out bool whole)
    {
        int top = body.Y + (int)(height * .006), bottom = Math.Min(hsv.Rows, body.Y + (int)(height * .019));
        int near = (int)Math.Ceiling(height * .003), far = (int)(height * .012);
        bool Clear(int from, int to)
        {
            if (from < 0 || to > hsv.Cols || bottom - top < 3) return false;
            using var beside = new Mat(hsv, new Rect(from, top, to - from, bottom - top));
            using var dark = new Mat();
            Cv2.InRange(beside, new Scalar(0, 0, 0), new Scalar(179, 255, 14), dark);
            return Cv2.CountNonZero(dark) >= dark.Total() * .8;
        }
        bool left = Clear(body.Left - far, body.Left - near), right = Clear(body.Right + near, body.Right + far);
        whole = left && right;
        // A fret beside the far end looks like a hidden end. Where the landing spot
        // touches only one end, that is the hidden one.
        if (!left && !right && spot is { } cover)
        {
            int touch = (int)(height * .006);
            bool Hidden(int end) => end >= cover.Left - touch && end <= cover.Right + touch;
            left = !Hidden(body.Left);
            right = !Hidden(body.Right);
        }
        if (left == right || fullWidth <= 0 || body.Width >= fullWidth * .97 || body.Width < fullWidth * .3) return body;
        var full = left ? body with { Width = fullWidth } : new Rect(body.Right - fullWidth, body.Y, fullWidth, body.Height);
        // At the end of the neck there is no fretboard left to see; nothing is hidden.
        double end = hsv.Cols / 2.0 - height * .51;
        return full.Left >= end && full.Right <= hsv.Cols - end ? full : body;
    }

    private static Rect? FindBody(Mat hsv, double height, int? flashingLine, out bool underWarning)
    {
        underWarning = false;
        // Every bar column holds one unbroken run of this steel blue. The parry
        // reticle's tint stays inside the range.
        using var steel = new Mat();
        // A parry makes the bar flash paler; that is only read on a found neck.
        // The ball's rings and the blade have the same colour, so stay on the neck.
        if (flashingLine is int line)
        {
            int end = Math.Min(hsv.Rows, line + (int)(height * .042));
            if (line < 1 || end <= line) return null;
            Cv2.InRange(hsv, new Scalar(101, 38, 75), new Scalar(106, 78, 235), steel);
            using var above = steel.RowRange(0, line);
            above.SetTo(Scalar.All(0));
            using var below = steel.RowRange(end, steel.Rows);
            below.SetTo(Scalar.All(0));
        }
        else Cv2.InRange(hsv, new Scalar(101, 53, 78), new Scalar(106, 74, 172), steel);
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
        // A fret tinted by the reticle is a sliver standing apart from the bar.
        bool Joins(Rect part, int space) => space <= gap && (part.Width >= height * .02 || space <= height * .03);
        foreach (var part in level.Where(r => r.Left >= main.Right))
        {
            int warned = WarnedWidth(hsv, main, right, part.Left, height);
            if (warned > 0 || Joins(part, part.Left - right)) { right = part.Right; covered += part.Width + warned; underWarning |= warned > 0; }
        }
        foreach (var part in level.Where(r => r.Right <= main.Left).Reverse())
        {
            int warned = WarnedWidth(hsv, main, part.Right, left, height);
            if (warned > 0 || Joins(part, left - part.Right)) { left = part.Left; covered += part.Width + warned; underWarning |= warned > 0; }
        }
        int width = right - left;
        return width >= height * .12 && width <= height * .65 && covered >= width * .45
            ? new Rect(left, main.Y, width, main.Height) : null;
    }

    // The red "!" warning is a see-through square with a wide glow. Bar on both
    // sides of it goes on underneath.
    private static int WarnedWidth(Mat hsv, Rect body, int from, int to, double height)
    {
        if (to - from < height * .06 || to - from > height * .24) return 0;
        using var gap = new Mat(hsv, new Rect(from, body.Y, to - from, body.Height));
        using var red = new Mat();
        Cv2.InRange(gap, new Scalar(170, 100, 95), new Scalar(179, 230, 255), red);
        using var columns = FullColumns(red);
        return Cv2.CountNonZero(columns) >= (to - from) * .3 ? to - from : 0;
    }

    // After the red "!" warning the bar can come back short and wrapped in grey
    // chains, with a red end. The chains cross every part of it, so a column counts
    // where a quarter of its rows show bar. Only read on a reel already being tracked.
    private static Rect? FindChainedBody(Mat hsv, int bandTop, double height)
    {
        int top = (int)(height * .832) - bandTop, bottom = (int)(height * .851) - bandTop;
        if (top < 0 || bottom > hsv.Rows || bottom - top < 6) return null;
        using var strip = hsv.RowRange(top, bottom);
        using var chain = new Mat();
        Cv2.InRange(strip, new Scalar(0, 0, 90), new Scalar(179, 14, 155), chain);
        if (Cv2.CountNonZero(chain) < strip.Rows * height * .009) return null;
        using var links = FullColumns(chain, .2);
        using var part = new Mat();
        using var bar = new Mat();
        Cv2.InRange(strip, new Scalar(101, 53, 60), new Scalar(106, 74, 172), bar);
        Cv2.InRange(strip, new Scalar(15, 20, 18), new Scalar(99, 110, 90), part);
        Cv2.BitwiseOr(bar, part, bar);
        Cv2.InRange(strip, new Scalar(0, 55, 20), new Scalar(14, 200, 210), part);
        Cv2.BitwiseOr(bar, part, bar);
        Cv2.InRange(strip, new Scalar(170, 60, 20), new Scalar(179, 200, 210), part);
        Cv2.BitwiseOr(bar, part, bar);
        using var columns = FullColumns(bar, .25);
        using var join = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(3, (int)(height * .038) | 1), 1));
        Cv2.MorphologyEx(columns, columns, MorphTypes.Close, join);
        Cv2.FindContours(columns, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        if (contours.Length == 0) return null;
        var body = contours.Select(Cv2.BoundingRect).MaxBy(r => r.Width);
        if (body.Width < height * .11 || body.Width > height * .65) return null;
        // Chains cross the whole bar, at regular distances.
        using var across = links.ColRange(body.Left, body.Right);
        int half = body.Width / 2;
        using var first = across.ColRange(0, half);
        using var second = across.ColRange(half, body.Width);
        if (Cv2.CountNonZero(first) < half * .10 || Cv2.CountNonZero(second) < half * .10) return null;
        return new Rect(body.Left, (int)(height * .826) - bandTop, body.Width, (int)(height * .041));
    }

    // While the blade is outside the bar the game draws the bar as a dark, see-through
    // panel. On the settled neck it is still brighter than the black fretboard. Too
    // plain to identify the rod, so it is only read on a reel already being tracked.
    private static Rect? FindDimmedBody(Mat hsv, int bandTop, double height)
    {
        int top = (int)(height * .832) - bandTop, bottom = (int)(height * .851) - bandTop;
        if (top < 0 || bottom > hsv.Rows || bottom - top < 6) return null;
        using var strip = hsv.RowRange(top, bottom);
        using var panel = new Mat();
        using var black = new Mat();
        // The reticle tint is blue; the panel is grey to green.
        Cv2.InRange(strip, new Scalar(0, 0, 18), new Scalar(99, 110, 78), panel);
        Cv2.InRange(strip, new Scalar(0, 0, 0), new Scalar(179, 255, 6), black);
        using var panelColumns = FullColumns(panel);
        using var blackColumns = FullColumns(black);
        // Dark scenery has no fretboard beside it.
        if (Cv2.CountNonZero(blackColumns) < height * .12) return null;
        using var join = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(3, (int)(height * .020) | 1), 1));
        Cv2.MorphologyEx(panelColumns, panelColumns, MorphTypes.Close, join);
        Cv2.FindContours(panelColumns, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var parts = contours.Select(Cv2.BoundingRect).Where(r => r.Width >= height * .02).OrderBy(r => r.X).ToArray();
        if (parts.Length == 0) return null;
        // Only the reticle or the ball can split the panel.
        int left = parts[0].Left, right = parts[0].Right, covered = parts[0].Width;
        foreach (var part in parts.Skip(1))
        {
            if (part.Left - right > height * .20) return null;
            right = part.Right;
            covered += part.Width;
        }
        int width = right - left;
        return width >= height * .12 && width <= height * .65 && covered >= width * .5
            ? new Rect(left, (int)(height * .826) - bandTop, width, (int)(height * .041)) : null;
    }

    private static Mat FullColumns(Mat mask, double share = .9)
    {
        using var counts = new Mat();
        Cv2.Reduce(mask, counts, ReduceDimension.Row, ReduceTypes.Sum, MatType.CV_32S);
        var full = new Mat();
        Cv2.InRange(counts, new Scalar(255 * mask.Rows * share), new Scalar(int.MaxValue), full);
        return full;
    }

    private static Rect? FindBlade(Mat hsv, Rect body, double height)
    {
        // The blade keeps one exact hue; bright water is a few steps bluer. A slash
        // saturates it, and a missed parry turns it red with the rest of the reel.
        using var steel = new Mat();
        using var slash = new Mat();
        Cv2.InRange(hsv, new Scalar(101, 40, 60), new Scalar(105, 56, 235), steel);
        Cv2.InRange(hsv, new Scalar(102, 120, 90), new Scalar(104, 165, 255), slash);
        Cv2.BitwiseOr(steel, slash, steel);
        Rect? blade = FindBlade(steel, body, height, out bool seen);
        if (seen)
        {
            if (blade is not null) return blade;
            // Snow and pale water blend into the wider range. The blade itself keeps
            // almost one exact colour, so look once more for only that.
            using var exact = new Mat();
            Cv2.InRange(hsv, new Scalar(102, 45, 60), new Scalar(104, 52, 235), exact);
            return FindBlade(exact, body, height, out _);
        }
        using var red = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 135, 60), new Scalar(5, 180, 235), red);
        return FindBlade(red, body, height, out _);
    }

    private static Rect? FindBlade(Mat pale, Rect body, double height, out bool seen)
    {
        // Leave out the neck itself, where the frets are.
        int neckTop = body.Y - (int)(height * .005), neckBottom = body.Bottom + (int)(height * .018);
        var above = Runs(pale, neckTop - (int)(height * .042), neckTop, height);
        var below = Runs(pale, neckBottom, neckBottom + (int)(height * .042), height);
        seen = above.Length + below.Length > 0;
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
    /// The black fretboard, red after a missed parry. Water can pass for the
    /// progress meter, but shadows and scenery are never this black or this red.
    /// </summary>
    internal static bool ShowsNeck(Mat crop, int offsetY, double height)
    {
        int top = (int)(height * .832) - offsetY, bottom = (int)(height * .851) - offsetY;
        if (height < 200 || top < 0 || bottom > crop.Rows || bottom - top < 6) return false;
        using var strip = crop.RowRange(top, bottom);
        using var hsv = new Mat();
        using var neck = new Mat();
        using var red = new Mat();
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(0, 0, 0), new Scalar(179, 255, 6), neck);
        Cv2.InRange(hsv, new Scalar(0, 140, 7), new Scalar(6, 220, 255), red);
        Cv2.BitwiseOr(neck, red, neck);
        using var columns = FullColumns(neck);
        return Cv2.CountNonZero(columns) >= height * .12;
    }

    /// <summary>
    /// The pale line along the top of the settled neck. A black shadow can pass for
    /// the fretboard, but has no such line.
    /// </summary>
    internal static bool ShowsFrame(Mat crop, int offsetY, double height)
    {
        int line = (int)Math.Round(height * SettledLine) - offsetY, near = Math.Max(2, (int)(height * .005));
        int half = Math.Min(crop.Width / 2, (int)(height * .45));
        if (height < 200 || line - near < 0 || line + near > crop.Rows) return false;
        using var band = new Mat(crop, new Rect(crop.Width / 2 - half, line - near, half * 2, near * 2));
        using var hsv = new Mat();
        using var pale = new Mat();
        using var rows = new Mat();
        Cv2.CvtColor(band, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(101, 38, 85), new Scalar(106, 80, 255), pale);
        Cv2.Reduce(pale, rows, ReduceDimension.Column, ReduceTypes.Avg, MatType.CV_32F);
        Cv2.MinMaxLoc(rows, out _, out double most);
        return most >= 255 * .3;
    }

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
        if (Cv2.CountNonZero(columns) >= columns.Width * .30) return true;
        // As the red fades out the settled fretboard stays red from top to bottom.
        int stripTop = (int)(height * .832) - offsetY, stripBottom = (int)(height * .851) - offsetY;
        if (stripTop < 0 || stripBottom > crop.Rows || stripBottom - stripTop < 6) return false;
        using var strip = crop.RowRange(stripTop, stripBottom);
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(0, 140, 7), new Scalar(6, 220, 255), red);
        using var tinted = FullColumns(red);
        return Cv2.CountNonZero(tinted) >= tinted.Width * .30;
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
        Cv2.InRange(hsv, new Scalar(102, 40, 105), new Scalar(106, 180, 255), fill);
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
