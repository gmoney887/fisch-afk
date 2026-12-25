using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public class NeverAfterTests
{
    // Retained reel captures (406,746) from the 1920x1009 session
    // session_20261225_033740_933_0f48c0575ad84e8faef08b029683d950.
    private static readonly Size Recorded = new(1920, 1009);
    private static readonly Rect Capture = new(406, 746, 1108, 202);
    private static Mat Frame(int id) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory,
        "Fixtures", "never-after", $"frame_{id:00000000}.png"));

    // Bar ends, fish and fill width measured on the recorded pixels.
    // 24: waiting. 42: red slash. 46, 50, 56: red tint. 47: fish at the bar's
    // end under a slash. 60: the bar has grown and a slash crosses its end.
    public static readonly (int Id, int Left, int Right, int Fish, double Fill)[] Reels =
    [
        (24, 436, 672, 553, .073), (42, 609, 915, 553, .226), (46, 589, 916, 553, .251), (47, 566, 881, 553, .250),
        (50, 276, 620, 553, .292), (56, 216, 623, 553, .390), (60, 178, 588, 553, .479)
    ];

    // The recorded reel, resized by window width and placed at the usual height.
    private static Mat InWindow(Mat source, Size window)
    {
        double scale = window.Width / (double)Recorded.Width;
        var target = new Mat(window, MatType.CV_8UC3, new Scalar(90, 80, 80));
        using var reel = new Mat();
        Cv2.Resize(source, reel, new Size(), scale, scale, scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Cubic);
        int x = (int)Math.Round(Capture.X * scale);
        int y = (int)Math.Round(window.Height * .8524 + (Capture.Y - Recorded.Height * .8524) * scale);
        var place = new Rect(x, y, reel.Width, reel.Height) & new Rect(0, 0, window.Width, window.Height);
        using var visible = new Mat(reel, new Rect(place.X - x, place.Y - y, place.Width, place.Height));
        using var area = new Mat(target, place);
        visible.CopyTo(area);
        return target;
    }

    [Theory]
    [InlineData(1920, 1009, MinigameTheme.AutoCalibrate)]
    [InlineData(1920, 1009, MinigameTheme.Default)]
    [InlineData(1920, 1009, MinigameTheme.NeverAfter)]
    [InlineData(1920, 1009, MinigameTheme.Ruinous)]
    [InlineData(3440, 1369, MinigameTheme.AutoCalibrate)]
    [InlineData(2560, 1369, MinigameTheme.AutoCalibrate)]
    [InlineData(2254, 1353, MinigameTheme.AutoCalibrate)]
    [InlineData(1366, 705, MinigameTheme.AutoCalibrate)]
    [InlineData(1280, 720, MinigameTheme.AutoCalibrate)]
    public void FollowsTheDarkBarAndWhiteFishInAnyWindow(int width, int height, MinigameTheme theme)
    {
        var window = new Size(width, height);
        double scale = width / (double)Recorded.Width;
        var vision = new VisionProcessor();
        foreach (var (id, left, right, fish, fill) in Reels)
        {
            using var source = Frame(id);
            using var frame = InWindow(source, window);
            var layout = vision.GetReelLayout(window);
            var region = vision.GetReelCapture(layout);
            using var capture = new Mat(frame, region);
            using var result = vision.ProcessReel(capture, region.X, region.Y, window, theme, false, acquiring: id == 24);
            var view = vision.GetReelView(capture, region.X, region.Y, vision.GetReelLayout(window));
            using var pixels = view.Pixels;
            double? measured = VisionProcessor.MeasureReelProgressFill(pixels, view.OffsetY, view.Height, result.ResolvedTheme);
            double Local(double x) => x / scale - Capture.X;
            Assert.True(result.ResolvedTheme == MinigameTheme.NeverAfter && result.HasLiveReel &&
                result.BarFound && result.FishFound && result.ReelProgressFound &&
                Math.Abs(Local(result.BarLeft) - left) <= 5 && Math.Abs(Local(result.BarRight) - right) <= 5 &&
                Math.Abs(Local(result.FishX) - fish) <= 4 && Math.Abs((measured ?? -1) - fill) <= .004,
                $"Frame {id} at {window}: {result.DetectorPath}, fish {Local(result.FishX):F0}, " +
                $"bar {Local(result.BarLeft):F0}..{Local(result.BarRight):F0}, fill {measured:F3}");
        }
    }

    [Theory]
    [InlineData("fish")]
    [InlineData("bar")]
    [InlineData("meter")]
    public void IncompleteReelCannotStart(string missing)
    {
        using var frame = Frame(24);
        Cv2.Rectangle(frame, missing switch
        {
            "fish" => new Rect(535, 70, 40, 75),
            "bar" => new Rect(430, 95, 250, 42),
            _ => new Rect(338, 164, 435, 18)
        }, new Scalar(120, 110, 110), -1);
        using var result = new VisionProcessor().ProcessReel(frame, Capture.X, Capture.Y, Recorded, MinigameTheme.AutoCalibrate, false);
        Assert.NotEqual(MinigameTheme.NeverAfter, result.ResolvedTheme);
    }

    [Fact]
    public void HiddenFishDoesNotEndAReelThatIsStillRunning()
    {
        var vision = new VisionProcessor();
        using var frame = Frame(24);
        DetectionResult Read() => vision.ProcessReel(frame, Capture.X, Capture.Y, Recorded, MinigameTheme.AutoCalibrate, false);
        using var first = Read();
        Assert.True(first.HasLiveReel && first.FishFound);
        Cv2.Rectangle(frame, new Rect(535, 70, 40, 75), new Scalar(120, 110, 110), -1);
        using var hidden = Read();
        Assert.Equal(MinigameTheme.NeverAfter, hidden.ResolvedTheme);
        Assert.True(hidden.BarFound && hidden.ReelProgressFound && !hidden.FishFound);
        using var gone = Frame(16);
        using var ended = vision.ProcessReel(gone, Capture.X, Capture.Y, Recorded, MinigameTheme.AutoCalibrate, false);
        Assert.False(ended.HasLiveReel || ended.BarFound);
    }

    [Theory]
    [InlineData(21)]
    [InlineData(24)]
    [InlineData(27)]
    [InlineData(28)]
    public void OrdinaryNatesBladeKeepsItsOwnReader(int id)
    {
        using var frame = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", $"nate_{id}.png"));
        using var result = new VisionProcessor().ProcessTrack(frame, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.True(result.HasLiveReel);
        Assert.Equal(MinigameTheme.Ruinous, result.ResolvedTheme);
    }
}
