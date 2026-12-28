using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public class WishkeeperTests
{
    // Retained reel-region crops (968,1013) from the 3440x1369 session
    // session_20261217_174613_857_719285f7f856415d85c17fe4297b76d2.
    private static Mat Frame(int id) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory,
        "Fixtures", "wishkeeper", $"frame_{id:00000000}.png"));

    [Theory]
    [InlineData(MinigameTheme.AutoCalibrate, 1369)]
    [InlineData(MinigameTheme.Default, 1080)]
    [InlineData(MinigameTheme.Wishkeeper, 720)]
    public void FollowsDecoratedBarAcrossTheTrackAndUnderTheMarker(MinigameTheme theme, int height)
    {
        var vision = new VisionProcessor();
        double scale = height / 1369.0;
        int x = (int)Math.Round(968 * scale), y = (int)Math.Round(1013 * scale);
        // 86/100/145: bar at the left stop. 113/124/131: bar moving under the
        // snow cap. 118: marker over the bar. 148: reel sliding away.
        foreach (var (id, left, right, fish) in new[] { (86, 51, 742, 791), (100, 51, 742, 932),
                     (113, 98, 781, 1198), (118, 695, 1359, 1237), (124, 76, 756, 1276),
                     (131, 92, 773, 1298), (145, 51, 733, 1194), (148, 0, 0, 0) })
        {
            using var source = Frame(id);
            using var crop = new Mat();
            Cv2.Resize(source, crop, new Size(), scale, scale);
            using var result = vision.ProcessTrack(crop, x, y, height / 1080.0, theme, false);
            if (id == 148) { Assert.False(result.HasLiveReel); continue; }
            Assert.True(result.ResolvedTheme == MinigameTheme.Wishkeeper && result.HasLiveReel &&
                Math.Abs(result.FishX - x - fish * scale) <= 3 &&
                Math.Abs(result.BarLeft - x - left * scale) <= 3 &&
                Math.Abs(result.BarRight - x - right * scale) <= 3,
                $"Frame {id} at {height}: {result.DetectorPath}, fish {result.FishX - x}, bar {result.BarLeft - x}..{result.BarRight - x}");
        }
    }

    // Plain red bar without the blue tint, from the 3440x1369 sessions
    // session_20261228_203637_429_6edba18e7d8846dc8d5cffd79901eb61 (a_) and
    // session_20261228_203805_237_b60db94e791246408d90f7cdc68c883d (b_).
    [Theory]
    [InlineData(MinigameTheme.AutoCalibrate, 1369)]
    [InlineData(MinigameTheme.Default, 1080)]
    [InlineData(MinigameTheme.Wishkeeper, 720)]
    public void FollowsThePlainRedBar(MinigameTheme theme, int height)
    {
        var vision = new VisionProcessor();
        double scale = height / 1369.0;
        int x = (int)Math.Round(968 * scale), y = (int)Math.Round(1013 * scale);
        // a_469 and b_99/b_165 sit at the left stop. a_451, a_487 and b_165
        // carry fire or glow effects. In b_143 the marker crosses the bar.
        foreach (var (name, left, right, fish) in new[] { ("a_00000441", 340, 1046, 752),
                     ("a_00000451", 508, 1176, 1012), ("a_00000469", 52, 708, 1090),
                     ("a_00000487", 179, 808, 918), ("b_00000099", 51, 758, 748),
                     ("b_00000143", 399, 1105, 752), ("b_00000165", 57, 728, 241) })
        {
            using var source = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "wishkeeper-plain", name + ".png"));
            using var crop = new Mat();
            Cv2.Resize(source, crop, new Size(), scale, scale);
            using var result = vision.ProcessTrack(crop, x, y, height / 1080.0, theme, false);
            Assert.True(result.ResolvedTheme == MinigameTheme.Wishkeeper && result.HasLiveReel &&
                Math.Abs(result.FishX - x - fish * scale) <= 3 &&
                Math.Abs(result.BarLeft - x - left * scale) <= 3 &&
                Math.Abs(result.BarRight - x - right * scale) <= 3,
                $"{name} at {height}: {result.DetectorPath}, fish {result.FishX - x}, bar {result.BarLeft - x}..{result.BarRight - x}");
        }
    }

    // a_491: a gold burst hides the marker and the bar's left end (visible
    // red starts near 870-930). b_166: fire covers the marker's upper half.
    [Theory]
    [InlineData("a_00000441", "a_00000491", 860, 940, 1420)]
    [InlineData("b_00000165", "b_00000166", 52, 58, 726)]
    public void KeepsTheBarWhileAnEffectHidesTheMarker(string before, string hidden, int minLeft, int maxLeft, int right)
    {
        Mat Plain(string name) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "wishkeeper-plain", name + ".png"));
        using var seen = Plain(before);
        using var covered = Plain(hidden);
        DetectionResult Read(VisionProcessor vision, Mat crop) => vision.ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);

        // Without a recent marker there is nothing to tie the red bar to.
        using (var cold = Read(new VisionProcessor(), covered))
            Assert.False(cold.BarFound || cold.ResolvedTheme == MinigameTheme.Wishkeeper);

        var vision = new VisionProcessor();
        using (var first = Read(vision, seen)) Assert.True(first.HasLiveReel);
        using var result = Read(vision, covered);
        Assert.Equal(MinigameTheme.Wishkeeper, result.ResolvedTheme);
        Assert.True(result.BarFound);
        Assert.False(result.FishFound);
        Assert.InRange(result.BarLeft - 968, minLeft, maxLeft);
        Assert.InRange(result.BarRight - 968, right - 3, right + 3);
    }

    [Fact]
    public void ForgetsTheMarkerAfterAboutASecond()
    {
        Mat Plain(string name) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "wishkeeper-plain", name + ".png"));
        using var seen = Plain("b_00000165");
        using var covered = Plain("b_00000166");
        using var empty = Frame(148);
        var vision = new VisionProcessor();
        DetectionResult Read(Mat crop) => vision.ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        using (var first = Read(seen)) Assert.True(first.HasLiveReel);
        for (int i = 0; i < 45; i++) Read(empty).Dispose();
        using var late = Read(covered);
        Assert.False(late.BarFound && late.ResolvedTheme == MinigameTheme.Wishkeeper);
    }

    [Fact]
    public void ReelContextAcquiresTheBarFromAFullCapture()
    {
        using var band = Frame(118);
        using var frame = new Mat(1369, 3440, MatType.CV_8UC3, new Scalar(60, 55, 50));
        band.CopyTo(new Mat(frame, new Rect(968, 1013, band.Width, band.Height)));
        using var result = new VisionProcessor().ProcessReelContext(frame, MinigameTheme.AutoCalibrate);
        Assert.Equal(MinigameTheme.Wishkeeper, result.ResolvedTheme);
        Assert.True(result.HasLiveReel);
        Assert.InRange(result.BarLeft - 968, 692, 698);
        Assert.InRange(result.FishX - 968, 1234, 1240);
    }

    [Fact]
    public void MeasuresTheOrdinaryWhiteProgressFill()
    {
        using var early = Frame(86);
        using var later = Frame(131);
        double? Fill(Mat crop) => VisionProcessor.MeasureReelProgressFill(crop, 1013, 1369, MinigameTheme.Wishkeeper);
        Assert.True(Fill(early) > Fill(later));
        Assert.InRange(Fill(later) ?? -1, .05, .20);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RequiresFreshMarkerAndBarEvidence(bool removeMarker)
    {
        var vision = new VisionProcessor();
        using var crop = Frame(100);
        DetectionResult Read() => vision.ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.Wishkeeper, false);
        using var first = Read();
        Assert.True(first.HasLiveReel);
        if (removeMarker)
            Cv2.Rectangle(crop, new Rect(920, 90, 26, 125), Scalar.White, -1);
        else
            Cv2.Rectangle(crop, new Rect(40, 100, 720, 110), new Scalar(30, 25, 22), -1);
        using var next = Read();
        Assert.False(next.HasLiveReel);
    }

    [Theory]
    [InlineData("oath_red_45.png")]
    [InlineData("nov04-reel/oath_236.png")]
    [InlineData("nov04-reel/oath_258.png")]
    [InlineData("random-rod/frame_00000045.png")]
    [InlineData("bright-meter/frame_00003000.png")]
    [InlineData("catch-end-dec15/frame_00000345.png")]
    [InlineData("oath_red_475.png")]
    [InlineData("reel_dim_bar_524.png")]
    public void LeavesOtherRodsToTheirOwnReaders(string fixture)
    {
        using var crop = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        using var result = new VisionProcessor().ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.NotEqual(MinigameTheme.Wishkeeper, result.ResolvedTheme);
    }
}
