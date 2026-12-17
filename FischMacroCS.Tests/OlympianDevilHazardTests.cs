using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;
using System.IO;
using System.Text.Json;

namespace FischMacroCS.Tests;

/// <summary>Olympian Devil reel crops from the 2026-12-12 recordings (3440x1369, capture 968,1013).</summary>
public class OlympianDevilHazardTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "olympian-devil-dec12");
    private static Mat Crop(string name) => Cv2.ImRead(Path.Combine(FixtureDir, name));
    private static IReadOnlyList<ReelHazard> Scan(string name)
    {
        using var crop = Crop(name);
        return OlympianHazardDetector.Find(crop, 968, 1013, 1369);
    }

    [Fact]
    public void FixturesAreUnchangedCopiesOfTheSavedFight()
    {
        using var provenance = JsonDocument.Parse(File.ReadAllText(Path.Combine(FixtureDir, "provenance.json")));
        foreach (var f in provenance.RootElement.GetProperty("Frames").EnumerateArray())
            Assert.Equal(f.GetProperty("SHA256").GetString(), Convert.ToHexStringLower(
                System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(
                    Path.Combine(FixtureDir, f.GetProperty("File").GetString()!)))));
    }

    [Theory]
    [InlineData("frame_00000540.png", 1756, 1965)]
    [InlineData("frame_00000607.png", 2132, 2341)]
    [InlineData("frame_00000683.png", 1706, 1915)]
    public void VioletColumnWarningHasTheAnnotatedBounds(string name, int left, int right)
    {
        var zone = Assert.Single(Scan(name), h => h.Kind == ReelHazardKind.VioletWarning);
        Assert.InRange(zone.Left, left - 8, left + 8);
        Assert.InRange(zone.Right, right - 8, right + 8);
    }

    [Theory]
    [InlineData("frame_00000545.png", 1795, 1910)]
    [InlineData("frame_00000612.png", 2188, 2300)]
    [InlineData("frame_00000688.png", 1772, 1938)]
    public void MagentaBeamStrikeIsReadWhereTheWarningWas(string name, int left, int right)
    {
        var zone = Assert.Single(Scan(name), h => h.Kind == ReelHazardKind.VioletBeam);
        Assert.InRange(zone.Left, left - 8, left + 8);
        Assert.InRange(zone.Right, right - 8, right + 8);
    }

    [Theory]
    [InlineData("frame_00000693.png", 1935, 2102)]
    [InlineData("sunblock_landing_crop.png", 1166, 1333)]
    public void FallingSunBlockIsRead(string name, int left, int right)
    {
        var zone = Assert.Single(Scan(name), h => h.Kind == ReelHazardKind.SunBlock);
        Assert.InRange(zone.Left, left - 8, left + 8);
        Assert.InRange(zone.Right, right - 8, right + 8);
    }

    [Theory]
    [InlineData("frame_00000537.png", 1983)]
    [InlineData("frame_00000619.png", 1538)]
    [InlineData("frame_00000701.png", 1459)]
    public void LightningExclamationMarksTheStrikeSpot(string name, int x)
    {
        var zone = Assert.Single(Scan(name), h => h.Kind == ReelHazardKind.LightningMark);
        Assert.InRange((zone.Left + zone.Right) / 2.0, x - 4, x + 4);
        Assert.True(zone.Right - zone.Left >= 100);
    }

    [Theory]
    [InlineData("frame_00000528.png")] // red slash across the bar
    [InlineData("frame_00000580.png")] // pink (stunned) control bar
    [InlineData("frame_00000600.png")] // tilted rail
    [InlineData("frame_00000621.png")] // bright magenta bar right after a lightning hit
    [InlineData("frame_00000624.png")] // tilted rail, electric scribble on the bar
    [InlineData("frame_00000626.png")] // yellow flash background
    [InlineData("frame_00000648.png")] // red sword on the rail
    [InlineData("frame_00000652.png")] // short orange block on the rail
    [InlineData("frame_00000660.png")] // blue block on the rail
    [InlineData("frame_00000704.png")] // whirlpool and yellow block
    public void OtherDevilEffectsAreNotDodged(string name) => Assert.Empty(Scan(name));

    [Theory]
    [InlineData("doom_idle_scenery.png")]
    [InlineData("oath_red_475.png")]
    [InlineData("oath_slash_297.png")]
    [InlineData("oath_brown_484.png")]
    public void OtherRecordedReelsAreNotDodged(string name)
    {
        using var crop = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
        Assert.DoesNotContain(OlympianHazardDetector.Find(crop, 968, crop.Height == 342 ? 1027 : 1013, 1369),
            h => h.Kind is ReelHazardKind.VioletWarning or ReelHazardKind.LightningMark);
    }

    [Fact]
    public void HammerheadLaserIsNotAlsoReadAsAVioletColumn()
    {
        using var frame = AncientHammerheadLaserTests.Frame(612);
        using var crop = AncientHammerheadLaserTests.Track(frame);
        Assert.DoesNotContain(OlympianHazardDetector.Find(crop, 968, 1013, 1369), h => h.Kind == ReelHazardKind.VioletWarning);
    }

    private static double P95(Action scan)
    {
        var times = new List<double>();
        for (int i = 0; i < 60; i++)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            scan();
            if (i >= 10) times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        times.Sort();
        return times[(int)Math.Ceiling(times.Count * .95) - 1];
    }

    [Theory]
    [InlineData("frame_00000540.png")]
    [InlineData("frame_00000612.png")]
    [InlineData("frame_00000626.png")]
    [Trait("Category", "Latency")]
    public void ScanCostsAboutAsMuchAsTheLaserScan(string name)
    {
        // Same 5ms share of the 25ms observation budget as the laser scan; on
        // a slower machine, no more than twice the laser scan of the same crop.
        using var crop = Crop(name);
        double laser = P95(() => ReelLaserDetector.Find(crop, 968, 1013, 1369));
        double hazard = P95(() => OlympianHazardDetector.Find(crop, 968, 1013, 1369));
        output.WriteLine($"{name}: hazard p95={hazard:F3}ms, laser p95={laser:F3}ms");
        Assert.True(hazard <= Math.Max(LatencyBudget.Ms(5), 2 * laser), $"Hazard scan p95={hazard:F3}ms, laser p95={laser:F3}ms");
    }

    // Saved layout: capture 968..2472, playable rail roughly 1030..2410.
    [Theory]
    [InlineData(1650, true)]
    [InlineData(2050, false)]
    public void BarLeavesTheBeamColumnOnItsNearestSide(double bar, bool left)
    {
        var avoidance = new ReelHazardAvoidance();
        Assert.True(avoidance.TryTarget(0, [new(1756, 1965, ReelHazardKind.VioletWarning)], bar, 210, 1860, 968, 2472, out double target));
        if (left) Assert.True(target + 105 < 1756);
        else Assert.True(target - 105 > 1965);
    }

    [Fact]
    public void FishInsideAClearLaneIsStillFollowed()
    {
        var avoidance = new ReelHazardAvoidance();
        // Far from the bar and the fish: normal tracking keeps control (Dec 13 run,
        // where a distant zone took over control without moving the target).
        Assert.False(avoidance.TryTarget(0, [new(2132, 2341, ReelHazardKind.VioletWarning)], 1500, 200, 1600, 968, 2472, out double target));
        Assert.Equal(1600, target);
        Assert.True(avoidance.IsActive);
    }

    [Fact]
    public void FishDriftingTowardAHeldZoneStartsTheDodge()
    {
        var avoidance = new ReelHazardAvoidance();
        Assert.False(avoidance.TryTarget(0, [new(2132, 2341, ReelHazardKind.SunBlock)], 1500, 200, 1600, 968, 2472, out _));
        Assert.True(avoidance.TryTarget(100, [], 1900, 200, 2050, 968, 2472, out double target));
        Assert.True(target + 100 < 2132, $"target {target}");
    }

    [Fact]
    public void SeveralHazardsLeaveOnlyTheGapBetweenThem()
    {
        var avoidance = new ReelHazardAvoidance();
        ReelHazard[] seen = [new(1300, 1450, ReelHazardKind.LightningMark), new(1935, 2102, ReelHazardKind.SunBlock)];
        Assert.True(avoidance.TryTarget(0, seen, 1700, 200, 1360, 968, 2472, out double target));
        Assert.True(target - 100 > 1450 && target + 100 < 1935, $"target {target}");
    }

    [Fact]
    public void StrikeAfterTheWarningFadesIsStillDodgedButNotForever()
    {
        var avoidance = new ReelHazardAvoidance();
        Assert.True(avoidance.TryTarget(0, [new(1490, 1590, ReelHazardKind.LightningMark)], 1540, 200, 1540, 968, 2472, out _));
        Assert.True(avoidance.TryTarget(400, [], 1540, 200, 1540, 968, 2472, out double during));
        Assert.True(Math.Abs(during - 1540) > 150);
        Assert.False(avoidance.TryTarget(400 + ReelHazardAvoidance.HoldMs(ReelHazardKind.LightningMark), [], 1540, 200, 1540, 968, 2472, out double after));
        Assert.Equal(1540, after);
    }

    [Fact]
    public void ChosenLaneDoesNotFlipWhileTheBarCrossesTheMiddle()
    {
        var avoidance = new ReelHazardAvoidance();
        ReelHazard[] seen = [new(1756, 1965, ReelHazardKind.VioletWarning)];
        Assert.True(avoidance.TryTarget(0, seen, 1800, 210, 1860, 968, 2472, out double first));
        Assert.True(avoidance.TryTarget(100, seen, 1900, 210, 1860, 968, 2472, out double second));
        Assert.Equal(first < 1756, second < 1756);
    }

    [Fact]
    public void NoLaneWideEnoughFallsBackToFollowingTheFish()
    {
        var avoidance = new ReelHazardAvoidance();
        Assert.False(avoidance.TryTarget(0, [new(1000, 2440, ReelHazardKind.VioletWarning)], 1700, 210, 1720, 968, 2472, out double target));
        Assert.Equal(1720, target);
    }
}
