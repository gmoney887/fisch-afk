using OpenCvSharp;
using FischMacroCS.Vision;

namespace FischMacroCS.Core;

public interface ICrateVision
{
    string[] MissingTemplates();
    Point? Find(Mat frame, string name);
    bool Selected(Mat frame, Point item);
    bool Empty(Mat frame);
    bool QuantityPresent(Mat frame);
    /// <summary>Center of the occupied inventory cell after <paramref name="skip"/> others, in reading order.</summary>
    Point? Crate(Mat frame, int skip);
    /// <summary>Lettering of the visible inventory rows, for telling whether opening a crate changed them.</summary>
    Mat? Contents(Mat frame);
    bool ContentsChanged(Mat before, Mat after);
}

/// <summary>Text and panel geometry from the September 18 manual crate demonstration.</summary>
/// <param name="search">Reads the search field and the prompt when the inventory is searched for something other than crates.</param>
public sealed class CrateVision(string directory, bool useBundledTemplates = false, IOpenableText? search = null) : ICrateVision, IDisposable
{
    public static readonly string[] Names = ["bag", "search", "item", "dialog", "one", "yes", "opened", "reward-word"];
    private readonly Dictionary<string, Mat> _templates = new();
    private readonly Dictionary<(string Key, int W, int H), Mat> _prepared = new();
    private readonly Dictionary<string, (int W, int H)> _lastSize = new();
    private int _viewportHeight;
    private Mat? _notificationFrame;
    private Mat? _normalizationSource, _normalized;
    private Point? _openedPoint, _cratePoint;
    private static readonly HashSet<string> Bundled = typeof(CrateVision).Assembly.GetManifestResourceNames().ToHashSet(StringComparer.Ordinal);
    private static string Resource(string name) => "FischMacroCS.Assets.Workflows.crate-" + name + ".png";
    public string[] MissingTemplates() => Names.Where(n => !System.IO.File.Exists(
        System.IO.Path.Combine(directory, "crate-" + n + ".png")) &&
        !(useBundledTemplates && Bundled.Contains(Resource(n)))).ToArray();

    private Mat? LoadColor(string name)
    {
        string path = System.IO.Path.Combine(directory, "crate-" + name + ".png");
        if (System.IO.File.Exists(path)) return Cv2.ImRead(path);
        if (!useBundledTemplates) return null;
        using var stream = typeof(CrateVision).Assembly.GetManifestResourceStream(Resource(name));
        if (stream == null) return null;
        using var bytes = new System.IO.MemoryStream(); stream.CopyTo(bytes);
        return Cv2.ImDecode(bytes.ToArray(), ImreadModes.Color);
    }

    public Point? Find(Mat frame, string name) => (search, name) switch
    {
        (null, _) => FindTemplate(frame, name),
        (_, "item") => null, // Its template is the word "Crate". Cells are picked by their place instead.
        (_, "search") => FindTemplate(frame, "bag") is { } header && search.Filtered(frame, header) ? SearchField(frame, header) : null,
        (_, "dialog") => FindTemplate(frame, "dialog") ?? FindOtherDialog(frame),
        _ => FindTemplate(frame, name)
    };

    public static Point SearchField(Mat frame, Point header) =>
        new(frame.Width / 2 + (int)(frame.Height * .08), header.Y + (int)(43 * frame.Height / 1369.0));

    // The title can name something other than crates. Then the prompt has to ask whether to open something.
    private bool _askedToOpen;
    private Point? FindOtherDialog(Mat frame)
    {
        if (FindTemplate(frame, "yes") is not { } yes) { _askedToOpen = false; return null; }
        // Moving scenery can make the prompt unreadable for a moment, but the dialog stays the same while its button is there.
        _askedToOpen = _askedToOpen || search!.AsksToOpen(frame);
        return _askedToOpen ? new Point(frame.Width / 2, yes.Y) : null;
    }

    private Point? FindTemplate(Mat frame, string name)
    {
        if (frame.Height <= 1369) return FindAtCaptureScale(frame, name);
        if (!ReferenceEquals(frame, _normalizationSource))
        {
            _normalized?.Dispose();
            _normalized = new Mat();
            _normalizationSource = frame;
            Cv2.Resize(frame, _normalized, new Size((int)Math.Round(frame.Width * 1369.0 / frame.Height), 1369));
        }
        var point = FindAtCaptureScale(_normalized!, name);
        return point.HasValue ? new Point((int)Math.Round(point.Value.X * frame.Width / (double)_normalized!.Width),
            (int)Math.Round(point.Value.Y * frame.Height / 1369.0)) : null;
    }

    private Point? FindAtCaptureScale(Mat frame, string name)
    {
        if (name is not ("opened" or "reward-word")) return FindUncached(frame, name);
        if (!ReferenceEquals(_notificationFrame, frame))
        {
            _notificationFrame = frame;
            _openedPoint = _cratePoint = null;
            Rect Row(Point point, int left, int right)
            {
                int top = Math.Max(0, point.Y - (int)(frame.Height * .012));
                return new Rect(left, top, Math.Max(1, right - left),
                    Math.Min(frame.Height - top, Math.Max(1, (int)(frame.Height * .024))));
            }
            var crate = FindUncached(frame, "reward-word");
            Point? opened = crate.HasValue ? FindUncached(frame, "opened", Row(crate.Value,
                Math.Max(0, crate.Value.X - (int)(frame.Height * .65)), crate.Value.X)) : null;
            if (!opened.HasValue && crate.HasValue)
            {
                // A suffix candidate can be another line of the reward list.
                // Fall back to the prefix, then constrain the suffix to its row.
                double edge = frame.Width / (2.0 * frame.Height);
                opened = FindUncached(frame, "opened", Region(frame, edge - .65, .20, edge - .004, .82));
                if (opened.HasValue) crate = FindUncached(frame, "reward-word",
                    Row(opened.Value, opened.Value.X, frame.Width));
            }
            if (opened.HasValue && crate.HasValue && crate.Value.X > opened.Value.X &&
                Math.Abs(crate.Value.Y - opened.Value.Y) < frame.Height * .012)
            { _openedPoint = opened; _cratePoint = crate; }
        }
        return name == "opened" ? _openedPoint : _cratePoint;
    }

    private Point? FindUncached(Mat frame, string name, Rect? notificationRow = null)
    {
        Point? Match(Mat image, string target, string template, bool whiteText = false) =>
            MatchTemplate(image, target, template, whiteText, notificationRow);
        // Dense stacks shrink/overlap labels and vary their background. Match
        // the white Crate lettering independently of the colored modifiers.
        if (name is "item" or "search")
        {
            var dense = Match(frame, name, name + "-dense", whiteText: true)
                ?? (name == "search" ? Match(frame, name, name + "-dense") : null);
            if (dense.HasValue) return dense;
        }
        if (name == "item")
        {
            var text = Match(frame, name, name, whiteText: true);
            if (text.HasValue) return text;
        }
        if (name is "opened" or "reward-word")
        {
            var text = Match(frame, name, name + "-current", whiteText: true)
                ?? Match(frame, name, name + "-compact", whiteText: true)
                ?? (name == "opened" ? Match(frame, name, "opened-mutated", whiteText: true) : null)
                ?? Match(frame, name, name, whiteText: true);
            if (text.HasValue) return text;
        }
        return (name is "bag" or "search" or "opened" or "reward-word" ? Match(frame, name, name + "-current") : null)
           ?? (name is "opened" or "reward-word" ? Match(frame, name, name + "-compact") : null)
           ?? Match(frame, name, name)
           // The button is translucent. Snow behind it changes the background, but not the strokes of its text.
           ?? (name == "bag" ? MatchTemplate(frame, name, "bag-current", strokes: true) : null);
    }

    // What is brighter than its surroundings and as narrow as a letter's stroke.
    private static void KeepStrokes(Mat gray, double unit)
    {
        int size = 2 * Math.Max(2, (int)Math.Round(4 * unit)) + 1;
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(size, size));
        Cv2.MorphologyEx(gray, gray, MorphTypes.TopHat, kernel);
    }

    private Point? MatchTemplate(Mat frame, string name, string templateName, bool whiteText = false, Rect? searchRegion = null, bool strokes = false)
    {
        if (_viewportHeight != frame.Height)
        {
            foreach (var image in _prepared.Values) image.Dispose();
            _prepared.Clear(); _lastSize.Clear(); _viewportHeight = frame.Height;
        }
        string cacheKey = templateName + (whiteText ? ":white" : strokes ? ":strokes" : "");
        if (!_templates.TryGetValue(cacheKey, out var template))
        {
            using var color = LoadColor(templateName);
            if (color == null || color.Empty()) return null;
            template = new Mat();
            if (whiteText) color.CopyTo(template);
            else Cv2.CvtColor(color, template, ColorConversionCodes.BGR2GRAY);
            // Colored labels may contain no white pixels. A constant template
            // produces meaningless perfect correlation on a blank region.
            Cv2.MeanStdDev(template, out _, out var deviation);
            if (deviation.Val0 < 1) { template.Dispose(); return null; }
            _templates[cacheKey] = template;
        }
        // Horizontal values are relative to viewport center, in viewport heights.
        var bounds = name switch
        {
            "bag" => (-.245, .62, -.115, .78),
            "search" => (-.015, .69, .200, .80),
            "item" => (-.228, .732, .228, .945),
            "dialog" => (-.120, .375, .120, .423),
            "one" => (-.018, .566, .018, .590),
            "yes" => (-.210, .546, -.080, .610),
            // Notification is anchored to the right edge, not the screen center.
            _ => (frame.Width / (2.0 * frame.Height) - .260, .20,
                  frame.Width / (2.0 * frame.Height) - .004, .82)
        };
        var rect = searchRegion ?? Region(frame, bounds.Item1, bounds.Item2, bounds.Item3, bounds.Item4);
        using var roi = new Mat(frame, rect); using var gray = new Mat();
        if (whiteText)
        {
            // Exact filter identity distinguishes "crate" from "crates"; retain its stricter comparison.
            var observed = name == "search" ? default : ObservedGlyphMatcher.Find(roi,template,ObservedGlyphMatcher.Ink.White,.96);
            if (observed.Found)
            {
                using var glyph = new Mat(roi,observed.Bounds);
                var snapped = new VisionProcessor().DynamicUISnapWithStatus(glyph,glyph.Width/2,glyph.Height/2,
                    VisionProcessor.UIColorType.WhiteText,Math.Max(glyph.Width,glyph.Height));
                if (snapped.Found) return new Point(rect.X+observed.Bounds.X+snapped.Pt.X,rect.Y+observed.Bounds.Y+snapped.Pt.Y);
            }
            using var ink = ObservedGlyphMatcher.Mask(roi,ObservedGlyphMatcher.Ink.White);
            ink.CopyTo(gray);
        }
        else Cv2.CvtColor(roi, gray, ColorConversionCodes.BGR2GRAY);
        if (strokes) KeepStrokes(gray, frame.Height / 1369.0);
        using var smoothed = Smooth(gray);
        double threshold = name is "one" or "search" ? .94 : .90;
        IEnumerable<(int W, int H)> Sizes()
        {
            if (_lastSize.TryGetValue(cacheKey, out var last)) yield return last;
            foreach (double textScale in name is "bag" or "search" or "item" or "opened" or "reward-word" && !strokes ? new[] { 1.0, .7, .8, .9 } : new[] { 1.0 })
            {
            double referenceHeight = templateName.EndsWith("-dense", StringComparison.Ordinal) ? 1353.0 : 1369.0;
            int width = Math.Max(1, (int)Math.Round(template.Width * frame.Height / referenceHeight * textScale));
            int height = Math.Max(1, (int)Math.Round(template.Height * frame.Height / referenceHeight * textScale));
            foreach (int dw in new[] { 0, -1, 1 })
            foreach (int dh in new[] { 0, -1, 1 })
                yield return (Math.Max(1, width + dw), Math.Max(1, height + dh));
            }
        }
        foreach (var size in Sizes().Distinct())
            {
                var dimensions = (cacheKey, size.W, size.H);
                if (!_prepared.TryGetValue(dimensions, out var scaled))
                {
                    using var resized = new Mat();
                    Cv2.Resize(template, resized, new Size(dimensions.Item2, dimensions.Item3));
                    using var textMask = new Mat();
                    if (whiteText) { using var ink = ObservedGlyphMatcher.Mask(resized,ObservedGlyphMatcher.Ink.White); ink.CopyTo(textMask); }
                    else resized.CopyTo(textMask);
                    if (strokes) KeepStrokes(textMask, frame.Height / 1369.0);
                    Cv2.MeanStdDev(textMask, out _, out var maskDeviation);
                    if (maskDeviation.Val0 < 1) continue;
                    _prepared[dimensions] = scaled = Smooth(textMask);
                }
                if (gray.Width < scaled.Width || gray.Height < scaled.Height) continue;
                using var scores = new Mat();
                Cv2.MatchTemplate(smoothed, scaled, scores, TemplateMatchModes.CCoeffNormed);
                Cv2.MinMaxLoc(scores, out _, out double confidence, out _, out var point);
                if (double.IsFinite(confidence) && confidence >= threshold)
                {
                    _lastSize[cacheKey] = size;
                    return new Point(rect.X + point.X + scaled.Width / 2, rect.Y + point.Y + scaled.Height / 2);
                }
            }
        return null;
    }

    private static Rect Region(Mat frame, double left, double top, double right, double bottom)
    {
        int x = Math.Clamp((int)(frame.Width / 2.0 + left * frame.Height), 0, frame.Width - 1);
        int y = Math.Clamp((int)(top * frame.Height), 0, frame.Height - 1);
        return new Rect(x, y, Math.Max(1, Math.Min(frame.Width, (int)(frame.Width / 2.0 + right * frame.Height)) - x),
            Math.Max(1, Math.Min(frame.Height, (int)(bottom * frame.Height)) - y));
    }

    public bool Selected(Mat frame, Point item)
    {
        if (Find(frame, "bag") is not { } header) return false;
        double firstRow = FirstRowCenter(frame, header);
        if (FilledCorners(frame, firstRow, item)) return true;
        // The white outline can stay on a cell that was clicked earlier. The filled corners then show which one is selected.
        return Outlined(frame, item) && !Enumerable.Range(0, Columns * FullRows).Any(cell => FilledCorners(frame, firstRow, new Point(
            (int)(frame.Width / 2.0 + (FirstColumn + cell % Columns * CellPitch) * frame.Height), (int)((firstRow + cell / Columns * CellPitch) * frame.Height))));
    }

    // The game fills the corners of a selected cell with triangles in the color of its rarity, whatever that color is.
    // An unselected cell can have an outline, lettering and a gradient, but nothing that is brighter in its corners only.
    private bool FilledCorners(Mat frame, double firstRow, Point item)
    {
        // A label can be anywhere in its cell, so go to the middle of that cell first.
        double unit = frame.Height / 1369.0;
        int column = (int)Math.Round(((item.X - frame.Width / 2.0) / frame.Height - FirstColumn) / CellPitch);
        int row = (int)Math.Round((item.Y / (double)frame.Height - firstRow) / CellPitch);
        if (column is < 0 or >= Columns || row < 0) return false;
        int half = (int)Math.Round(34 * unit), side = (int)Math.Round(16 * unit);
        // The place of the rows is measured, but not to the pixel. This never reaches the corners of the next cell.
        int slackX = (int)Math.Ceiling(5 * unit), slackY = (int)Math.Ceiling(9 * unit);
        var area = new Rect((int)Math.Round(frame.Width / 2.0 + (FirstColumn + column * CellPitch) * frame.Height) - half - slackX,
            (int)Math.Round((firstRow + row * CellPitch) * frame.Height) - half - slackY, 2 * (half + slackX), 2 * (half + slackY));
        if ((area & new Rect(0, 0, frame.Width, frame.Height)) != area) return false;
        using var cell = new Mat(frame, area);
        using var brightest = new Mat();
        using (var hsv = new Mat()) { Cv2.CvtColor(cell, hsv, ColorConversionCodes.BGR2HSV); Cv2.ExtractChannel(hsv, brightest, 2); }

        // For every place the cell can have: how well each corner looks like a triangle, and how much brighter the triangle is.
        (Mat Shape, Mat Difference) Corner(bool right, bool bottom)
        {
            using var triangle = CornerTriangle(side, 11 * unit, right, bottom);
            using var around = new Mat(brightest, new Rect(right ? 2 * half - side : 0, bottom ? 2 * half - side : 0, side + 2 * slackX, side + 2 * slackY));
            var shape = new Mat();
            var difference = new Mat();
            Cv2.MatchTemplate(around, triangle, shape, TemplateMatchModes.CCoeffNormed);
            Cv2.MatchTemplate(around, triangle, difference, TemplateMatchModes.CCoeff);
            double part = Cv2.Mean(triangle).Val0 / 255;
            difference.ConvertTo(difference, MatType.CV_32F, 1 / (255 * part * (1 - part) * side * side)); // To gray levels.
            return (shape, difference);
        }
        var (topLeft, bottomLeft, topRight, bottomRight) = (Corner(false, false), Corner(false, true), Corner(true, false), Corner(true, true));
        try
        {
            // The amount and the weight can cover one of the corners on the right.
            using var difference = AllCorners(topLeft.Difference, bottomLeft.Difference, topRight.Difference, bottomRight.Difference);
            using var shape = AllCorners(topLeft.Shape, bottomLeft.Shape, topRight.Shape, bottomRight.Shape);
            using var bright = new Mat();
            using var shaped = new Mat();
            Cv2.InRange(difference, new Scalar(50), new Scalar(255), bright);
            Cv2.InRange(shape, new Scalar(.35), new Scalar(1.01), shaped);
            Cv2.BitwiseAnd(bright, shaped, bright);
            return Cv2.CountNonZero(bright) > 0;
        }
        finally
        {
            foreach (var (shape, difference) in new[] { topLeft, bottomLeft, topRight, bottomRight }) { shape.Dispose(); difference.Dispose(); }
        }
    }

    private static Mat AllCorners(Mat topLeft, Mat bottomLeft, Mat topRight, Mat bottomRight)
    {
        var all = new Mat();
        using var right = new Mat();
        Cv2.Max(topRight, bottomRight, right);
        Cv2.Min(topLeft, bottomLeft, all);
        Cv2.Min(all, right, all);
        return all;
    }

    private static Mat CornerTriangle(int side, double leg, bool right, bool bottom)
    {
        // Drawn larger and then reduced, for the same soft edge as in a small window.
        const int Detail = 8;
        int size = side * Detail, length = (int)Math.Round(leg * Detail);
        Point At(int x, int y) => new(right ? size - 1 - x : x, bottom ? size - 1 - y : y);
        using var large = new Mat(size, size, MatType.CV_8UC1, Scalar.Black);
        Cv2.FillConvexPoly(large, new[] { At(0, 0), At(length, 0), At(0, length) }, Scalar.White);
        var triangle = new Mat();
        Cv2.Resize(large, triangle, new Size(side, side), 0, 0, InterpolationFlags.Area);
        return triangle;
    }

    // A cell can also get a closed white outline.
    private static bool Outlined(Mat frame, Point item)
    {
        // Require both horizontal and vertical sides, not white item lettering.
        int size = Math.Max(1, (int)Math.Round(70 * frame.Height / 1369.0));
        int x = Math.Max(0, item.X - size), y = Math.Max(0, item.Y - size);
        var region = new Rect(x, y, Math.Min(frame.Width - x, size * 2), Math.Min(frame.Height - y, size * 2));
        using var cell = new Mat(frame, region);
        using var white = new Mat();
        Cv2.InRange(cell, new Scalar(95, 95, 95), Scalar.All(255), white);
        Cv2.FindContours(white, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        foreach (var contour in contours)
        {
            var bounds = Cv2.BoundingRect(contour);
            if (bounds.Width < size * .8 || bounds.Width > size * 1.2 ||
                bounds.Height < size * .8 || bounds.Height > size * 1.2 ||
                !bounds.Contains(new Point(item.X - x, item.Y - y))) continue;
            // A connected outline surrounds the chosen text. Its contour encloses
            // most of the cell, unlike disconnected white item lettering.
            if (Cv2.ContourArea(contour) >= bounds.Width * bounds.Height * .8) return true;
        }
        return false;
    }

    public bool Empty(Mat frame)
    {
        // A lack of item matches is NOT empty-inventory evidence. The entire
        // result grid must be a blank, dark panel with the exact filter visible.
        var header = Find(frame, "bag");
        if (header == null || Find(frame, "search") == null) return false;
        using var grid = new Mat(frame, Region(frame, -.220, header.Value.Y / (double)frame.Height + 75 / 1369.0, .222, Math.Min(.937, header.Value.Y / (double)frame.Height + 307 / 1369.0)));
        // Bright scenery shows faintly through the translucent panel. Lettering is far brighter.
        using var ink = Lettering(grid);
        return Cv2.CountNonZero(ink) < 10;
    }

    // Inventory cells hang below the "Appraise Fish" button. Both observed layouts
    // (97 and 108 reference pixels to the first row) keep these centers well inside a cell.
    private const int Columns = 9, FullRows = 3;
    private const double CellPitch = 69 / 1369.0, FirstColumn = -276 / 1369.0, FirstRow = 102 / 1369.0;

    /// <summary>
    /// The middle of the first row that is completely visible, in viewport heights. The list keeps its scroll position
    /// from the search before, so its rows can be anywhere. Every cell gets brighter towards its lower edge and the
    /// next one starts dark, which shows the rows whatever is written in them.
    /// </summary>
    private static double FirstRowCenter(Mat frame, Point header)
    {
        double unit = frame.Height / 1369.0, pitch = CellPitch * frame.Height;
        int left = (int)Math.Round(frame.Width / 2.0 + (FirstColumn - CellPitch / 2) * frame.Height), width = (int)Math.Round(Columns * pitch);
        int top = header.Y + (int)Math.Round(50 * unit), bottom = Math.Min(frame.Height, header.Y + (int)Math.Round(357 * unit));
        double usual = header.Y / (double)frame.Height + FirstRow;
        if (left < 0 || left + width > frame.Width || bottom - top < 3 * pitch) return usual;
        using var brightness = new Mat();
        using (var panel = new Mat(frame, new Rect(left, top, width, bottom - top)))
        using (var hsv = new Mat()) { Cv2.CvtColor(panel, hsv, ColorConversionCodes.BGR2HSV); Cv2.ExtractChannel(hsv, brightness, 2); }
        brightness.ConvertTo(brightness, MatType.CV_32F);

        // The list starts right below a thin line under the search field.
        double line = 13 * unit;
        using (var profile = new Mat())
        {
            using var search = brightness.RowRange(0, (int)Math.Round(32 * unit));
            // Unlike the text around it, the line has no gaps, so it is the brightest row by its darkest part.
            using var parts = new Mat();
            Cv2.Resize(search, parts, new Size(24, search.Rows), 0, 0, InterpolationFlags.Area);
            Cv2.Reduce(parts, profile, ReduceDimension.Column, ReduceTypes.Min, MatType.CV_32F);
            using var thin = new Mat();
            using var ridge = Mat.FromPixelData(7, 1, MatType.CV_32F, new float[] { -.25f, -.25f, 0, 1, 0, -.25f, -.25f }).Clone();
            Cv2.Filter2D(profile, thin, -1, ridge);
            Cv2.MinMaxLoc(thin, out _, out double strength, out _, out var at);
            if (strength > 10) line = at.Y;
        }

        // How much darker it gets at each height, in each column of cells.
        // Only along the left side of each cell, where neither the name nor the weight is.
        using var sides = new Mat();
        var strips = Enumerable.Range(0, Columns).Select(c => (int)Math.Round(c * pitch + 3 * unit)).Select(x => brightness.ColRange(x, x + Math.Max(3, (int)Math.Round(7 * unit)))).ToArray();
        Cv2.HConcat(strips, sides);
        foreach (var strip in strips) strip.Dispose();
        using var columns = new Mat();
        Cv2.Resize(sides, columns, new Size(Columns, brightness.Rows), 0, 0, InterpolationFlags.Area);
        int above = Math.Max(2, (int)Math.Round(5 * unit)), below = Math.Max(3, (int)Math.Round(8 * unit)), gap = Math.Max(1, (int)Math.Round(3 * unit));
        using var step = new Mat(2 * (gap + below) + 1, 1, MatType.CV_32F, Scalar.All(0));
        int middle = gap + below;
        using (var part = step.RowRange(middle - gap - above, middle - gap)) part.SetTo(Scalar.All(1.0 / above));
        using (var part = step.RowRange(middle + gap + 1, middle + gap + 1 + below)) part.SetTo(Scalar.All(-1.0 / below));
        using var drops = new Mat();
        Cv2.Filter2D(columns, drops, -1, step, null, 0, BorderTypes.Replicate);
        Cv2.Max(drops, new Scalar(0), drops);
        using var total = new Mat();
        Cv2.Reduce(drops, total, ReduceDimension.Column, ReduceTypes.Sum, MatType.CV_32F);
        if (!total.GetArray(out float[] edges)) return usual;

        // Letters have edges too, but only the rows repeat with the distance of the cells.
        double unscrolled = line + 40.5 * unit, best = 0, center = unscrolled;
        for (double first = line + 37 * unit; first < line + 37 * unit + pitch; first++)
        {
            double sum = 0;
            for (double edge = first + pitch / 2; edge < edges.Length - middle; edge += pitch) sum += edges[(int)Math.Round(edge)];
            if (sum > best) (best, center) = (sum, first);
        }
        // One cell alone already gives more than this. Without any cell there is nothing to measure.
        return (top + (best > 25 ? center : unscrolled)) / frame.Height;
    }

    private static Mat Lettering(Mat region)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(region, hsv, ColorConversionCodes.BGR2HSV);
        var ink = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 0, 140), new Scalar(180, 255, 255), ink);
        return ink;
    }

    public Point? Crate(Mat frame, int skip)
    {
        // With the exact filter confirmed, every occupied cell is a crate. Picking by
        // cell does not depend on reading labels, whose colors, wrapping and overlaps
        // vary by mutation. Partly scrolled rows are left out: they have no full outline.
        var header = Find(frame, "bag");
        if (header == null || Find(frame, "search") == null) return null;
        double firstRow = FirstRowCenter(frame, header.Value);
        for (int cell = 0; cell < Columns * FullRows; cell++)
        {
            double x = FirstColumn + cell % Columns * CellPitch, y = firstRow + cell / Columns * CellPitch;
            using var inside = new Mat(frame, Region(frame, x - CellPitch * .36, y - CellPitch * .36, x + CellPitch * .36, y + CellPitch * .36));
            using var ink = Lettering(inside);
            if (Cv2.CountNonZero(ink) < inside.Width * inside.Height * .02) continue;
            if (skip-- <= 0) return new Point((int)Math.Round(frame.Width / 2.0 + x * frame.Height), (int)Math.Round(y * frame.Height));
        }
        return null;
    }

    /// <summary>A picture of the inventory cell around <paramref name="item"/>.</summary>
    internal static Mat Cell(Mat frame, Point item)
    {
        int size = Math.Max(1, (int)Math.Round(CellPitch * frame.Height));
        using var cell = new Mat(frame, new Rect(item.X - size / 2, item.Y - size / 2, size, size) & new Rect(0, 0, frame.Width, frame.Height));
        return cell.Clone();
    }

    public Mat? Contents(Mat frame)
    {
        var header = Find(frame, "bag");
        if (header == null) return null;
        double top = header.Value.Y / (double)frame.Height + FirstRow - CellPitch / 2;
        using var grid = new Mat(frame, Region(frame, FirstColumn - CellPitch / 2, top,
            FirstColumn + (Columns - .5) * CellPitch, top + FullRows * CellPitch));
        return Lettering(grid);
    }

    public bool ContentsChanged(Mat before, Mat after)
    {
        if (before.Size() != after.Size()) return true;
        using var difference = new Mat();
        Cv2.BitwiseXor(before, after, difference);
        // A tile is about one stack-count digit, so x94 becoming x93 still counts.
        double tile = 12 / 69.0 * before.Height / FullRows;
        using var tiles = new Mat();
        Cv2.Resize(difference, tiles, new Size(Math.Max(1, (int)(before.Width / tile)), Math.Max(1, (int)(before.Height / tile))), 0, 0, InterpolationFlags.Area);
        Cv2.MinMaxLoc(tiles, out _, out double most);
        return most > 255 * .12;
    }

    public bool QuantityPresent(Mat frame)
    {
        // The game clamps the requested upper bound to the available stack.
        // Check for visible field text, not an exact quantity of one. A caret
        // alone must not authorize confirmation. This is not a count reader.
        using var field = new Mat(frame, Region(frame, -.040, .566, .040, .590));
        using var ink = new Mat();
        Cv2.InRange(field, new Scalar(130, 130, 130), Scalar.All(255), ink);
        Cv2.FindContours(ink, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        double scale = frame.Height / 1369.0;
        return contours.Any(c =>
        {
            var box = Cv2.BoundingRect(c);
            return box.Width >= Math.Max(2, 3 * scale) && box.Height >= 5 * scale &&
                box.Height <= 20 * scale && Cv2.ContourArea(c) >= 3 * scale * scale;
        });
    }

    // Exact 3x3 [1 2 1] smoothing with reflect-101 borders. Avoid the native
    // GaussianBlur path which access-violated during live inventory closure.
    // Source and destination are separate and both owned for the entire loop.
    private static Mat Smooth(Mat source)
    {
        var result = new Mat(source.Rows, source.Cols, MatType.CV_8UC1);
        ImageSmoothing.Apply(source, result);
        return result;
    }

    public void Dispose()
    {
        _normalized?.Dispose();
        _normalizationSource = _notificationFrame = null;
        foreach (var template in _templates.Values) template.Dispose();
        foreach (var template in _prepared.Values) template.Dispose();
        _templates.Clear(); _prepared.Clear();
    }
}

public static class CrateWorkflow
{
    public const string StackQuantityRequest = "999999";
    /// <summary>Consecutive failed tries, or openings that changed nothing, before giving up.</summary>
    private const int MaximumFailures = 3;
    private const int PollMs = 30;
    public const string CrateSearch = "crate";
    /// <summary>Stacks in a row that may fail to show the dialog before a run that has not opened anything ends.</summary>
    private const int MaximumWrongItems = 2;

    /// <summary>
    /// Opens up to <paramref name="limit"/> stacks. Every step waits for what it should see and no longer.
    /// A stack counts as opened when its verified Yes closed the dialog. The next look at the inventory
    /// then confirms that its contents changed, which costs nothing extra because the bag has to be reopened
    /// anyway. The reward notification is not consulted: looking for one that is not there takes a second or
    /// more, and its text is easily lost against the scenery behind it.
    /// </summary>
    public static WorkflowResult Run(ICrateVision vision, Func<Mat?> capture, Action<int> delay,
        Action<Point> click, Action<char> key, Action<string, bool> replaceText, CancellationToken cancellation,
        Action<string>? progress = null, IClock? clock = null, int limit = 1, ICrateObserver? observer = null, string search = CrateSearch)
    {
        bool crates = search == CrateSearch;
        string noun = crates ? "crate stack" : "stack", searchUnconfirmed = $"The {(crates ? "crate " : "")}search text was not confirmed.";
        cancellation.ThrowIfCancellationRequested();
        var missing = vision.MissingTemplates();
        if (missing.Length > 0) return new(ActionOutcome.Unknown, "Crate automation templates missing: " + string.Join(", ", missing));
        clock ??= new MonotonicClock();
        Mat Frame()
        {
            cancellation.ThrowIfCancellationRequested();
            var frame = capture();
            if (frame == null || frame.Empty()) { frame?.Dispose(); throw new GameplayInterruptedException("Invalid crate capture."); }
            return frame;
        }
        bool See(Func<Mat, bool> predicate) { using var frame = Frame(); return predicate(frame); }
        bool Await(Func<Mat, bool> predicate, int timeout, int holdMs = 0)
        {
            long started = clock.Timestamp;
            long? since = null;
            while (clock.ElapsedMilliseconds(started) <= timeout)
            {
                bool seen = See(predicate);
                if (clock.ElapsedMilliseconds(started) > timeout) return false;
                if (!seen) since = null;
                else if (since == null) since = clock.Timestamp;
                else if (clock.ElapsedMilliseconds(since.Value) >= holdMs) return true;
                delay(PollMs);
            }
            return false;
        }
        bool Shows(Mat frame, string name) => vision.Find(frame, name) != null;
        void Look() { if (observer != null) { using var frame = Frame(); observer.Reward(frame); } }
        // Repeats an input that Roblox can drop, but only while its effect is still missing.
        bool Until(Func<Mat, bool> predicate, Action act, int tries = 3, int timeout = 1500)
        {
            for (int i = 0; i < tries; i++) { act(); if (Await(predicate, timeout)) return true; }
            return false;
        }
        bool CloseBag()
        {
            bool again = false;
            return See(f => !Shows(f, "bag")) || Until(f => !Shows(f, "bag"), () =>
            {
                // While the search field has the focus, the key is typed into it. A click beside the field ends that.
                if (again)
                {
                    using var frame = Frame();
                    if (vision.Find(frame, "bag") is not { } header) return;
                    click(new Point(frame.Width / 2 - (int)(60 * frame.Height / 1369.0), CrateVision.SearchField(frame, header).Y));
                }
                again = true;
                key('g');
            }, 2, 2000);
        }

        // Returns null once the filtered inventory is open and has stopped moving.
        string? OpenBag()
        {
            Point? previous = null;
            bool Settled(Mat frame)
            {
                var header = vision.Find(frame, "bag");
                bool settled = header.HasValue && previous.HasValue &&
                    Math.Abs(header.Value.X - previous.Value.X) <= 2 && Math.Abs(header.Value.Y - previous.Value.Y) <= 2;
                previous = header;
                return settled;
            }
            if (!Until(Settled, () => { if (See(f => !Shows(f, "bag"))) key('g'); }, 2, 2000))
                return "Inventory did not open after G. No equipment tool was selected.";
            if (Await(f => Shows(f, "search"), 300)) return null; // The game keeps the filter between openings.
            Point field;
            using (var frame = Frame())
            {
                var header = vision.Find(frame, "bag");
                if (header == null) return "Inventory disappeared before focusing search.";
                field = CrateVision.SearchField(frame, header.Value);
            }
            click(field);
            delay(250); // Field focus has no visible sign to wait for.
            replaceText(search, true);
            key('\r'); // Leaves the field, so that G closes the inventory again instead of being typed.
            return Await(f => Shows(f, "bag") && Shows(f, "search"), 3000) ? null : searchUnconfirmed;
        }

        // Returns null once the verified Yes button has closed the dialog.
        string? Confirm(bool thorough)
        {
            using (var frame = Frame()) click(new Point(frame.Width / 2, (int)(frame.Height * .576)));
            delay(150); // Field focus has no visible sign to wait for.
            replaceText(StackQuantityRequest, thorough);
            // Commit the field without confirming the open action.
            using (var frame = Frame()) click(new Point(frame.Width / 2, (int)(frame.Height * .40)));
            Point? yes = null;
            if (!Await(f => Shows(f, "dialog") && vision.QuantityPresent(f) && (yes = vision.Find(f, "yes")) != null, 2000))
                return $"The {(crates ? "crate " : "")}quantity field is blank or unreadable after requesting the full stack.";
            return Until(f => !Shows(f, "dialog"), () =>
            {
                // Never click where the button used to be.
                using var frame = Frame();
                if (Shows(frame, "dialog") && vision.QuantityPresent(frame) && vision.Find(frame, "yes") is { } button)
                {
                    observer?.Confirming(frame);
                    click(button);
                }
            }, 3, 2000) ? null : "Crate dialog remained open after three verified confirmation attempts.";
        }

        WorkflowResult GiveUp(string reason)
        {
            // Leave no dialog or inventory over the game.
            CloseDialog();
            CloseBag();
            return new(ActionOutcome.Unknown, reason);
        }

        // No mirrors Yes about the screen center.
        void CloseDialog() { using var frame = Frame(); if (Shows(frame, "dialog") && vision.Find(frame, "yes") is { } yes) click(new Point(frame.Width - yes.X, yes.Y)); }

        // A stopped run leaves its dialog open.
        if (See(f => Shows(f, "dialog")) && !Until(f => !Shows(f, "dialog"), CloseDialog))
            return new(ActionOutcome.Unknown, "Close the existing crate dialog before starting.");
        // A stack that cannot be opened stays in the inventory, so the next one is looked for after it.
        int opened = 0, failures = 0, unchanged = 0, skip = 0, openedThisPass = 0, wrongItems = 0;
        var skipped = new List<Mat>();
        Mat? cell = null; // The stack that is being opened.
        void Skip() { skip++; if (cell != null) skipped.Add(cell); cell = null; }
        bool verify = false; // The last stack's effect on the inventory has not been checked yet.
        Mat? contents = null;
        long stackStarted = clock.Timestamp;
        try
        {
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                string? problem = null;
                bool skips = false;
                if (See(f => Shows(f, "dialog"))) problem = Confirm(thorough: true); // Left open by the previous try.
                else
                {
                    progress?.Invoke(crates ? "Looking for crates in the inventory..." : $"Looking for \"{search}\" in the inventory...");
                    problem = OpenBag();
                    // Do not keep typing into a field that cannot be read back.
                    if (problem == searchUnconfirmed) return GiveUp(problem);
                    if (problem == null && verify)
                    {
                        // The server takes a moment to remove the opened stack.
                        bool changed = Await(f =>
                        {
                            using var now = vision.Contents(f);
                            return now != null && (contents == null || vision.ContentsChanged(contents, now));
                        }, 1500);
                        verify = false;
                        if (changed) unchanged = 0;
                        else
                        {
                            observer?.NotOpened();
                            opened--; openedThisPass--; Skip();
                            if (++unchanged >= MaximumFailures)
                                return GiveUp($"The game accepted {MaximumFailures} openings in a row, but the inventory did not change. Opened {opened} before that.");
                        }
                    }
                    if (problem == null && opened > 0) Look();
                    if (problem == null && opened >= limit)
                        return CloseBag() ? new(ActionOutcome.ConfirmedSuccess, $"Opened {opened} {noun}(s); inventory change confirmed", RewardClaimed: true)
                            : new(ActionOutcome.Unknown, $"Opened {opened} {noun}(s), but the inventory did not close.");
                    Point? target = null;
                    if (problem == null)
                    {
                        Point? Choose(Mat f) => failures == 1 && skip == 0 ? vision.Find(f, "item") ?? vision.Crate(f, skip)
                            : vision.Crate(f, skip) ?? (skip == 0 ? vision.Find(f, "item") : null);
                        if (!Await(f => (target = Choose(f)) != null, 1000))
                        {
                            // Results can appear late, so an empty grid has to stay empty.
                            if (Await(vision.Empty, 2000, 600))
                            {
                                if (opened > 0) Look();
                                return CloseBag() ? new(ActionOutcome.ConfirmedSuccess, $"Empty inventory and inventory closure visually confirmed; opened {opened} {noun}(s)", RewardClaimed: opened > 0)
                                    : new(ActionOutcome.Unknown, "Empty inventory detected, but inventory closure was not confirmed.");
                            }
                            // The game can sort the inventory again after an opening, and a slow moment can look like a
                            // stack that cannot be opened. So try the rest once more, but only after a pass that opened something.
                            if (skip > 0 && openedThisPass > 0)
                            {
                                skip = openedThisPass = 0;
                                foreach (var image in skipped) image.Dispose();
                                skipped.Clear();
                                continue;
                            }
                            if (skip > 0) return GiveUp($"Opened {opened} {noun}(s). {skip} could not be opened.");
                            problem = $"No recognizable {(crates ? "crate" : "item")} or verified empty result grid was found.";
                        }
                    }
                    if (problem == null)
                    {
                        contents?.Dispose();
                        cell?.Dispose();
                        using (var frame = Frame()) { contents = vision.Contents(frame); cell = CrateVision.Cell(frame, target!.Value); }
                        // Clicking a selected cell would deselect it.
                        if (!Until(f => vision.Selected(f, target!.Value), () => { if (See(f => !vision.Selected(f, target!.Value))) click(target!.Value); }, 2, 1000))
                        { problem = $"{(crates ? "Crate" : "Item")} selection was not confirmed."; skips = true; }
                    }
                    if (problem == null && !CloseBag()) problem = "Inventory did not close.";
                    if (problem == null)
                    {
                        progress?.Invoke($"Opening the selected {noun}...");
                        if (opened > 0) Look(); // Opening the dialog hides the last notification.
                        if (!Until(f => Shows(f, "dialog"), () => { using var frame = Frame(); click(new Point(frame.Width / 2, (int)(frame.Height * .65))); }, crates ? 3 : 2))
                        { problem = $"The selected {(crates ? "crate" : "item")} did not open a confirmation dialog."; skips = true; wrongItems++; }
                    }
                    problem ??= Confirm(thorough: false);
                }
                if (skips)
                {
                    // One kind of crate must not keep the others from being opened. Only the visible cells are tried, so this ends.
                    Skip();
                    failures = 0;
                    // A click with some items uses them up, so do not go through everything that the search happened to find.
                    if (!crates && opened == 0 && wrongItems >= MaximumWrongItems)
                        return GiveUp($"{problem} \"{search}\" does not seem to find items that can be opened, so the run ended before trying more of them.");
                    progress?.Invoke($"{problem} Going on with the next {noun}...");
                    continue;
                }
                if (problem != null)
                {
                    if (++failures >= MaximumFailures) return GiveUp(opened > 0 ? $"{problem} Opened {opened} {noun}(s) before that." : problem);
                    progress?.Invoke($"{problem} Trying again ({failures}/{MaximumFailures - 1})...");
                    continue;
                }
                failures = 0;
                opened++;
                openedThisPass++;
                observer?.Opened();
                verify = true;
                progress?.Invoke($"Opened {noun} {opened} in {clock.ElapsedMilliseconds(stackStarted) / 1000:F1}s");
                stackStarted = clock.Timestamp;
            }
        }
        finally
        {
            if (skipped.Count > 0) observer?.Skipped(skipped);
            contents?.Dispose(); cell?.Dispose();
            foreach (var image in skipped) image.Dispose();
        }
    }
}
