using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>Fabulous Rod and Lemonade Serenade, recorded live in a 1920x1009 window.</summary>
public class PaintedReelTests
{
    private const int CropX = 406, CropY = 746;
    private static readonly Size Window = new(1920, 1009);

    private static Mat Frame(string rod, int id) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory,
        "Fixtures", rod, $"frame_{id:00000000}.png"));

    private static DetectionResult Read(VisionProcessor vision, Mat source, double scale, MinigameTheme theme, out double? fill)
    {
        using var crop = new Mat();
        Cv2.Resize(source, crop, new Size(), scale, scale, scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Linear);
        var window = new Size((int)Math.Round(Window.Width * scale), (int)Math.Round(Window.Height * scale));
        int x = (int)Math.Round(CropX * scale), y = (int)Math.Round(CropY * scale);
        var result = vision.ProcessReel(crop, x, y, window, theme, false, true);
        var view = vision.GetReelView(crop, x, y, vision.GetReelLayout(window));
        using var pixels = view.Pixels;
        fill = VisionProcessor.MeasureReelProgressFill(pixels, view.OffsetY, view.Height, result.ResolvedTheme);
        return result;
    }

    [Theory]
    [InlineData(1920)]
    [InlineData(1600)]
    [InlineData(1366)]
    [InlineData(2560)]
    [InlineData(3440)]
    public void ReadsTheFabulousRodAtEveryWindowSize(int width)
    {
        double scale = width / 1920.0;
        // 25/35: lit bar. 36/37/42/48: the dimmed bar left behind, with a slash over the needle or the meter.
        foreach (var (id, left, right, fish, progress) in new[] { (25, 438, 670, 554, .082), (35, 364, 597, 562, .139),
                     (36, 300, 533, 572, .156), (37, 183, 416, 584, .152), (42, 178, 411, 619, .114), (48, 165, 399, 651, .047) })
        {
            using var source = Frame("fabulous", id);
            foreach (var theme in new[] { MinigameTheme.AutoCalibrate, MinigameTheme.Fabulous })
            {
                using var result = Read(new VisionProcessor(), source, scale, theme, out double? fill);
                AssertReel(result, MinigameTheme.Fabulous, scale, id, left, right, fish, 4);
                Assert.InRange(fill ?? -1, progress - .012, progress + .012);
            }
        }
    }

    [Theory]
    [InlineData(1920)]
    [InlineData(1600)]
    [InlineData(2560)]
    [InlineData(3440)]
    public void ReadsLemonadeSerenadeAtEveryWindowSize(int width)
    {
        double scale = width / 1920.0;
        // 42: marker over the bar's right end. 52: slash over the marker. 60/86: marker outside the bar.
        foreach (var (id, left, right, fish, progress) in new[] { (25, 345, 763, 554, .086), (42, 152, 569, 543, .247),
                     (52, 152, 566, 566, .383), (60, 152, 568, 648, .317), (86, 361, 733, 755, .058) })
        {
            using var source = Frame("lemonade-serenade", id);
            foreach (var theme in new[] { MinigameTheme.AutoCalibrate, MinigameTheme.LemonadeSerenade })
            {
                using var result = Read(new VisionProcessor(), source, scale, theme, out double? fill);
                AssertReel(result, MinigameTheme.LemonadeSerenade, scale, id, left, right, fish, 5);
                Assert.InRange(fill ?? -1, progress - .012, progress + .012);
            }
        }
    }

    private static void AssertReel(DetectionResult result, MinigameTheme rod, double scale, int id, int left, int right, int fish, double allowed)
    {
        double Local(double x) => x / scale - CropX;
        Assert.True(result.ResolvedTheme == rod && result.HasLiveReel && result.BarFound &&
            Math.Abs(Local(result.BarLeft) - left) <= allowed && Math.Abs(Local(result.BarRight) - right) <= allowed &&
            Math.Abs(Local(result.FishX) - fish) <= allowed,
            $"Frame {id} at {scale:0.00}: {result.DetectorPath}, fish {Local(result.FishX):0}, bar {Local(result.BarLeft):0}..{Local(result.BarRight):0}");
    }

    [Theory]
    [InlineData("fabulous", 57)]
    [InlineData("lemonade-serenade", 15)]
    public void SeesNoReelBeforeOrAfterOne(string rod, int id)
    {
        using var source = Frame(rod, id);
        using var result = Read(new VisionProcessor(), source, 1, MinigameTheme.AutoCalibrate, out _);
        Assert.False(result.HasLiveReel);
    }

    [Theory]
    [InlineData("fabulous", 25, 548, 80, 14, 70)]
    [InlineData("lemonade-serenade", 60, 634, 70, 28, 84)]
    public void RequiresTheMarkerInEveryFrame(string rod, int id, int x, int y, int width, int height)
    {
        var vision = new VisionProcessor();
        var theme = rod == "fabulous" ? MinigameTheme.Fabulous : MinigameTheme.LemonadeSerenade;
        using var source = Frame(rod, id);
        using var first = Read(vision, source, 1, theme, out _);
        Assert.True(first.HasLiveReel);
        Cv2.Rectangle(source, new Rect(x, y, width, height), new Scalar(82, 76, 79), -1);
        using var next = Read(vision, source, 1, theme, out _);
        Assert.False(next.HasLiveReel);
    }

    [Fact]
    public void LeavesEveryOtherFixtureToItsOwnReader()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        int seen = 0;
        var mistaken = new List<string>();
        foreach (string file in Directory.EnumerateFiles(root, "*.png", SearchOption.AllDirectories))
        {
            if (Path.GetRelativePath(root, file) is var name && (name.StartsWith("fabulous") || name.StartsWith("lemonade"))) continue;
            using var image = Cv2.ImRead(file);
            // Reel crops of the 3440x1369 recordings.
            if (image.Height is < 200 or > 300 || image.Width < 1400) continue;
            seen++;
            if (FabulousReelDetector.Find(image, 1013, 1369) is not null) mistaken.Add($"{name} read as Fabulous");
            if (LemonadeSerenadeReelDetector.Find(image, 1013, 1369) is not null) mistaken.Add($"{name} read as Lemonade Serenade");
        }
        Assert.Empty(mistaken);
        Assert.True(seen > 100, $"Only {seen} fixtures were compared");
    }
}
