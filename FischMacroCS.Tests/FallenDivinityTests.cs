using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>Fallen Divinity in its angel and devil forms, recorded live in a 3424x1353 window.</summary>
public class FallenDivinityTests
{
    private const int CropX = 968, CropY = 1001;
    private static readonly Size Recorded = new(3424, 1353);

    private static Mat Crop(string name) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory,
        "Fixtures", "fallen-divinity", $"{name}.png"));

    internal static Mat Window(int id, int width, int height) => Window($"frame_{id:00000000}", width, height);

    /// <summary>
    /// The recorded reel in a window of another shape: sized by its width, at the
    /// same distance from the usual rail height.
    /// </summary>
    internal static Mat Window(string name, int width, int height)
    {
        using var crop = Crop(name);
        double scale = new ReelLayout(width, height).ReelHeight / Recorded.Height;
        using var sized = new Mat();
        Cv2.Resize(crop, sized, new Size(), scale, scale, scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Linear);
        var frame = new Mat(height, width, MatType.CV_8UC3, new Scalar(70, 62, 80));
        int x = (int)Math.Round(width / 2.0 + (CropX - Recorded.Width / 2.0) * scale);
        int y = new ReelLayout(width, height).ToWindowY((int)Math.Round(CropY * scale));
        var target = new Rect(x, y, sized.Width, sized.Height) & new Rect(0, 0, width, height);
        using var area = new Mat(frame, target);
        using var part = new Mat(sized, new Rect(target.X - x, target.Y - y, target.Width, target.Height));
        part.CopyTo(area);
        return frame;
    }

    private static DetectionResult Read(VisionProcessor vision, Mat frame, MinigameTheme theme, out double? fill)
    {
        var layout = vision.GetReelLayout(frame.Size());
        var region = vision.GetReelCapture(layout);
        using var capture = new Mat(frame, region);
        var result = vision.ProcessReel(capture, region.X, region.Y, frame.Size(), theme, false, true);
        var view = vision.GetReelView(capture, region.X, region.Y, vision.GetReelLayout(frame.Size()));
        using var pixels = view.Pixels;
        fill = VisionProcessor.MeasureReelProgressFill(pixels, view.OffsetY, view.Height, result.ResolvedTheme);
        return result;
    }

    [Theory]
    [InlineData(3424, 1353)]
    [InlineData(3440, 1369)]
    [InlineData(2560, 1440)]
    [InlineData(2254, 1353)]
    [InlineData(1920, 1080)]
    [InlineData(1920, 1009)]
    [InlineData(1366, 768)]
    public void ReadsTheReelInEveryWindowShape(int width, int height)
    {
        double scale = new ReelLayout(width, height).ReelHeight / Recorded.Height;
        // 53/49: sword at or over the right end. 69: sword over the left end. 62: a feather's ring over the bar.
        foreach (var (id, left, right, sword, progress) in new[] { (42, 309, 1179, 745, .094), (49, 84, 953, 943, -1.0),
                     (53, 217, 1086, 1074, .126), (58, 76, 945, 883, .194), (62, 497, 1366, 1066, -1.0),
                     (67, 590, 1459, 790, .378), (69, 588, 1457, 593, -1.0), (73, 48, 917, 690, .444) })
            foreach (var theme in new[] { MinigameTheme.AutoCalibrate, MinigameTheme.FallenDivinity })
            {
                var vision = new VisionProcessor();
                using var frame = Window(id, width, height);
                using (Read(vision, frame, theme, out _)) { }
                // Once the rod is known, the capture reaches down to its meter.
                using var result = Read(vision, frame, theme, out double? fill);
                double Local(double x) => (x - width / 2.0) / scale + Recorded.Width / 2.0 - CropX;
                Assert.True(result.ResolvedTheme == MinigameTheme.FallenDivinity && result.BarFound && result.FishFound &&
                    Math.Abs(Local(result.BarLeft) - left) <= 12 && Math.Abs(Local(result.BarRight) - right) <= 12 &&
                    Math.Abs(Local(result.FishX) - sword) <= 5,
                    $"Frame {id}, {theme}: {result.DetectorPath}, sword {Local(result.FishX):0}, bar {Local(result.BarLeft):0}..{Local(result.BarRight):0}");
                if (progress < 0) continue;
                Assert.True(result.ReelProgressFound, $"Frame {id}: no meter");
                Assert.InRange(fill ?? -1, progress - .006, progress + .006);
            }
    }

    [Theory]
    [InlineData(3424, 1353)]
    [InlineData(2560, 1440)]
    [InlineData(1920, 1080)]
    [InlineData(1366, 768)]
    [InlineData(1920, 1009)]
    public void ReadsTheReelThroughEffects(int width, int height)
    {
        double scale = new ReelLayout(width, height).ReelHeight / Recorded.Height;
        // The Empyrean enchant's slash crosses the sword; it is steep in 331. Fire covers part of the meter
        // in 359. A feather bursts right on the sword in 1544, which only the bar and the meter survive.
        // Upright slashes hide the sword's core completely.
        foreach (var (name, left, right, sword, progress) in new[] { ("slash-267", 676, 1114, 873, .344),
                     ("slash-331", 520, 958, 745, .137), ("fire-359", 191, 628, 380, .402), ("burst-1544", 587, 1457, -1, .430),
                     ("slash-upright-182", 916, 1354, 1092, .443), ("slash-upright-138", 756, 1194, 947, .519) })
        {
            var vision = new VisionProcessor();
            using (var before = Window(42, width, height)) using (Read(vision, before, MinigameTheme.AutoCalibrate, out _)) { }
            using var frame = Window(name, width, height);
            using var result = Read(vision, frame, MinigameTheme.AutoCalibrate, out double? fill);
            double Local(double x) => (x - width / 2.0) / scale + Recorded.Width / 2.0 - CropX;
            Assert.True(result.ResolvedTheme == MinigameTheme.FallenDivinity && result.BarFound && result.ReelProgressFound &&
                Math.Abs(Local(result.BarLeft) - left) <= 12 && Math.Abs(Local(result.BarRight) - right) <= 12 &&
                result.FishFound == sword >= 0 && (sword < 0 || Math.Abs(Local(result.FishX) - sword) <= 8),
                $"{name}: {result.DetectorPath}, sword {Local(result.FishX):0}, bar {Local(result.BarLeft):0}..{Local(result.BarRight):0}, meter {fill:0.000}");
            Assert.InRange(fill ?? -1, progress - .01, progress + .01);
        }
    }

    [Theory]
    [InlineData(3424, 1353)]
    [InlineData(3440, 1369)]
    [InlineData(2560, 1440)]
    [InlineData(2254, 1353)]
    [InlineData(1920, 1080)]
    [InlineData(1920, 1009)]
    [InlineData(1366, 768)]
    public void ReadsTheDevilFormInEveryWindowShape(int width, int height)
    {
        double scale = new ReelLayout(width, height).ReelHeight / Recorded.Height;
        // 28: the rail's veins touch the rim of the bar. 35 and 37: a slash and fire over the sword.
        foreach (var (name, left, right, sword, progress) in new[] { ("devil-20", 562, 927, 745, .060), ("devil-28", 278, 645, 800, -1.0),
                     ("devil-30", 107, 473, 839, .186), ("devil-slash-35", 30, 395, 1075, -1.0), ("devil-37", 30, 395, 1088, .087) })
            foreach (var theme in new[] { MinigameTheme.AutoCalibrate, MinigameTheme.FallenDivinity })
            {
                var vision = new VisionProcessor();
                using var frame = Window(name, width, height);
                using (Read(vision, frame, theme, out _)) { }
                using var result = Read(vision, frame, theme, out double? fill);
                double Local(double x) => (x - width / 2.0) / scale + Recorded.Width / 2.0 - CropX;
                Assert.True(result.ResolvedTheme == MinigameTheme.FallenDivinity && result.BarFound && result.FishFound &&
                    Math.Abs(Local(result.BarLeft) - left) <= 12 && Math.Abs(Local(result.BarRight) - right) <= 12 &&
                    Math.Abs(Local(result.FishX) - sword) <= 5,
                    $"{name}, {theme}: {result.DetectorPath}, sword {Local(result.FishX):0}, bar {Local(result.BarLeft):0}..{Local(result.BarRight):0}");
                if (progress < 0) continue;
                Assert.True(result.ReelProgressFound, $"{name}: no meter");
                Assert.InRange(fill ?? -1, progress - .01, progress + .01);
            }
    }

    [Fact]
    public void ABarWithoutItsSwordDoesNotStartAReel()
    {
        using var frame = Window("burst-1544", 3424, 1353);
        using var result = Read(new VisionProcessor(), frame, MinigameTheme.AutoCalibrate, out _);
        Assert.False(result.ResolvedTheme == MinigameTheme.FallenDivinity && result.HasLiveReel);
    }

    [Fact]
    public void SeesNoReelBeforeOne()
    {
        using var frame = Window(36, 3424, 1353);
        using var result = Read(new VisionProcessor(), frame, MinigameTheme.AutoCalibrate, out _);
        Assert.False(result.HasLiveReel);
    }

    [Fact]
    public void AHiddenSwordIsMissingAndNotReplacedByScenery()
    {
        var vision = new VisionProcessor();
        using var frame = Window(58, 3424, 1353);
        using (var first = Read(vision, frame, MinigameTheme.AutoCalibrate, out _)) Assert.True(first.HasLiveReel);
        Cv2.Rectangle(frame, new Rect(CropX + 860, CropY, 45, 220), new Scalar(70, 62, 80), -1);
        for (int i = 0; i < 20; i++)
        {
            using var next = Read(vision, frame, MinigameTheme.AutoCalibrate, out _);
            Assert.False(next.FishFound);
        }
    }

    [Fact]
    public void LeavesTheRodOnceItsReelIsGone()
    {
        var vision = new VisionProcessor();
        using var reel = Window(58, 3424, 1353);
        using (Read(vision, reel, MinigameTheme.AutoCalibrate, out _)) { }
        var usual = new ReelLayout(3424, 1353).CaptureRegion;
        Assert.True(vision.GetReelCapture(vision.GetReelLayout(reel.Size())).Bottom > usual.Bottom);
        using var scenery = Window(36, 3424, 1353);
        for (int i = 0; i < 40; i++) using (var next = Read(vision, scenery, MinigameTheme.AutoCalibrate, out _)) Assert.False(next.HasLiveReel);
        Assert.Equal(usual, vision.GetReelCapture(vision.GetReelLayout(reel.Size())));
    }

    [Fact]
    public void LeavesEveryOtherFixtureToItsOwnReader()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        int seen = 0;
        var mistaken = new List<string>();
        foreach (string file in Directory.EnumerateFiles(root, "*.png", SearchOption.AllDirectories))
        {
            if (Path.GetRelativePath(root, file) is var name && name.StartsWith("fallen-divinity")) continue;
            using var image = Cv2.ImRead(file);
            // Reel crops of the 3440x1369 recordings.
            if (image.Height is < 200 or > 300 || image.Width < 1400) continue;
            seen++;
            if (FallenDivinityReelDetector.Find(image, 1013, 1369) is not null) mistaken.Add(name);
        }
        Assert.Empty(mistaken);
        Assert.True(seen > 100, $"Only {seen} fixtures were compared");
    }
}
