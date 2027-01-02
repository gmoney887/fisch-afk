using System.Globalization;
using System.IO;
using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>
/// Reads the billboard over the held item (modifier line, name, "1.2Kg") by drawing the known
/// words in the game's own typeface and matching them. Every billboard letter is one fill inside
/// a black outline, so the match compares a letter's inside with its own outline: the colour does
/// not matter, down to a near-black "Mourned". The NPC's dialogue in front of the line is left out.
/// </summary>
internal sealed class BillboardReader : IDisposable
{
    // Printable ASCII in Source Sans Pro Bold, then Bold Italic: 48 px glyphs in 72x84 cells.
    private const int Cell = 72, CellHeight = 84, Columns = 16, Baseline = 60, Margin = 12, EmSize = 48;
    private static readonly double[][] Advances = new[]
    {
        "9.59 16.31 25.78 25.34 25.34 41.14 32.02 14.41 16.52 16.52 21.94 25.34 14.41 15.94 14.41 16.27 25.34 25.34 25.34 25.34 25.34 25.34 25.34 25.34 25.34 25.34 14.41 14.41 25.34 25.34 25.34 22.22 43.34 27.5 29.05 27.94 30.48 26.3 25.16 30.62 32.36 14.45 24.44 29.47 24.86 36.58 31.92 32.83 28.61 32.83 29.42 26.69 26.69 31.92 26.69 39.03 27.22 25.2 25.97 16.52 16.27 16.52 25.34 24.0 26.64 25.3 27.5 22.42 27.5 24.86 16.38 25.62 27.41 13.25 13.34 26.3 13.73 41.14 27.45 26.64 27.5 27.5 19.11 21.27 18.39 27.27 25.11 37.25 24.67 25.02 22.08 16.52 12.86 16.52 25.34",
        "9.59 15.89 24.48 24.28 24.44 39.8 30.39 13.97 15.8 15.89 21.03 24.44 13.97 15.36 13.97 15.8 24.44 24.44 24.44 24.44 24.44 24.44 24.44 24.44 24.44 24.44 13.97 13.97 24.44 24.44 24.44 21.31 41.56 26.3 28.98 27.22 29.56 25.3 24.19 29.33 31.3 14.11 23.56 28.98 24.0 35.52 30.86 31.69 27.98 31.69 28.61 25.39 25.53 30.86 26.59 38.11 26.55 24.44 25.2 15.84 15.8 15.84 24.28 23.09 25.62 26.5 26.55 21.27 26.2 23.81 15.7 26.2 26.25 12.72 12.81 25.2 13.2 39.7 26.5 25.58 26.55 26.5 18.44 20.36 17.61 26.16 23.95 35.91 23.52 23.95 21.27 15.75 12.23 15.89 24.44"
    }.Select(line => line.Split(' ').Select(a => double.Parse(a, CultureInfo.InvariantCulture)).ToArray()).ToArray();
    private static readonly HashSet<string> Italic = new(StringComparer.OrdinalIgnoreCase) { "Shiny", "Sparkling", "Alpha" };
    private static readonly string[] AttributeWords = { "Big", "Giant", "Shiny", "Sparkling" };
    private static readonly string[] Attributes = { "", "Big ", "Giant ", "Shiny ", "Sparkling ", "Shiny Sparkling ", "Big Shiny ", "Big Sparkling ",
        "Giant Shiny ", "Giant Sparkling ", "Big Shiny Sparkling ", "Giant Shiny Sparkling " };

    // Scores are correlations. Over the saved captures a right line scored .52 to .92, and any line on
    // an item without modifiers at most .2.
    private const double NameScore = .55, LineScore = .42, TargetLead = .1, OtherLead = .15,
        SpelledScore = .5, SpelledLead = .2;

    internal enum Outcome
    {
        /// <summary>The item's name or weight was not found: nothing is known.</summary>
        NotFound,
        /// <summary>The item has no modifier line.</summary>
        Plain,
        /// <summary>The line reads, and the wanted mutation is not on it.</summary>
        Other,
        /// <summary>The wanted mutation is on the line.</summary>
        Target,
        /// <summary>There is a modifier line, but it can't be told what it says.</summary>
        Unsure
    }
    internal readonly record struct Reading(Outcome Outcome, string Line, string Note);

    private readonly record struct Hit(double Score, double X, double Y, double Size);
    private sealed record Template(Mat Fill, Mat FillSquared, Mat Cover, double CoverArea, double CenterX, double BaseY) : IDisposable
    {
        public void Dispose() { Fill.Dispose(); FillSquared.Dispose(); Cover.Dispose(); }
    }
    private sealed class Layer : IDisposable
    {
        internal readonly Mat Seen, Light, LightSquared;
        // How bright each pixel is (the strongest channel), counted only where 'seen' is set.
        internal Layer(Mat value, Mat? hidden)
        {
            Seen = new Mat(value.Size(), MatType.CV_32FC1, Scalar.All(1));
            if (hidden != null) Seen.SetTo(Scalar.All(0), hidden);
            Light = new Mat(); LightSquared = new Mat();
            Cv2.Multiply(value, Seen, Light);
            Cv2.Multiply(Light, value, LightSquared);
        }
        public void Dispose() { Seen.Dispose(); Light.Dispose(); LightSquared.Dispose(); }
    }

    // How bright each pixel is, once as it is and once without the NPC's dialogue.
    private sealed class Layers : IDisposable
    {
        internal readonly Layer Whole, Clear;
        internal Layers(Mat frame)
        {
            using var hsv = new Mat();
            Cv2.CvtColor(frame, hsv, ColorConversionCodes.BGR2HSV);
            using var value = new Mat();
            Cv2.ExtractChannel(hsv, value, 2);
            value.ConvertTo(value, MatType.CV_32FC1, 1 / 255.0);
            // White options with cream numbers, and their soft edges.
            using var white = new Mat();
            using var cream = new Mat();
            using var dialogue = new Mat();
            Cv2.InRange(hsv, new Scalar(0, 0, 190), new Scalar(180, 45, 255), white);
            Cv2.InRange(hsv, new Scalar(15, 30, 200), new Scalar(35, 140, 255), cream);
            Cv2.BitwiseOr(white, cream, dialogue);
            using (var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3))) Cv2.Dilate(dialogue, dialogue, kernel);
            Whole = new Layer(value, null);
            Clear = new Layer(value, dialogue);
        }
        public void Dispose() { Whole.Dispose(); Clear.Dispose(); }
    }

    private readonly string _item;
    private readonly string[] _wanted;
    private const int ReferenceHeight = 1369;
    private readonly double _enlarge;
    private readonly Mat _glyphs;
    private readonly string[] _known, _lines, _wantedLines;
    private Hit? _lastName;
    private string _lastLine = "";

    /// <param name="known">The mutations to look for besides the wanted one; any other is spelled out.</param>
    internal BillboardReader(string item, string mutation, int windowHeight, string[]? known = null)
    {
        _known = known ?? AppraisalWorkflow.Modifiers;
        // Everything is measured at the size of the reference window. Letters in a smaller one are
        // only a few pixels tall: enlarged, they can be lined up to a fraction of a pixel.
        _enlarge = Math.Clamp(ReferenceHeight / (double)Math.Max(1, windowHeight), 1, 3);
        _item = Drawable(item);
        _wanted = AppraisalWorkflow.Wanted(mutation).Select(Drawable).Where(w => w.Length > 0).Select(w =>
            _known.FirstOrDefault(k => k.Equals(w, StringComparison.OrdinalIgnoreCase)) ?? char.ToUpperInvariant(w[0]) + w[1..]).ToArray();
        using var stream = typeof(BillboardReader).Assembly.GetManifestResourceStream("FischMacroCS.Assets.Workflows.appraise-glyphs.png")
            ?? throw new InvalidOperationException("Missing appraisal glyphs.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        _glyphs = Cv2.ImDecode(bytes.ToArray(), ImreadModes.Grayscale);

        bool Wants(string line) => _wanted.Any(w => (" " + line + " ").Contains(" " + w + " ", StringComparison.OrdinalIgnoreCase));
        var all = Attributes.SelectMany(a => _known.Except(AttributeWords).Concat(_wanted).Append("")
            .Select(m => (a + m).Trim())).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _wantedLines = all.Where(Wants).ToArray();
        _lines = all.Where(l => !Wants(l)).ToArray();
    }

    private static string Drawable(string text) =>
        string.Join(" ", new string(text.Where(c => c is >= ' ' and <= '~').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <param name="center">Where the middle of the game window lies in the frame.</param>
    internal Reading Read(Mat frame, double center, CancellationToken cancellation)
    {
        if (_item.Length < 3 || _wanted.Length == 0) return new(Outcome.NotFound, "", "nothing to draw");
        if (_enlarge <= 1.01) return ReadEnlarged(frame, center, cancellation);
        using var enlarged = new Mat();
        Cv2.Resize(frame, enlarged, default, _enlarge, _enlarge, InterpolationFlags.Cubic);
        return ReadEnlarged(enlarged, center * _enlarge, cancellation);
    }

    private Reading ReadEnlarged(Mat frame, double center, CancellationToken cancellation)
    {
        Hit name;
        using (var layers = new Layers(frame))
        {
            if (FindName(layers.Whole, center) is not Hit found)
            {
                _lastName = null;
                return new(Outcome.NotFound, "", "name not matched");
            }
            _lastName = name = found;
            cancellation.ThrowIfCancellationRequested();
            if (name.Size >= 36) return ReadAround(layers, name, cancellation);
        }
        // With the camera far back the weight is only a few pixels tall. Read the part around the name enlarged.
        double zoom = Math.Min(3, 48 / name.Size);
        var part = new Rect((int)(center - 9 * name.Size), (int)(name.Y - 3 * name.Size), (int)(18 * name.Size), (int)(5 * name.Size))
            & new Rect(0, 0, frame.Width, frame.Height);
        using var around = new Mat(frame, part);
        using var closer = new Mat();
        Cv2.Resize(around, closer, default, zoom, zoom, InterpolationFlags.Cubic);
        using var near = new Layers(closer);
        return ReadAround(near, new(name.Score, (name.X - part.X) * zoom, (name.Y - part.Y) * zoom, name.Size * zoom), cancellation);
    }

    private Reading ReadAround(Layers layers, Hit name, CancellationToken cancellation)
    {
        // The weight's size against the name's, and how far below it lies, are the same at any distance.
        // A short name is drawn the largest: .27 for "Opal", .31 for "Driftwood" and .5 for the longest.
        var weight = Best(Enumerable.Range(0, 37).Select(i => name.Size * (.2 + .01 * i)), size =>
            Match(layers.Whole, "Kg", size, name.X + 1.6 * size, name.Y - .33 * name.Size + 2.85 * size, (int)(1.7 * size), (int)Math.Ceiling(.55 * size)));
        string note = $"name {name.Score:0.00} size {name.Size:0.0} at {name.X:0},{name.Y:0}; Kg {weight.Score:0.00} size {weight.Size:0.0}";
        if (weight.Score < NameScore) return new(Outcome.NotFound, "", note);
        cancellation.ThrowIfCancellationRequested();

        // A modifier line takes room from the name, which then sits closer to the weight. Measured
        // from the middle of the name in units of the weight's size: 3.0 to 3.3 on every saved item
        // without modifiers, 2.3 to 2.7 with them, at any camera distance and for any item.
        double gap = (weight.Y - name.Y + .33 * name.Size) / weight.Size;
        bool plain = gap >= 2.95;
        note += $"; gap {gap:0.00}";

        // The line is sized like the name, except that a long name is shrunk to fit; then the weight tells.
        bool longName = weight.Size / name.Size > .45;
        // Its distance from the name gives the weight's size better than its few pixels do.
        double unit = plain ? weight.Size : gap * weight.Size / 2.55;
        double lineSize = longName ? unit * 1.39 : name.Size * .53;
        double lineY = longName ? weight.Y - 4.2 * unit : name.Y - .965 * name.Size;
        int slack = Math.Max(2, (int)Math.Round(.05 * name.Size));
        double[] coarse = { -.03, 0, .03 };

        double WordScore(string word, double size, double x, int rangeX) => cancellation.IsCancellationRequested ? -1 :
            // White or cream words look like dialogue themselves, so also match without leaving it
            // out. The dialogue can pass for a short word there: ask for more.
            Math.Max(Match(layers.Clear, word, size, x, lineY, rangeX, slack).Score,
                Match(layers.Whole, word, size, x, lineY, rangeX, slack).Score - .15);
        double Score(string line, double size)
        {
            // Each word has a colour of its own, so each is matched by itself at its place in the line.
            // One word that does not fit speaks against the line, however well the others do.
            var words = Words(line).Select(w => WordScore(w.Word, size, name.X + w.Middle * size / EmSize, 2)).ToArray();
            return (words.Average() + words.Min()) / 2;
        }
        (double Score, string Line) Finest(IEnumerable<string> lines, int keep) => lines.AsParallel()
            .Select(l => (Score: coarse.Max(d => Score(l, lineSize * (1 + d))), Line: l)).OrderByDescending(s => s.Score).Take(keep).ToArray()
            .AsParallel().Select(s => (Enumerable.Range(-6, 13).Max(i => Score(s.Line, lineSize * (1 + .01 * i))), s.Line)).DefaultIfEmpty((-1, "")).Max();

        // Without a modifier line this only double-checks. With many wanted mutations, the words alone will do:
        // five in six rolls are plain, and every line drawn slows them down.
        var wanted = Finest(plain && _wanted.Length > 1 ? _wanted : _wantedLines, 4);
        (double Score, string Line) other = (-1, "");
        // Each result is looked at several times: try what the last look read before everything else.
        // The wanted mutation has been tried above either way.
        if (!plain && _lastLine.Length > 0) other = Finest(new[] { _lastLine }, 1);
        if (!plain && (other.Score < .5 || other.Score < wanted.Score + .2))
        {
            // Most results are a single word. Try the longer lines only when no single word fits well,
            // and then with the words that fit best anywhere on the line.
            other = Finest(_lines.Where(l => !l.Contains(' ') || _known.Contains(l)), 6);
            if (other.Score < .6 || AttributeWords.Contains(other.Line))
            {
                var likely = _lines.Where(l => !l.Contains(' ') && !AttributeWords.Contains(l)).ToArray().AsParallel()
                    .Select(w => (Score: coarse.Max(d => WordScore(w, lineSize * (1 + d), name.X, (int)(5 * lineSize))), Word: w))
                    .OrderByDescending(s => s.Score).Take(8).Select(s => s.Word).ToHashSet();
                other = new[] { other, Finest(_lines.Where(l => l.Contains(' ') &&
                    (likely.Contains(l.Split(' ')[^1]) || AttributeWords.Contains(l.Split(' ')[^1]))), 8) }.Max();
            }
        }
        cancellation.ThrowIfCancellationRequested();
        note += $"; wanted \"{wanted.Line}\" {wanted.Score:0.00}, other \"{other.Line}\" {other.Score:0.00}";

        if (wanted.Score >= LineScore && wanted.Score >= other.Score + TargetLead) return new(Outcome.Target, wanted.Line, note);
        if (plain && wanted.Score < LineScore) return new(Outcome.Plain, "", note);
        // A weaker reading will do when the wanted mutation fits much worse still.
        if (other.Score >= LineScore && other.Score >= wanted.Score + OtherLead ||
            other.Score >= .35 && other.Score >= wanted.Score + .2)
        {
            _lastLine = other.Line;
            return new(Outcome.Other, other.Line, note);
        }
        // New mutations turn up with every event. One that is not in the list still says that it is not
        // the wanted one when its letters read clearly.
        (double Score, string Line) spelled = (-1, "");
        if (!plain)
        {
            // A part of a word fits as well as the whole: the longer one counts.
            var spellings = new[] { -.03, 0, .03 }.AsParallel().SelectMany(d => Spell(layers, name.X, lineY, lineSize * (1 + d), slack)).Distinct().ToArray();
            spelled = spellings.AsParallel().Select(l => Finest(new[] { l }, 1)).OrderByDescending(f => (f.Score - .35) * Words(f.Line).Sum(w => Width(w.Word)))
                .FirstOrDefault((-1, ""));
        }
        cancellation.ThrowIfCancellationRequested();
        note += $", spelled \"{spelled.Line}\" {spelled.Score:0.00}";
        if (spelled.Score >= SpelledScore && spelled.Score >= wanted.Score + SpelledLead && !spelled.Line.Split(' ').Any(w => _wanted.Any(m => AppraisalWorkflow.NearMutation(w, m))))
        {
            _lastLine = spelled.Line;
            return new(Outcome.Other, spelled.Line, note);
        }
        return new(Outcome.Unsure, "", note);
    }

    // The likeliest spellings of a line, one letter at a time: a capital and small letters, perhaps after
    // the attributes, with the whole line centred on the name.
    private string[] Spell(Layers layers, double center, double baseY, double size, int slack)
    {
        double scale = size / EmSize;
        int left = (int)(center - 7 * size), width = (int)(14 * size);
        // How well each letter fits with its middle at each pixel.
        var letters = Enumerable.Range('A', 26).Concat(Enumerable.Range('a', 26)).Select(i => (char)i).ToArray();
        var fits = letters.AsParallel().AsOrdered().Select(c =>
        {
            var fit = Enumerable.Repeat(-1.0, width).ToArray();
            foreach (var (layer, less) in new[] { (layers.Clear, 0.0), (layers.Whole, .15) })
            {
                using var t = Render(c.ToString(), size);
                using var scores = t == null ? null : Scores(layer, t, left + width / 2.0, baseY, width / 2, slack, out _);
                if (t == null || scores == null) continue;
                using var best = new Mat();
                Cv2.Reduce(scores, best, ReduceDimension.Row, ReduceTypes.Max, -1);
                int first = Math.Max(0, (int)Math.Round(left + width / 2.0 - t.CenterX) - width / 2);
                for (int x = 0; x < best.Cols; x++)
                {
                    int middle = (int)Math.Round(first + x + t.CenterX) - left;
                    if (middle >= 0 && middle < width) fit[middle] = Math.Max(fit[middle], best.At<float>(0, x) - less);
                }
            }
            return fit;
        }).ToArray();
        var advance = letters.Select(c => Advances[0][c - ' '] * scale).ToArray();
        var found = new List<(double Score, string Line)>();
        foreach (string attribute in Attributes)
        {
            double before = attribute.Length == 0 ? 0 : (attribute.Split(' ', StringSplitOptions.RemoveEmptyEntries).Sum(w => Width(w) + Advances[0][0])) * scale;
            for (int start = 0; start < width; start++)
            {
                // The line runs as far right of the middle as it starts left of it.
                int end = (int)Math.Round(2 * (center - left) - (start - before));
                if (end - start < 2 * size * .5 || end >= width) continue;
                var total = new double[end - start + 1];
                var from = new (int At, int Letter)[end - start + 1];
                Array.Fill(total, double.NegativeInfinity);
                total[0] = 0;
                for (int at = 0; at < end - start; at++)
                {
                    if (double.IsNegativeInfinity(total[at])) continue;
                    for (int i = at == 0 ? 0 : 26; i < (at == 0 ? 26 : 52); i++)
                        for (int off = 0; off <= 1; off++)
                        {
                            int next = at + (int)advance[i] + off, middle = start + at + (int)Math.Round(advance[i] / 2);
                            if (next > end - start || middle >= width) continue;
                            double sum = total[at] + fits[i][middle] * (next - at) - .05 * size;
                            if (sum > total[next]) { total[next] = sum; from[next] = (at, i); }
                        }
                }
                int last = end - start;
                if (double.IsNegativeInfinity(total[last])) continue;
                string word = "";
                for (int at = last; at > 0; at = from[at].At) word = letters[from[at].Letter] + word;
                if (word.Length >= 4) found.Add((total[last] - .45 * last, attribute + word));
            }
        }
        return found.OrderByDescending(f => f.Score).Take(12).Select(f => f.Line).ToArray();
    }

    private static double Width(string word) => word.Sum(c => Advances[Italic.Contains(word) ? 1 : 0][c - ' ']);

    // The words of a line, with where the middle of each lies from the middle of the line at 48 px.
    private static (string Word, double Middle)[] Words(string line)
    {
        var words = line.Split(' ');
        double at = -(words.Sum(Width) + (words.Length - 1) * Advances[0][0]) / 2;
        return words.Select(w =>
        {
            double middle = at + Width(w) / 2;
            at += Width(w) + Advances[0][0];
            return (w, middle);
        }).ToArray();
    }

    private static Hit Best(IEnumerable<double> sizes, Func<double, Hit> match) =>
        sizes.AsParallel().Select(match).DefaultIfEmpty(new Hit(-1, 0, 0, 0)).MaxBy(h => h.Score);

    // The name stays put while rolling, but shrinks by a ninth when a modifier line joins it.
    private Hit? FindName(Layer layer, double center)
    {
        Hit Around(Hit near, double low, double high, double step, int dy) => Best(
            Enumerable.Range(0, (int)Math.Round((high - low) / step) + 1).Select(i => near.Size * (low + step * i)),
            size => Match(layer, _item, size, center, near.Y, Slack(size), dy));
        int Slack(double size) => Math.Max(3, (int)(.12 * size));

        if (_lastName is Hit last)
        {
            var again = Around(last, .85, 1.18, .03, (int)Math.Ceiling(.3 * last.Size));
            if (again.Score >= .3) again = Around(again, .97, 1.03, .01, 2);
            if (again.Score >= NameScore) return again;
        }
        int height = layer.Seen.Rows, top = (int)(.03 * ReferenceHeight);
        var rough = Best(Enumerable.Range(0, 47).Select(i => .0088 * ReferenceHeight * Math.Pow(1.05, i)),
            size => Match(layer, _item, size, center, (top + height) / 2.0, Slack(size), (height - top) / 2));
        if (rough.Score < .3) return null;
        var fine = Around(rough, .95, 1.05, .01, 4);
        return fine.Score >= NameScore ? fine : null;
    }

    // Correlates the drawn line with the picture over the letters and their outline only, at each
    // place within (rangeX, rangeY) of the expected one.
    private Hit Match(Layer layer, string line, double size, double centerX, double baseY, int rangeX, int rangeY)
    {
        var none = new Hit(-1, 0, 0, size);
        using var t = Render(line, size);
        if (t == null) return none;
        using var score = Scores(layer, t, centerX, baseY, rangeX, rangeY, out var area);
        if (score == null) return none;
        Cv2.MinMaxLoc(score, out _, out double best, out _, out var at);
        return best <= -1 ? none : new(best, area.X + at.X + t.CenterX, area.Y + at.Y + t.BaseY, size);
    }

    // The correlation at each of those places, or -1 where the dialogue hides too much.
    private static Mat? Scores(Layer layer, Template t, double centerX, double baseY, int rangeX, int rangeY, out Rect area)
    {
        area = new Rect((int)Math.Round(centerX - t.CenterX) - rangeX, (int)Math.Round(baseY - t.BaseY) - rangeY,
            t.Fill.Width + 2 * rangeX, t.Fill.Height + 2 * rangeY) & new Rect(0, 0, layer.Seen.Width, layer.Seen.Height);
        if (area.Width < t.Fill.Width || area.Height < t.Fill.Height) return null;
        using var seen = new Mat(layer.Seen, area);
        using var light = new Mat(layer.Light, area);
        using var lightSquared = new Mat(layer.LightSquared, area);
        // MatchTemplate is slow for a template nearly as large as the image (3 ms): the few places a
        // line can be in are summed one by one instead.
        int across = area.Width - t.Fill.Width + 1, down = area.Height - t.Fill.Height + 1;
        Mat Sum(Mat image, Mat template)
        {
            var sum = new Mat(down, across, MatType.CV_32FC1);
            if (across * down > 60) Cv2.MatchTemplate(image, template, sum, TemplateMatchModes.CCorr);
            else
                for (int y = 0; y < down; y++)
                    for (int x = 0; x < across; x++)
                        using (var place = new Mat(image, new Rect(x, y, template.Width, template.Height)))
                            sum.Set(y, x, (float)place.Dot(template));
            return sum;
        }
        using var n = Sum(seen, t.Cover);
        using var g = Sum(light, t.Cover);
        using var gg = Sum(lightSquared, t.Cover);
        using var f = Sum(seen, t.Fill);
        using var ff = Sum(seen, t.FillSquared);
        using var fg = Sum(light, t.Fill);
        using var enough = new Mat();
        Cv2.Compare(n, Scalar.All(.3 * t.CoverArea), enough, CmpTypes.GE);
        if (Cv2.CountNonZero(enough) == 0) return null;
        Cv2.Add(n, Scalar.All(1e-3), n);
        // (fg - f g / n) / sqrt((ff - f f / n) (gg - g g / n + noise n))
        using var product = new Mat();
        using var covariance = new Mat();
        using var fillVariance = new Mat();
        using var lightVariance = new Mat();
        using var noise = new Mat();
        Cv2.Multiply(f, g, product); Cv2.Divide(product, n, product); Cv2.Subtract(fg, product, covariance);
        Cv2.Multiply(f, f, product); Cv2.Divide(product, n, product); Cv2.Subtract(ff, product, fillVariance);
        Cv2.Multiply(g, g, product); Cv2.Divide(product, n, product); Cv2.Subtract(gg, product, lightVariance);
        n.ConvertTo(noise, MatType.CV_32FC1, .0004);
        Cv2.Add(lightVariance, noise, lightVariance);
        Cv2.Multiply(fillVariance, lightVariance, product);
        Cv2.Add(product, Scalar.All(1e-6), product);
        Cv2.Sqrt(product, product);
        var score = new Mat();
        Cv2.Divide(covariance, product, score);
        using var hidden = new Mat();
        Cv2.BitwiseNot(enough, hidden);
        score.SetTo(Scalar.All(-1), hidden);
        return score;
    }

    private Template? Render(string line, double size)
    {
        if (size < 5) return null;
        double end = 0;
        var places = new List<(double X, int Font, int Glyph)>();
        foreach (string word in line.Split(' '))
        {
            if (places.Count > 0) end += Advances[0][0];
            int font = Italic.Contains(word) && !line.Equals(_item, StringComparison.Ordinal) ? 1 : 0;
            foreach (char c in word) { places.Add((end, font, c - ' ')); end += Advances[font][c - ' ']; }
        }
        int width = (int)Math.Ceiling(end) + 2 * Margin;
        using var ink = new Mat(CellHeight, width + Cell, MatType.CV_8UC1, Scalar.All(0));
        foreach (var (x, font, glyph) in places)
        {
            using var target = new Mat(ink, new Rect((int)Math.Round(x), 0, Cell, CellHeight));
            using var source = new Mat(_glyphs, new Rect(glyph % Columns * Cell, (font * 6 + glyph / Columns) * CellHeight, Cell, CellHeight));
            Cv2.Add(target, source, target); // Glyphs barely touch. Cv2.Max takes 0.5 ms here.
        }
        using var drawn = new Mat(ink, new Rect(0, 0, width, CellHeight));
        using var outlined = new Mat();
        using (var kernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(5, 5))) Cv2.Dilate(drawn, outlined, kernel);
        double scale = size / EmSize;
        var small = new Size(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(CellHeight * scale)));
        using var fill = new Mat();
        using var cover = new Mat();
        Cv2.Resize(drawn, fill, small, 0, 0, InterpolationFlags.Area);
        Cv2.Resize(outlined, cover, small, 0, 0, InterpolationFlags.Area);
        // Only pixels wholly inside the outline: a bright background showing through its edge would
        // outweigh dark letters.
        Cv2.Threshold(cover, cover, 245, 255, ThresholdTypes.Binary);
        var box = Cv2.BoundingRect(cover);
        if (box.Width < 3 || box.Height < 3) return null;
        Cv2.BitwiseAnd(fill, cover, fill);
        var fillPart = new Mat();
        var coverPart = new Mat();
        var squared = new Mat();
        using (var part = new Mat(fill, box)) part.ConvertTo(fillPart, MatType.CV_32FC1, 1 / 255.0);
        using (var part = new Mat(cover, box)) part.ConvertTo(coverPart, MatType.CV_32FC1, 1 / 255.0);
        Cv2.Multiply(fillPart, fillPart, squared);
        return new(fillPart, squared, coverPart, Cv2.Sum(coverPart).Val0, small.Width / 2.0 - box.X, Baseline * scale - box.Y);
    }

    public void Dispose() => _glyphs.Dispose();
}
