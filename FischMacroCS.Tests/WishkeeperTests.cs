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
    public void LeavesOtherRodsToTheirOwnReaders(string fixture)
    {
        using var crop = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        using var result = new VisionProcessor().ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.NotEqual(MinigameTheme.Wishkeeper, result.ResolvedTheme);
    }
}
