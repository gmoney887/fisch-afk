using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>
/// Position loss: closed-loop return policy against a simulated character, and the saved-spot
/// comparison against synthetic scenery. Neither establishes live Roblox behavior.
/// </summary>
public class PositionReturnTests
{
    // A simulated character: each key moves it at a fixed speed. The camera maps position to an
    // image offset; `mirrored` flips that mapping so the first-guess direction is wrong.
    private sealed class World(double x, double y, bool mirrored = false, double lostBeyond = double.PositiveInfinity)
    {
        public double X = x, Y = y;
        public readonly List<(MoveKey Key, int Ms)> Taps = new();
        public int Measures, Releases;
        public bool Stuck;
        public void Tap(MoveKey key, int ms)
        {
            Taps.Add((key, ms));
            if (Stuck) return;
            double d = ms / 1000.0 * .25; // fraction of screen height per second
            switch (key)
            {
                case MoveKey.Right: X += d; break;
                case MoveKey.Left: X -= d; break;
                case MoveKey.Forward: Y += d; break;
                case MoveKey.Back: Y -= d; break;
            }
        }
        public SpotReading Measure()
        {
            Measures++;
            if (Math.Sqrt(X * X + Y * Y) > lostBeyond) return SpotReading.Unrecognized(8);
            double dx = mirrored ? X : -X, dy = Y;
            var state = Math.Sqrt(dx * dx + dy * dy) <= .025 ? SpotState.Home : SpotState.Displaced;
            return new SpotReading(state, dx, dy, 8, 8, .9);
        }
    }

    private static ReturnReport Run(World world, PositionReturnPlanner? planner = null, CancellationToken cancellation = default) =>
        (planner ?? new PositionReturnPlanner()).Run(world.Measure, world.Tap, () => world.Releases++, cancellation);

    [Fact]
    public void ReturnsFromSidewaysDriftWithVerifiedTaps()
    {
        var world = new World(-.09, 0);
        var report = Run(world);
        Assert.Equal(ReturnResult.Returned, report.Result);
        Assert.Equal(SpotState.Home, report.Final.State);
        Assert.True(Math.Abs(world.X) <= .025);
        Assert.All(world.Taps, t => Assert.Equal(MoveKey.Right, t.Key)); // first guess was right; no wasted moves
        Assert.Equal(1, world.Releases);
        Assert.True(report.MoveMs <= new PositionReturnOptions().MaxMoveMs);
    }

    [Fact]
    public void WrongFirstGuessIsUndoneAndTheOtherDirectionIsUsed()
    {
        var world = new World(.08, -.05, mirrored: true);
        var report = Run(world);
        Assert.Equal(ReturnResult.Returned, report.Result);
        Assert.Contains(report.Steps, s => s.StartsWith("Undone"));
        Assert.True(Math.Sqrt(world.X * world.X + world.Y * world.Y) <= .025);
    }

    [Fact]
    public void UnrecognizedPlaceGetsNoMovement()
    {
        var world = new World(1, 1, lostBeyond: .5);
        var report = Run(world);
        Assert.Equal(ReturnResult.Unrecognized, report.Result);
        Assert.Empty(world.Taps);
        Assert.Equal(1, world.Releases);
    }

    [Fact]
    public void AlreadyHomeNeedsTwoAgreeingFramesAndNoInput()
    {
        var world = new World(.01, 0);
        var report = Run(world);
        Assert.Equal(ReturnResult.AlreadyHome, report.Result);
        Assert.Empty(world.Taps);
        Assert.Equal(2, world.Measures);
    }

    [Fact]
    public void LosingTheSceneryUndoesTheStepAndStopsIfStillLost()
    {
        // Heuristic step toward home is wrong (mirrored) and leaves the recognizable area.
        var world = new World(.10, 0, mirrored: true, lostBeyond: .12);
        var report = Run(world);
        Assert.NotEqual(ReturnResult.Unrecognized, report.Result);
        Assert.Contains(report.Steps, s => s.StartsWith("Undone"));
        Assert.Equal(ReturnResult.Returned, report.Result);
    }

    [Fact]
    public void StuckCharacterEndsWithoutNetMovement()
    {
        var world = new World(.10, 0) { Stuck = true };
        var options = new PositionReturnOptions { MaxTaps = 40, MaxMoveMs = 10000 };
        var report = Run(world, new PositionReturnPlanner(options));
        Assert.Equal(ReturnResult.NoProgress, report.Result);
        // Every tried tap was paired with its opposite.
        foreach (var key in Enum.GetValues<MoveKey>())
            Assert.Equal(world.Taps.Where(t => t.Key == key).Sum(t => t.Ms),
                world.Taps.Where(t => t.Key == PositionReturnPlanner.Opposite(key)).Sum(t => t.Ms));
        Assert.Equal(50, world.Taps[^1].Ms);
    }

    [Fact]
    public void MovementBudgetIsBounded()
    {
        var world = new World(-.6, 0);
        var report = Run(world, new PositionReturnPlanner(new PositionReturnOptions { MaxMoveMs = 1000 }));
        Assert.Equal(ReturnResult.BudgetExhausted, report.Result);
        Assert.True(world.Taps.Sum(t => t.Ms) <= 1000);
        Assert.True(report.Taps <= new PositionReturnOptions().MaxTaps);
    }

    [Fact]
    public void AttemptsNeedAConfirmedCatchInBetween()
    {
        var planner = new PositionReturnPlanner();
        Run(new World(-.09, 0), planner);
        Run(new World(-.09, 0), planner);
        var blocked = new World(-.09, 0);
        Assert.Equal(ReturnResult.AttemptsExhausted, Run(blocked, planner).Result);
        Assert.Empty(blocked.Taps);
        Assert.Equal(0, blocked.Measures);
        planner.ConfirmCatch();
        Assert.Equal(ReturnResult.Returned, Run(new World(-.09, 0), planner).Result);
    }

    [Fact]
    public void StopDuringReturnReleasesInput()
    {
        using var stop = new CancellationTokenSource();
        var world = new World(-.3, 0);
        var planner = new PositionReturnPlanner();
        Assert.Throws<OperationCanceledException>(() => planner.Run(() =>
        {
            if (world.Taps.Count == 2) stop.Cancel();
            return world.Measure();
        }, world.Tap, () => world.Releases++, stop.Token));
        Assert.Equal(1, world.Releases);
        Assert.Equal(2, world.Taps.Count);
    }

    [Fact]
    public void DriftNeedsRepeatedAgreeingReadings()
    {
        var monitor = new PositionDriftMonitor();
        var drifted = new SpotReading(SpotState.Displaced, .08, 0, 6, 8, .8);
        Assert.False(monitor.Observe(drifted));
        Assert.False(monitor.Observe(SpotReading.Unrecognized(8)));
        Assert.False(monitor.Observe(drifted));
        Assert.True(monitor.Observe(drifted));
        Assert.False(monitor.Observe(new SpotReading(SpotState.Displaced, .03, 0, 6, 8, .8)));
    }

    [Fact]
    public void ConsensusIgnoresOutliersAndRequiresHalfTheLandmarks()
    {
        var offsets = new List<(double, double, double)> { (.10, 0, .9), (.105, .005, .8), (.095, -.004, .85), (.10, .002, .7), (-.2, .3, .95) };
        var reading = HomeSpotAnchor.Consensus(offsets, 8, .025);
        Assert.Equal(SpotState.Displaced, reading.State);
        Assert.Equal(4, reading.Inliers);
        Assert.InRange(reading.Dx, .095, .105);
        Assert.Equal(SpotState.Unrecognized, HomeSpotAnchor.Consensus(offsets.Take(3).ToList(), 8, .025).State);
        Assert.Equal(SpotState.Home, HomeSpotAnchor.Consensus(new List<(double, double, double)>
            { (.01, 0, .9), (0, .01, .9), (.005, .005, .9) }, 5, .025).State);
    }

    private static Mat Scenery(int seed, int width = 1280, int height = 720)
    {
        var random = new Random(seed);
        var image = new Mat(height, width, MatType.CV_8UC3, new Scalar(90, 110, 120));
        for (int i = 0; i < 500; i++)
        {
            int w = random.Next(15, 110), h = random.Next(15, 110);
            var color = new Scalar(random.Next(256), random.Next(256), random.Next(256));
            Cv2.Rectangle(image, new Rect(random.Next(-50, width), random.Next(-50, height), w, h), color, -1);
        }
        return image;
    }

    private static Mat Shift(Mat source, double dx, double dy)
    {
        using var transform = Mat.FromArray(new double[,] { { 1, 0, dx }, { 0, 1, dy } });
        var shifted = new Mat();
        Cv2.WarpAffine(source, shifted, transform, source.Size(), InterpolationFlags.Linear, BorderTypes.Constant, new Scalar(90, 110, 120));
        return shifted;
    }

    [Fact]
    public void SavedSpotRecognizesHomeAndMeasuresDisplacement()
    {
        using var home = Scenery(7);
        using var anchor = new HomeSpotAnchor();
        Assert.True(anchor.Capture(home));
        Assert.True(anchor.LandmarkCount >= SpotReading.MinimumInliers);
        Assert.Equal(SpotState.Home, anchor.Measure(home).State);

        using var right = Shift(home, 72, 0); // 0.10 of height
        var moved = anchor.Measure(right);
        Assert.Equal(SpotState.Displaced, moved.State);
        Assert.InRange(moved.Dx, .09, .11);
        Assert.InRange(moved.Dy, -.01, .01);

        using var up = Shift(home, 0, -50);
        var vertical = anchor.Measure(up);
        Assert.Equal(SpotState.Displaced, vertical.State);
        Assert.InRange(vertical.Dy, -.08, -.06);
    }

    [Fact]
    public void SavedSpotRejectsOtherPlacesAndChangedWindows()
    {
        using var home = Scenery(7);
        using var elsewhere = Scenery(99);
        using var resized = new Mat();
        Cv2.Resize(home, resized, new Size(1920, 1080));
        using var anchor = new HomeSpotAnchor();
        Assert.True(anchor.Capture(home));
        Assert.Equal(SpotState.Unrecognized, anchor.Measure(elsewhere).State);
        Assert.Equal(SpotState.Unrecognized, anchor.Measure(resized).State);
    }

    [Fact]
    public void RefreshingDuringSlowDriftKeepsTheOriginalSpot()
    {
        using var home = Scenery(7);
        using var anchor = new HomeSpotAnchor();
        Assert.True(anchor.Capture(home));
        for (int step = 1; step <= 20; step++)
        {
            using var drifted = Shift(home, 4 * step, 0);
            anchor.RefreshIfHome(drifted);
        }
        using var final = Shift(home, 80, 0);
        var reading = anchor.Measure(final);
        Assert.Equal(SpotState.Displaced, reading.State);
        Assert.InRange(reading.Dx, .10, .125); // 80 px of 720
        Assert.Equal(SpotState.Home, anchor.Measure(home).State);
    }

    [Fact]
    public void FeaturelessViewIsNotSaved()
    {
        using var water = new Mat(720, 1280, MatType.CV_8UC3, new Scalar(160, 120, 40));
        using var anchor = new HomeSpotAnchor();
        Assert.False(anchor.Capture(water));
        Assert.False(anchor.IsCaptured);
        Assert.Equal(SpotState.Unrecognized, anchor.Measure(water).State);
    }

    [Fact]
    public void RefreshOnlyFollowsTheSameSpot()
    {
        using var home = Scenery(7);
        using var dimmer = new Mat();
        home.ConvertTo(dimmer, MatType.CV_8UC3, .8, 0); // evening light
        using var elsewhere = Scenery(99);
        using var anchor = new HomeSpotAnchor();
        Assert.True(anchor.Capture(home));
        Assert.True(anchor.RefreshIfHome(dimmer));
        Assert.False(anchor.RefreshIfHome(elsewhere));
        Assert.Equal(SpotState.Home, anchor.Measure(dimmer).State);
    }
}
