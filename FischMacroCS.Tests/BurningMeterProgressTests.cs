using System.IO;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>
/// 2026-12-22: a fire effect fades the leading part of the progress fill from
/// white to orange. Only the white was measured, so progress appeared to drop
/// by half and pause for up to 2 s in every ordinary-bar reel.
/// </summary>
public class BurningMeterProgressTests
{
    // Reel-region crops (968,1013) from 3440x1369 session_20261222_214235_873.
    private static Mat Frame(int id) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory,
        "Fixtures", "burning-meter", $"frame_{id:00000000}.png"));

    [Theory]
    [InlineData(151, 210)] // Last frame before the fire
    [InlineData(154, 240)]
    [InlineData(157, 272)]
    [InlineData(163, 329)]
    public void MeasuresTheWholeFillWhileItBurns(int id, int fillPixels)
    {
        using var crop = Frame(id);
        double? fill = VisionProcessor.MeasureReelProgressFill(crop, 1013, 1369);
        Assert.NotNull(fill);
        Assert.InRange(fill!.Value * 1369, fillPixels - 4, fillPixels + 4);
    }

    [Fact]
    public void FlamesBeyondTheFillAreNotProgress()
    {
        using var crop = Frame(151);
        // An orange patch on the empty track, clear of the fill.
        Cv2.Rectangle(crop, new Rect(640, 250, 40, 13), new Scalar(40, 140, 255), -1);
        double? fill = VisionProcessor.MeasureReelProgressFill(crop, 1013, 1369);
        Assert.NotNull(fill);
        Assert.InRange(fill!.Value * 1369, 206, 214);
    }
}
