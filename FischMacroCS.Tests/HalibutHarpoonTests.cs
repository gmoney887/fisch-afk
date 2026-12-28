using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public class HalibutHarpoonTests
{
    // Reel-region crops (968,1013) from two 3440x1369 sessions of 2026-12-24; see Fixtures/PROVENANCE.md.
    private static Mat Frame(string name) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "halibut", name + ".png"));

    [Theory]
    [InlineData(MinigameTheme.AutoCalibrate, 1369)]
    [InlineData(MinigameTheme.Default, 1080)]
    [InlineData(MinigameTheme.HalibutHarpoon, 720)]
    [InlineData(MinigameTheme.AutoCalibrate, 540)]
    public void ReadsBarMarkerMarkAndMeter(MinigameTheme theme, int height)
    {
        var vision = new VisionProcessor();
        double scale = height / 1369.0;
        int x = (int)Math.Round(968 * scale), y = (int)Math.Round(1013 * scale);
        // frame_26 and play_40: "!" up, bright and dim. play_08: a red slash cuts the marker.
        // frame_28: harpoons landing. frame_33 and frame_47: marker outside and near the end of the bar.
        foreach (var (name, left, right, fish, mark, fill) in new[] {
                     ("frame_00000017", 479, 1025, 752, 0, .099), ("frame_00000026", 466, 1011, 752, 568, .209),
                     ("frame_00000028", 328, 865, 863, 0, .471), ("frame_00000033", 96, 642, 1059, 0, .451),
                     ("frame_00000047", 861, 1406, 1308, 0, .515), ("play_00000008", 437, 983, 752, 0, .353),
                     ("play_00000040", 597, 1143, 752, 1077, .214) })
        {
            if (height < 720 && name == "play_00000008") continue; // Too few pixels of the cut marker remain.
            using var source = Frame(name);
            using var crop = new Mat();
            Cv2.Resize(source, crop, new Size(), scale, scale, InterpolationFlags.Area);
            using var result = vision.ProcessTrack(crop, x, y, height / 1080.0, theme, false);
            string read = $"{name} at {height}: {result.DetectorPath}, fish {result.FishX - x}, bar {result.BarLeft - x}..{result.BarRight - x}, mark {result.RailMark}";
            Assert.True(result.ResolvedTheme == MinigameTheme.HalibutHarpoon && result.HasLiveReel && result.BarFound && result.ReelProgressFound, read);
            Assert.True(Math.Abs(result.FishX - x - fish * scale) <= 4 && Math.Abs(result.BarLeft - x - left * scale) <= 4 &&
                Math.Abs(result.BarRight - x - right * scale) <= 4, read);
            Assert.True(result.RailMark.HasValue == mark > 0, read);
            if (result.RailMark is { } seen) Assert.True(Math.Abs((seen.Left + seen.Right) / 2 - x - mark * scale) <= 4, read);
            double measured = VisionProcessor.MeasureReelProgressFill(crop, y, height, result.ResolvedTheme) ?? -1;
            Assert.True(Math.Abs(measured - fill) <= .012, $"{read}, fill {measured:0.000}");
        }
    }

    [Theory]
    [InlineData("frame_00000017")] [InlineData("frame_00000026")] [InlineData("frame_00000028")]
    [InlineData("play_00000008")] [InlineData("play_00000040")]
    public void NothingOnThisReelLooksLikeAnAttackToDodge(string name)
    {
        using var crop = Frame(name);
        Assert.Null(ReelLaserDetector.Find(crop, 968, 1013, 1369));
        Assert.Empty(OlympianHazardDetector.Find(crop, 968, 1013, 1369));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RequiresFreshMarkerAndBarEvidence(bool removeMarker)
    {
        var vision = new VisionProcessor();
        using var crop = Frame("frame_00000033");
        DetectionResult Read() => vision.ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.HalibutHarpoon, false);
        using var first = Read();
        Assert.True(first.HasLiveReel);
        Cv2.Rectangle(crop, removeMarker ? new Rect(1040, 131, 40, 46) : new Rect(90, 131, 560, 46), new Scalar(117, 38, 42), -1);
        using var next = Read();
        Assert.False(next.HasLiveReel);
    }

    // Recorded on 2026-12-27: a blue slash over the marker (415, fading in 417, 2846), a red one (2847),
    // and in 433 a landing harpoon beside the marker, which leaves only the bar certain.
    [Theory]
    [InlineData(3440, 1369)] [InlineData(2560, 1440)] [InlineData(2254, 1353)]
    [InlineData(1920, 1080)] [InlineData(1920, 1009)] [InlineData(1366, 768)]
    public void SlashesOverTheMarkerDoNotHideTheReel(int width, int height)
    {
        var vision = new VisionProcessor();
        double scale = width / 3440.0;
        foreach (var (name, left, right, fish) in new[] { ("frame_00000033", 96, 642, 1059), ("slash_00000415", 619, 1164, 1103),
                     ("slash_00000417", 794, 1339, 1178), ("slash_00002846", 464, 1010, 752), ("slash_00002847", 407, 953, 753),
                     ("landing_00000433", 63, 608, 0) })
        {
            using var band = Frame(name);
            using var frame = WindowShapeTests.Frame(band, width, height);
            var region = vision.GetReelCapture(vision.GetReelLayout(frame.Size()));
            using var crop = new Mat(frame, region);
            using var result = vision.ProcessReel(crop, region.X, region.Y, frame.Size(), MinigameTheme.AutoCalibrate, false);
            double Place(int x) => width / 2.0 + (x + 968 - 1720) * scale;
            string read = $"{name} at {width}x{height}: {result.DetectorPath}, fish {result.FishX}, bar {result.BarLeft}..{result.BarRight}";
            Assert.True(result.ResolvedTheme == MinigameTheme.HalibutHarpoon && result.BarFound && result.ReelProgressFound, read);
            Assert.True(Math.Abs(result.BarLeft - Place(left)) <= 4 && Math.Abs(result.BarRight - Place(right)) <= 4, read);
            Assert.True(result.FishFound == fish > 0 && (fish == 0 || Math.Abs(result.FishX - Place(fish)) <= 4), read);
        }
    }

    [Theory]
    [InlineData(1369)] [InlineData(1080)] [InlineData(720)]
    public void KeepsReadingTheBarWhileTheMarkerIsHidden(int height)
    {
        double scale = height / 1369.0;
        int x = (int)Math.Round(968 * scale), y = (int)Math.Round(1013 * scale);
        using var source = Frame("frame_00000033");
        using var clear = new Mat();
        Cv2.Resize(source, clear, new Size(), scale, scale, InterpolationFlags.Area);
        using var hidden = source.Clone();
        Cv2.Rectangle(hidden, new Rect(1030, 90, 60, 120), new Scalar(255, 200, 120), -1);
        Cv2.Resize(hidden, hidden, new Size(), scale, scale, InterpolationFlags.Area);

        var vision = new VisionProcessor();
        DetectionResult Read(Mat crop) => vision.ProcessTrack(crop, x, y, height / 1080.0, MinigameTheme.AutoCalibrate, false);
        // The bar alone does not identify the rod.
        using (var unknown = Read(hidden)) Assert.NotEqual(MinigameTheme.HalibutHarpoon, unknown.ResolvedTheme);
        using (var first = Read(clear)) Assert.True(first.HasLiveReel);
        for (int i = 0; i < 60; i++)
        {
            using var next = Read(hidden);
            Assert.True(next.ResolvedTheme == MinigameTheme.HalibutHarpoon && next.BarFound && next.ReelProgressFound && !next.FishFound);
            Assert.InRange(next.BarLeft - x, 96 * scale - 4, 96 * scale + 4);
        }
        // Once the reel is gone, other rods are looked for again.
        using var scenery = new Mat(clear.Size(), MatType.CV_8UC3, new Scalar(61, 33, 37));
        for (int i = 0; i < 40; i++) Read(scenery).Dispose();
        using var after = Read(hidden);
        Assert.NotEqual(MinigameTheme.HalibutHarpoon, after.ResolvedTheme);
    }

    [Theory]
    [InlineData("wishkeeper/frame_00000100.png")]
    [InlineData("oath_red_45.png")]
    [InlineData("random-rod/frame_00000045.png")]
    [InlineData("leviathan/reel-band.png")]
    public void LeavesOtherRodsToTheirOwnReaders(string fixture)
    {
        using var crop = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        using var result = new VisionProcessor().ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.NotEqual(MinigameTheme.HalibutHarpoon, result.ResolvedTheme);
    }

    // Rail 0..1504, bar 540 wide, 100 px of room kept around the fish.
    private static bool Follow(ReelMarkFollower follower, double ms, double fish, (double, double)? mark, out double target) =>
        follower.TryTarget(ms, mark, 540, fish, 100, 0, 1504, out target);

    [Fact]
    public void CoversTheMarkWithoutLettingGoOfTheFish()
    {
        var follower = new ReelMarkFollower();
        Assert.False(Follow(follower, 0, 750, null, out _));
        // Already covered: stay centred on the fish.
        Assert.True(Follow(follower, 0, 750, (860, 934), out double target));
        Assert.Equal(750, target);
        // Farther away: move just enough to cover it.
        Assert.True(Follow(follower, 100, 750, (1040, 1114), out target));
        Assert.InRange(target, 844, 920);
        Assert.InRange(750, target - 170, target + 170);
        // Harpoons land after the mark fades, and the hold then ends.
        Assert.True(Follow(follower, 700, 750, null, out target));
        Assert.InRange(target, 844, 920);
        Assert.False(Follow(follower, 900, 750, null, out target));
        Assert.Equal(750, target);
    }

    [Fact]
    public void TheFishWinsWhenBothDoNotFitAndTheRailEndsAreRespected()
    {
        var follower = new ReelMarkFollower();
        Assert.False(Follow(follower, 0, 400, (1040, 1114), out double target));
        Assert.Equal(400, target);
        follower.Reset();
        // The bar cannot go further left than the rail, where it covers both anyway.
        Assert.True(Follow(follower, 0, 200, (70, 144), out target));
        Assert.InRange(target, 325, 335);
        Assert.False(Follow(follower, 10, double.NaN, (70, 144), out _));
        Assert.False(Follow(follower, 20, 200, null, out _));
    }

    /// <summary>Draws the gun's button from its measured colours: black lettering on an indigo disc, with a bright rim once lit.</summary>
    internal static void DrawButton(Mat scene, Point center, double scale, bool lit)
    {
        int R(double r) => (int)Math.Round(r * scale);
        void Disc(double radius, Scalar color) => Cv2.Circle(scene, center, R(radius), color, -1, LineTypes.AntiAlias);
        if (lit) Disc(92, new Scalar(255, 106, 99));
        Disc(83, new Scalar(75, 25, 22));
        Disc(79, new Scalar(167, 68, 64));
        Disc(74, new Scalar(86, 24, 19));
        Disc(71, new Scalar(167, 68, 64));
        using var stream = typeof(HarpoonButtonDetector).Assembly.GetManifestResourceStream("FischMacroCS.Assets.harpoon_pull.png")!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        using var word = Cv2.ImDecode(bytes.ToArray(), ImreadModes.Color);
        using var ink = ObservedGlyphMatcher.Mask(word, ObservedGlyphMatcher.Ink.White);
        using var letters = new Mat(ink, Cv2.BoundingRect(ink));
        using var sized = new Mat();
        Cv2.Resize(letters, sized, new Size(R(111), R(111.0 * letters.Height / letters.Width)), 0, 0, InterpolationFlags.Area);
        Cv2.Threshold(sized, sized, 128, 255, ThresholdTypes.Binary);
        using var target = new Mat(scene, new Rect(center.X - sized.Width / 2, center.Y - sized.Height / 2, sized.Width, sized.Height));
        target.SetTo(Scalar.Black, sized);
    }

    [Theory]
    [InlineData(3440, 1369)] [InlineData(1920, 1080)] [InlineData(1280, 720)]
    public void EveryBlueGunButtonIsFoundAndNoneIsATrap(int width, int height)
    {
        using var scene = new Mat(height, width, MatType.CV_8UC3, new Scalar(61, 33, 37)); // The night sea behind the recorded ones
        double scale = height / 1369.0;
        var unlit = new Point(width / 2 - (int)(300 * scale), height / 2); var lit = new Point(width / 2 + (int)(300 * scale), height / 3);
        DrawButton(scene, unlit, scale, false);
        DrawButton(scene, lit, scale, true);
        using var bgra = new Mat();
        Cv2.CvtColor(scene, bgra, ColorConversionCodes.BGR2BGRA);
        foreach (var picture in new[] { scene, bgra })
        {
            var found = HarpoonButtonDetector.FindAll(picture);
            Assert.Equal(2, found.Count);
            Assert.All(found, b => Assert.True(b.Kind == HarpoonButtonKind.Pull && !b.Trap && b.Look.Grey));
            var ready = Assert.Single(found, b => b.Ready);
            Assert.True(ready.Center.DistanceTo(lit) < 8);
            Assert.True(Assert.Single(found, b => !b.Ready).Center.DistanceTo(unlit) < 8);
            Assert.NotNull(new HarpoonClickPolicy().Choose(found, 0));
            // While aiming, the engine only looks at the surroundings of one button.
            foreach (var button in found)
            {
                int reach = (int)Math.Max(180, button.Bounds.Width * 1.6);
                var region = new Rect(button.Center.X - reach, button.Center.Y - reach, 2 * reach, 2 * reach) & new Rect(0, 0, width, height);
                using var piece = new Mat(picture, region);
                var near = Assert.Single(HarpoonButtonDetector.FindAll(piece, new Rect(0, 0, piece.Width, piece.Height), height));
                Assert.True((near.Center + region.Location).DistanceTo(button.Center) < 6 && near.Ready == button.Ready);
            }
        }
    }

    [Fact]
    public void ABlueDiscNeedsTheLetteringAndAPurpleOneIsLeftAlone()
    {
        using var scene = new Mat(1369, 3440, MatType.CV_8UC3, new Scalar(61, 33, 37));
        Cv2.Circle(scene, new Point(1500, 600), 71, new Scalar(167, 68, 64), -1);
        Assert.Empty(HarpoonButtonDetector.FindAll(scene));
        DrawButton(scene, new Point(1900, 700), 1, false);
        Assert.Single(HarpoonButtonDetector.FindAll(scene));
        // The same button in purple is not one of the Halibut gun's.
        using var purple = new Mat();
        Cv2.CvtColor(scene, purple, ColorConversionCodes.BGR2HSV);
        Cv2.Add(purple, new Scalar(20, 0, 0), purple);
        Cv2.CvtColor(purple, purple, ColorConversionCodes.HSV2BGR);
        Assert.Empty(HarpoonButtonDetector.FindAll(purple));
    }
}

public partial class FishingEngineReplayTests
{
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task HarpoonAssistPressesTheHalibutGunsBlueButtons(bool lightsUp)
    {
        var clock = new Clock();
        var input = new Input(clock);
        var at = new Point(1300, 800);
        bool pointed = false;
        input.AfterMove = (_, _) => pointed = true;
        using var frames = new Frames(() =>
        {
            var scene = new Mat(Desktop.Height, Desktop.Width, MatType.CV_8UC3, new Scalar(61, 33, 37));
            HalibutHarpoonTests.DrawButton(scene, at, 1, pointed && lightsUp);
            return scene;
        }, clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false }, frames, frames, clock: clock, desktop: new Desktop(), hardware: input);
        engine.OnTelemetry += t => t.Dispose();
        var presses = new List<(int X, int Y)>();
        input.AfterDown = (x, y) => { presses.Add((x, y)); engine.Stop(); };
        clock.Tick = () => { if (clock.Timestamp > 4000) engine.Stop(); };
        engine.Start(harpoonAssist: true);
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(30)); }
        finally { engine.Stop(); }
        Assert.NotEmpty(presses);
        Assert.InRange(clock.Timestamp, 0, lightsUp ? 700 : 2000); // A lit rim is not waited on.
    }

    // Closed loop like LeviathanSteeringTests: the engine's own presses move the drawn bar.
    // Every 5 s a "!" is up for 1 s and its harpoons land 0.3-0.7 s after it fades.
    // With slashes, the harpoon is hidden for 0.7 s out of every 2 s, and flames stand on the frame.
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task HalibutMarksLandInsideTheBarWhileTheFishStaysInIt(bool slashes)
    {
        const int width = 546, x0 = 968, y0 = 1013, end = 21000;
        const double left = x0 + 55, right = x0 + 1449, pull = 1100, fall = 1150;
        double[] offsets = [-330, 310, -250, 290];
        using var band = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "halibut", "frame_00000033.png"));
        Cv2.Rectangle(band, new Rect(70, 131, 1364, 46), new Scalar(117, 38, 42), -1);
        Cv2.Rectangle(band, new Rect(70, 152, 1364, 5), new Scalar(211, 99, 104), -1);
        double FishAt(double ms) => 1720 + 130 * Math.Sin(ms / 1900);
        // The mark is placed relative to the fish when it appears and does not move.
        (double X, double Age)? MarkAt(double ms) =>
            ms < 1000 || (int)((ms - 1000) / 5000) is var n && n >= offsets.Length ? null
            : (FishAt(1000 + n * 5000) + offsets[n], ms - 1000 - n * 5000);

        var clock = new Clock { CaptureMs = 20 };
        var input = new Input(clock);
        var edges = new List<(long At, bool Held)> { (0, false) };
        input.AfterDown = (_, _) => edges.Add((clock.Timestamp, true));
        input.AfterUp = () => edges.Add((clock.Timestamp, false));
        long start = -1, simulated = 0;
        double bar = 1720, velocity = 0;
        int fishOutside = 0, landing = 0, landed = 0;
        var missed = new SortedSet<string>();
        FishingEngine? running = null;

        void Advance()
        {
            while (start >= 0 && simulated < clock.Timestamp - start)
            {
                simulated++;
                bool held = edges.LastOrDefault(e => e.At <= start + simulated - 40).Held;
                velocity += (held ? pull : -fall) / 1000;
                bar += velocity / 1000;
                double lo = left + width / 2.0, hi = right - width / 2.0;
                if (bar < lo) { bar = lo; velocity = Math.Max(0, velocity); }
                if (bar > hi) { bar = hi; velocity = Math.Min(0, velocity); }
                if (Math.Abs(bar - FishAt(simulated)) > width / 2.0) fishOutside++;
                if (MarkAt(simulated) is { Age: >= 1300 and < 1700 } mark)
                {
                    landing++;
                    if (Math.Abs(bar - mark.X) <= width / 2.0) landed++;
                    else missed.Add($"bar {bar:0} fish {FishAt(simulated):0} mark {mark.X:0} at {simulated / 200 * 200}");
                }
            }
            if (simulated >= end) running?.Stop();
        }

        using var frames = new Frames(() =>
        {
            Advance();
            var full = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(20));
            using var reel = new Mat(full, new Rect(x0, y0, band.Width, band.Height));
            band.CopyTo(reel);
            int barLeft = (int)Math.Round(bar - width / 2.0) - x0, fish = (int)Math.Round(FishAt(simulated)) - x0;
            Cv2.Rectangle(reel, new Rect(barLeft, 131, width, 46), new Scalar(27, 42, 60), -1);
            Cv2.Rectangle(reel, new Rect(barLeft + 8, 131, width - 16, 46), new Scalar(160, 72, 83), -1);
            Cv2.Rectangle(reel, new Rect(fish - 5, 98, 10, 104), new Scalar(12, 10, 10), -1);
            if (slashes)
            {
                if (simulated % 2000 >= 1300) Cv2.Rectangle(reel, new Rect(fish - 8, 60, 16, 170), new Scalar(255, 200, 120), -1);
                Cv2.Rectangle(reel, new Rect(fish + 60, 40, 90, 88), new Scalar(20, 130, 240), -1);
            }
            Cv2.Rectangle(reel, new Rect(377, 250, (int)(100 + 600 * simulated / (double)end), 15), new Scalar(160, 67, 71), -1);
            if (MarkAt(simulated) is { Age: < 1000 } mark)
            {
                var center = new Point((int)mark.X - x0, 57);
                Cv2.Circle(reel, center, 40, new Scalar(35, 12, 9), -1);
                Cv2.Circle(reel, center, 37, new Scalar(255, 85, 55), -1);
                Cv2.Rectangle(reel, new Rect(center.X - 5, 29, 11, 46), new Scalar(35, 12, 9), -1);
            }
            return full;
        }, clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false, EnableHumanizedJitter = false }, frames, frames,
            clock: clock, desktop: new Desktop { ClientWidth = 3440, ClientHeight = 1369 }, hardware: input);
        running = engine;
        int leftEarly = 0;
        engine.OnTelemetry += t =>
        {
            if (start < 0 && t.State == MacroState.Reeling) start = clock.Timestamp;
            if (start >= 0 && simulated < end && t.State == MacroState.PostCatch) leftEarly++;
            t.Dispose();
        };
        clock.Tick = () => { Advance(); if (clock.Timestamp > 60000) engine.Stop(); };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(60)); }
        finally { engine.Stop(); }
        string result = $"{simulated} ms, fish outside {fishOutside} ms, mark covered {landed} of {landing} ms, left the reel {leftEarly}; {string.Join(", ", missed.Take(5))}";
        Assert.True(simulated >= end * .9 && landing >= 1500 && leftEarly == 0, result);
        Assert.True(fishOutside == 0 && landed >= landing * .95, result);
    }
}
