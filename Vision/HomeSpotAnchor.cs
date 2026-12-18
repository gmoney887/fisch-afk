using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>
/// The saved view of the place where fishing last worked. Unlike <see cref="FishingViewGuard"/>,
/// which relearns after every confirmed catch, this reference is kept for the whole Start and
/// only refreshed while the character is still at it. It measures where the saved scenery
/// appears now: a consistent offset of several landmarks means the character (or its camera)
/// moved; no agreeing landmarks means the place is not recognized (water, respawn, teleport).
/// It never claims a world position, and a match is not evidence that fishing works.
/// </summary>
public sealed class HomeSpotAnchor : IDisposable
{
    // Landmarks are compared at this height so cost and thresholds do not depend on resolution.
    private const int WorkHeight = 360;
    private const double TileSize = .14;       // of height
    private const double SearchRadius = .24;    // of height, each direction
    private const double MinCorrelation = .62;
    private const double InlierTolerance = .035; // of height, from the consensus offset
    private const double RefreshTolerance = .008;
    private static readonly double[] Zooms = { 1, .95, 1.05, .90, 1.10, .85, 1.15, .80, 1.20 };

    private readonly List<(Rect Region, Mat Image)> _landmarks = new();
    private Size _viewport;

    public bool IsCaptured => _landmarks.Count >= SpotReading.MinimumInliers;
    public int LandmarkCount => _landmarks.Count;
    /// <summary>Offset (fraction of height) still treated as being at the saved spot.</summary>
    public double HomeTolerance { get; init; } = .025;

    /// <summary>
    /// Saves the current view. Returns false, keeping any previous spot, when the view has too
    /// little stable texture to recognize later.
    /// </summary>
    public bool Capture(Mat frame)
    {
        if (frame.Empty() || frame.Height < 200) return false;
        using var small = Prepare(frame);
        int h = small.Height, w = small.Width, size = (int)(h * TileSize);
        var candidates = new List<(Rect Region, double Score)>();
        // Leave out the avatar and its effects (center), the top menu row, the quest panel
        // column at the right edge, and the hotbar/reel band at the bottom.
        foreach (double y in new[] { .20, .34, .48, .62 })
        foreach (double x in new[] { .06, .18, .30, .62, .74, .84 })
        {
            var region = new Rect((int)(x * w), (int)(y * h), size, size);
            if (region.Right > w || region.Bottom > h) continue;
            using var tile = new Mat(small, region);
            Cv2.MeanStdDev(tile, out _, out Scalar deviation);
            using var edges = new Mat();
            Cv2.Canny(tile, edges, 45, 100);
            double density = Cv2.CountNonZero(edges) / (double)(region.Width * region.Height);
            if (deviation.Val0 < 8 || density < .01 || density > .40) continue;
            candidates.Add((region, deviation.Val0 * Math.Min(density, .2)));
        }
        if (candidates.Count < SpotReading.MinimumInliers) return false;
        Reset();
        foreach (var (region, _) in candidates.OrderByDescending(c => c.Score).Take(8))
        {
            using var roi = new Mat(small, region);
            _landmarks.Add((region, roi.Clone()));
        }
        _viewport = frame.Size();
        return true;
    }

    /// <summary>
    /// Follows day/night and weather lighting while the character is still at the saved spot.
    /// Landmark images are re-cut where they are now but keep their original positions, so
    /// repeated refreshes cannot walk the saved spot along with a slow drift.
    /// </summary>
    public bool RefreshIfHome(Mat frame)
    {
        if (!IsCaptured || frame.Empty() || frame.Size() != _viewport) return false;
        using var small = Prepare(frame);
        var reading = MeasureAtZoom(small, 1);
        if (reading.State != SpotState.Home || reading.Inliers < _landmarks.Count || reading.Error > RefreshTolerance) return false;
        int ox = (int)Math.Round(reading.Dx * small.Height), oy = (int)Math.Round(reading.Dy * small.Height);
        var cuts = _landmarks.Select(l => new Rect(l.Region.X + ox, l.Region.Y + oy, l.Region.Width, l.Region.Height)).ToList();
        if (cuts.Any(c => c.X < 0 || c.Y < 0 || c.Right > small.Width || c.Bottom > small.Height)) return false;
        for (int i = 0; i < _landmarks.Count; i++)
        {
            using var roi = new Mat(small, cuts[i]);
            var replacement = roi.Clone();
            _landmarks[i].Image.Dispose();
            _landmarks[i] = (_landmarks[i].Region, replacement);
        }
        return true;
    }

    public SpotReading Measure(Mat frame)
    {
        if (!IsCaptured || frame.Empty() || frame.Height < 200 || frame.Size() != _viewport)
            return SpotReading.Unrecognized(_landmarks.Count);
        using var small = Prepare(frame);
        SpotReading best = SpotReading.Unrecognized(_landmarks.Count);
        foreach (double zoom in Zooms)
        {
            var reading = MeasureAtZoom(small, zoom);
            if (reading.Inliers > best.Inliers ||
                (reading.Inliers == best.Inliers && reading.Inliers > 0 && reading.Error < best.Error))
                best = reading;
            // The unzoomed view is the common case; stop early when it already agrees fully.
            if (zoom == 1 && reading.Inliers == _landmarks.Count) break;
        }
        return best;
    }

    private SpotReading MeasureAtZoom(Mat small, double zoom)
    {
        int h = small.Height, w = small.Width;
        var offsets = new List<(double Dx, double Dy, double Score)>();
        foreach (var (region, reference) in _landmarks)
        {
            // Fishing animations change the field of view around the screen center.
            double cx = w / 2.0 + (region.X - w / 2.0) * zoom, cy = h / 2.0 + (region.Y - h / 2.0) * zoom;
            int tw = Math.Max(4, (int)Math.Round(region.Width * zoom)), th = Math.Max(4, (int)Math.Round(region.Height * zoom));
            int radius = (int)(h * SearchRadius);
            int left = Math.Max(0, (int)cx - radius), top = Math.Max(0, (int)cy - radius);
            int right = Math.Min(w, (int)cx + tw + radius), bottom = Math.Min(h, (int)cy + th + radius);
            if (right - left < tw + 2 || bottom - top < th + 2) continue;
            using var scaled = new Mat();
            Cv2.Resize(reference, scaled, new Size(tw, th), 0, 0, InterpolationFlags.Area);
            using var search = new Mat(small, new Rect(left, top, right - left, bottom - top));
            using var scores = new Mat();
            Cv2.MatchTemplate(search, scaled, scores, TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(scores, out _, out double correlation, out _, out Point location);
            if (!double.IsFinite(correlation) || correlation < MinCorrelation) continue;
            offsets.Add(((left + location.X - cx) / h, (top + location.Y - cy) / h, correlation));
        }
        return Consensus(offsets, _landmarks.Count, HomeTolerance);
    }

    /// <summary>Finds the largest group of landmarks that moved together. Public for tests.</summary>
    public static SpotReading Consensus(IReadOnlyList<(double Dx, double Dy, double Score)> offsets, int landmarks, double homeTolerance)
    {
        if (offsets.Count < SpotReading.MinimumInliers) return SpotReading.Unrecognized(landmarks);
        List<(double Dx, double Dy, double Score)> bestGroup = new();
        foreach (var seed in offsets)
        {
            var group = offsets.Where(o => Math.Abs(o.Dx - seed.Dx) <= InlierTolerance && Math.Abs(o.Dy - seed.Dy) <= InlierTolerance).ToList();
            if (group.Count > bestGroup.Count ||
                (group.Count == bestGroup.Count && group.Sum(g => g.Score) > bestGroup.Sum(g => g.Score)))
                bestGroup = group;
        }
        // Require agreement from at least half of the saved landmarks; a few repeated
        // textures (water, planks) must not be mistaken for the saved place.
        int required = Math.Max(SpotReading.MinimumInliers, (landmarks + 1) / 2);
        if (bestGroup.Count < required) return SpotReading.Unrecognized(landmarks);
        double dx = Median(bestGroup.Select(g => g.Dx)), dy = Median(bestGroup.Select(g => g.Dy));
        var state = Math.Sqrt(dx * dx + dy * dy) <= homeTolerance ? SpotState.Home : SpotState.Displaced;
        return new SpotReading(state, dx, dy, bestGroup.Count, landmarks, bestGroup.Average(g => g.Score));
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        int mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    private static Mat Prepare(Mat frame)
    {
        using var gray = new Mat();
        if (frame.Channels() == 1) frame.CopyTo(gray);
        else Cv2.CvtColor(frame, gray, frame.Channels() == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
        var small = new Mat();
        double scale = WorkHeight / (double)frame.Height;
        Cv2.Resize(gray, small, new Size(Math.Max(1, (int)Math.Round(frame.Width * scale)), WorkHeight), 0, 0, InterpolationFlags.Area);
        ImageSmoothing.Apply(small, small);
        return small;
    }

    public void Reset()
    {
        foreach (var landmark in _landmarks) landmark.Image.Dispose();
        _landmarks.Clear();
        _viewport = default;
    }

    public void Dispose() => Reset();
}
