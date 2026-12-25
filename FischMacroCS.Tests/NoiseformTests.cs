using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public class NoiseformTests
{
    // Reel-region crops (406,746) from a 1920x1009 session of 2026-12-25; see Fixtures/PROVENANCE.md.
    private const int CropX = 406, CropY = 746;
    private static Mat Crop(string name) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "noiseform", name + ".png"));

    /// <summary>A window with the recorded reel at the size and height the game would give it there.</summary>
    private static Mat Window(string name, int width, int height)
    {
        using var crop = Crop(name);
        double scale = width / 1920.0;
        using var sized = new Mat();
        Cv2.Resize(crop, sized, new Size(), scale, scale, scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Cubic);
        var window = new Mat(height, width, MatType.CV_8UC3, Scalar.All(120));
        int x = (int)Math.Round(CropX * scale), y = (int)Math.Round(height * .8535 - (861.2 - CropY) * scale);
        var area = new Rect(x, y, sized.Width, sized.Height) & new Rect(0, 0, width, height);
        using var from = new Mat(sized, new Rect(0, 0, area.Width, area.Height));
        using var to = new Mat(window, area);
        from.CopyTo(to);
        return window;
    }

    private static DetectionResult Read(VisionProcessor vision, Mat frame, MinigameTheme theme)
    {
        var region = vision.GetReelCapture(vision.GetReelLayout(frame.Size()));
        using var capture = new Mat(frame, region);
        return vision.ProcessReel(capture, region.X, region.Y, frame.Size(), theme, false);
    }

    [Theory]
    [InlineData(MinigameTheme.AutoCalibrate, 1920, 1009)]
    [InlineData(MinigameTheme.Default, 1920, 1080)]
    [InlineData(MinigameTheme.Noiseform, 2560, 1440)]
    [InlineData(MinigameTheme.AutoCalibrate, 3440, 1369)]
    [InlineData(MinigameTheme.AutoCalibrate, 1366, 768)]
    [InlineData(MinigameTheme.AutoCalibrate, 1280, 720)]
    public void ReadsBarMarkerMeterAndZones(MinigameTheme theme, int width, int height)
    {
        var vision = new VisionProcessor();
        double scale = width / 1920.0;
        // 152: the marker hides the right arrow. 155: a slash along the marker. 157 and 166:
        // zones up, one of them over an arrow. 173: the bar after a wrong zone, .72x as wide.
        foreach (var (name, left, right, fish, fill, zones) in new[] {
                     ("frame_146", 439, 669, 553, .093, false), ("frame_152", 351, 582, 546, .169, false),
                     ("frame_157", 224, 454, 501, .202, true), ("frame_166", 167, 398, 436, .160, true),
                     ("frame_173", 167, 333, 418, .064, false) })
        {
            using var frame = Window(name, width, height);
            using var result = Read(vision, frame, theme);
            double X(double x) => x / scale - CropX;
            string read = $"{name} at {width}x{height}: {result.DetectorPath}, fish {X(result.FishX):0}, bar {X(result.BarLeft):0}..{X(result.BarRight):0}, " +
                string.Join(" ", (result.Zones ?? []).Select(z => $"{z.Shape} {X(z.Left):0}..{X(z.Right):0}"));
            Assert.True(result.ResolvedTheme == MinigameTheme.Noiseform && result.HasLiveReel && result.BarFound && result.ReelProgressFound, read);
            Assert.True(Math.Abs(X(result.FishX) - fish) <= 4 && Math.Abs(X(result.BarLeft) - left) <= 5 && Math.Abs(X(result.BarRight) - right) <= 5, read);
            Assert.Equal(zones ? 3 : 0, result.Zones!.Count);
            if (zones)
            {
                Assert.Equal([NoiseformShape.Triangle, NoiseformShape.Square, NoiseformShape.Circle], result.Zones.Select(z => z.Shape));
                foreach (var (zone, l, r) in result.Zones.Zip([295, 476, 644], [388, 569, 737]))
                    Assert.True(Math.Abs(X(zone.Left) - l) <= 4 && Math.Abs(X(zone.Right) - r) <= 4, read);
            }
            var layout = vision.GetReelLayout(frame.Size());
            var region = vision.GetReelCapture(layout);
            using var capture = new Mat(frame, region);
            var view = vision.GetReelView(capture, region.X, region.Y, layout);
            using var pixels = view.Pixels;
            double measured = VisionProcessor.MeasureReelProgressFill(pixels, view.OffsetY, view.Height, result.ResolvedTheme) ?? -1;
            Assert.True(Math.Abs(measured - fill) <= .008, $"{read}, fill {measured:0.000}");
            Assert.Null(ReelLaserDetector.Find(pixels, view.X, view.OffsetY, view.Height));
            Assert.Empty(OlympianHazardDetector.Find(pixels, view.X, view.OffsetY, view.Height));
        }
    }

    [Fact]
    public void ASlashAlongTheMarkerDoesNotHideIt()
    {
        using var frame = Window("frame_155", 1920, 1009);
        using var result = Read(new VisionProcessor(), frame, MinigameTheme.AutoCalibrate);
        Assert.InRange(result.FishX - CropX, 513, 521);
    }

    [Fact]
    public void ASnowflakeOverDarkClothingIsNotAReel()
    {
        using var frame = Window("frame_104", 1920, 1009);
        using var result = Read(new VisionProcessor(), frame, MinigameTheme.AutoCalibrate);
        Assert.False(result.HasLiveReel);
    }

    [Theory]
    [InlineData("wishkeeper/frame_00000100.png")]
    [InlineData("halibut/frame_00000033.png")]
    [InlineData("random-rod/frame_00000045.png")]
    [InlineData("oath_red_45.png")]
    public void LeavesOtherRodsToTheirOwnReaders(string fixture)
    {
        using var crop = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        using var result = new VisionProcessor().ProcessTrack(crop, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.NotEqual(MinigameTheme.Noiseform, result.ResolvedTheme);
    }

    /// <summary>
    /// The announcement, from the measured colours of the recorded square. The other two
    /// shapes are drawn the same way; only the square has been recorded.
    /// </summary>
    internal static void DrawWarning(Mat window, NoiseformShape shape)
    {
        var center = new Point(window.Width / 2, (window.Height + 58) / 2);
        double unit = window.Height / 1009.0;
        void Fill(double radius, Scalar color)
        {
            int r = (int)Math.Round(radius * unit);
            if (shape == NoiseformShape.Square) Cv2.Rectangle(window, new Rect(center.X - r, center.Y - r, 2 * r, 2 * r), color, -1);
            else if (shape == NoiseformShape.Circle) Cv2.Circle(window, center, r, color, -1);
            else Cv2.FillConvexPoly(window, [new Point(center.X, center.Y - r), new Point(center.X + r, center.Y + r), new Point(center.X - r, center.Y + r)], color);
        }
        Fill(138, new Scalar(232, 233, 234));
        Fill(126, new Scalar(147, 141, 132));
        Fill(117, new Scalar(232, 233, 234));
        int half = (int)(10 * unit);
        Cv2.Rectangle(window, new Rect(center.X - half, center.Y - (int)(64 * unit), half * 2, (int)(86 * unit)), new Scalar(93, 83, 73), -1);
        Cv2.Circle(window, center + new Point(0, (int)(53 * unit)), half, new Scalar(93, 83, 73), -1);
    }

    [Theory]
    [InlineData(1920, 1009)] [InlineData(3440, 1369)] [InlineData(1280, 720)]
    public void ReadsTheAnnouncedShape(int width, int height)
    {
        foreach (var shape in Enum.GetValues<NoiseformShape>())
        {
            using var window = new Mat(height, width, MatType.CV_8UC3, new Scalar(125, 113, 113));
            var region = NoiseformReelDetector.WarningRegion(window.Size());
            using var middle = new Mat(window, region);
            Assert.Null(NoiseformReelDetector.FindWarning(middle, height));
            DrawWarning(window, shape);
            Assert.Equal(shape, NoiseformReelDetector.FindWarning(middle, height));
        }
        // Plain snow is no announcement.
        using var snow = new Mat(height, width, MatType.CV_8UC3, new Scalar(250, 240, 238));
        using var part = new Mat(snow, NoiseformReelDetector.WarningRegion(snow.Size()));
        Assert.Null(NoiseformReelDetector.FindWarning(part, height));
    }

    private static readonly NoiseformZone[] Zones =
        [new(NoiseformShape.Triangle, 700, 794), new(NoiseformShape.Square, 880, 974), new(NoiseformShape.Circle, 1050, 1144)];

    [Fact]
    public void OnlyTheAnnouncedZoneMovesTheBar()
    {
        var zones = new NoiseformZones();
        Assert.True(zones.ObserveZones(0, Zones));
        Assert.False(zones.TryTarget(0, 230, 1200, 569, 1352, out double target)); // Nothing announced: stay on the fish.
        Assert.Equal(1200, target);
        Assert.False(zones.ObserveZones(1000, null));

        zones.ObserveWarning(2000, NoiseformShape.Circle);
        zones.ObserveWarning(2100, NoiseformShape.Square);
        Assert.Null(zones.Announced);
        zones.ObserveWarning(2300, NoiseformShape.Square);
        Assert.True(zones.ObserveZones(3000, Zones));
        Assert.False(zones.ObserveZones(3050, Zones));
        // The whole square is on the bar, on the side of the fish.
        Assert.True(zones.TryTarget(3050, 230, 1200, 569, 1352, out target));
        Assert.InRange(target, 927, 995);
        Assert.True(target - 115 < 880 && target + 115 > 974);
        // The fish fits as well: stay centred on it.
        Assert.True(zones.TryTarget(3050, 230, 940, 569, 1352, out target));
        Assert.Equal(940, target);
        // A bar narrower than the zone goes to its middle.
        Assert.True(zones.TryTarget(3050, 86, 1200, 569, 1352, out target));
        Assert.InRange(target, 915, 940);
        // The strike may come just after the last sight of the zones, and then it is over.
        Assert.False(zones.ObserveZones(3200, null));
        Assert.True(zones.TryTarget(3200, 230, 1200, 569, 1352, out _));
        Assert.False(zones.ObserveZones(3400, null));
        Assert.False(zones.TryTarget(3400, 230, 1200, 569, 1352, out _));
        // An old announcement does not count for the next set.
        Assert.True(zones.ObserveZones(5000, Zones));
        Assert.False(zones.TryTarget(5000, 230, 1200, 569, 1352, out _));
    }
}

public partial class FishingEngineReplayTests
{
    // Closed loop like the Halibut test: the engine's own presses move the drawn bar. Each round
    // flashes a shape three times, then shows three zones for 2.1 s and strikes them.
    [Theory]
    [InlineData(1920, 1009)] [InlineData(3440, 1369)]
    public async Task NoiseformBarIsOnTheAnnouncedZoneWhenItStrikes(int windowWidth, int windowHeight)
    {
        const int end = 26000;
        double s = windowWidth / 1920.0, axis = Math.Round(windowHeight * .8535), middle = windowWidth / 2.0;
        double railLeft = middle - 391 * s, railRight = middle + 391 * s, pull = 750 * s, fall = 800 * s;
        double[] places = [-218, -38, 130];
        NoiseformShape[] right = [NoiseformShape.Square, NoiseformShape.Circle, NoiseformShape.Triangle, NoiseformShape.Circle];
        double FishAt(double ms) => middle + (150 * Math.Sin(ms / 1700) + 40 * Math.Sin(ms / 610)) * s;
        // Milliseconds into round n; it starts at 1500 + 5500n.
        (int Round, double Age)? RoundAt(double ms) => ms < 1500 || (int)((ms - 1500) / 5500) is var n && n >= right.Length ? null : (n, ms - 1500 - n * 5500);

        using var arrow = Cv2.ImDecode(ReadAsset("ReelShapes.random_arrow.png"), ImreadModes.Grayscale);
        var clock = new Clock { CaptureMs = 20 };
        var input = new Input(clock);
        var edges = new List<(long At, bool Held)> { (0, false) };
        input.AfterDown = (_, _) => edges.Add((clock.Timestamp, true));
        input.AfterUp = () => edges.Add((clock.Timestamp, false));
        long start = -1, simulated = 0;
        double bar = middle, velocity = 0, width = 231 * s;
        int fishOutside = 0, strikes = 0;
        var missed = new List<string>();
        FishingEngine? running = null;

        void Advance()
        {
            while (start >= 0 && simulated < clock.Timestamp - start)
            {
                simulated++;
                bool held = edges.LastOrDefault(e => e.At <= start + simulated - 40).Held;
                velocity += (held ? pull : -fall) / 1000;
                bar += velocity / 1000;
                double lo = railLeft + width / 2, hi = railRight - width / 2;
                if (bar < lo) { bar = lo; velocity = Math.Max(0, velocity); }
                if (bar > hi) { bar = hi; velocity = Math.Min(0, velocity); }
                var round = RoundAt(simulated);
                bool zonesUp = round is { Age: >= 1500 and < 4600 }; // Including the way back to the fish.
                if (!zonesUp && Math.Abs(bar - FishAt(simulated)) > width / 2) fishOutside++;
                if (round is { Age: >= 3600 and < 3601 } hit)
                {
                    strikes++;
                    double zone = middle + places[(int)right[hit.Round]] * s;
                    if (Math.Abs(bar - zone) > width / 2 - 30 * s) { missed.Add($"round {hit.Round}: bar {bar:0} zone {zone:0}"); width *= .72; }
                }
            }
            if (simulated >= end) running?.Stop();
        }

        int P(double v) => (int)Math.Round(v);
        void Box(Mat m, double x0, double y0, double x1, double y1, Scalar c) => Cv2.Rectangle(m, new Rect(P(x0), P(y0), Math.Max(1, P(x1) - P(x0)), Math.Max(1, P(y1) - P(y0))), c, -1);
        void Arrow(Mat m, double x, bool toRight)
        {
            using var sized = new Mat();
            Cv2.Resize(arrow, sized, new Size(P(width * .118), P(width * .121)), 0, 0, InterpolationFlags.Area);
            if (!toRight) Cv2.Flip(sized, sized, FlipMode.Y);
            Cv2.Threshold(sized, sized, 127, 255, ThresholdTypes.Binary);
            using var at = new Mat(m, new Rect(P(x), P(axis - sized.Height / 2.0), sized.Width, sized.Height));
            at.SetTo(Scalar.Black, sized);
        }

        using var frames = new Frames(() =>
        {
            Advance();
            var full = new Mat(windowHeight, windowWidth, MatType.CV_8UC3, new Scalar(125, 113, 113));
            var round = RoundAt(simulated);
            if (round is { Age: < 1200 } flash && flash.Age % 400 < 200) NoiseformTests.DrawWarning(full, right[flash.Round]);
            Box(full, railLeft, axis - 19 * s, railRight, axis + 19 * s, new Scalar(98, 145, 49));
            double left = bar - width / 2, last = bar + width / 2;
            Box(full, left, axis - 20 * s, last, axis + 20 * s, new Scalar(122, 125, 143));
            Box(full, last - 2 * s, axis - 20 * s, last, axis + 20 * s, Scalar.Black);
            if (round is { Age: >= 1500 and < 3600 })
                for (int i = 0; i < 3; i++)
                {
                    double x = middle + places[i] * s, r = 9 * s;
                    Box(full, x - 46 * s, axis - 15 * s, x + 46 * s, axis + 15 * s, new Scalar(40, 46, 44));
                    var white = Scalar.All(255);
                    if (i == 0) Cv2.FillConvexPoly(full, [new Point(P(x), P(axis - r)), new Point(P(x + r), P(axis + r)), new Point(P(x - r), P(axis + r))], white);
                    else if (i == 1) Box(full, x - r, axis - r, x + r, axis + r, white);
                    else Cv2.Circle(full, P(x), P(axis), P(r), white, -1);
                }
            Arrow(full, left + width * .0695, false);
            Arrow(full, last - width * .0695 - P(width * .118), true);
            double fish = FishAt(simulated);
            Box(full, fish - 6 * s, axis - 33 * s, fish + 6 * s, axis + 31 * s, new Scalar(107, 249, 155));
            Box(full, fish - 4 * s, axis - 31 * s, fish + 4 * s, axis + 29 * s, new Scalar(33, 57, 5));
            Box(full, middle - 210 * s, axis + 52 * s, middle + 211 * s, axis + 63 * s, new Scalar(60, 61, 61));
            Box(full, middle - 209 * s, axis + 54 * s, middle - 209 * s + (60 + 300 * simulated / (double)end) * s, axis + 60 * s, new Scalar(207, 253, 233));
            return full;
        }, clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false, EnableHumanizedJitter = false }, frames, frames,
            clock: clock, desktop: new Desktop { ClientWidth = windowWidth, ClientHeight = windowHeight }, hardware: input);
        running = engine;
        engine.OnTelemetry += t => { if (start < 0 && t.State == MacroState.Reeling) start = clock.Timestamp; t.Dispose(); };
        clock.Tick = () => { Advance(); if (clock.Timestamp > 60000) engine.Stop(); };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(60)); }
        finally { engine.Stop(); }
        string result = $"{simulated} ms, fish outside {fishOutside} ms, {strikes} strikes; {string.Join(", ", missed)}";
        Assert.True(simulated >= end * .9 && strikes == right.Length, result);
        Assert.True(missed.Count == 0 && fishOutside == 0, result);
    }

    private static byte[] ReadAsset(string name)
    {
        using var stream = typeof(FishingEngine).Assembly.GetManifestResourceStream("FischMacroCS.Assets." + name)!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }
}
