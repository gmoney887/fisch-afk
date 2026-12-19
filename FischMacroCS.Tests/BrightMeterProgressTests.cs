using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>
/// 2026-12-19: on bright snow/haze scenery the backdrop around the progress
/// meter reads V 200-215, so the 210+ white mask joined it to the fill and the
/// meter was never measured. Reels then hit the 35 s stall timeout and were
/// reset mid-fight (Olympian Devil fights included).
/// </summary>
public class BrightMeterProgressTests
{
    // Reel-region crops (968,1013) from 3440x1369 sessions
    // session_20261219_162425_789_... (1800, 1850, 1890) and
    // session_20261219_162911_626_... (2318, 2380, 3000).
    private static Mat Frame(int id) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory,
        "Fixtures", "bright-meter", $"frame_{id:00000000}.png"));

    [Theory]
    [InlineData(1800, 133)]
    [InlineData(1850, 242)]
    [InlineData(1890, 338)]
    [InlineData(2318, 286)]
    [InlineData(2380, 198)]
    [InlineData(3000, 727)]
    public void MeasuresTheWhiteFillAgainstBrightScenery(int id, int fillPixels)
    {
        using var crop = Frame(id);
        double? fill = VisionProcessor.MeasureReelProgressFill(crop, 1013, 1369);
        Assert.NotNull(fill);
        Assert.InRange(fill!.Value * 1369, fillPixels - 4, fillPixels + 4);
    }

    [Fact]
    public void BrightSceneryWithoutAMeterIsNotProgress()
    {
        using var crop = Frame(1800);
        // Paint over the meter row with the surrounding bright backdrop.
        int top = (int)(1369 * .90) - 1013;
        Cv2.Rectangle(crop, new Rect(0, top, crop.Width, crop.Height - top), new Scalar(205, 205, 205), -1);
        Assert.Null(VisionProcessor.MeasureReelProgressFill(crop, 1013, 1369));
    }
}
