using System.IO;
using FischMacroCS.Vision;
using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public class ShakeDetectionTests
{
    [Theory]
    [InlineData(1080, 480, 128, new int[] { 0, 352, 600 })]
    [InlineData(832, 480, 128, new int[] { 0, 352 })]
    [InlineData(120, 120, 128, new int[] { 0 })]
    public void ShakeFallbackVisitsEachTileOriginOnce(int extent, int tile, int overlap, int[] expected)
    {
        Assert.Equal(expected, VisionProcessor.TileOrigins(extent, tile, overlap));
    }

    [Theory]
    [InlineData(18)]
    [InlineData(26)]
    public void CompanionCatchCaptionCannotHideShakeBehindAFalseReel(int number)
    {
        using var frame = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", $"shake_companion_{number}.png"));
        Assert.False(frame.Empty());
        var vision = new VisionProcessor();
        using var track = new Mat(frame, new Rect(968, 1013, 1504, 273));
        using var result = vision.ProcessTrack(track, 968, 1013, 1369.0 / 1080, MinigameTheme.AutoCalibrate, false);
        Assert.False(result.HasLiveReel);
        Assert.False(vision.DetectCatchNotification(track, 1369));
        using var context = vision.ProcessReelContext(frame, MinigameTheme.AutoCalibrate);
        Assert.False(context.HasLiveReel);
        var shake = vision.DetectShakeIcon(frame, 0, 0, 1369.0 / 1080, false);
        Assert.True(shake.Found);
        Assert.InRange(shake.Center.X, 2590, 2640);
        Assert.InRange(shake.Center.Y, 450, 500);
    }

    [Theory]
    [InlineData(.5)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void CenterLetteringIsDetectedAtIndependentUiScaleOverScenery(double scale)
    {
        using var stream = typeof(VisionProcessor).Assembly.GetManifestResourceStream("FischMacroCS.Assets.shake_template.png")!;
        using var bytes = new MemoryStream(); stream.CopyTo(bytes);
        using var original = Cv2.ImDecode(bytes.ToArray(), ImreadModes.Color);
        using var text = new Mat();
        Cv2.Resize(original, text, new Size((int)(original.Width * scale), (int)(original.Height * scale)));
        using var frame = new Mat(1009, 1920, MatType.CV_8UC3, new Scalar(100, 55, 30));
        Cv2.Circle(frame, new Point(960, 504), 180, new Scalar(220, 100, 70), -1);
        using var letters = ObservedGlyphMatcher.Mask(text, ObservedGlyphMatcher.Ink.Shake);
        var bounds = new Rect(960 - text.Width / 2, 504 - text.Height / 2, text.Width, text.Height);
        using (var roi = new Mat(frame, bounds)) text.CopyTo(roi, letters);
        var result = new VisionProcessor().DetectShakeIcon(frame, 13, 29, generateDebug: false);
        using var center = new Mat(frame, new Rect(640, 352, 640, 480));
        var measured = ObservedGlyphMatcher.Find(center, original, ObservedGlyphMatcher.Ink.Shake, .94);
        Assert.True(result.Found, $"UI scale {scale}; measured {measured}");
        Assert.InRange(result.Center.X, 960 + 13 - 5, 960 + 13 + 5);
        Assert.InRange(result.Center.Y, 504 + 29 - 5, 504 + 29 + 5);
    }

    [Fact]
    public void BusySceneryCannotCrowdOutButtonInAnotherPartOfViewport()
    {
        using var stream = typeof(VisionProcessor).Assembly.GetManifestResourceStream("FischMacroCS.Assets.shake_template.png")!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        using var original = Cv2.ImDecode(bytes.ToArray(), ImreadModes.Color);
        using var template = new Mat();
        Cv2.Resize(original, template, new Size((int)Math.Round(original.Width * 1009.0 / 1369),
            (int)Math.Round(original.Height * 1009.0 / 1369)));
        // Alternating bright pixels disappear in the coarse pass, but fail the
        // full-resolution text match. Several distractors outrank the real button.
        using var distractor = template.Clone();
        int distractorHeight = distractor.Height;
        int distractorWidth = distractor.Width;
        for (int y = 0; y < distractorHeight; y++)
        for (int x = 0; x < distractorWidth; x++)
        {
            var pixel = template.At<Vec3b>(y, x);
            int noise = (x + y) % 2 == 0 ? 255 : 0;
            distractor.Set(y, x, new Vec3b((byte)(pixel.Item0 * .25 + noise * .75),
                (byte)(pixel.Item1 * .25 + noise * .75), (byte)(pixel.Item2 * .25 + noise * .75)));
        }
        using var frame = new Mat(1009, 1921, MatType.CV_8UC3, Scalar.All(30));
        for (int i = 0; i < 4; i++)
        {
            using var destination = new Mat(frame, new Rect(40 + i * 130, 40, distractor.Width, distractor.Height));
            distractor.CopyTo(destination);
        }
        using var button = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "shake_1009_button.png"));
        int buttonX = frame.Width - button.Width, buttonY = frame.Height - button.Height;
        using (var destination = new Mat(frame, new Rect(buttonX, buttonY, button.Width, button.Height))) button.CopyTo(destination);
        var result = new VisionProcessor().DetectShakeIcon(frame, 31, 47, generateDebug: false);
        Assert.True(result.Found);
        Assert.InRange(result.Center.X, buttonX + 31 + 45, buttonX + 31 + 65);
        Assert.InRange(result.Center.Y, buttonY + 47 + 45, buttonY + 47 + 65);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(.5, .5)]
    public void SecondPcButtonIsDetectedAtCornersAndOverCharacter(double horizontal, double vertical)
    {
        using var button = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "shake_1009_button.png"));
        Assert.False(button.Empty());
        using var frame = new Mat(1009, 1920, MatType.CV_8UC3, Scalar.All(30));
        // Colored central effects must not create an avatar exclusion zone.
        Cv2.Circle(frame, new Point(frame.Width / 2, frame.Height / 2), frame.Height / 4, new Scalar(240, 230, 20), -1);
        int x = (int)((frame.Width - button.Width) * horizontal);
        int y = (int)((frame.Height - button.Height) * vertical);
        using (var destination = new Mat(frame, new Rect(x, y, button.Width, button.Height))) button.CopyTo(destination);
        var result = new VisionProcessor().DetectShakeIcon(frame, 0, 0, generateDebug: false);
        Assert.True(result.Found);
        Assert.InRange(result.Center.X, x + 45, x + 65);
        Assert.InRange(result.Center.Y, y + 45, y + 65);
    }

    [Fact]
    public void BrightCharacterEffectsWithoutShakeTextAreNotClicked()
    {
        using var frame = new Mat(1009, 1920, MatType.CV_8UC3, Scalar.All(45));
        Cv2.Circle(frame, new Point(960, 504), 100, Scalar.White, 5);
        Cv2.PutText(frame, "Garden Snail", new Point(790, 480), HersheyFonts.HersheySimplex, 1.2, Scalar.White, 2);
        Assert.False(new VisionProcessor().DetectShakeIcon(frame, 0, 0, generateDebug: false).Found);
    }
    [Fact]
    public void DetectsLowerRightButtonInUserScreenshot()
    {
        using var frame = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "shake_lower_right.png"));
        Assert.False(frame.Empty());
        var vision = new VisionProcessor();
        var result = vision.DetectShakeIcon(frame, 0, 0, generateDebug: false);
        Assert.True(result.Found);
        Assert.InRange(result.Center.X, 1730, 1800);
        Assert.InRange(result.Center.Y, 1070, 1120);
    }

    [Theory]
    [InlineData(0, 0.15)]
    [InlineData(0, 0.78)]
    [InlineData(1, 0.15)]
    [InlineData(1, 0.78)]
    public void DetectsRecordedButtonAtWideViewportEdges(int side, double verticalPosition)
    {
        using var source = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "shake_lower_right.png"));
        Assert.False(source.Empty());
        using var button = new Mat(source, new Rect(1690, 1020, 155, 155));
        using var frame = new Mat(source.Height, 3440, MatType.CV_8UC3, Scalar.All(25));
        int x = side == 0 ? 10 : frame.Width - button.Width - 10;
        int y = (int)(frame.Height * verticalPosition);
        using (var destination = new Mat(frame, new Rect(x, y, button.Width, button.Height)))
            button.CopyTo(destination);
        var vision = new VisionProcessor();
        var result = vision.DetectShakeIcon(frame, 31, 47, generateDebug: false);
        Assert.True(result.Found);
        Assert.InRange(result.Center.X, x + 31 + 45, x + 31 + 110);
        Assert.InRange(result.Center.Y, y + 47 + 45, y + 47 + 110);
    }

    private static Mat Fixture(string name) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void LiveSearchFindsAUsualSizedButtonOnItsFirstFrame()
    {
        using var frame = Fixture("shake_companion_26.png");
        var result = new VisionProcessor().DetectShakeIcon(frame, 13, 29, generateDebug: false, incremental: true);
        Assert.True(result.Found);
        Assert.InRange(result.Center.X, 2603, 2653);
        Assert.InRange(result.Center.Y, 479, 529);
    }

    [Theory]
    [InlineData(.5, 12)] // too small for a direct match, so each button takes a round of slices
    [InlineData(1.5, 1)]
    [InlineData(2.0, 1)]
    public void LiveSearchFindsAnUnusualSizeWithinAFewFramesThenRemembersIt(double scale, int nextFrames)
    {
        using var stream = typeof(VisionProcessor).Assembly.GetManifestResourceStream("FischMacroCS.Assets.shake_template.png")!;
        using var bytes = new MemoryStream(); stream.CopyTo(bytes);
        using var original = Cv2.ImDecode(bytes.ToArray(), ImreadModes.Color);
        using var text = new Mat();
        Cv2.Resize(original, text, new Size((int)(original.Width * scale), (int)(original.Height * scale)));
        using var letters = ObservedGlyphMatcher.Mask(text, ObservedGlyphMatcher.Ink.Shake);
        Mat Scene(int x, int y)
        {
            var frame = new Mat(1009, 1920, MatType.CV_8UC3, new Scalar(100, 55, 30));
            using var roi = new Mat(frame, new Rect(x - text.Width / 2, y - text.Height / 2, text.Width, text.Height));
            text.CopyTo(roi, letters);
            return frame;
        }
        var vision = new VisionProcessor();
        using var first = Scene(960, 504);
        int frames = 1;
        while (!vision.DetectShakeIcon(first, 0, 0, generateDebug: false, incremental: true).Found) Assert.True(++frames <= 12);
        // The next button is somewhere else, and must not need a longer search than the first.
        using var second = Scene(400, 760);
        var next = new ShakeDetectionResult();
        for (int i = 0; i < nextFrames && !next.Found; i++)
            next = vision.DetectShakeIcon(second, 0, 0, generateDebug: false, incremental: true);
        Assert.True(next.Found, $"Scale {scale} was found after {frames} frames, but the next button took more than {nextFrames}.");
        Assert.InRange(next.Center.X, 392, 408);
        Assert.InRange(next.Center.Y, 752, 768);
    }

    [Fact]
    public void LiveSearchReportsAnInterruptionInsteadOfAMiss()
    {
        using var frame = new Mat(1009, 1920, MatType.CV_8UC3, Scalar.All(45));
        var result = new VisionProcessor().DetectShakeIcon(frame, 0, 0, generateDebug: false, shouldInterrupt: () => true, incremental: true);
        Assert.True(result.Interrupted);
        Assert.False(result.Found);
    }

    // Live 2026-12-24: a caught-fish popup hid all but "KE" for over four seconds.
    [Fact]
    public void ButtonBehindTheCatchPopupIsFoundOnItsUncoveredSide()
    {
        using var patch = Fixture("shake_covered.png");
        using var frame = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(100));
        using (var target = new Mat(frame, new Rect(1720, 900, patch.Width, patch.Height))) patch.CopyTo(target);
        var vision = new VisionProcessor();
        var result = new ShakeDetectionResult();
        for (int i = 0; i < 3 && !result.Found; i++)
            result = vision.DetectShakeIcon(frame, 0, 0, generateDebug: false, incremental: true);
        Assert.True(result.Found);
        // The button is centered on (1845, 995). The fish covers its left half.
        Assert.InRange(result.Center.X, 1850, 1900);
        Assert.InRange(result.Center.Y, 950, 1030);
    }

    [Fact]
    public void RoundSceneryWithoutTheButtonsRingIsNotClicked()
    {
        using var frame = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(100));
        Cv2.Circle(frame, new Point(800, 600), 73, Scalar.All(40), -1); // plain dark disc
        Cv2.Circle(frame, new Point(1600, 600), 66, Scalar.All(200), 2); // ring on open water
        Cv2.Circle(frame, new Point(2400, 600), 73, Scalar.All(40), -1);
        Cv2.Ellipse(frame, new Point(2400, 600), new Size(66, 66), 0, 0, 90, Scalar.All(120), 2); // a quarter of the ring
        Assert.False(ShakeTextSearch.MatchOutline(frame, 1).HasValue);
        Assert.False(new VisionProcessor().DetectShakeIcon(frame, 0, 0, generateDebug: false).Found);
    }
}
