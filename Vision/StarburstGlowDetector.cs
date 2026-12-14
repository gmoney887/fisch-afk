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
}
