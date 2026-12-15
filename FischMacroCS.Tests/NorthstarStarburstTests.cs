using FischMacroCS.Vision;
using OpenCvSharp;
using System.IO;
using System.Text.Json;

namespace FischMacroCS.Tests;

/// <summary>Northstar-mutation reel crops from the 2026-12-14 recording (3440x1369, capture 968,1013).</summary>
public class NorthstarStarburstTests
{
    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "northstar-dec14");
    private static StarburstGlowDetector.Glow? Scan(string dir, string name)
    {
        using var crop = Cv2.ImRead(Path.Combine(dir, name));
        return StarburstGlowDetector.Find(crop, 968, 1369);
    }

    [Fact]
    public void FixturesAreUnchangedCopiesOfTheSavedReel()
    {
        using var provenance = JsonDocument.Parse(File.ReadAllText(Path.Combine(FixtureDir, "provenance.json")));
        foreach (var f in provenance.RootElement.GetProperty("Frames").EnumerateArray())
            Assert.Equal(f.GetProperty("SHA256").GetString(), Convert.ToHexStringLower(
                System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(
                    Path.Combine(FixtureDir, f.GetProperty("File").GetString()!)))));
    }

    // Fish x is the needle position the engine read just before each burst
    // (or the needle visible through it on 667 and 691).
    [Theory]
    [InlineData("frame_00000368.png", 1604)]
    [InlineData("frame_00000372.png", 1607)]
    [InlineData("frame_00000661.png", 1800)]
    [InlineData("frame_00000667.png", 1804)]
    [InlineData("frame_00000691.png", 2160)]
    [InlineData("blue_00000055.png", 2198)]
    [InlineData("blue_00000062.png", 2270)]
    [InlineData("blue_00000300.png", 1318)]
    [InlineData("blue_00000304.png", 1238)]
    public void BurstIsFoundCentredOnTheFish(string name, int fishX)
    {
        var glow = Scan(FixtureDir, name);
        Assert.NotNull(glow);
        Assert.InRange(glow.Value.CenterX, fishX - 25, fishX + 25);
    }

    [Theory]
    [InlineData("frame_00000364.png")]
    [InlineData("frame_00000645.png")]
    [InlineData("frame_00000673.png")]
    [InlineData("blue_00000054.png")]
    [InlineData("blue_00000307.png")]
    public void PlainNorthstarReelFramesHaveNoBurst(string name) => Assert.Null(Scan(FixtureDir, name));

    [Theory]
    [InlineData("olympian-devil-dec12")]
    [InlineData("nov02")]
    public void SunlitSandSnowAndOtherReelsAreNotBursts(string dir)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", dir);
        foreach (var file in Directory.GetFiles(path, "*.png"))
        {
            using var image = Cv2.ImRead(file);
            if (image.Width != 1504 || image.Height != 273) continue;
            Assert.True(StarburstGlowDetector.Find(image, 968, 1369) is null, Path.GetFileName(file));
        }
    }

    [Fact]
    public void FalseNeedleUnderTheBurstIsReplacedByTheBurstCentre()
    {
        // Frame 661: last fish 1799, burst at 1800, needle search read 1119.
        var glow = Scan(FixtureDir, "frame_00000661.png");
        Assert.True(StarburstGlowDetector.TryCorrectFish(glow, 1799, true, 1119, 1504, out double fish));
        Assert.InRange(fish, 1790, 1810);
        Assert.True(StarburstGlowDetector.TryCorrectFish(glow, 1799, false, 0, 1504, out fish));
        Assert.InRange(fish, 1790, 1810);
    }

    [Fact]
    public void RealNeedleNearTheLastFishIsKept()
    {
        var glow = new StarburstGlowDetector.Glow(1800, 1745, 1855, 20000);
        Assert.False(StarburstGlowDetector.TryCorrectFish(glow, 1799, true, 1795, 1504, out double fish));
        Assert.Equal(1795, fish);
        // A nearby lamp while the needle moves smoothly is not the fish.
        Assert.False(StarburstGlowDetector.TryCorrectFish(glow, 1680, true, 1690, 1504, out fish));
        Assert.Equal(1690, fish);
        // A burst away from the fish says nothing about it.
        Assert.False(StarburstGlowDetector.TryCorrectFish(glow, 1300, true, 2300, 1504, out _));
    }
}
