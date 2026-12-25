using System.IO;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>
/// The player catch text over different scenery, from the 2026-12-24 sessions in
/// which many real catches were counted as Unknown (3440x1369, capture 968,1013).
/// </summary>
public class CatchStrokeTests
{
    private static Mat Load(string name) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "catch-strokes", name + ".png"));

    [Theory]
    [InlineData("wood_settled")]
    [InlineData("wood_fading")]
    [InlineData("water_fading")]
    [InlineData("bright_water_fading")]
    [InlineData("sand_fading")]
    [InlineData("third_line")]
    public void PlayerCatchIsFoundWhateverIsBehindIt(string name)
    {
        using var frame = Load(name);
        Assert.False(frame.Empty());
        Assert.True(new VisionProcessor().DetectCatchNotification(frame, 1369));
    }

    [Theory]
    [InlineData("pet_only")]
    [InlineData("pet_stacked")]
    [InlineData("loot_only")]
    [InlineData("water_reel")]
    [InlineData("snow_reel")]
    public void PetCatchesLootAndReelsAreNotPlayerCatches(string name)
    {
        using var frame = Load(name);
        Assert.False(frame.Empty());
        Assert.False(new VisionProcessor().DetectCatchNotification(frame, 1369));
    }

    // Synthetic: no failing frame of the snow scene survived. The recorded letters
    // are kept and only the scene behind them is lightened, as daylight does.
    [Theory]
    [InlineData(.2)] [InlineData(.4)] [InlineData(.6)]
    public void DaylightBehindTheTextDoesNotHideTheCatch(double light)
    {
        using var frame = Load("wood_settled");
        using var gray = new Mat(); using var strokes = new Mat(); using var letters = new Mat(); using var lit = new Mat();
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5, 5));
        Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);
        Cv2.MorphologyEx(gray, strokes, MorphTypes.TopHat, kernel);
        Cv2.InRange(strokes, new Scalar(60), new Scalar(255), letters);
        frame.ConvertTo(lit, MatType.CV_8UC3, 1 - light, 225 * light);
        frame.CopyTo(lit, letters);
        Assert.True(new VisionProcessor().DetectCatchNotification(lit, 1369));
    }
}
