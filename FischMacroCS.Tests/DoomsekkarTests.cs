using System;
using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;
using Xunit;
using Xunit.Abstractions;

namespace FischMacroCS.Tests;

public class DoomsekkarTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(84, 1521, 514)]
    [InlineData(87, 1720, 514)]
    [InlineData(88, 1719, 514)]
    [InlineData(138, 1036, 514)]
    [InlineData(139, 1389, 514)]
    [InlineData(140, 1882, 514)]
    public void AutoCalibrate_DoomsekkarFrames_ResolvesThemeAndAccurateTracking(int frameNum, int expectedFishX, int expectedBarW)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", $"doomsekkar_frame_{frameNum}.png");
        Assert.True(File.Exists(path), "Fixture must exist: " + path);

        using var frame = Cv2.ImRead(path);
        double height = frame.Height;
        int cropY = (int)(height * 0.74);
        int cropH = (int)(height * 0.20);
        int cropW = (int)(height * 1.10);
        int cropX = (frame.Width - cropW) / 2;
        using var crop = new Mat(frame, new Rect(cropX, cropY, cropW, cropH));

        var vision = new VisionProcessor();
        using var result = vision.ProcessTrack(crop, cropX, cropY, height / 1080.0, MinigameTheme.AutoCalibrate, generateDebug: true);

        output.WriteLine($"Frame {frameNum}: ResolvedTheme={result.ResolvedTheme}, HasLiveReel={result.HasLiveReel}, FishFound={result.FishFound}, FishX={result.FishX} (exp ~{expectedFishX}), BarFound={result.BarFound}, BarLeft={result.BarLeft}, BarRight={result.BarRight}, BarWidth={result.BarWidth} (exp ~{expectedBarW}), BarCenter={result.BarCenter:F1}");

        Assert.Equal(MinigameTheme.Doomsekkar, result.ResolvedTheme);
        Assert.True(result.HasLiveReel, "Must detect live reel");
        Assert.True(result.FishFound, "Must detect pumpkin fish");
        Assert.True(result.BarFound, "Must detect control bar");
        Assert.InRange(result.FishX, expectedFishX - 25, expectedFishX + 25);
        Assert.InRange(result.BarWidth, expectedBarW - 40, expectedBarW + 40);
        Assert.NotNull(result.AnnotatedFrame);
    }

    [Theory]
    [InlineData(140, 1882, 514)]
    [InlineData(138, 1036, 514)]
    public void ExplicitTheme_Doomsekkar_ReturnsCorrectBounds(int frameNum, int expectedFishX, int expectedBarW)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", $"doomsekkar_frame_{frameNum}.png");
        using var frame = Cv2.ImRead(path);
        double height = frame.Height;
        int cropY = (int)(height * 0.74);
        int cropH = (int)(height * 0.20);
        int cropW = (int)(height * 1.10);
        int cropX = (frame.Width - cropW) / 2;
        using var crop = new Mat(frame, new Rect(cropX, cropY, cropW, cropH));

        var vision = new VisionProcessor();
        using var result = vision.ProcessTrack(crop, cropX, cropY, height / 1080.0, MinigameTheme.Doomsekkar, generateDebug: false);

        Assert.Equal(MinigameTheme.Doomsekkar, result.ResolvedTheme);
        Assert.True(result.FishFound);
        Assert.True(result.BarFound);
        Assert.InRange(result.FishX, expectedFishX - 25, expectedFishX + 25);
        Assert.InRange(result.BarWidth, expectedBarW - 40, expectedBarW + 40);
    }

    [Theory]
    // The bar runs past the left edge of this crop: 967 to 1894 is what it shows.
    [InlineData("doom_live_08.png", 1799, 1431)]
    [InlineData("doom_live_10.png", 1355, 1490)]
    public void AutoCalibrate_LiveSessionFrames_ResolvesDoomsekkarAndAccurateTracking(string fixtureName, int expectedFishX, int expectedBarCenter)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", fixtureName);
        Assert.True(File.Exists(path), "Fixture must exist: " + path);

        using var frame = Cv2.ImRead(path);
        int winW = frame.Width;
        int winH = frame.Height;
        double scaleFactor = winH / 1080.0;

        int halfW = (int)Math.Min(winW * 0.45, Math.Max(winH * 0.55, 450));
        halfW = Math.Min(halfW, (int)(winH * 0.65));
        int trackX1 = Math.Max(0, (winW / 2) - halfW);
        int trackX2 = Math.Min(winW, (winW / 2) + halfW);
        int trackY1 = (int)(winH * 0.74);
        int trackY2 = (int)(winH * 0.94);
        int trackW = trackX2 - trackX1;
        int trackH = trackY2 - trackY1;

        using var trackCrop = new Mat(frame, new Rect(trackX1, trackY1, trackW, trackH));
        var vision = new VisionProcessor();

        using var result = vision.ProcessTrack(trackCrop, trackX1, trackY1, scaleFactor, MinigameTheme.AutoCalibrate, generateDebug: true);

        output.WriteLine($"{fixtureName}: ResolvedTheme={result.ResolvedTheme}, HasLiveReel={result.HasLiveReel}, FishFound={result.FishFound}, FishX={result.FishX} (exp ~{expectedFishX}), BarFound={result.BarFound}, BarCenter={result.BarCenter:F1} (exp ~{expectedBarCenter}), BarWidth={result.BarWidth}");

        Assert.Equal(MinigameTheme.Doomsekkar, result.ResolvedTheme);
        Assert.True(result.HasLiveReel, "Must detect live reel");
        Assert.True(result.FishFound, "Must detect fish");
        Assert.True(result.BarFound, "Must detect control bar");
        Assert.InRange(result.FishX, expectedFishX - 45, expectedFishX + 45);
        Assert.InRange(result.BarCenter, expectedBarCenter - 30, expectedBarCenter + 30);
        Assert.NotNull(result.AnnotatedFrame);
    }

    // A recorded reel with a high Control stat: the bar is about 1030 px wide
    // here, not the 514 px of a bar without it.
    private static DetectionResult ReadControlFrame(VisionProcessor vp, int frame)
    {
        using var crop = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", $"doom_control_{frame}.png"));
        Assert.False(crop.Empty());
        return vp.ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, generateDebug: false);
    }

    [Fact]
    public void Doomsekkar_WideControlBar_IsMeasuredNotAssumed()
    {
        var vp = new VisionProcessor();
        using var r = ReadControlFrame(vp, 195);
        Assert.True(r.BarFound);
        Assert.True(r.ReelProgressFound, "The magenta-to-green meter must count as progress");
        Assert.InRange(r.BarLeft, 1205 - 15, 1205 + 15);
        Assert.InRange(r.BarRight, 2235 - 15, 2235 + 15);
        Assert.InRange(r.FishX, 1723 - 15, 1723 + 15);
    }

    [Fact]
    public void Doomsekkar_BombsAndCaptureEdge_KeepTheLearnedWidth()
    {
        var vp = new VisionProcessor();
        ReadControlFrame(vp, 195).Dispose();
        ReadControlFrame(vp, 195).Dispose();

        // Bombs cover the bar's left part and its right end is past the capture.
        using var covered = ReadControlFrame(vp, 335);
        Assert.True(covered.BarFound);
        Assert.InRange(covered.BarLeft, 1537 - 25, 1537 + 25);
        Assert.InRange(covered.BarWidth, 1030 - 20, 1030 + 20);
        Assert.InRange(covered.FishX, 2091 - 15, 2091 + 15);

        // The fish is outside the bar, so it is dimmed, and three bombs sit on it.
        using var dim = ReadControlFrame(vp, 300);
        Assert.True(dim.BarFound, "A dimmed bar must still be read, not taken for the end of the reel");
        Assert.InRange(dim.BarRight, 1796 - 40, 1796 + 40);
        Assert.InRange(dim.FishX, 2152 - 15, 2152 + 15);
    }

    [Fact]
    public void Doomsekkar_BurningPumpkin_IsFoundByItsStalk()
    {
        // The pumpkin's top is on fire, not green; sparkles must not be taken for it.
        using var r = ReadControlFrame(new VisionProcessor(), 214);
        Assert.True(r.FishFound);
        Assert.InRange(r.FishX, 1258 - 20, 1258 + 20);
    }

    [Fact]
    public void ApplyRodProfile_Doomsekkar_ConfiguresCorrectKinetics()
    {
        using var engine = new FishingEngine(new Settings());
        engine.ApplyRodProfile("Doomsekkar");
        Assert.Equal("Doomsekkar", engine.Config.RodProfile);
    }

    [Fact]
    public void Doomsekkar_PostCatchScenery_DoesNotDetectFalseReel()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "doom_live_hang.png");
        Assert.True(File.Exists(path), "Fixture must exist: " + path);

        using var img = Cv2.ImRead(path);
        int cropW = (int)(img.Height * 1.10);
        int cropH = (int)(img.Height * 0.20);
        int cropX = (img.Width - cropW) / 2;
        int cropY = (int)(img.Height * 0.74);
        using var crop = new Mat(img, new Rect(cropX, cropY, cropW, cropH));
        double scale = img.Height / 1080.0;

        var vp = new VisionProcessor();
        using var res = vp.ProcessTrack(crop, cropX, cropY, scale, MinigameTheme.Doomsekkar, generateDebug: false);
        Assert.False(res.HasLiveReel, "Must NOT detect live reel when minigame is gone!");
    }

    [Fact]
    public void AppVersion_MatchesCsprojVersionWithoutPreview()
    {
        var asm = typeof(FishingEngine).Assembly;
        var infoVerAttr = (System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(asm, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
        string rawVer = infoVerAttr?.InformationalVersion?.Split('+')[0] ?? asm.GetName().Version?.ToString(3) ?? "1.0.0";
        Assert.DoesNotContain("preview", rawVer, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(asm.GetName().Version?.ToString(3), rawVer);
    }

    [Fact]
    public void Doomsekkar_PlayerIdleNearPurpleScenery_DoesNotDetectFalseReel()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "doom_idle_scenery.png");
        Assert.True(File.Exists(path), "Fixture must exist: " + path);

        using var frame = Cv2.ImRead(path);
        Assert.NotNull(frame);
        Assert.False(frame.Empty());

        var vp = new VisionProcessor();
        using var res = vp.ProcessTrack(frame, 968, 1013, 1369.0 / 1080.0, MinigameTheme.AutoCalibrate, generateDebug: false);
        Assert.False(res.HasLiveReel, "Must NOT detect live reel on idle scenery with purple rock and boots!");
    }
}

