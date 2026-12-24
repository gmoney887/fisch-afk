using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>
/// The reel is sized from the window's width and positioned from its height.
/// Real captures: reel_1009_active (1920x1009) and reel_live_false_exit
/// (2254x1353). The other shapes place 3440x1369 captures the same way; they
/// do not prove live play at those sizes.
/// </summary>
public class WindowShapeTests
{
    private static Mat Load(string name) =>
        Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", name.Replace('/', Path.DirectorySeparatorChar)));

    // Lays a 3440x1369 reel band out as the game does in another window.
    internal static Mat Frame(Mat band, int width, int height, double shift = 0)
    {
        double scale = width / 3440.0;
        using var reel = new Mat();
        Cv2.Resize(band, reel, new Size((int)Math.Round(band.Width * scale), (int)Math.Round(band.Height * scale)), 0, 0,
            scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Linear);
        int x = width / 2 - reel.Width / 2;
        int y = (int)Math.Round(height * (.8524 + shift)) - (int)Math.Round((1167 - 1013) * scale);
        int visible = Math.Min(reel.Height, height - y);
        using var shown = reel.RowRange(0, visible);
        var frame = new Mat();
        Cv2.CopyMakeBorder(shown, frame, y, height - y - visible, x, width - x - reel.Width, BorderTypes.Replicate);
        return frame;
    }

    [Fact]
    public void ReferenceAndWiderWindowsKeepTheirGeometry()
    {
        foreach (var (w, h) in new[] { (3440, 1369), (3424, 1353), (2714, 1080), (5120, 1440) })
        {
            var layout = new ReelLayout(w, h, .007);
            Assert.True(layout.IsReference);
            Assert.Equal(h, layout.ReelHeight);
            Assert.Equal(700, layout.ToReelY(700));
        }
    }

    [Theory]
    [InlineData(1920, 1009)]
    [InlineData(1920, 1080)]
    [InlineData(1366, 768)]
    [InlineData(2560, 1440)]
    [InlineData(1280, 1024)]
    public void ReelRegionFollowsWidthAndStaysInsideTheCapture(int width, int height)
    {
        var layout = new ReelLayout(width, height);
        Assert.False(layout.IsReference);
        Assert.Equal(width * 1369 / 3440.0, layout.ReelHeight, 6);
        Assert.Equal(layout.ReelRegion, layout.ReelRegion & layout.CaptureRegion);
        Assert.Equal(width * 1504 / 3440.0, layout.ReelRegion.Width, 3.0);
        Assert.Equal(500, layout.ToWindowY(layout.ToReelY(500)));
    }

    [Fact]
    public void Captured1920x1009ReelHasAReadableMeter()
    {
        using var crop = Load("reel_1009_active.png");
        var vision = new VisionProcessor();
        var window = new Size(1920, 1009);
        using var result = vision.ProcessReel(crop, 406, 746, window, MinigameTheme.AutoCalibrate, false, true);
        Assert.True(result.BarFound && result.FishFound && result.ReelProgressFound);
        Assert.InRange(result.BarLeft, 735, 739);
        Assert.InRange(result.BarRight, 1161, 1165);
        Assert.InRange(result.FishX, 957, 962);
        var view = vision.GetReelView(crop, 406, 746, vision.GetReelLayout(window));
        using var pixels = view.Pixels;
        // 304 px of fill. Measured against the window's height it was unreadable,
        // so the 35 s stall timeout reset the rod in the middle of a good reel.
        Assert.Null(VisionProcessor.MeasureReelProgressFill(crop, 746, 1009));
        Assert.Equal(304 / 764.1, VisionProcessor.MeasureReelProgressFill(pixels, view.OffsetY, view.Height)!.Value, .005);
    }

    [Fact]
    public void Captured2254x1353ReelIsReadAtItsLowerPosition()
    {
        using var crop = Load("reel_live_false_exit.png");
        var vision = new VisionProcessor();
        var window = new Size(2254, 1353);
        using var result = vision.ProcessReel(crop, 383, 1001, window, MinigameTheme.AutoCalibrate, false, true);
        Assert.True(result.BarFound && result.FishFound && result.ReelProgressFound);
        Assert.InRange(result.BarLeft, 669, 674);
        Assert.InRange(result.BarRight, 1097, 1103);
    }

    public static TheoryData<string, int, int, double> Rods()
    {
        var data = new TheoryData<string, int, int, double>();
        foreach (var name in new[] { "nate_24.png", "glorp_128.png", "oath_red_55.png", "random-rod/frame_00000440.png",
            "catch-end-dec15/frame_00000345.png", "duskwire-nov06/frame_00000044.png" })
        foreach (var (w, h, shift) in new[] { (1920, 1080, 0.0), (1920, 1080, .007), (1920, 1009, 0), (1920, 1200, 0), (2560, 1440, 0), (1600, 900, 0) })
        {
            // Known gap: Ruinous Oath's dim red bar is not reliable below 1680 px wide.
            if (w == 1600 && name.StartsWith("oath")) continue;
            data.Add(name, w, h, shift);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Rods))]
    public void RodsReadTheSameInOtherWindowShapes(string name, int width, int height, double shift)
    {
        using var source = Load(name);
        using var band = source.Height == 1369 ? new Mat(source, new Rect(968, 1013, 1504, 273)).Clone() : source.Clone();
        using var expected = Read(new VisionProcessor(), band, 968, 1013, new Size(3440, 1369));
        Assert.True(expected.BarFound && expected.FishFound);
        using var frame = Frame(band, width, height, shift);
        var vision = new VisionProcessor();
        var capture = vision.GetReelCapture(vision.GetReelLayout(frame.Size()));
        using var crop = new Mat(frame, capture);
        using var result = Read(vision, crop, capture.X, capture.Y, frame.Size());
        Assert.True(result.BarFound && result.FishFound && result.ReelProgressFound,
            $"bar {result.BarFound}, fish {result.FishFound}, meter {result.ReelProgressFound}, {result.DetectorPath}");
        double scale = width / 3440.0, tolerance = Math.Max(4, 12 * scale);
        // Soft or glowing bar ends may move with resampling; the centre must stay close.
        Assert.Equal((expected.BarCenter - 1720) * scale + width / 2.0, result.BarCenter, Math.Max(tolerance, expected.BarWidth * scale * .06));
        Assert.Equal((expected.FishX - 1720) * scale + width / 2.0, result.FishX, tolerance);
    }

    private static DetectionResult Read(VisionProcessor vision, Mat crop, int x, int y, Size window)
    {
        for (int i = 0; i < 3; i++) vision.ProcessReel(crop, x, y, window, MinigameTheme.AutoCalibrate, false, true).Dispose();
        return vision.ProcessReel(crop, x, y, window, MinigameTheme.AutoCalibrate, false);
    }
}
