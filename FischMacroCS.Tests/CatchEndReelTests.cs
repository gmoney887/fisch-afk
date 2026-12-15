using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;
using System.IO;
using System.Text.Json;

namespace FischMacroCS.Tests;

/// <summary>
/// End of a reel from the 2026-12-15 recording (3440x1369, capture 968,1013).
/// The engine carries the bar forward through short occlusions only while the
/// catch-progress meter is still on screen; these frames pin the evidence it uses.
/// </summary>
public class CatchEndReelTests
{
    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "catch-end-dec15");

    private static DetectionResult Read(string dir, string name)
    {
        using var crop = Cv2.ImRead(Path.Combine(dir, name));
        return new VisionProcessor().ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.Default, false);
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

    [Fact]
    public void LiveReelShowsTheProgressMeter()
    {
        using var r = Read(FixtureDir, "frame_00000345.png");
        Assert.True(r.BarFound && r.FishFound && r.ReelProgressFound);
    }

    // The catch art still reads as a needle, but the meter is gone with the reel,
    // so the engine must not carry the bar forward and press through the catch.
    [Theory]
    [InlineData("frame_00000349.png")]
    [InlineData("frame_00000350.png")]
    public void CaughtFishHasNoProgressMeter(string name)
    {
        using var r = Read(FixtureDir, name);
        Assert.False(r.BarFound);
        Assert.False(r.ReelProgressFound);
        Assert.False(r.HasLiveReel);
    }

    // Northstar bursts hide the bar mid-reel; the meter stays, so the bar is
    // still carried through them.
    [Theory]
    [InlineData("blue_00000055.png")]
    [InlineData("blue_00000062.png")]
    [InlineData("blue_00000300.png")]
    [InlineData("blue_00000304.png")]
    [InlineData("frame_00000368.png")]
    [InlineData("frame_00000661.png")]
    [InlineData("frame_00000691.png")]
    public void StarburstOcclusionKeepsTheProgressMeter(string name)
    {
        using var r = Read(Path.Combine(AppContext.BaseDirectory, "Fixtures", "northstar-dec14"), name);
        Assert.False(r.BarFound);
        Assert.True(r.ReelProgressFound);
    }
}
