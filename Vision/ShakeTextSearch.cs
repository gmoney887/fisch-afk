using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>
/// Finds the Shake lettering anywhere in a viewport. <see cref="FindInFrame"/> tries every
/// method on one frame, which takes seconds on a wide screen when no button is up.
/// <see cref="FindNext"/> is for a live loop: each call checks the likely size on the whole
/// frame plus one slice of the slower methods, so a new button is seen on a fresh frame.
/// </summary>
internal sealed class ShakeTextSearch
{
    internal readonly record struct Hit(Rect Bounds, double Confidence);
    private readonly record struct Pass(bool Letters, double Scale);

    private const double Certain = .85, ColorThreshold = .58, LettersThreshold = .72, TileThreshold = .94;
    private const int TilesPerSlice = 6, ConfirmedSliceInterval = 3, OutlineInterval = 2;
    private const double ReferenceHeight = 1369.0;

    private Size _viewport;
    private Pass? _confirmed;
    private int _slice, _missed;

    public Hit? FindInFrame(Mat frame, Mat template, Func<bool> interrupted)
    {
        double scale = frame.Height / ReferenceHeight;
        double[] scales = [scale, scale * .88, scale * 1.14];
        using var glyphs = new Glyphs(template);
        using var scene = new Scene(frame);
        foreach (bool letters in new[] { false, true })
        {
            Hit? best = null;
            foreach (double candidate in scales)
            {
                if (interrupted()) return null;
                var hit = Match(scene, glyphs, new Pass(letters, candidate), interrupted);
                if (hit is { } found && found.Confidence > (best?.Confidence ?? 0)) best = found;
                if (best?.Confidence >= Certain) break;
            }
            if (best.HasValue || interrupted()) return best;
        }
        return MatchOutline(scene, scale) ?? MatchTiles(frame, template, Tiles(frame.Size()), interrupted);
    }

    public Hit? FindNext(Mat frame, Mat template, Func<bool> interrupted)
    {
        if (frame.Size() != _viewport)
        {
            _viewport = frame.Size();
            _confirmed = null;
            _slice = _missed = 0;
        }
        double scale = frame.Height / ReferenceHeight;
        using var glyphs = new Glyphs(template);
        using var scene = new Scene(frame);

        var usual = new Pass(false, scale);
        var likely = _confirmed ?? usual;
        if (interrupted()) return null;
        if (Match(scene, glyphs, likely, interrupted) is { } expected)
        {
            _confirmed = likely;
            _missed = 0;
            return expected;
        }
        // Once the size is known, a miss almost always means that no button is up.
        // Keep most frames short so that the next button is seen as soon as it appears.
        ++_missed;
        if (_missed % OutlineInterval == 1 && !interrupted() && MatchOutline(scene, likely.Scale) is { } covered) return covered;
        if (_confirmed.HasValue && _missed % ConfirmedSliceInterval != 0) return null;

        // Everything else is spread over successive frames, then starts again.
        Pass[] others = [usual, new(true, scale), new(false, scale * .88), new(false, scale * 1.14),
            new(true, scale * .88), new(true, scale * 1.14)];
        var passes = others.Where(pass => pass != likely).ToArray();
        var tiles = Tiles(frame.Size());
        int slices = passes.Length + (tiles.Length + TilesPerSlice - 1) / TilesPerSlice;
        int slice = _slice % slices;
        if (interrupted()) return null;
        if (slice < passes.Length)
        {
            var hit = Match(scene, glyphs, passes[slice], interrupted);
            if (interrupted()) return null;
            _slice = slice + 1;
            if (hit.HasValue) _confirmed = passes[slice];
            return hit;
        }
        int first = (slice - passes.Length) * TilesPerSlice;
        var found = MatchTiles(frame, template, tiles.Skip(first).Take(TilesPerSlice).ToArray(), interrupted);
        if (interrupted()) return null;
        _slice = slice + 1;
        // Look for the measured size first from now on, if a direct match can see it at all.
        // Very small lettering can only be read by the tiles, so those keep running for it.
        if (found is { } measured)
        {
            double size = measured.Bounds.Height / (double)glyphs.InkHeight;
            foreach (var pass in new[] { new Pass(false, size), new Pass(true, size) })
            {
                if (Match(scene, glyphs, pass, interrupted) is not { } again || !again.Bounds.IntersectsWith(measured.Bounds)) continue;
                _confirmed = pass;
                break;
            }
        }
        return found;
    }

    private static Hit? Match(Scene scene, Glyphs glyphs, Pass pass, Func<bool> interrupted)
    {
        Mat full = pass.Letters ? scene.Letters : scene.Color;
        Mat half = pass.Letters ? scene.HalfLetters : scene.HalfGray;
        Mat glyph = pass.Letters ? glyphs.Letters : glyphs.Color;
        double threshold = pass.Letters ? LettersThreshold : ColorThreshold;
        int width = (int)Math.Round(glyph.Width * pass.Scale), height = (int)Math.Round(glyph.Height * pass.Scale);
        if (width < 18 || height < 10 || width >= full.Width || height >= full.Height) return null;
        using var fullGlyph = new Mat();
        Cv2.Resize(glyph, fullGlyph, new Size(width, height));
        using var halfGlyph = new Mat();
        Cv2.Resize(fullGlyph, halfGlyph, new Size(Math.Max(1, width / 2), Math.Max(1, height / 2)));
        if (halfGlyph.Channels() == 3) Cv2.CvtColor(halfGlyph, halfGlyph, ColorConversionCodes.BGR2GRAY);
        using var coarse = new Mat();
        Cv2.MatchTemplate(half, halfGlyph, coarse, TemplateMatchModes.CCoeffNormed);

        Hit? best = null;
        foreach (var location in Candidates(coarse, halfGlyph.Size()))
        {
            if (interrupted()) return null;
            int pad = Math.Max(2, height);
            int x = Math.Max(0, location.X * 2 - pad), y = Math.Max(0, location.Y * 2 - pad);
            int right = Math.Min(full.Width, location.X * 2 + width + pad);
            int bottom = Math.Min(full.Height, location.Y * 2 + height + pad);
            using var roi = new Mat(full, new Rect(x, y, right - x, bottom - y));
            using var refined = new Mat();
            Cv2.MatchTemplate(roi, fullGlyph, refined, TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(refined, out _, out double confidence, out _, out Point found);
            if (!double.IsFinite(confidence) || confidence < threshold || confidence <= (best?.Confidence ?? 0)) continue;
            best = new Hit(new Rect(x + found.X, y + found.Y, width, height), confidence);
            if (confidence >= Certain) break;
        }
        return best;
    }

    // The button is a dark disc with a thin light ring just inside its edge. At the
    // reference height the ring's radius is 66 pixels.
    private const double RingRadius = 66, MinimumVisibleRing = .40;
    private const int RingSamples = 90, RingCandidates = 12, RingContrast = 12;

    /// <summary>
    /// Finds a button by its ring when something, such as the caught-fish popup, covers the
    /// word. The result is a small area on the uncovered side of the button.
    /// </summary>
    internal static Hit? MatchOutline(Mat frame, double scale)
    {
        using var scene = new Scene(frame);
        return MatchOutline(scene, scale);
    }

    private static Hit? MatchOutline(Scene scene, double scale)
    {
        double radius = RingRadius * scale;
        int reach = (int)(radius / 2) + 4;
        Mat gray = scene.Gray;
        // Below this size the ring is thinner than a pixel.
        if (radius < 24 || reach * 4 + 4 >= Math.Min(gray.Width, gray.Height)) return null;

        using var lines = new Mat();
        int thickness = Math.Max(3, (int)Math.Round(7 * scale)) | 1;
        using (var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(thickness, thickness)))
            Cv2.MorphologyEx(gray, lines, MorphTypes.TopHat, kernel);
        Cv2.Threshold(lines, lines, RingContrast - 1, 255, ThresholdTypes.Binary);
        using var half = new Mat();
        Cv2.Resize(lines, half, new Size(gray.Width / 2, gray.Height / 2), 0, 0, InterpolationFlags.Area);
        using Mat ring = Mat.Zeros(2 * reach + 1, 2 * reach + 1, MatType.CV_8UC1);
        Cv2.Circle(ring, new Point(reach, reach), (int)Math.Round(radius / 2), Scalar.White, 2);
        using var scores = new Mat();
        Cv2.MatchTemplate(half, ring, scores, TemplateMatchModes.CCoeffNormed);

        (double Visible, Point Center, double X, double Y) best = default;
        for (int i = 0; i < RingCandidates; i++)
        {
            Cv2.MinMaxLoc(scores, out _, out double score, out _, out Point location);
            if (!double.IsFinite(score) || score < .15) break;
            Cv2.Circle(scores, location, 12, Scalar.All(-1), -1);
            var measured = MeasureRing(gray, new Point((location.X + reach) * 2, (location.Y + reach) * 2), radius, scale);
            if (measured.Visible > best.Visible) best = measured;
        }
        if (best.Visible < MinimumVisibleRing) return null;
        // The mean direction of the visible ring points away from whatever covers the rest.
        double length = Math.Sqrt(best.X * best.X + best.Y * best.Y);
        double shift = length < .1 ? 0 : Math.Min(1, length * 1.5) * .6 * radius / length;
        int x = best.Center.X + (int)Math.Round(best.X * shift), y = best.Center.Y + (int)Math.Round(best.Y * shift);
        int size = Math.Max(4, (int)Math.Round(20 * scale));
        var bounds = new Rect(x - size / 2, y - size / 2, size, size) & new Rect(0, 0, gray.Width, gray.Height);
        return bounds.Width > 0 && bounds.Height > 0 ? new Hit(bounds, best.Visible) : null;
    }

    /// <summary>
    /// The share of the circle with the button's profile: equally dark on both sides of a thin
    /// light line, and lighter outside. Also the mean direction of that share.
    /// </summary>
    private static (double Visible, Point Center, double X, double Y) MeasureRing(Mat gray, Point around, double radius, double scale)
    {
        var pixels = gray.GetGenericIndexer<byte>();
        int width = gray.Width, height = gray.Height;
        (double Visible, Point Center, double X, double Y) best = default;
        var directions = new (double X, double Y)[RingSamples];
        for (int i = 0; i < RingSamples; i++)
            directions[i] = (Math.Cos(2 * Math.PI * i / RingSamples), Math.Sin(2 * Math.PI * i / RingSamples));
        for (int size = -3; size <= 3; size++)
        for (int dy = -3; dy <= 3; dy++)
        for (int dx = -3; dx <= 3; dx++)
        {
            double r = radius + size;
            int count = 0;
            double sumX = 0, sumY = 0;
            foreach (var direction in directions)
            {
                int Sample(double distance)
                {
                    int x = (int)Math.Round(around.X + dx + distance * direction.X);
                    int y = (int)Math.Round(around.Y + dy + distance * direction.Y);
                    return x < 0 || y < 0 || x >= width || y >= height ? -1 : pixels[y, x];
                }
                int inside = Sample(r - 6 * scale), gap = Sample(r + 4 * scale), outside = Sample(r + 11 * scale);
                if (inside < 0 || gap < 0 || Math.Abs(inside - gap) > 10 || outside - gap < 8) continue;
                int line = Math.Max(Sample(r), Math.Max(Sample(r - 1), Sample(r + 1)));
                if (line - Math.Max(inside, gap) < RingContrast) continue;
                count++;
                sumX += direction.X;
                sumY += direction.Y;
            }
            double visible = count / (double)RingSamples;
            if (visible > best.Visible)
                best = (visible, new Point(around.X + dx, around.Y + dy), sumX / count, sumY / count);
        }
        return best;
    }

    /// <summary>
    /// The three best places in every part of the viewport, best first. A shortlist for the
    /// whole viewport lets scenery in one area hide a button elsewhere.
    /// </summary>
    private static IEnumerable<Point> Candidates(Mat coarse, Size glyph)
    {
        var candidates = new List<(Point Location, double Score)>();
        int width = coarse.Width, height = coarse.Height;
        for (int top = 0; top < height; top += 240)
        for (int left = 0; left < width; left += 320)
        {
            using var tile = new Mat(coarse, new Rect(left, top, Math.Min(320, width - left), Math.Min(240, height - top)));
            for (int i = 0; i < 3; i++)
            {
                Cv2.MinMaxLoc(tile, out _, out double score, out _, out Point location);
                if (!double.IsFinite(score) || score < .42) break;
                location.X += left;
                location.Y += top;
                candidates.Add((location, score));
                int x = Math.Max(0, location.X - glyph.Width / 2), y = Math.Max(0, location.Y - glyph.Height / 2);
                using var excluded = new Mat(coarse, new Rect(x, y,
                    Math.Min(glyph.Width, width - x), Math.Min(glyph.Height, height - y)));
                excluded.SetTo(Scalar.All(-1));
            }
        }
        return candidates.OrderByDescending(candidate => candidate.Score).Select(candidate => candidate.Location);
    }

    // Recognizes measured lettering at any UI scale. Tiles overlap so that a word at a
    // tile's edge is whole in the next one.
    private static Rect[] Tiles(Size frame)
    {
        int width = Math.Min(640, frame.Width), height = Math.Min(480, frame.Height);
        return (from top in VisionProcessor.TileOrigins(frame.Height, height, 128)
                from left in VisionProcessor.TileOrigins(frame.Width, width, 256)
                select new Rect(left, top, width, height)).ToArray();
    }

    private static Hit? MatchTiles(Mat frame, Mat template, Rect[] tiles, Func<bool> interrupted)
    {
        Hit? best = null;
        foreach (var batch in tiles.Chunk(TilesPerSlice))
        {
            if (interrupted()) return null;
            var matches = new ObservedGlyphMatcher.Match[batch.Length];
            // Leave most of the processor to the game.
            Parallel.For(0, batch.Length, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
            {
                using var tile = new Mat(frame, batch[i]);
                matches[i] = ObservedGlyphMatcher.Find(tile, template, ObservedGlyphMatcher.Ink.Shake, TileThreshold);
            });
            for (int i = 0; i < batch.Length; i++)
            {
                var match = matches[i];
                if (!match.Found || match.Ambiguous || match.Confidence <= (best?.Confidence ?? 0)) continue;
                var bounds = match.Bounds;
                best = new Hit(new Rect(batch[i].X + bounds.X, batch[i].Y + bounds.Y, bounds.Width, bounds.Height), match.Confidence);
            }
        }
        return best;
    }

    // Isolates white lettering so that colored companions and scenery behind the
    // translucent button do not dominate the correlation.
    private static Mat WhiteLetters(Mat image)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(image, hsv, ColorConversionCodes.BGR2HSV);
        var letters = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 0, 160), new Scalar(180, 75, 255), letters);
        return letters;
    }

    private sealed class Glyphs(Mat template) : IDisposable
    {
        private Mat? _letters;
        public Mat Color => template;
        public Mat Letters => _letters ??= WhiteLetters(template);
        public int InkHeight
        {
            get
            {
                using var mask = ObservedGlyphMatcher.Mask(template, ObservedGlyphMatcher.Ink.Shake);
                return Math.Max(1, Cv2.BoundingRect(mask).Height);
            }
        }
        public void Dispose() => _letters?.Dispose();
    }

    private sealed class Scene(Mat frame) : IDisposable
    {
        private Mat? _gray, _halfGray, _letters, _halfLetters;
        public Mat Gray
        {
            get
            {
                if (_gray is null)
                {
                    _gray = new Mat();
                    Cv2.CvtColor(frame, _gray, ColorConversionCodes.BGR2GRAY);
                }
                return _gray;
            }
        }
        public Mat Color => frame;
        public Mat HalfGray => _halfGray ??= Half(frame);
        public Mat Letters => _letters ??= WhiteLetters(frame);
        public Mat HalfLetters => _halfLetters ??= Half(Letters);

        private static Mat Half(Mat image)
        {
            var half = new Mat();
            Cv2.Resize(image, half, new Size(Math.Max(1, image.Width / 2), Math.Max(1, image.Height / 2)));
            if (half.Channels() == 3) Cv2.CvtColor(half, half, ColorConversionCodes.BGR2GRAY);
            return half;
        }

        public void Dispose()
        {
            _gray?.Dispose();
            _halfGray?.Dispose();
            _letters?.Dispose();
            _halfLetters?.Dispose();
        }
    }
}
