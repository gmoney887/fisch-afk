using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public class RandomRodTests
{
    // Retained reel-region crops (968,1013) from the 3440x1369 session
    // session_20261116_024836_363_9d610db806794f3dba6885f2ef82a82a.
    private static Mat Frame(int id) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory,
        "Fixtures", "random-rod", $"frame_{id:00000000}.png"));

    [Theory]
    [InlineData(MinigameTheme.AutoCalibrate, 1369)]
    [InlineData(MinigameTheme.Default, 1080)]
    [InlineData(MinigameTheme.RandomRod, 720)]
    public void FollowsEntryArrowOverlapEscapeAndExit(MinigameTheme theme, int height)
    {
        var vision = new VisionProcessor();
        double scale = height / 1369.0;
        int x = (int)Math.Round(968 * scale), y = (int)Math.Round(1013 * scale);
        foreach (var (id, left, right, fish) in new[] { (26,596,908,752), (28,596,908,752),
                     (40,470,783,752), (45,168,480,714), (54,58,370,657), (59,57,372,641), (62,0,0,0) })
        {
            using var source = Frame(id);
            using var crop = new Mat();
            Cv2.Resize(source, crop, new Size(), scale, scale);
            using var result = vision.ProcessTrack(crop, x, y, height / 1080.0, theme, false);
            if (id == 62) { Assert.False(result.HasLiveReel); continue; }
            Assert.True(result.ResolvedTheme == MinigameTheme.RandomRod && result.HasLiveReel &&
                Math.Abs(result.FishX - x - fish * scale) <= 3 &&
                Math.Abs(result.BarLeft - x - left * scale) <= 3 &&
                Math.Abs(result.BarRight - x - right * scale) <= 3,
                $"Frame {id} at {height}: {result.DetectorPath}, fish {result.FishX-x}, bar {result.BarLeft-x}..{result.BarRight-x}");
        }
    }

    [Fact]
    public void MeasuresWideSingleArrowBarIndependentlyOfPreviousReelWidth()
    {
        using var crop = Frame(324); // Earlier reel in session_20261116_022519.
        using var reading = new VisionProcessor().ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.Equal(MinigameTheme.RandomRod, reading.ResolvedTheme);
        Assert.InRange(reading.BarLeft - 968, 509, 513);
        Assert.InRange(reading.BarRight - 968, 1416, 1420);
        Assert.InRange(reading.FishX - 968, 942, 946);
    }

    [Fact]
    public void MeasuresBlackProgressFromTheLeftEdge()
    {
        using var early = Frame(28);
        using var later = Frame(45);
        double? Fill(Mat crop) => VisionProcessor.MeasureReelProgressFill(crop, 1013, 1369, MinigameTheme.RandomRod);
        Assert.InRange(Fill(early) ?? -1, .038, .044);
        Assert.InRange(Fill(later) ?? -1, .090, .098);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RequiresFreshMarkerAndArrowEvidence(bool removeMarker)
    {
        var vision = new VisionProcessor();
        using var crop = Frame(28);
        DetectionResult Read() => vision.ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.RandomRod, false);
        using var first = Read();
        Assert.True(first.HasLiveReel);
        if (removeMarker)
            Cv2.Rectangle(crop, new Rect(742, 99, 20, 118), Scalar.White, -1);
        else
        {
            Cv2.Rectangle(crop, new Rect(614, 139, 47, 45), Scalar.White, -1);
            Cv2.Rectangle(crop, new Rect(844, 139, 47, 45), Scalar.White, -1);
        }
        using var next = Read();
        Assert.False(next.HasLiveReel);
    }

    [Theory]
    [InlineData(720)]
    [InlineData(1080)]
    [InlineData(1369)]
    [InlineData(2160)]
    public void DetectsNarrowWhiteAndEscapedRedBarsAcrossViewports(int height)
    {
        var vision = new VisionProcessor();
        double scale = height / 1369.0;
        int x = (int)Math.Round(968 * scale), y = (int)Math.Round(1013 * scale);
        foreach (var (id, left, right, fish) in new[] { (405, 651, 853, 752), (436, 58, 245, 254), (440, 58, 259, 309) })
        {
            using var source = Frame(id);
            using var crop = height == 1369 ? source.Clone() : new Mat();
            if (height != 1369) Cv2.Resize(source, crop, new Size(), scale, scale);
            using var result = vision.ProcessTrack(crop, x, y, height / 1080.0, MinigameTheme.AutoCalibrate, false);
            Assert.True(result.ResolvedTheme == MinigameTheme.RandomRod && result.HasLiveReel &&
                Math.Abs(result.FishX - x - fish * scale) <= 4 &&
                Math.Abs(result.BarLeft - x - left * scale) <= 4 &&
                Math.Abs(result.BarRight - x - right * scale) <= 4,
                $"Frame {id} at {height}: {result.DetectorPath}, fish {result.FishX - x}, bar {result.BarLeft - x}..{result.BarRight - x}");
        }
    }

    [Theory]
    [InlineData(831)] // Touching inner edge of the sole visible right arrow (844..891)
    [InlineData(846)] // Partially overlapping inner portion of the sole visible right arrow
    public void DetectsSoleRemainingArrowWhenTouchedOrOverlappedByMarker(int newMarkerLeft)
    {
        using var crop = Frame(28);
        // Hide left arrow so only the right arrow remains visible.
        Cv2.Rectangle(crop, new Rect(614, 139, 47, 45), Scalar.White, -1);
        // Erase original marker (white inside bar rows 126..196, neighboring water above/below).
        using (var patchAbove = new Mat(crop, new Rect(710, 99, 20, 27)))
        using (var dstAbove = new Mat(crop, new Rect(742, 99, 20, 27)))
            patchAbove.CopyTo(dstAbove);
        Cv2.Rectangle(crop, new Rect(742, 126, 20, 71), Scalar.White, -1);
        using (var patchBelow = new Mat(crop, new Rect(710, 197, 20, 20)))
        using (var dstBelow = new Mat(crop, new Rect(742, 197, 20, 20)))
            patchBelow.CopyTo(dstBelow);
        // Draw crisp black vertical fish marker touching or clipping the right arrow.
        Cv2.Rectangle(crop, new Rect(newMarkerLeft, 106, 14, 111), Scalar.Black, -1);

        using var result = new VisionProcessor().ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.Equal("RandomRod", result.DetectorPath);
        Assert.Equal(MinigameTheme.RandomRod, result.ResolvedTheme);
        Assert.True(result.HasLiveReel);
        Assert.InRange(result.BarLeft - 968, 594, 598);
        Assert.InRange(result.BarRight - 968, 906, 910);
        Assert.InRange(result.FishX - 968, newMarkerLeft + 5, newMarkerLeft + 9);
    }

    [Fact]
    public void AutoCalibrateHoldsRandomRodAcrossMomentaryArrowOcclusionAndClearsOnExit()
    {
        var vision = new VisionProcessor();
        using var entry = Frame(28);
        using var first = vision.ProcessTrack(entry, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.Equal("RandomRod", first.DetectorPath);
        Assert.True(first.HasLiveReel);

        // Paint out both outward arrows while the Random Rod black progress meter remains.
        using var occluded = Frame(28);
        Cv2.Rectangle(occluded, new Rect(614, 139, 47, 45), Scalar.White, -1);
        Cv2.Rectangle(occluded, new Rect(844, 139, 47, 45), Scalar.White, -1);
        using var held = vision.ProcessTrack(occluded, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.Equal("RandomRod", held.DetectorPath);
        Assert.Equal(MinigameTheme.RandomRod, held.ResolvedTheme);
        Assert.False(held.HasLiveReel);
        Assert.False(held.BarFound);
        Assert.False(held.FishFound);

        // Once the reel exits (no black meter and no Random Rod body), the hint clears cleanly.
        using var exit = Frame(62);
        using var ended = vision.ProcessTrack(exit, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.NotEqual("RandomRod", ended.DetectorPath);
        Assert.False(ended.HasLiveReel);
    }
}
