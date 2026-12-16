using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>
/// Finds the warm-white starburst that Northstar-mutation fish flash over
/// their own needle during the reel (Dec 13 recordings). The burst hides the
/// needle, and the needle search then latches onto a far-away false target.
/// The burst is centred on the fish, so its centre stands in for the needle.
/// </summary>
public static class StarburstGlowDetector
{
    public readonly record struct Glow(double CenterX, int Left, int Right, int Pixels);

    // The reel bar is cool white (blue above red); the burst is cream or
    // pale yellow (red above blue). Snow and grey scenery have blue ~= red.
    private static unsafe bool IsGlow(byte* p) =>
        p[2] > 225 && p[1] > 215 && p[0] < p[2] - 12 && p[0] > 120;

    public static unsafe Glow? Find(Mat pixels, int offsetX, double viewportHeight)
    {
        if (pixels.Empty() || pixels.Type() != MatType.CV_8UC3 || viewportHeight <= 0) return null;
        const int step = 2;
        int width = pixels.Width, height = pixels.Height;
        var columns = new int[width];
        int total = 0;
        byte* data = (byte*)pixels.Data;
        long stride = pixels.Step();
        for (int y = 0; y < height; y += step)
        {
            byte* row = data + y * stride;
            for (int x = 0; x < width; x += step)
                if (IsGlow(row + x * 3)) { columns[x]++; total++; }
        }
        // At least a (.05 vh)^2 patch of burst pixels, counted at 1/step^2.
        double needed = viewportHeight * .05 * viewportHeight * .05 / (step * step);
        if (total < needed) return null;
        int Percentile(double share)
        {
            int target = (int)Math.Ceiling(total * share), seen = 0;
            for (int x = 0; x < width; x++) { seen += columns[x]; if (seen >= target) return x; }
            return width - 1;
        }
        int left = Percentile(.1), center = Percentile(.5), right = Percentile(.9);
        // The burst is a compact flare; sunlit sand or snow spreads wide.
        if (right - left > viewportHeight * .12) return null;
        return new Glow(offsetX + center, offsetX + left, offsetX + right, total * step * step);
    }

    /// <summary>
    /// Replaces a needle reading that the burst has thrown far from the fish.
    /// Returns true when <paramref name="fishX"/> was set from the burst.
    /// </summary>
    public static bool TryCorrectFish(Glow? glow, double lastTrustedFishX, bool readingFound, double readingX,
        double trackWidth, out double fishX)
    {
        fishX = readingX;
        if (glow is not { } g || lastTrustedFishX <= 0 || trackWidth <= 0) return false;
        // The burst must sit where the fish last was: it rides on the fish.
        if (Math.Abs(g.CenterX - lastTrustedFishX) > trackWidth * .15) return false;
        // A reading close to the burst is the real needle showing through, and
        // one that moved smoothly from the last fish is a needle the burst does
        // not cover (a lamp or flare that only happens to be nearby).
        if (readingFound && (Math.Abs(readingX - g.CenterX) <= trackWidth * .05 ||
            Math.Abs(readingX - lastTrustedFishX) <= trackWidth * .1)) return false;
        fishX = g.CenterX;
        return true;
    }

    // The track is dark navy; the bar (and a burst over it) is pale.
    private static unsafe bool IsTrack(byte* p) => p[0] < 110 && p[1] < 80 && p[2] < 60 && p[0] >= p[2];
    private static unsafe bool IsPale(byte* p) => p[0] > 120 && p[1] > 120 && p[2] > 120;

    /// <summary>
    /// Pale runs along the reel track, in crop columns. The needle, the arrow
    /// icon and small gaps inside the bar are bridged. Scenery past the track
    /// ends is saturated, not pale, so a bar at the end stops at the end.
    /// </summary>
    private static unsafe List<(int L, int R)> PaleRuns(Mat pixels, int bridge)
    {
        var runs = new List<(int L, int R)>();
        if (pixels.Empty() || pixels.Type() != MatType.CV_8UC3) return runs;
        int width = pixels.Width, height = pixels.Height;
        byte* data = (byte*)pixels.Data;
        long stride = pixels.Step();
        // Track rows: mostly dark navy across the width.
        var rows = new List<int>();
        for (int y = 0; y < height; y++)
        {
            byte* row = data + y * stride; int dark = 0;
            for (int x = 0; x < width; x += 4) if (IsTrack(row + x * 3)) dark++;
            if (dark * 4 > width * .4) rows.Add(y);
        }
        if (rows.Count < 6) return runs;
        var open = new bool[width];
        for (int x = 0; x < width; x++)
        {
            int pale = 0;
            foreach (int y in rows) if (IsPale(data + y * stride + x * 3)) pale++;
            open[x] = pale * 10 >= rows.Count * 3;
        }
        for (int x = 0, last = -1; x < width; x++)
        {
            if (!open[x]) continue;
            if (last >= 0 && x - last > 1 && x - last <= bridge) for (int k = last + 1; k < x; k++) open[k] = true;
            last = x;
        }
        for (int x = 0; x < width;)
        {
            if (!open[x]) { x++; continue; }
            int s = x; while (x < width && open[x]) x++;
            runs.Add((s, x - 1));
        }
        return runs;
    }

    /// <summary>
    /// Width of the pale bar around a detected bar centre, on a clear frame.
    /// The bar search reads a slightly narrower body; burst reads use this one.
    /// </summary>
    public static int? MeasureBarWidth(Mat pixels, int offsetX, double barCenter, int detectedWidth)
    {
        int c = (int)Math.Round(barCenter - offsetX);
        foreach (var r in PaleRuns(pixels, Math.Max(4, detectedWidth / 8)))
            if (c >= r.L && c <= r.R)
            {
                int w = r.R - r.L + 1;
                return w >= detectedWidth * .9 && w <= detectedWidth * 1.3 ? w : null;
            }
        return null;
    }

    /// <summary>
    /// Reads the reel bar through a burst. The burst washes out the bar's
    /// colour, so the bar search loses it, but the bar still stands out from
    /// the dark track on both sides. An edge inside the burst can be the burst
    /// spilling onto the track, so that side is rebuilt from the other edge and
    /// the pale bar width seen before the burst. Returns absolute x coordinates.
    /// </summary>
    public static (int Left, int Right)? FindBar(Mat pixels, int offsetX, Glow glow, int expectedWidth, double expectedCenter)
    {
        if (expectedWidth <= 0) return null;
        int localCenter = (int)Math.Round(expectedCenter - offsetX);
        int gl = glow.Left - offsetX, gr = glow.Right - offsetX;
        (int L, int R)? best = null; int bestScore = int.MaxValue;
        foreach (var (s, e) in PaleRuns(pixels, Math.Max(4, expectedWidth / 8)))
        {
            if (e - s + 1 < expectedWidth / 3) continue;
            // The run must hold the burst or the expected bar position.
            if (!(e >= gl && s <= gr || localCenter >= s && localCenter <= e)) continue;
            int score = Math.Abs((s + e) / 2 - localCenter);
            if (score < bestScore) { bestScore = score; best = (s, e); }
        }
        if (best is not { } run) return null;
        int margin = Math.Max(3, expectedWidth / 40);
        bool leftInGlow = run.L >= gl - margin && run.L <= gr + margin;
        bool rightInGlow = run.R >= gl - margin && run.R <= gr + margin;
        int w = run.R - run.L + 1, left, right;
        if (!leftInGlow && !rightInGlow)
        {
            if (Math.Abs(w - expectedWidth) > expectedWidth * .08) return null;
            left = run.L; right = run.R;
        }
        else if (leftInGlow && rightInGlow) return null;
        else if (leftInGlow) { right = run.R; left = right - expectedWidth + 1; }
        else { left = run.L; right = left + expectedWidth - 1; }
        // The burst only adds pale pixels; a rebuilt bar never extends past them.
        if (left < run.L - margin || right > run.R + margin) return null;
        return (offsetX + left, offsetX + right);
    }
}
