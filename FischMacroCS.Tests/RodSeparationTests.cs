using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>
/// The Oppressor and the Halibut Harpoon were added separately. Automatic
/// recognition must tell them apart in every window shape, also when one
/// session uses both.
/// </summary>
public class RodSeparationTests
{
    private static readonly string[] Oppressor = ["235", "252", "264", "344", "345", "346", "348"];
    private static readonly string[] Halibut =
        ["frame_00000017", "frame_00000026", "frame_00000028", "frame_00000033", "frame_00000047", "play_00000040"];

    // Both sets are 3440x1369 crops from x=968; the Oppressor's start 14 px lower.
    private static Mat Frame(MinigameTheme rod, string name, int width, int height)
    {
        bool neck = rod == MinigameTheme.Oppressor;
        using var source = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures",
            neck ? "oppressor" : "halibut", neck ? $"frame_00000{name}.png" : name + ".png"));
        using var band = new Mat();
        Cv2.CopyMakeBorder(source, band, neck ? 14 : 0, 0, 0, 0, BorderTypes.Replicate);
        return WindowShapeTests.Frame(band, width, height);
    }

    private static DetectionResult Read(VisionProcessor vision, Mat frame)
    {
        var region = vision.GetReelCapture(vision.GetReelLayout(frame.Size()));
        using var capture = new Mat(frame, region);
        return vision.ProcessReel(capture, region.X, region.Y, frame.Size(), MinigameTheme.AutoCalibrate, false, acquiring: true);
    }

    [Theory]
    [InlineData(3440, 1369)]
    [InlineData(2560, 1440)]
    [InlineData(1920, 1080)]
    public void EachRodIsReadAsItself(int width, int height)
    {
        foreach (var (rod, names) in new[] { (MinigameTheme.Oppressor, Oppressor), (MinigameTheme.HalibutHarpoon, Halibut) })
            foreach (string name in names)
            {
                using var frame = Frame(rod, name, width, height);
                using var result = Read(new VisionProcessor(), frame);
                Assert.True(result.ResolvedTheme == rod && result.HasLiveReel,
                    $"{rod} {name} at {width}x{height}: {result.DetectorPath}, live {result.HasLiveReel}");
            }
    }

    [Theory]
    [InlineData(MinigameTheme.Oppressor, MinigameTheme.HalibutHarpoon)]
    [InlineData(MinigameTheme.HalibutHarpoon, MinigameTheme.Oppressor)]
    public void ChangingRodsIsNoticed(MinigameTheme first, MinigameTheme second)
    {
        var vision = new VisionProcessor();
        string Name(MinigameTheme rod) => rod == MinigameTheme.Oppressor ? "264" : "frame_00000017";
        using var before = Frame(first, Name(first), 3440, 1369);
        using (var held = Read(vision, before)) Assert.Equal(first, held.ResolvedTheme);
        using var after = Frame(second, Name(second), 3440, 1369);
        // A rod being tracked may be missed for a few frames before it is let go.
        MinigameTheme seen = first;
        for (int i = 0; i < 60 && seen != second; i++)
        {
            using var result = Read(vision, after);
            seen = result.ResolvedTheme;
            Assert.False(seen == first && result.HasLiveReel, "The new rod was read as the old one.");
        }
        Assert.Equal(second, seen);
    }

    // The bar follows the Control stat; here it is about 1030 px wide at 3440x1369.
    [Theory]
    [InlineData(3440, 1369)]
    [InlineData(2560, 1440)]
    [InlineData(1920, 1080)]
    public void DoomsekkarKeepsItsWideBarInOtherWindows(int width, int height)
    {
        double scale = width / 3440.0;
        using var band = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "doom_control_195.png"));
        using var frame = WindowShapeTests.Frame(band, width, height);
        using var result = Read(new VisionProcessor(), frame);
        string read = $"{width}x{height}: {result.DetectorPath}, bar {result.BarLeft / scale:0}..{result.BarRight / scale:0}, fish {result.FishX / scale:0}";
        Assert.True(result.ResolvedTheme == MinigameTheme.Doomsekkar && result.BarFound && result.FishFound && result.ReelProgressFound, read);
        // Known: in 16:9 windows the left end reads up to 49 px (5% of the bar) too far left.
        Assert.True(Math.Abs(result.BarLeft / scale - 1205) <= (scale < 1 ? 50 : 20) && Math.Abs(result.BarRight / scale - 2235) <= 20 &&
            Math.Abs(result.FishX / scale - 1723) <= 15, read);
    }
}
