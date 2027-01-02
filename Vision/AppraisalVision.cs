using System.IO;
using System.Text.RegularExpressions;
using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Vision;

internal sealed class AppraisalVision : IDisposable
{
    private readonly Func<Rect, Mat> _capture;
    private readonly int _width, _height;
    private readonly string _item, _mutation;
    private string Wanted => string.Join(" or ", AppraisalWorkflow.Wanted(_mutation).Select(m => $"\"{m}\""));
    private readonly CancellationToken _cancellation;
    private readonly AppraisalTextReader _reader = new();
    private readonly Dictionary<string, Mat> _templates = new();
    private readonly Dictionary<(string, int), Mat> _scaled = new();
    private readonly Dictionary<string, int> _lastWidth = new();
    // What the last unreadable look at the held item saw, kept for the failure report.
    private readonly List<string> _notes = new();
    private Mat? _lastHeld;
    private readonly BillboardReader _billboard;
    private bool _billboardSeen;
    internal string LastProblem { get; private set; } = "";
    internal IReadOnlyList<string> Notes => _notes;

    internal AppraisalVision(int width, int height, string item, string mutation, Func<Rect, Mat> capture, CancellationToken cancellation)
    {
        _width = width; _height = height; _item = item; _mutation = mutation;
        _capture = capture; _cancellation = cancellation;
        _billboard = new BillboardReader(item, mutation, height);
        foreach (string name in new[] { "again", "again-large", "held-driftwood", "held-driftwood-mutated", "poisoned", "weight" })
        {
            using var stream = typeof(AppraisalVision).Assembly.GetManifestResourceStream(
                $"FischMacroCS.Assets.Workflows.appraise-{name}.png") ?? throw new InvalidOperationException("Missing appraisal template: " + name);
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            using var color = Cv2.ImDecode(bytes.ToArray(), ImreadModes.Color);
            _templates[name] = Mask(color, name);
        }
    }

    private static Mat Mask(Mat image, string name)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(image, hsv, ColorConversionCodes.BGR2HSV);
        var result = new Mat();
        if (name.StartsWith("held-driftwood", StringComparison.Ordinal))
            Cv2.InRange(hsv, new Scalar(0, 0, 114), new Scalar(180, 72, 174), result);
        else if (name == "poisoned")
            Cv2.InRange(hsv, new Scalar(125, 96, 65), new Scalar(143, 158, 178), result);
        else
            Cv2.InRange(hsv, new Scalar(0, 0, 180), new Scalar(180, 68, 255), result);
        return result;
    }

    private Rect? Match(Mat region, string name, bool everyWidth = false)
    {
        using var mask = Mask(region, name);
        var source = _templates[name];
        // Roblox dialogue scales with viewport size. Backpack and notice text can also retain native sizing.
        var widths = new List<int>();
        if (_lastWidth.TryGetValue(name, out int last)) widths.Add(last);
        widths.Add(source.Width);
        int referenceHeight = name is "again-large" or "held-driftwood-mutated" or "poisoned" ? 1369 : 600;
        foreach (double factor in new[] { 1.0, .98, 1.02, .95, 1.05, .90, 1.10, .85, 1.15, .80, 1.20, .75, 1.25 })
            widths.Add((int)Math.Round(source.Width * _height / referenceHeight * factor));
        // The Kg line is a world billboard: it shrinks as the camera pulls back.
        if (everyWidth)
            for (int w = 8; w <= source.Width * _height / referenceHeight * 1.25; w++) widths.Add(w);
        Rect? best = null;
        double bestScore = .73;
        foreach (int w in widths.Distinct())
        {
            int h = (int)Math.Round(source.Height * w / (double)source.Width);
            if (w < 5 || h < 4 || w > region.Width || h > region.Height) continue;
            if (!_scaled.TryGetValue((name, w), out var template))
            {
                template = new Mat();
                Cv2.Resize(source, template, new Size(w, h));
                _scaled[(name, w)] = template;
            }
            using var scores = new Mat();
            Cv2.MatchTemplate(mask, template, scores, TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(scores, out _, out double score, out _, out var location);
            if (score <= bestScore) continue;
            bestScore = score;
            best = new Rect(location, new Size(w, h));
            if (name != "weight" || score > .98) break;
        }
        if (best.HasValue) _lastWidth[name] = best.Value.Width;
        return best;
    }

    private Rect Clip(int x, int y, int width, int height) =>
        new Rect(x, y, width, height) & new Rect(0, 0, _width, _height);
    private int H(double fraction) => (int)Math.Round(_height * fraction);

    private static readonly Regex CashAmount = new(@"(?<![\d,])(?<value>\d{1,3}(?:,\d{3})+|\d+)\s*C\s*[$S]", RegexOptions.IgnoreCase);
    private static long? Amount(string text)
    {
        var match = CashAmount.Match(text);
        return match.Success && long.TryParse(match.Groups["value"].Value.Replace(",", ""), out long value) ? value : null;
    }

    // OCR can lose the end of "again? [5 C$]": then the number after the question is the price.
    private static readonly Regex PriceAfterQuestion = new(@"gain\W*(?<value>\d{1,3}(?:,\d{3})+|\d+)", RegexOptions.IgnoreCase);
    internal static long? Price(string text) => Amount(text) ??
        (PriceAfterQuestion.Match(text) is { Success: true } match && long.TryParse(match.Groups["value"].Value.Replace(",", ""), out long value) ? value : null);

    internal AppraisalBalance? Balance()
    {
        var box = Clip(_width - H(.51), H(.915), H(.51), _height - H(.915));
        using var frame = _capture(box);
        using var hsv = new Mat();
        using var cash = new Mat();
        Cv2.CvtColor(frame, hsv, ColorConversionCodes.BGR2HSV);
        // The HUD's cash ink is cream (255,253,228). Keep solid strokes independent
        // of the moving game world behind the translucent HUD.
        Cv2.InRange(hsv, new Scalar(15, 10, 240), new Scalar(42, 55, 255), cash);
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(9, H(.019)), 3));
        using var joined = new Mat();
        Cv2.MorphologyEx(cash, joined, MorphTypes.Close, kernel);
        Cv2.FindContours(joined, out Point[][] groups, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var row = groups.Select(Cv2.BoundingRect).Where(r => r.Width >= 3 * r.Height && r.Height >= H(.009)
            && frame.Width - r.Right < H(.08)).OrderByDescending(r => r.Bottom).FirstOrDefault();
        if (row.Width < 4) return null;
        using var glyphs = new Mat(cash, row);
        int inkCount = Cv2.CountNonZero(glyphs);
        if (inkCount < 20) return null;
        using var fixedPosition = new Mat(frame.Size(), MatType.CV_8UC1, Scalar.All(0));
        using (var target = new Mat(fixedPosition, row)) glyphs.CopyTo(target);
        fixedPosition.GetArray(out byte[] pixels);
        return new AppraisalBalance(fixedPosition.Width, pixels, inkCount);
    }
    private Mat? _lastChoice;
    private readonly List<string> _choiceNotes = new();

    internal AppraisalQuote? Choice()
    {
        var box = Clip(_width / 2 - H(.06), H(.40), H(1.0), H(.16));
        using var frame = _capture(box);
        _lastChoice?.Dispose();
        _lastChoice = frame.Clone();
        _choiceNotes.Clear();
        _choiceNotes.Add($"choice box {box}");
        if (Option(frame, box, 0, out int leftover) is AppraisalQuote quote) return quote;
        // Right after a roll OCR can return the leftover line alone: look again below it.
        return leftover > 0 && leftover < frame.Height / 2 ? Option(frame, box, leftover, out _) : null;
    }

    // The option just picked stays on screen for some seconds as the player's own line, with the same
    // words, and clicking it does nothing. It is centred in the window, so its "appraise" starts left
    // of the middle; the menu's options start at the middle. leftover: where such a line ends.
    private AppraisalQuote? Option(Mat picture, Rect box, int top, out int leftover)
    {
        leftover = 0;
        box = new Rect(box.X, box.Y + top, box.Width, box.Height - top);
        using var frame = new Mat(picture, new Rect(0, top, box.Width, box.Height));
        int middle = _width / 2 - box.X;
        foreach (var line in _reader.Read(frame, Math.Clamp(1800.0 / _height, 1, 3), _cancellation))
        {
            string text = string.Join(" ", line.Select(w => w.Text));
            _choiceNotes.Add("choice ocr: " + string.Join(" | ", line.Select(w => $"{w.Text}@{w.Bounds}")));
            // The NPC's previous sentence can sit behind this option, so match loosely:
            // the line that says "apprais..." and "again", not "How does 'appraising' work?".
            string flat = text.ToLowerInvariant();
            if (!flat.Contains("apprais") || !(flat.Contains("again") || flat.Contains("agai") || flat.Contains("gain")) ||
                flat.Contains("work") || flat.Contains("how"))
                continue;
            long? cost = Price(text);
            var word = line.FirstOrDefault(w => w.Text.Contains("apprais", StringComparison.OrdinalIgnoreCase))
                ?? line.FirstOrDefault(w => w.Text.Equals("you", StringComparison.OrdinalIgnoreCase));
            Rect? phrase = word?.Bounds ?? Match(frame, "again") ?? Match(frame, "again-large");
            if (phrase is not Rect r) continue;
            if (r.X < middle + (word == null ? H(.1) : 0))
            {
                _choiceNotes.Add($"leftover line at {r}");
                leftover = Math.Max(leftover, r.Bottom);
                continue;
            }
            using var glyph = new Mat(frame, r);
            var snap = new VisionProcessor().DynamicUISnapWithStatus(glyph, r.Width / 2, r.Height / 2,
                VisionProcessor.UIColorType.WhiteText, r.Height);
            var point = snap.Found ? new Point(r.X + snap.Pt.X, r.Y + snap.Pt.Y) : new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            if (cost == null)
            {
                // Look at this line alone, twice as large.
                var row = new Rect(r.X, r.Y - r.Height / 2, frame.Width - r.X, 2 * r.Height) & new Rect(0, 0, frame.Width, frame.Height);
                using var closer = new Mat(frame, row);
                string again = string.Join(" ", _reader.Read(closer, 2 * Math.Clamp(1800.0 / _height, 1, 3), _cancellation).SelectMany(l => l).Select(w => w.Text));
                _choiceNotes.Add("price ocr: " + again);
                cost = Price(again);
            }
            _choiceNotes.Add($"choice at {point}, cost {cost?.ToString() ?? "not read"}");
            return new AppraisalQuote(new Point(box.X + point.X, box.Y + point.Y), cost ?? 0);
        }
        return null;
    }
    private bool Driftwood => _item.Equals("Driftwood", StringComparison.OrdinalIgnoreCase);

    // The player stands still while appraising, so the name billboard stays where it was first
    // found. Remember it (and its pixels, to confirm the same item is still held) so later looks
    // skip the slow full OCR, which can also miss a styled name under the NPC's dialogue.
    private Rect? _rememberedName;
    private Mat? _rememberedNamePixels;
    private Rect? _rememberedKg;
    private bool _rememberedCrop;

    internal void Remember(Mat frame, Rect name, bool matchedCrop = false, Rect? kg = null)
    {
        _rememberedName = name;
        if (kg != null) _rememberedKg = kg;
        _rememberedCrop = matchedCrop;
        _rememberedNamePixels?.Dispose();
        using var crop = new Mat(frame, name);
        _rememberedNamePixels = new Mat();
        Cv2.CvtColor(crop, _rememberedNamePixels, ColorConversionCodes.BGR2GRAY);
    }

    // Finds the remembered name near where it was. Null when it is no longer there.
    private Rect? RememberedName(Mat frame)
    {
        if (_rememberedName is not Rect name || _rememberedNamePixels == null) return null;
        int margin = Math.Max(4, name.Height / 2);
        var area = new Rect(name.X - margin, name.Y - margin, name.Width + 2 * margin, name.Height + 2 * margin)
            & new Rect(0, 0, frame.Width, frame.Height);
        if (area.Width < name.Width || area.Height < name.Height) return null;
        using var region = new Mat(frame, area);
        using var gray = new Mat();
        Cv2.CvtColor(region, gray, ColorConversionCodes.BGR2GRAY);
        using var scores = new Mat();
        Cv2.MatchTemplate(gray, _rememberedNamePixels, scores, TemplateMatchModes.CCoeffNormed);
        Cv2.MinMaxLoc(scores, out _, out double score, out _, out var at);
        _notes.Add($"remembered name score {score:0.###}");
        return score >= .5 ? new Rect(area.X + at.X, area.Y + at.Y, name.Width, name.Height) : null;
    }

    internal AppraisalResult Held()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = ReadHeld();
        _notes.Add($"Held() took {watch.ElapsedMilliseconds} ms");
        return result;
    }

    private AppraisalResult ReadHeld()
    {
        var result = ReadHeld(out var billboard);
        _notes.Insert(0, $"billboard {billboard.Outcome} {billboard.Line}: {billboard.Note}");
        bool lost = billboard.Outcome == BillboardReader.Outcome.NotFound && _billboardSeen;
        _billboardSeen |= billboard.Outcome != BillboardReader.Outcome.NotFound;
        if (!lost && billboard.Outcome != BillboardReader.Outcome.Unsure || result.Reading != AppraisalReading.Other ||
            result.Name.Length > _item.Length) return result;
        // OCR reports a line it can't read as no line. Here the smaller name shows that there is a
        // mutation (or the name, read before, can't be made out now). It could be the wanted one, so
        // it must not count as "no mutation" and be paid away.
        LastProblem = lost ? $"could not make out \"{_item}\" well enough to rule out a mutation"
            : $"\"{_item}\" seems to have a mutation whose name could not be read, so it may be {Wanted}";
        _notes.Add("FAIL: " + LastProblem);
        return new(AppraisalReading.Unreadable);
    }

    private AppraisalResult ReadHeld(out BillboardReader.Reading billboard)
    {
        billboard = default;
        var box = Clip(_width / 2 - H(.38), H(.48), H(.76), H(.30));
        using var frame = _capture(box);
        _notes.Clear();
        _notes.Add($"window {_width}x{_height}, held box {box}");
        _lastHeld?.Dispose();
        _lastHeld = frame.Clone();
        AppraisalResult Fail(string why)
        {
            LastProblem = why;
            _notes.Add("FAIL: " + why);
            return new(AppraisalReading.Unreadable);
        }
        billboard = _billboard.Read(frame, _width / 2.0 - box.X, _cancellation);
        switch (billboard.Outcome)
        {
            case BillboardReader.Outcome.Plain: return new(AppraisalReading.Other, _item);
            case BillboardReader.Outcome.Other: return new(AppraisalReading.Other, $"{billboard.Line} {_item}");
            case BillboardReader.Outcome.Target: return new(AppraisalReading.Target, $"{billboard.Line} {_item}");
        }
        // Not settled by the drawn words: look harder with OCR below.
        Rect? baseName = null, weightLine = null;
        bool matchedCrop = false, remembered = false;
        if (_rememberedName != null)
        {
            // A new modifier can resize the name; then look for it afresh below.
            baseName = RememberedName(frame);
            if (baseName != null)
            {
                _notes.Add("using remembered name position");
                matchedCrop = _rememberedCrop;
                remembered = true;
            }
            else _notes.Add("remembered name not seen; reading the whole box");
        }
        if (!remembered)
            matchedCrop = Driftwood && (baseName = Match(frame, "held-driftwood")).HasValue;
        if (!remembered && Driftwood && !matchedCrop)
            matchedCrop = (baseName = Match(frame, "held-driftwood-mutated")).HasValue;
        if (!remembered && !matchedCrop)
        {
            var lines = _reader.Read(frame, 1.5, _cancellation);
            Note("name ocr", lines);
            baseName = FindName(lines, box, 0, 0);
            // Styled names (purple on a glow, for example) can be invisible to Windows OCR even
            // when the small white Kg line under them reads fine. Find the name from that line.
            weightLine = WeightLine(lines, box);
            if (baseName == null && weightLine is Rect weight)
            {
                _notes.Add($"weight line at {weight}");
                baseName = NameAbove(frame, box, weight);
            }
            // OCR can miss the Kg line too. Find "Kg" by its shape in a centred column below the
            // NPC's options, and read the name above a weight line centred on the screen there.
            if (baseName == null)
            {
                int centre = _width / 2 - box.X;
                var column = new Rect(centre - H(.12), frame.Height / 5, H(.24), frame.Height - frame.Height / 5)
                    & new Rect(0, 0, frame.Width, frame.Height);
                using var columnRegion = new Mat(frame, column);
                // First a closer read of just that column: the small Kg line reads better enlarged.
                var near = _reader.Read(columnRegion, 3, _cancellation)
                    .Select(l => l.Select(w => w with { Bounds = new Rect(w.Bounds.X + column.X, w.Bounds.Y + column.Y, w.Bounds.Width, w.Bounds.Height) }).ToArray())
                    .ToArray();
                Note("column ocr", near);
                baseName = NameBelow(frame, box, near.Concat(lines));
                if (baseName == null && WeightLine(near, box) is Rect closer)
                {
                    _notes.Add($"weight line (column) at {closer}");
                    weightLine ??= closer;
                    baseName = NameAbove(frame, box, closer);
                }
            }
            if (baseName == null)
            {
                int centre = _width / 2 - box.X;
                var column = new Rect(centre - H(.12), frame.Height / 5, H(.24), frame.Height - frame.Height / 5)
                    & new Rect(0, 0, frame.Width, frame.Height);
                using var columnRegion = new Mat(frame, column);
                if (Match(columnRegion, "weight", everyWidth: true) is Rect k)
                {
                    var line = new Rect(centre - k.Width * 3 / 2, column.Y + k.Y, k.Width * 3, k.Height);
                    _notes.Add($"Kg shape at {new Rect(column.X + k.X, column.Y + k.Y, k.Width, k.Height)}, weight line {line}");
                    weightLine ??= line;
                    baseName = NameAbove(frame, box, line);
                }
            }
        }
        if (baseName is not Rect name)
            return Fail($"did not find \"{_item}\" centred under your character");
        _notes.Add($"name at {name}");
        if (Math.Abs(box.X + name.X + name.Width / 2 - _width / 2) > name.Height * .65)
            return Fail($"\"{_item}\" was not centred");
        if (!remembered) Remember(frame, name, matchedCrop);

        var above = new Rect(0, Math.Max(0, name.Top - H(.085)), frame.Width, Math.Min(name.Top, H(.085)));
        if (above.Height > 0)
        {
            using var modifierRow = new Mat(frame, above);
            if (Match(modifierRow, "poisoned") is Rect poison &&
                Math.Abs(poison.X + poison.Width / 2 - (name.X + name.Width / 2)) < poison.Height * .5)
                return AppraisalWorkflow.Identify("Poisoned", _item, _mutation);
        }

        // Fisch fits the name and modifiers into one billboard. With a modifier the base name
        // shrinks, while the separate Kg line keeps its scale. Measure both on the same frame.
        int weightWidth = Math.Min(name.Width, H(.18));
        var weightBox = new Rect(name.X + (name.Width - weightWidth) / 2, name.Bottom, weightWidth, name.Height * 4)
            & new Rect(0, 0, frame.Width, frame.Height);
        if (weightBox.Height < 4 || weightBox.Width < 4) return Fail("no room for the weight under the name");
        using var weightRegion = new Mat(frame, weightBox);
        Rect kg;
        if ((Match(weightRegion, "weight") ?? Match(weightRegion, "weight", everyWidth: true)) is Rect matched) kg = matched;
        else if (weightLine is Rect w && w.Top >= name.Bottom - 2 && w.Top - name.Bottom < name.Height * 2 &&
                 Math.Abs(w.X + w.Width / 2 - (name.X + name.Width / 2)) < name.Height)
        {
            // OCR read the Kg line even though the template did not match it. "Kg" is about
            // as wide as the line is tall, like the template.
            int kgWidth = (int)Math.Round(w.Height * _templates["weight"].Width / (double)_templates["weight"].Height);
            kg = new Rect(w.Right - kgWidth, w.Y, kgWidth, w.Height);
            _notes.Add($"Kg from the OCR weight line {w}");
        }
        else if ((!remembered || _rememberedKg == null) && WeightUnder(frame, box, name) is Rect read)
        {
            int kgWidth = (int)Math.Round(read.Height * _templates["weight"].Width / (double)_templates["weight"].Height);
            kg = new Rect(read.Right - kgWidth, read.Y, kgWidth, read.Height);
            _notes.Add($"Kg from a close read under the name {read}");
        }
        else if (remembered && _rememberedKg is Rect lastKg)
        {
            kg = lastKg;
            _notes.Add($"using remembered Kg at {kg}");
        }
        else return Fail("did not find the Kg weight under the name");
        // Kg is in weightRegion coordinates; keep it to stand in when a later look misses it.
        _rememberedKg = kg;

        double scale = kg.Width / (double)_templates["weight"].Width;
        // The Driftwood reference is a lower-half crop. OCR returns the full glyph height.
        double textScale = matchedCrop ? name.Width / (double)_templates["held-driftwood"].Width : name.Height / 31.0;
        var modifierBox = new Rect(frame.Width / 2 - (int)(135 * scale), name.Top - (int)((matchedCrop ? 33 : 26) * scale),
            (int)(270 * scale), (int)(27 * scale)) & new Rect(0, 0, frame.Width, frame.Height);
        if (modifierBox.Width < 3 || modifierBox.Height < 3) return Fail("no room for the mutation line");
        _notes.Add($"kg at {kg}, scale {scale:0.###}, name scale {textScale:0.###}, ratio {textScale / scale:0.###}, mutation box {modifierBox}");
        using var strip = new Mat(frame, modifierBox);
        var modifier = ReadModifier(strip, scale);
        if (modifier.Reading == AppraisalReading.Target) return modifier;
        // Full-size name: there is no mutation line, whatever the strip shows. The name's
        // measured height includes its outline when it was found in a cleaned band, so this
        // ratio is only a hint: the coloured-ink look below runs either way.
        bool fullSize = textScale / scale is >= .94 and <= 1.07;
        if (modifier.Reading == AppraisalReading.Unreadable)
            return fullSize ? new(AppraisalReading.Other, _item)
                : Fail($"a word on the mutation line looks like {Wanted} but did not read cleanly");
        {
            // Coloured mutation text can sit underneath the white NPC dialogue. Isolate
            // saturated ink and look once more for the wanted mutation before calling it another.
            using var hsv = new Mat();
            using var ink = new Mat();
            using var isolated = new Mat();
            Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
            Cv2.InRange(hsv, new Scalar(0, 145, 58), new Scalar(180, 255, 255), ink);
            Cv2.BitwiseNot(ink, ink);
            Cv2.CvtColor(ink, isolated, ColorConversionCodes.GRAY2BGR);
            var coloured = ReadModifier(isolated, scale);
            if (coloured.Reading == AppraisalReading.Target) return coloured;
            if (coloured.Reading == AppraisalReading.Unreadable && !fullSize)
                return Fail($"a word on the mutation line looks like {Wanted} but did not read cleanly");
            // A centred line of known modifiers right above the name outweighs the size hint.
            if (fullSize && modifier.Name.Length <= _item.Length && coloured.Name.Length <= _item.Length)
                return new(AppraisalReading.Other, _item);
            if (coloured.Name.Length > modifier.Name.Length) return coloured;
        }
        return modifier;
    }

    private void Note(string label, IEnumerable<AppraisalTextReader.Word[]> lines)
    {
        foreach (var line in lines)
            _notes.Add(label + ": " + string.Join(" | ", line.Select(w => $"{w.Text}@{w.Bounds}")));
    }

    // Finds the item's name among OCR lines read from a region at (dx, dy) inside the held box.
    private Rect? FindName(AppraisalTextReader.Word[][] lines, Rect box, int dx, int dy, bool loose = false)
    {
        Rect? found = null;
        foreach (var row in lines.Concat(Rows(lines)))
        {
            if (!AppraisalWorkflow.NameMatches(string.Join(" ", row.Select(w => w.Text)), _item, loose)) continue;
            var bounds = row[0].Bounds;
            foreach (var word in row.Skip(1)) bounds |= word.Bounds;
            // The [AFK] tag's brackets stand taller than the name. Size the name by its own words.
            var clear = row.Where(w => !w.Text.Contains("AFK", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (clear.Length > 0 && clear.Length < row.Length)
            {
                int top = clear.Min(w => w.Bounds.Top), bottom = clear.Max(w => w.Bounds.Bottom);
                bounds = new Rect(bounds.X, top, bounds.Width, bottom - top);
            }
            bounds = new Rect(bounds.X + dx, bounds.Y + dy, bounds.Width, bounds.Height);
            if (Math.Abs(box.X + bounds.X + bounds.Width / 2 - _width / 2) <= bounds.Height * .5)
                found = bounds;
        }
        return found;
    }

    private static readonly Regex WeightText = new(@"^\d[\d.,:;'ilIoO]*\s*K\s*[gq9]?$", RegexOptions.IgnoreCase);

    // The held item's "21.2Kg" line: OCR text ending in Kg, centred on the screen.
    private Rect? WeightLine(AppraisalTextReader.Word[][] lines, Rect box)
    {
        Rect? best = null;
        foreach (var line in lines)
            // OCR can split the line at its decimal point ("1" | ".5Kg"): also try runs of words.
            for (int first = 0; first < line.Length; first++)
            {
                string text = "";
                var b = line[first].Bounds;
                for (int last = first; last < line.Length && last < first + 3; last++)
                {
                    text += line[last].Text;
                    b |= line[last].Bounds;
                    if (!WeightText.IsMatch(text) || Math.Abs(box.X + b.X + b.Width / 2 - _width / 2) > Math.Max(b.Height, b.Width / 2))
                        continue;
                    if (best is not Rect r || b.Bottom > r.Bottom) best = b;
                }
            }
        return best;
    }

    // Reads the band just above the weight line with the glow and colour removed several ways,
    // and returns the item's name if one of them shows it.
    private Rect? NameAbove(Mat frame, Rect box, Rect weight)
    {
        int bandHeight = Math.Max(weight.Height * 4, 12);
        int bandWidth = Math.Min(frame.Width, Math.Max(weight.Width * 8, H(.2)));
        var band = new Rect(weight.X + weight.Width / 2 - bandWidth / 2, weight.Top - bandHeight, bandWidth, bandHeight)
            & new Rect(0, 0, frame.Width, frame.Height);
        return NameInBand(frame, box, band, Math.Clamp(60.0 / weight.Height, 1.5, 4));
    }

    // The centred modifier line ("Shiny Sparkling Alpha") sits right on top of the name: when
    // neither the name nor the Kg line reads, look for the name just under it.
    private Rect? NameBelow(Mat frame, Rect box, IEnumerable<AppraisalTextReader.Word[]> lines)
    {
        foreach (var row in Rows(lines))
        {
            var r = row[0].Bounds;
            foreach (var w in row.Skip(1)) r |= w.Bounds;
            if (Math.Abs(box.X + r.X + r.Width / 2 - _width / 2) > r.Height * 2) continue;
            var reading = AppraisalWorkflow.Identify(string.Join(" ", row.Select(w => w.Text)), "", _mutation);
            if (reading.Reading == AppraisalReading.Unreadable || reading.Name.Trim().Length == 0) continue;
            int bandWidth = Math.Min(frame.Width, Math.Max(r.Width * 3 / 2, H(.2)));
            var band = new Rect(r.X + r.Width / 2 - bandWidth / 2, r.Bottom, bandWidth, r.Height * 3)
                & new Rect(0, 0, frame.Width, frame.Height);
            _notes.Add($"modifier line at {r}: {reading.Name}");
            if (NameInBand(frame, box, band, Math.Clamp(90.0 / r.Height, 1.5, 4)) is Rect name) return name;
        }
        return null;
    }

    // The small white "18.1Kg" can vanish into bright snow for a plain read. Read the band under
    // the name enlarged, plain and with the background removed several ways.
    private Rect? WeightUnder(Mat frame, Rect box, Rect name)
    {
        var band = new Rect(name.X, name.Bottom, name.Width, Math.Max(12, name.Height)) & new Rect(0, 0, frame.Width, frame.Height);
        if (band.Width < 8 || band.Height < 8) return null;
        using var region = new Mat(frame, band);
        foreach (var (label, variant) in NameVariants(region).Prepend(("plain", region.Clone())))
        {
            using (variant)
            using (var padded = new Mat())
            {
                Cv2.CopyMakeBorder(variant, padded, 8, 8, 8, 8, BorderTypes.Replicate);
                var lines = _reader.Read(padded, 4, _cancellation)
                    .Select(l => l.Select(w => w with { Bounds = new Rect(w.Bounds.X + band.X - 8, w.Bounds.Y + band.Y - 8, w.Bounds.Width, w.Bounds.Height) }).ToArray())
                    .ToArray();
                Note("weight " + label, lines);
                if (WeightLine(lines, box) is Rect found) return found;
                // Right under the name, a centred word ending in "Kg" is the weight line even
                // when its digits come back garbled ("fÅR1åkg").
                foreach (var word in lines.SelectMany(l => l))
                {
                    var b = word.Bounds;
                    if (word.Text.Length >= 3 && word.Text.EndsWith("kg", StringComparison.OrdinalIgnoreCase) &&
                        Math.Abs(box.X + b.X + b.Width / 2 - _width / 2) <= Math.Max(b.Height, b.Width / 2))
                        return b;
                }
            }
        }
        return null;
    }

    private Rect? NameInBand(Mat frame, Rect box, Rect band, double scale)
    {
        if (band.Width < 8 || band.Height < 8) return null;
        using var region = new Mat(frame, band);
        foreach (var (label, variant) in NameVariants(region))
        {
            using (variant)
            {
                var lines = _reader.Read(variant, scale, _cancellation);
                Note("name " + label, lines);
                if (FindName(lines, box, band.X, band.Y, loose: true) is Rect name) return name;
            }
        }
        return null;
    }

    // Black text on white, from the name's coloured fill, its light outline, or its dark edge.
    internal static IEnumerable<(string, Mat)> NameVariants(Mat region)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(region, hsv, ColorConversionCodes.BGR2HSV);
        using var gray = new Mat();
        Cv2.CvtColor(region, gray, ColorConversionCodes.BGR2GRAY);

        Mat Ink(Mat mask)
        {
            using var cleaned = new Mat();
            Cv2.MorphologyEx(mask, cleaned, MorphTypes.Open, Cv2.GetStructuringElement(MorphShapes.Rect, new Size(2, 2)));
            Cv2.BitwiseNot(cleaned, cleaned);
            var bgr = new Mat();
            Cv2.CvtColor(cleaned, bgr, ColorConversionCodes.GRAY2BGR);
            return bgr;
        }

        // Pale tinted fill (cream, light blue) inside a dark outline, away from the strongly
        // saturated glow: keep letter-sized pieces only, so glow patches and the dark
        // outline drop out.
        using (var tint = new Mat())
        using (var dark = new Mat())
        {
            Cv2.InRange(hsv, new Scalar(0, 20, 140), new Scalar(180, 200, 255), tint);
            Cv2.InRange(hsv, new Scalar(0, 0, 0), new Scalar(180, 255, 80), dark);
            Cv2.BitwiseNot(dark, dark);
            Cv2.BitwiseAnd(tint, dark, tint);
            using var labels = new Mat();
            using var stats = new Mat();
            using var centroids = new Mat();
            int count = Cv2.ConnectedComponentsWithStats(tint, labels, stats, centroids);
            var letters = new Mat(tint.Size(), MatType.CV_8UC1, Scalar.All(255));
            for (int i = 1; i < count; i++)
            {
                int w = stats.At<int>(i, (int)ConnectedComponentsTypes.Width), h = stats.At<int>(i, (int)ConnectedComponentsTypes.Height);
                if (stats.At<int>(i, (int)ConnectedComponentsTypes.Area) < 2 || h > region.Height * .75 || w > region.Height * 1.4) continue;
                using var piece = new Mat();
                Cv2.Compare(labels, i, piece, CmpTypes.EQ);
                letters.SetTo(Scalar.All(0), piece);
            }
            var bgr = new Mat();
            Cv2.CvtColor(letters, bgr, ColorConversionCodes.GRAY2BGR);
            letters.Dispose();
            yield return ("tinted", bgr);
        }
        // White fill inside a coloured outline: bright and unsaturated, unlike a yellow glow.
        using (var white = new Mat())
        {
            Cv2.InRange(hsv, new Scalar(0, 0, 205), new Scalar(180, 55, 255), white);
            yield return ("white", Ink(white));
        }
        // The fill's own hue: the commonest saturated hue in the middle of the band, which the
        // glow behind the name (another hue, or near-white) does not share.
        using var saturated = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 90, 70), new Scalar(180, 255, 255), saturated);
        var hist = new int[180];
        hsv.GetArray(out Vec3b[] pixels);
        saturated.GetArray(out byte[] mask);
        for (int i = 0; i < pixels.Length; i++)
            if (mask[i] != 0) hist[pixels[i].Item0]++;
        int peak = Array.IndexOf(hist, hist.Max());
        if (hist[peak] > 0)
        {
            using var fill = new Mat();
            using var wrapped = new Mat();
            Cv2.InRange(hsv, new Scalar(Math.Max(0, peak - 12), 70, 50), new Scalar(Math.Min(179, peak + 12), 255, 255), fill);
            if (peak - 12 < 0) { Cv2.InRange(hsv, new Scalar(180 + peak - 12, 70, 50), new Scalar(180, 255, 255), wrapped); Cv2.BitwiseOr(fill, wrapped, fill); }
            if (peak + 12 > 179) { Cv2.InRange(hsv, new Scalar(0, 70, 50), new Scalar(peak + 12 - 180, 255, 255), wrapped); Cv2.BitwiseOr(fill, wrapped, fill); }
            yield return ("fill", Ink(fill));
        }
        using (var any = new Mat())
        {
            Cv2.InRange(hsv, new Scalar(0, 90, 50), new Scalar(180, 255, 255), any);
            yield return ("saturated", Ink(any));
        }
        using (var dark = new Mat())
        {
            Cv2.Threshold(gray, dark, 0, 255, ThresholdTypes.BinaryInv | ThresholdTypes.Otsu);
            yield return ("dark", Ink(dark));
        }
        using (var light = new Mat())
        {
            Cv2.Threshold(gray, light, 0, 255, ThresholdTypes.Binary | ThresholdTypes.Otsu);
            yield return ("light", Ink(light));
        }
        var inverted = new Mat();
        Cv2.BitwiseNot(region, inverted);
        yield return ("inverted", inverted);
    }

    // The modifier line's cream ink (a pale warm yellow, dimmer where the dialogue's backdrop
    // covers it), black on white. The NPC's white dialogue, drawn over the line when the camera
    // is close, is unsaturated and drops out; so do glow patches, far larger than a letter.
    // The dialogue's list numbers are cream too but have no black outline: keep only cream
    // ink next to the dark outline every billboard letter has.
    internal static Mat Cream(Mat region, int minValue = 120, int minSat = 20, int maxSat = 170, int outline = 5)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(region, hsv, ColorConversionCodes.BGR2HSV);
        using var cream = new Mat();
        Cv2.InRange(hsv, new Scalar(10, minSat, minValue), new Scalar(45, maxSat, 255), cream);
        if (outline > 0)
        {
            using var dark = new Mat();
            Cv2.InRange(hsv, new Scalar(0, 0, 0), new Scalar(180, 255, 80), dark);
            using var kernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(outline, outline));
            Cv2.Dilate(dark, dark, kernel);
            Cv2.BitwiseAnd(cream, dark, cream);
        }
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        int count = Cv2.ConnectedComponentsWithStats(cream, labels, stats, centroids);
        using var letters = new Mat(cream.Size(), MatType.CV_8UC1, Scalar.All(255));
        for (int i = 1; i < count; i++)
        {
            int w = stats.At<int>(i, (int)ConnectedComponentsTypes.Width), h = stats.At<int>(i, (int)ConnectedComponentsTypes.Height);
            if (stats.At<int>(i, (int)ConnectedComponentsTypes.Area) < 3 || h > region.Height * .85 || w > region.Height * 1.4) continue;
            using var piece = new Mat();
            Cv2.Compare(labels, i, piece, CmpTypes.EQ);
            letters.SetTo(Scalar.All(0), piece);
        }
        var bgr = new Mat();
        Cv2.CvtColor(letters, bgr, ColorConversionCodes.GRAY2BGR);
        return bgr;
    }

    // OCR can return one billboard line as several lines when a tag splits it. Rejoin words
    // that share a row, left to right.
    internal static List<AppraisalTextReader.Word[]> Rows(IEnumerable<AppraisalTextReader.Word[]> lines)
    {
        var rows = new List<List<AppraisalTextReader.Word>>();
        foreach (var word in lines.SelectMany(l => l).OrderBy(w => w.Bounds.Top + w.Bounds.Height / 2))
        {
            int middle = word.Bounds.Top + word.Bounds.Height / 2;
            var row = rows.FirstOrDefault(r =>
            {
                int top = r.Min(w => w.Bounds.Top), bottom = r.Max(w => w.Bounds.Bottom);
                int height = bottom - top;
                return middle > top && middle < bottom && r.Any(w =>
                    word.Bounds.Left - w.Bounds.Right < height * 2 && w.Bounds.Left - word.Bounds.Right < height * 2);
            });
            if (row == null) rows.Add(row = new());
            row.Add(word);
        }
        return rows.Select(r => r.OrderBy(w => w.Bounds.X).ToArray()).ToList();
    }

    private AppraisalResult ReadModifier(Mat strip, double scale)
    {
        // Glowing or coloured mutation text can drop words in a plain read. Read the strip
        // clean several ways. Any sighting of the wanted mutation, in any line any pass reads,
        // wins; any near-miss of it concludes nothing. Otherwise it is another result, named by
        // the fullest list of known modifiers read, also assembled word by word across reads.
        AppraisalResult best = new(AppraisalReading.Other, _item);
        bool nearMiss = false;
        var words = new List<AppraisalTextReader.Word>();
        var plain = strip.Clone();
        foreach (var (label, image) in NameVariants(strip).Prepend(("cream", Cream(strip))).Prepend(("plain", plain)))
        {
            using (image)
            using (var padded = new Mat())
            {
                // Windows OCR returns nothing for a line that fills its image edge to edge.
                // Give the strip a margin; the binarised variants are black on white.
                int pad = Math.Max(4, strip.Height / 2);
                if (label == "plain") Cv2.CopyMakeBorder(image, padded, pad, pad, pad, pad, BorderTypes.Replicate);
                else Cv2.CopyMakeBorder(image, padded, pad, pad, pad, pad, BorderTypes.Constant, Scalar.All(255));
                double ocrScale = Math.Clamp(2.5 / scale, 2, 4);
                var reads = _reader.Read(padded, ocrScale, _cancellation).AsEnumerable();
                // The cream pass is the one that sees past the dialogue; Windows OCR guesses its
                // half-covered letters differently at each size, so give it a second size.
                if (label == "cream") reads = reads.Concat(_reader.Read(padded, ocrScale * .75, _cancellation));
                foreach (var line in reads)
                {
                    Note("mutation " + label, new[] { line });
                    var reading = AppraisalWorkflow.Identify(string.Join(" ", line.Select(w => w.Text)), _item, _mutation);
                    if (reading.Reading == AppraisalReading.Target) return reading;
                    if (reading.Reading == AppraisalReading.Unreadable) { nearMiss = true; continue; }
                    // Only a centred line, the billboard's own, names the result.
                    var center = (line[0].Bounds.Left + line[^1].Bounds.Right) / 2 - pad;
                    if (Math.Abs(center - strip.Width / 2) > 9 * scale) continue;
                    if (reading.Name.Length > best.Name.Length) best = reading;
                    words.AddRange(line);
                }
            }
            // Speed: the plain and cream reads settle most looks. Run the slower clean-ups only
            // when they read nothing, or something that looked close to the wanted mutation.
            if (label == "cream" && !nearMiss && words.Count > 0)
            {
                _notes.Add("mutation: stopped after plain + cream");
                break;
            }
        }
        if (nearMiss)
        {
            _notes.Add($"near-miss of {Wanted} on the mutation line");
            return new(AppraisalReading.Unreadable);
        }
        var combined = Combine(words);
        if (combined.Reading == AppraisalReading.Target) return combined;
        if (combined.Reading == AppraisalReading.Other && combined.Name.Length > best.Name.Length)
        {
            _notes.Add("mutation combined: " + combined.Name);
            best = combined;
        }
        return best;
    }

    // Names another result from the word positions read by any pass: the first reading at
    // each that names one modifier. Every position must resolve, or the line's own reading
    // names the result instead.
    private AppraisalResult Combine(List<AppraisalTextReader.Word> words)
    {
        // A pass that runs two words together ("hint*parktmg") would bridge two positions into
        // one and let either word stand for both. Leave out any word that spans the centres of
        // two other words lying side by side.
        static int Mid(AppraisalTextReader.Word w) => w.Bounds.X + w.Bounds.Width / 2;
        words = words.Where(word =>
        {
            var inside = words.Where(o => !ReferenceEquals(o, word) && o.Bounds.Width < word.Bounds.Width &&
                Mid(o) > word.Bounds.Left && Mid(o) < word.Bounds.Right).ToList();
            return !inside.Any(a => inside.Any(b => a.Bounds.Right <= Mid(b) && Mid(a) < b.Bounds.Left));
        }).ToList();
        var groups = new List<List<AppraisalTextReader.Word>>();
        foreach (var word in words.OrderBy(w => w.Bounds.X))
        {
            int middle = word.Bounds.X + word.Bounds.Width / 2;
            var group = groups.FirstOrDefault(g => g.Any(o => middle > o.Bounds.Left && middle < o.Bounds.Right ||
                o.Bounds.X + o.Bounds.Width / 2 > word.Bounds.Left && o.Bounds.X + o.Bounds.Width / 2 < word.Bounds.Right));
            if (group == null) groups.Add(group = new());
            group.Add(word);
        }
        if (groups.Count == 0) return new(AppraisalReading.Unreadable);
        var names = new List<string>();
        foreach (var group in groups.OrderBy(g => g.Min(w => w.Bounds.X)))
        {
            string? name = null;
            foreach (var word in group)
            {
                var one = AppraisalWorkflow.Identify(word.Text, "", _mutation);
                if (one.Reading == AppraisalReading.Target) return AppraisalWorkflow.Identify(word.Text, _item, _mutation);
                if (one.Reading == AppraisalReading.Unreadable && AppraisalWorkflow.NearMutation(word.Text, _mutation))
                    return new(AppraisalReading.Unreadable);
                if (one.Reading == AppraisalReading.Other && name == null && one.Name.Trim().Length > 0) name = one.Name.Trim();
            }
            if (name == null) return new(AppraisalReading.Unreadable);
            names.Add(name);
        }
        return AppraisalWorkflow.Identify(string.Join(" ", names), _item, _mutation);
    }
    // Saves the last unreadable held-item look (and the whole window) on this PC only, so a
    // failed run can be diagnosed. Returns the folder, or null when there is nothing to save.
    internal string? SaveProblem(string folder)
    {
        if (_lastHeld == null) return null;
        try
        {
            Directory.CreateDirectory(folder);
            Cv2.ImWrite(Path.Combine(folder, "held.png"), _lastHeld);
            if (_lastChoice != null) Cv2.ImWrite(Path.Combine(folder, "choice.png"), _lastChoice);
            using (var whole = _capture(Clip(0, 0, _width, _height))) Cv2.ImWrite(Path.Combine(folder, "window.png"), whole);
            File.WriteAllLines(Path.Combine(folder, "notes.txt"), _notes.Concat(_choiceNotes).Prepend($"item \"{_item}\", mutation \"{_mutation}\""));
            return folder;
        }
        catch (Exception) { return null; }
    }

    public void Dispose()
    {
        _billboard.Dispose();
        _rememberedNamePixels?.Dispose();
        _lastHeld?.Dispose();
        _lastChoice?.Dispose();
        foreach (var mat in _templates.Values.Concat(_scaled.Values)) mat.Dispose();
    }
}
