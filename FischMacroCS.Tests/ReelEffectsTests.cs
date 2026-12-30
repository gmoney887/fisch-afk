using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

// Reels that were given up while still on screen on 2026-12-29 and 30; see Fixtures/PROVENANCE.md.
public class ReelEffectsTests
{
    internal static Mat Band(string name) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reel-effects", name + ".png"));

    internal static Mat Window(string name, int width, int height)
    {
        using var band = Band(name);
        return WindowShapeTests.Frame(band, width, height);
    }

    public static TheoryData<string, int, int, int, int, int> Reels()
    {
        var data = new TheoryData<string, int, int, int, int, int>();
        foreach (var (width, height) in new[] { (3440, 1369), (2560, 1440), (2254, 1353), (1920, 1080), (1920, 1009), (1366, 768) })
            foreach (var (name, left, right, fish) in new[] {
                ("fairylight-clear", 72, 627, 315), ("fairylight-gold", 57, 614, 297), ("fairylight-dim-gold", 58, 614, 872),
                ("fairylight-dim-green", 58, 613, 710), ("fairylight-fire", 531, 1087, 776), ("fairylight-dim-red", 72, 552, 763),
                ("blade-clear", 613, 891, 752), ("blade-fire", 547, 1012, 752), ("blade-slash", 68, 599, 890) })
                data.Add(name, width, height, left, right, fish);
        return data;
    }

    [Theory]
    [MemberData(nameof(Reels))]
    public void EffectsDoNotHideTheReel(string name, int width, int height, int left, int right, int fish)
    {
        var vision = new VisionProcessor();
        bool light = name.StartsWith("fairylight");
        DetectionResult Read(string reel)
        {
            using var frame = Window(reel, width, height);
            var region = vision.GetReelCapture(vision.GetReelLayout(frame.Size()));
            using var crop = new Mat(frame, region);
            return vision.ProcessReel(crop, region.X, region.Y, frame.Size(), MinigameTheme.AutoCalibrate, false);
        }
        using (var first = Read(light ? "fairylight-clear" : "blade-clear")) Assert.True(first.HasLiveReel && first.BarFound);
        using var result = Read(name);
        double scale = width / 3440.0;
        double Place(int x) => width / 2.0 + (x + 968 - 1720) * scale;
        string read = $"{name} at {width}x{height}: {result.DetectorPath}, fish {result.FishX}, bar {result.BarLeft}..{result.BarRight}";
        Assert.True(result.ResolvedTheme == (light ? MinigameTheme.Fairylight : MinigameTheme.Ruinous) && result.BarFound && result.FishFound, read);
        Assert.True(Math.Abs(result.BarLeft - Place(left)) <= 5 && Math.Abs(result.BarRight - Place(right)) <= 5, read);
        // Fire and a slash blur where the blade's fish is by less than its own width.
        Assert.True(Math.Abs(result.FishX - Place(fish)) <= (name is "blade-fire" or "blade-slash" ? 30 * scale : 4), read);
    }

    [Theory]
    [InlineData("fairylight-clear", .266)] [InlineData("fairylight-gold", .404)]
    public void ALitMeterKeepsItsLength(string name, double fill)
    {
        using var band = Band(name);
        double measured = VisionProcessor.MeasureReelProgressFill(band, 1013, 1369, MinigameTheme.Fairylight) ?? -1;
        Assert.InRange(measured, fill - .008, fill + .008);
    }

    [Theory]
    [InlineData("lights")] [InlineData("meter")] [InlineData("bar")] [InlineData("fish")]
    public void OnlyTheWholeReelIdentifiesTheFairylightLine(string missing)
    {
        using var band = Band("fairylight-clear");
        var area = missing switch { "lights" => new Rect(0, 191, 1504, 57), "meter" => new Rect(370, 249, 765, 24),
            "bar" => new Rect(60, 110, 575, 80), _ => new Rect(260, 0, 110, 215) };
        using (var part = new Mat(band, area)) part.SetTo(new Scalar(60, 60, 60));
        using var result = new VisionProcessor().ProcessTrack(band, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.NotEqual(MinigameTheme.Fairylight, result.ResolvedTheme);
    }

    [Theory]
    [InlineData(3440, 1369)] [InlineData(1920, 1080)] [InlineData(1366, 768)]
    public void AnAnnouncementIsNoReel(int width, int height)
    {
        var vision = new VisionProcessor();
        using var frame = Window("announcement", width, height);
        var region = vision.GetReelCapture(vision.GetReelLayout(frame.Size()));
        using var crop = new Mat(frame, region);
        for (int i = 0; i < 3; i++)
        {
            using var result = vision.ProcessReel(crop, region.X, region.Y, frame.Size(), MinigameTheme.AutoCalibrate, false);
            Assert.False(result.BarFound || result.HasLiveReel, $"{result.DetectorPath} {result.BarLeft}..{result.BarRight}");
        }
    }
}
