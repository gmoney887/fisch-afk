using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;
using System.IO;
using System.Text.Json;

namespace FischMacroCS.Tests;

/// <summary>
/// The bar stays visible through a Northstar burst, only washed pale; the bar
/// search loses it. These crops (3440x1369, capture 968,1013) pin the pale read.
/// </summary>
public class NorthstarBarUnderBurstTests
{
    private static string Dir(string set) => Path.Combine(AppContext.BaseDirectory, "Fixtures", set);
    private const int PaleWidth = 486;

    [Fact]
    public void FixturesAreUnchangedCopiesOfTheSavedReel()
    {
        using var provenance = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir("northstar-dec16"), "provenance.json")));
        foreach (var f in provenance.RootElement.GetProperty("Frames").EnumerateArray())
            Assert.Equal(f.GetProperty("SHA256").GetString(), Convert.ToHexStringLower(
                System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(
                    Path.Combine(Dir("northstar-dec16"), f.GetProperty("File").GetString()!)))));
    }

    [Theory]
    [InlineData("northstar-dec16", "frame_00004793.png")]
    [InlineData("northstar-dec14", "blue_00000054.png")]
    [InlineData("northstar-dec14", "frame_00000364.png")]
    [InlineData("northstar-dec14", "frame_00000645.png")]
    public void ClearFrameGivesThePaleBarWidth(string set, string name)
    {
        using var crop = Cv2.ImRead(Path.Combine(Dir(set), name));
        using var reading = new VisionProcessor().ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.Default, false);
        Assert.True(reading.BarFound);
        int? width = StarburstGlowDetector.MeasureBarWidth(crop, 968, reading.BarCenter, reading.BarWidth);
        Assert.NotNull(width);
        Assert.InRange(width!.Value, PaleWidth - 3, PaleWidth + 3);
    }

    // Edges read by eye from the crops. Glow bounds are the burst found on the
    // frame, or the last one seen while its halo fades (4796, 4797).
    [Theory]
    [InlineData("northstar-dec16", "frame_00004794.png", 2034, 2148, 2089, 1850, 2336)]
    [InlineData("northstar-dec16", "frame_00004796.png", 2034, 2148, 2093, 1858, 2344)]
    [InlineData("northstar-dec16", "frame_00004797.png", 2034, 2148, 2100, 1846, 2332)]
    [InlineData("northstar-dec16", "frame_00004799.png", 1900, 2064, 2089, 1804, 2290)]
    [InlineData("northstar-dec16", "frame_00004800.png", 1890, 1974, 2047, 1604, 2090)]
    [InlineData("northstar-dec14", "blue_00000055.png", 2134, 2256, 2172, 1920, 2406)]
    [InlineData("northstar-dec14", "blue_00000062.png", 2218, 2340, 2172, 1928, 2414)]
    [InlineData("northstar-dec14", "blue_00000300.png", 1258, 1374, 1300, 1026, 1512)]
    [InlineData("northstar-dec14", "blue_00000304.png", 1164, 1326, 1300, 1060, 1546)]
    [InlineData("northstar-dec14", "frame_00000368.png", 1526, 1672, 1591, 1334, 1820)]
    [InlineData("northstar-dec14", "frame_00000661.png", 1742, 1854, 1826, 1516, 2002)]
    [InlineData("northstar-dec14", "frame_00000691.png", 2078, 2230, 2150, 1928, 2412)]
    public void BarIsReadThroughTheBurst(string set, string name, int glowLeft, int glowRight, double lastCenter, int left, int right)
    {
        using var crop = Cv2.ImRead(Path.Combine(Dir(set), name));
        var glow = new StarburstGlowDetector.Glow((glowLeft + glowRight) / 2.0, glowLeft, glowRight, 1);
        var bar = StarburstGlowDetector.FindBar(crop, 968, glow, PaleWidth, lastCenter);
        Assert.NotNull(bar);
        Assert.InRange(bar!.Value.Left, left - 6, left + 6);
        Assert.InRange(bar.Value.Right, right - 6, right + 6);
    }

    [Fact]
    public void BlindEstimateFollowsTheInputsSent()
    {
        // Released for the whole spell: the bar falls; held: it rises.
        var motion = new ReelInputMotion();
        motion.Input(0, false);
        var fell = motion.Integrate(0, 1000, pull: 800, fall: 600);
        Assert.True(fell.Displacement < -250);
        motion.Input(1000, true);
        var rose = motion.Integrate(1000, 2500, pull: 800, fall: 600);
        Assert.True(rose.Displacement > 0);
        // Edges older than a second are kept for a long blind spell: the whole
        // spell also carries the 1 s fall's downward velocity through the hold.
        var whole = motion.Integrate(0, 2500, pull: 800, fall: 600);
        Assert.Equal(fell.Displacement + rose.Displacement + fell.Velocity * 1.5, whole.Displacement, 3);
    }
}
