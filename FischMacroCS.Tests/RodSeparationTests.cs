using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>
/// These rods' readers were added separately. Automatic recognition must tell
/// them apart in every window shape, also when one session uses several.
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

    // Every rod reader added since v1.0.35, on one recorded reel each in a 1920x1009 window.
    private static readonly (MinigameTheme Rod, string File)[] Reels =
    [
        (MinigameTheme.Oppressor, "264"), (MinigameTheme.HalibutHarpoon, "frame_00000017"),
        (MinigameTheme.Noiseform, "noiseform/frame_146.png"), (MinigameTheme.NeverAfter, "never-after/frame_00000042.png"),
        (MinigameTheme.Fabulous, "fabulous/frame_00000035.png"), (MinigameTheme.LemonadeSerenade, "lemonade-serenade/frame_00000025.png"),
        (MinigameTheme.FallenDivinity, "frame_00000058"), (MinigameTheme.FallenDivinity, "devil-20"),
        (MinigameTheme.Fairylight, "fairylight-clear"), (MinigameTheme.Ruinous, "blade-clear"),
        (MinigameTheme.PinionsAria, "105")
    ];

    private static Mat Window(MinigameTheme rod, string file)
    {
        if (rod is MinigameTheme.Oppressor or MinigameTheme.HalibutHarpoon) return Frame(rod, file, 1920, 1009);
        if (rod is MinigameTheme.Fairylight or MinigameTheme.Ruinous) return ReelEffectsTests.Window(file, 1920, 1009);
        if (rod == MinigameTheme.FallenDivinity) return FallenDivinityTests.Window(file, 1920, 1009);
        if (rod == MinigameTheme.PinionsAria) return PinionsAriaTests.Window(int.Parse(file), 1920, 1009);
        using var crop = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
        var frame = new Mat(1009, 1920, MatType.CV_8UC3, Scalar.All(100));
        using var area = new Mat(frame, new Rect(406, 746, crop.Width, crop.Height));
        crop.CopyTo(area);
        return frame;
    }

    [Fact]
    public void ChangingBetweenAnyTwoRodsIsNoticed()
    {
        foreach (var first in Reels)
            foreach (var second in Reels.Where(r => r.Rod != first.Rod))
            {
                var vision = new VisionProcessor();
                using var before = Window(first.Rod, first.File);
                using (var held = Read(vision, before)) Assert.True(held.ResolvedTheme == first.Rod && held.HasLiveReel, $"{first.Rod}: {held.DetectorPath}");
                using var after = Window(second.Rod, second.File);
                // A rod being tracked may be missed for a few frames before it is let go.
                MinigameTheme seen = first.Rod;
                for (int i = 0; i < 60 && seen != second.Rod; i++)
                {
                    using var result = Read(vision, after);
                    seen = result.ResolvedTheme;
                    Assert.True(seen == second.Rod || !(result.BarFound && result.FishFound), $"{second.Rod} was read as {seen} after {first.Rod}.");
                }
                Assert.True(seen == second.Rod, $"{second.Rod} was not recognized after {first.Rod}.");
            }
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
        Assert.True(Math.Abs(result.BarLeft / scale - 1205) <= 20 && Math.Abs(result.BarRight / scale - 2235) <= 20 &&
            Math.Abs(result.FishX / scale - 1723) <= 15, read);
    }
}
