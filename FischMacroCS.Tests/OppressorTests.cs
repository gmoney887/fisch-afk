using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public class OppressorTests
{
    // Crops at (968,1027) from the 3440x1369 session
    // session_20261224_174828_324_a3d5d3bb36ad40768f8bcf9c7425de08.
    private const int X = 968, Y = 1027;
    private static Mat Frame(int id) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory,
        "Fixtures", "oppressor", $"frame_{id:00000000}.png"));

    private static DetectionResult Read(VisionProcessor vision, int id, double scale = 1, MinigameTheme theme = MinigameTheme.AutoCalibrate)
    {
        using var source = Frame(id);
        using var crop = new Mat();
        Cv2.Resize(source, crop, new Size(), scale, scale, InterpolationFlags.Area);
        return vision.ProcessTrack(crop, (int)Math.Round(X * scale), (int)Math.Round(Y * scale), 1369 * scale / 1080, theme, false);
    }

    [Theory]
    [InlineData(MinigameTheme.AutoCalibrate, 1369)]
    [InlineData(MinigameTheme.Default, 1080)]
    [InlineData(MinigameTheme.Oppressor, 720)]
    public void FollowsTheBarAndBladeInsteadOfTheFrets(MinigameTheme theme, int height)
    {
        double scale = height / 1369.0;
        // 252: neck still sliding in. 344: slash over the blade. 346/348/235:
        // landing reticle on the bar. 349: neck sliding out under a catch banner.
        foreach (var (id, left, right, fish) in new[] { (252, 472, 1031, 751), (264, 472, 1031, 751), (344, 474, 1033, 751),
                     (345, 466, 1025, 650), (346, 326, 885, 577), (348, 375, 934, 456), (235, 368, 921, 751), (349, 327, 887, 521) })
        {
            using var result = Read(new VisionProcessor(), id, scale, theme);
            Assert.True(result.ResolvedTheme == MinigameTheme.Oppressor && result.BarFound && result.FishFound &&
                Math.Abs(result.BarLeft / scale - X - left) <= 5 && Math.Abs(result.BarRight / scale - X - right) <= 5 &&
                Math.Abs(result.FishX / scale - X - fish) <= 4,
                $"Frame {id} at {height}: {result.DetectorPath}, bar {result.BarLeft / scale - X:0}..{result.BarRight / scale - X:0}, fish {result.FishX / scale - X:0}");
        }
    }

    [Fact]
    public void KeepsTheReelThroughTheBallAndTheStunButNotAfterTheCatch()
    {
        var vision = new VisionProcessor();
        using var glow = Read(vision, 235);
        Assert.True(glow.HasLiveReel);
        using var ball = Read(vision, 236);
        Assert.True(ball.BarFound && ball.ResolvedTheme == MinigameTheme.Oppressor);
        Assert.False(ball.FishFound);
        using var stunned = Read(vision, 238);
        Assert.True(stunned.ControlStunned);
        Assert.False(stunned.BarFound);
        using var caught = Read(vision, 350);
        Assert.False(caught.HasLiveReel || caught.BarFound || caught.ControlStunned);
        // Red scenery is never a stun unless this rod was being tracked.
        using var fresh = Read(new VisionProcessor(), 238);
        Assert.False(fresh.ControlStunned);
    }

    // Frames 380-448: session_20261224_193724_705, the reel lost to an unpressed
    // parry, over water that is nearly the colour of the bar and the blade.
    [Theory]
    [InlineData(1369)] [InlineData(1080)] [InlineData(720)]
    public void FollowsTheReelOverBrightWaterAndWhileTheBarIsDark(int height)
    {
        double scale = height / 1369.0;
        // 388 and 396-398: the blade is outside the bar, which is drawn dark.
        foreach (var (id, left, right, fish) in new[] { (380, 474, 1030, 751), (388, 58, 613, 662), (394, 399, 954, 566),
                     (396, 670, 1219, 549), (397, 734, 1282, 544), (398, 710, 1258, 540), (402, 138, 603, 526),
                     (438, 548, 1104, 820), (440, 606, 1162, 850), (446, 663, 1212, 881) })
        {
            var vision = new VisionProcessor();
            using (Read(vision, 264, scale)) { }
            using var result = Read(vision, id, scale);
            Assert.True(result.ResolvedTheme == MinigameTheme.Oppressor && result.BarFound && result.FishFound &&
                Math.Abs(result.BarLeft / scale - X - left) <= 6 && Math.Abs(result.BarRight / scale - X - right) <= 6 &&
                Math.Abs(result.FishX / scale - X - fish) <= 4,
                $"Frame {id} at {height}: {result.DetectorPath}, bar {result.BarLeft / scale - X:0}..{result.BarRight / scale - X:0}, fish {result.FishX / scale - X:0}");
            // The slow banner search must not run while the parry is pending.
            Assert.False(result.CatchNotificationFound ?? true);
        }
    }

    [Fact]
    public void StunHoldsUntilTheRedFadesAndWaterIsNotAReel()
    {
        var vision = new VisionProcessor();
        using (Read(vision, 397)) { }
        using (Read(vision, 380)) { }
        foreach (int id in new[] { 399, 401 })
        {
            using var stunned = Read(vision, id);
            Assert.True(stunned.ControlStunned, $"Frame {id}");
        }
        foreach (int id in new[] { 448, 418 })
        {
            using var water = Read(vision, id);
            Assert.False(water.BarFound || water.HasLiveReel || water.ControlStunned, $"Frame {id}");
            // Nothing here may veto the search for the catch text.
            if (water.DetectorPath == "Oppressor") Assert.Null(water.CatchNotificationFound);
        }
        // A dark panel alone never identifies the rod.
        using var fresh = Read(new VisionProcessor(), 299);
        Assert.NotEqual(MinigameTheme.Oppressor, fresh.ResolvedTheme);
    }

    [Fact]
    public void MeasuresProgressUnderSlashAndFire()
    {
        double Fill(int id)
        {
            using var crop = Frame(id);
            return VisionProcessor.MeasureReelProgressFill(crop, Y, 1369, MinigameTheme.Oppressor) ?? -1;
        }
        Assert.InRange(Fill(264), .095, .105);
        Assert.InRange(Fill(344), .185, .205);
        Assert.InRange(Fill(345), .24, .26);
        Assert.InRange(Fill(346), .28, .30);
        Assert.InRange(Fill(348), .50, .54);
        Assert.Equal(-1, Fill(350));
    }

    [Theory]
    [InlineData(1369)] [InlineData(1080)] [InlineData(720)]
    public void ReadsTheLandingSpotAndOnlyItsClosedGlow(int height)
    {
        double scale = height / 1369.0;
        foreach (var (id, center, glowing) in new[] { (346, 689.0, false), (348, 689.0, false), (235, 667.0, true),
                     (391, 1070.0, false), (394, 1070.0, false), (396, 1070.0, false), (397, 1070.0, true), (438, 201.0, false), (440, 201.0, false) })
        {
            using var source = Frame(id);
            using var crop = new Mat();
            Cv2.Resize(source, crop, new Size(), scale, scale, InterpolationFlags.Area);
            var mark = OppressorParryDetector.Find(crop, 0, (int)Math.Round(Y * scale), height);
            Assert.True(mark is { } m && m.Glowing == glowing && Math.Abs(m.Center / scale - center) <= 5, $"{id} at {height}: {mark}");
        }
        foreach (int id in new[] { 236, 238, 252, 264, 344, 345, 349, 350, 380, 388, 398, 399, 401, 402, 418, 446, 448 })
        {
            using var crop = Frame(id);
            Assert.Null(OppressorParryDetector.Find(crop, 0, Y, 1369));
        }
    }

    [Fact]
    public void LeavesEveryOtherRecordedReelToItsOwnReader()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        int read = 0;
        foreach (string file in Directory.GetFiles(root, "*.png", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(Path.GetDirectoryName(file)) == "oppressor") continue;
            using var image = Cv2.ImRead(file);
            if (image.Width != 1504) continue;
            read++;
            Assert.False(OppressorReelDetector.Find(image, 1013, 1369) is { Blade: not null }, file);
            Assert.Null(OppressorParryDetector.Find(image, 0, 1013, 1369));
        }
        Assert.True(read > 100, $"Only {read} reel crops were checked");
    }

    [Fact]
    public void PressesOncePerLandingAndAgainForTheReturnedBall()
    {
        var parry = new OppressorParry();
        ParryMark wide = new(600, 860, false), closed = new(684, 776, true);
        Assert.False(parry.Observe(0, wide, 400, 960));
        // Fish at the far right: stay as close as the landing spot allows.
        Assert.True(parry.TryTarget(0, 560, 1200, out double target));
        Assert.Equal(730 + 560 * .39, target, 3);
        Assert.False(parry.TryTarget(0, 560, 700, out _));
        Assert.True(parry.Observe(500, closed, 400, 960));
        Assert.False(parry.Observe(540, closed, 400, 960));
        Assert.False(parry.TryTarget(540, 560, 1200, out _));
        Assert.False(parry.Observe(580, wide, 400, 960));
        Assert.True(parry.Observe(900, closed, 400, 960));
    }

    [Fact]
    public void NeverPressesWithoutTheBarOnTheSpot()
    {
        var parry = new OppressorParry();
        Assert.False(parry.Observe(0, new ParryMark(684, 776, true), 100, 600));
        Assert.True(parry.TryTarget(100, 500, 300, out _));
        Assert.False(parry.Observe(400, null, 100, 600));
        Assert.False(parry.TryTarget(400, 500, 300, out _));
    }

    [Fact]
    public void PressesOnTheGlowWhenTheBarCannotBeRead()
    {
        var parry = new OppressorParry();
        Assert.False(parry.Observe(0, new ParryMark(600, 860, false), 0, 0, false));
        Assert.True(parry.Observe(100, new ParryMark(684, 776, true), 0, 0, false));
        Assert.False(parry.Observe(120, new ParryMark(684, 776, true), 0, 0, false));
    }
}

public partial class FishingEngineReplayTests
{
    // The reel that was lost live: same frames, same order. The bar reaches the
    // spot only after the blade has left it, so it is dark when the spot lights up.
    [Theory]
    [InlineData(35)] [InlineData(70)]
    public Task OppressorParriesWithTheBarDark(int cadence) => ReplayOppressor(cadence, 397, 1100,
        [(380, 900), (388, 150), (391, 300), (394, 400), (396, 170), (397, 200), (398, 170), (399, 170), (401, 1200), (402, 600)]);

    [Theory]
    [InlineData(35)] [InlineData(70)]
    public Task OppressorReelParriesOnceAndSurvivesTheStun(int cadence) => ReplayOppressor(cadence, 235, 210,
        [(264, 900), (345, 300), (346, 500), (348, 400), (235, 200), (236, 250), (238, 1500), (345, 600)]);

    private static async Task ReplayOppressor(int cadence, int glow, double reach, (int, int)[] script)
    {
        // Real frames held for synthetic durations: the start of a reel, the
        // landing spot closing and glowing, then the ball and the red stun.
        var clock = new Clock { CaptureMs = cadence }; var input = new Input(clock);
        var desktop = new Desktop { ClientWidth = 3440, ClientHeight = 1369 };
        var images = script.Select(s => s.Item1).Distinct().ToDictionary(id => id, id => Cv2.ImRead(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "oppressor", $"frame_{id:D8}.png")));
        long? started = null; int phase = 0;
        using var frames = new Frames(() =>
        {
            double elapsed = clock.Timestamp - (started ?? clock.Timestamp);
            phase = script[^1].Item1; double end = 0;
            foreach (var (id, duration) in script) { end += duration; if (elapsed < end) { phase = id; break; } }
            var full = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(35));
            using var roi = new Mat(full, new Rect(968, 1027, 1504, 259)); images[phase].CopyTo(roi); return full;
        }, clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false }, frames, frames, clock: clock, desktop: desktop, hardware: input);
        var presses = new List<int>(); var actions = new HashSet<string>(); string? left = null; double farthest = 0;
        input.AfterMouseEvent = flags => { if (flags == (int)FischMacroCS.Native.Win32.MOUSEEVENTF_RIGHTDOWN) presses.Add(phase); };
        engine.OnTelemetry += t =>
        {
            if (t.State == MacroState.Reeling)
            {
                started ??= clock.Timestamp;
                actions.Add(t.Action);
                if (t.ObservedFishX is int fish && t.ObservedBarCenter is double bar) farthest = Math.Max(farthest, Math.Abs(fish - bar));
            }
            else if (started is long begun && t.State != MacroState.Stopped) left ??= $"{t.State} during frame {phase} after {clock.Timestamp - begun} ms: {t.Action}";
            t.Dispose();
        };
        clock.Tick = () => { if (started is long s && clock.Timestamp - s > script.Sum(x => x.Item2) - 150 || clock.Timestamp > 20000) engine.Stop(); };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(30)); }
        finally { engine.Stop(); foreach (var image in images.Values) image.Dispose(); }
        Assert.True(started.HasValue, engine.PauseReason);
        Assert.True(left is null, left);
        Assert.Equal([glow], presses);
        Assert.Contains("Bar stunned; waiting", actions);
        Assert.InRange(farthest, 1, reach);
        Assert.Equal(presses.Count, input.MouseEdges.Count(e => e.Flags == (int)FischMacroCS.Native.Win32.MOUSEEVENTF_RIGHTUP));
        Assert.False(input.Held); Assert.Empty(input.HeldKeys);
    }
}
