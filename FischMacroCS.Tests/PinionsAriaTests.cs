using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>The Pinion's Aria, recorded live in a 3440x1369 window; see Fixtures/PROVENANCE.md.</summary>
public class PinionsAriaTests
{
    internal static Mat Load(string name) =>
        Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "pinions-aria", name + ".png"));

    internal static Mat Window(int id, int width, int height)
    {
        using var band = Load($"frame_{id:00000000}");
        return WindowShapeTests.Frame(band, width, height);
    }

    private static DetectionResult Read(VisionProcessor vision, Mat frame, MinigameTheme theme, out double? fill, bool acquiring = true)
    {
        var layout = vision.GetReelLayout(frame.Size());
        var region = vision.GetReelCapture(layout);
        using var capture = new Mat(frame, region);
        var result = vision.ProcessReel(capture, region.X, region.Y, frame.Size(), theme, false, acquiring);
        var view = vision.GetReelView(capture, region.X, region.Y, layout);
        using var pixels = view.Pixels;
        fill = VisionProcessor.MeasureReelProgressFill(pixels, view.OffsetY, view.Height, result.ResolvedTheme);
        Assert.Null(ReelLaserDetector.Find(pixels, view.X, view.OffsetY, view.Height));
        Assert.Null(StarburstGlowDetector.Find(pixels, view.X, view.Height));
        return result;
    }

    // 65, 72: grey, the fish is outside. 123: the fish at the right end. 134, 147: the red flash after a missed
    // note. 137: still reddish, fire on the meter. 152: the pink bar at the end of the rail. 163: shrunk to 270 px.
    private static readonly (int Id, int Left, int Right, int Fish, double Fill)[] Reels =
    [
        (65, 1008, 1412, 633, .077), (72, 797, 1192, 621, .023), (105, 537, 967, 752, .077), (123, 287, 715, 687, .203),
        (134, 387, 778, 434, .214), (137, 94, 449, 534, .224), (147, 79, 443, 295, .240), (152, 53, 361, 220, .257),
        (163, 698, 968, 489, .341)
    ];

    [Theory]
    [InlineData(3440, 1369)]
    [InlineData(2560, 1440)]
    [InlineData(2254, 1353)]
    [InlineData(1920, 1080)]
    [InlineData(1920, 1009)]
    [InlineData(1366, 768)]
    public void ReadsTheReelInEveryWindowShape(int width, int height)
    {
        double scale = width / 3440.0;
        double Local(double x) => (x - width / 2.0) / scale + 752;
        foreach (var (id, left, right, fish, progress) in Reels)
            foreach (var theme in new[] { MinigameTheme.AutoCalibrate, MinigameTheme.PinionsAria })
            {
                using var frame = Window(id, width, height);
                using var result = Read(new VisionProcessor(), frame, theme, out double? fill);
                string read = $"{id}, {theme}: {result.DetectorPath}, fish {Local(result.FishX):0}, bar {Local(result.BarLeft):0}..{Local(result.BarRight):0}, meter {fill:0.000}";
                Assert.True(result.ResolvedTheme == MinigameTheme.PinionsAria && result.BarFound && result.FishFound && result.ReelProgressFound, read);
                Assert.True(Math.Abs(Local(result.BarLeft) - left) <= 15 && Math.Abs(Local(result.BarRight) - right) <= 15 &&
                    Math.Abs(Local(result.FishX) - fish) <= 6 && Math.Abs((fill ?? -1) - progress) <= .014, read);
            }
    }

    [Theory]
    [InlineData(3440, 1369)]
    [InlineData(1920, 1080)]
    public void AHiddenStemKeepsTheBarAndIsNotReplaced(int width, int height)
    {
        using var band = Load("frame_00000105");
        Cv2.Rectangle(band, new Rect(735, 0, 60, 235), new Scalar(70, 62, 80), -1);
        using var hidden = WindowShapeTests.Frame(band, width, height);
        using (var fresh = Read(new VisionProcessor(), hidden, MinigameTheme.AutoCalibrate, out _))
            Assert.NotEqual(MinigameTheme.PinionsAria, fresh.ResolvedTheme); // The bar alone does not identify the rod.
        var vision = new VisionProcessor();
        // The first look also measures the height of the reel, which starts the recognition over.
        using (var seen = Window(105, width, height))
            for (int i = 0; i < 2; i++) using (Read(vision, seen, MinigameTheme.AutoCalibrate, out _)) { }
        for (int i = 0; i < 20; i++)
        {
            using var next = Read(vision, hidden, MinigameTheme.AutoCalibrate, out _, acquiring: false);
            Assert.True(next.ResolvedTheme == MinigameTheme.PinionsAria && next.BarFound && !next.FishFound);
        }
    }

    [Fact]
    public void LeavesTheRodOnceItsReelIsGone()
    {
        var vision = new VisionProcessor();
        using (var reel = Window(105, 3440, 1369)) using (Read(vision, reel, MinigameTheme.AutoCalibrate, out _)) { }
        using var empty = new Mat(1369, 3440, MatType.CV_8UC3, new Scalar(70, 62, 80));
        MinigameTheme? last = null;
        for (int i = 0; i < 40; i++)
        {
            using var next = Read(vision, empty, MinigameTheme.AutoCalibrate, out _);
            Assert.False(next.HasLiveReel);
            last = next.ResolvedTheme;
        }
        Assert.NotEqual(MinigameTheme.PinionsAria, last);
    }

    [Fact]
    public void LeavesEveryOtherFixtureToItsOwnReader()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        int seen = 0;
        var mistaken = new List<string>();
        foreach (string file in Directory.EnumerateFiles(root, "*.png", SearchOption.AllDirectories))
        {
            if (Path.GetRelativePath(root, file) is var name && name.StartsWith("pinions-aria")) continue;
            using var image = Cv2.ImRead(file);
            // Reel crops of the 3440x1369 recordings.
            if (image.Height is < 200 or > 300 || image.Width < 1400) continue;
            seen++;
            if (PinionsAriaReelDetector.Find(image, 1013, 1369) is { Marker: not null }) mistaken.Add(name);
        }
        Assert.Empty(mistaken);
        Assert.True(seen > 100, $"Only {seen} fixtures were compared");
    }

    /// <summary>Draws a recorded note with its center at a window position.</summary>
    internal static void DrawNote(Mat window, Mat note, double x, double y, double scale)
    {
        using var sized = new Mat();
        Cv2.Resize(note, sized, new Size(), scale, scale, scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Linear);
        var place = new Rect((int)Math.Round(x - sized.Width / 2.0), (int)Math.Round(y - sized.Height / 2.0), sized.Width, sized.Height);
        var shown = place & new Rect(0, 0, window.Width, window.Height);
        if (shown.Width <= 0 || shown.Height <= 0) return;
        using var to = new Mat(window, shown);
        using var from = new Mat(sized, new Rect(shown.X - place.X, shown.Y - place.Y, shown.Width, shown.Height));
        Cv2.Max(to, from, to);
    }

    [Theory]
    [InlineData(3440, 1369)]
    [InlineData(2560, 1440)]
    [InlineData(1920, 1009)]
    [InlineData(1366, 768)]
    public void FindsBothKindsOfNotes(int width, int height)
    {
        var layout = new ReelLayout(width, height);
        var region = PinionsAriaReelDetector.NoteRegion(layout);
        double scale = layout.ReelHeight / 1369;
        foreach (string name in new[] { "note-142", "note-159" })
        {
            using var note = Load(name);
            using var window = new Mat(height, width, MatType.CV_8UC3, new Scalar(48, 40, 38));
            using var area = new Mat(window, region);
            Assert.Empty(PinionsAriaReelDetector.FindNotes(area, layout.ReelHeight));
            double x = width * .55, y = PinionsAriaReelDetector.RailY(layout) - .3 * layout.ReelHeight;
            DrawNote(window, note, x, y, scale);
            var found = Assert.Single(PinionsAriaReelDetector.FindNotes(area, layout.ReelHeight));
            Assert.InRange(region.X + found.X + found.Width / 2.0, x - 12 * scale, x + 12 * scale);
            Assert.InRange(region.Y + found.Y + found.Height / 2.0, y - 6 * scale - 1, y + 6 * scale + 1);
        }
    }

    [Fact]
    public void OnlyAFallingNoteMarksTheRail()
    {
        const double rail = 1166, height = 1369;
        var notes = new AriaNotes();
        // Scenery in the color of a note stands still, and something moving sideways is no note either.
        Assert.False(notes.Observe(0, [(1500, 600, 100), (2000, 500, 100)], rail, height));
        Assert.False(notes.Observe(80, [(1500, 600, 100), (2100, 600, 100)], rail, height));
        Assert.Null(notes.Mark(80));
        // 116 px in 80 ms: it lands 324 ms later.
        Assert.True(notes.Observe(160, [(1500, 600, 100), (2102, 716, 100)], rail, height));
        Assert.InRange(notes.LandsMs, 440, 500);
        Assert.Equal((2052, 2152), notes.Mark(300));
        Assert.True(notes.Falling(500));
        Assert.False(notes.Observe(300, [(1500, 600, 100)], rail, height));
        Assert.Null(notes.Mark(notes.LandsMs + 200));
        // Sightings too far apart do not belong together.
        Assert.False(notes.Observe(2000, [(1700, 400, 100)], rail, height));
        Assert.False(notes.Observe(2500, [(1700, 900, 100)], rail, height));
    }
}

public partial class FishingEngineReplayTests
{
    // Closed loop like the Halibut test: the engine's own presses move the drawn bar, with the speed measured on
    // the recording. A note lands every 1.8 s. The third and sixth are out of reach, and shrink the bar.
    [Theory]
    [InlineData(3440, 1369)] [InlineData(1920, 1080)]
    public async Task PinionsAriaNotesLandInTheBarWhileTheFishStaysInIt(int windowWidth, int windowHeight)
    {
        const int end = 17000, axis = 153;
        const double railLeft = 58, railRight = 1443, pull = 2600, fall = 2900, fallMs = 1100;
        double[] offsets = [-210, 200, 560, -190, 180, -520, 170, -120];
        var layout = new ReelLayout(windowWidth, windowHeight);
        double scale = windowWidth / 3440.0, railY = PinionsAriaReelDetector.RailY(layout);
        // Reel positions are pixels of the recorded crop.
        double FishAt(double ms) => 752 + 130 * Math.Sin(ms / 1500) + 30 * Math.Sin(ms / 420);
        double LandsAt(int n) => 2000 + n * 1800;
        double NoteX(int n) => FishAt(LandsAt(n)) + offsets[n];

        using var band = PinionsAriaTests.Load("frame_00000105");
        using var note = PinionsAriaTests.Load("note-142");
        using var stem = new Mat(band, new Rect(744, 95, 17, 115)).Clone();
        // Plain rail over the recorded bar.
        using (var plain = new Mat(band, new Rect(978, 0, 448, 245)).Clone())
        using (var over = new Mat(band, new Rect(530, 0, 448, 245))) plain.CopyTo(over);

        var clock = new Clock { CaptureMs = 20 };
        var input = new Input(clock);
        var edges = new List<(long At, bool Held)> { (0, false) };
        input.AfterDown = (_, _) => edges.Add((clock.Timestamp, true));
        input.AfterUp = () => edges.Add((clock.Timestamp, false));
        long start = -1, simulated = 0;
        double bar = 752, velocity = 0, width = 428;
        int fishOutside = 0, landed = 0;
        var log = new List<string>();
        var missed = new List<int>();
        FishingEngine? running = null;

        void Advance()
        {
            while (start >= 0 && simulated < clock.Timestamp - start)
            {
                simulated++;
                bool held = edges.LastOrDefault(e => e.At <= start + simulated - 60).Held;
                velocity += (held ? pull : -fall) / 1000;
                bar += velocity / 1000;
                double lo = railLeft + width / 2, hi = railRight - width / 2;
                if (bar < lo) { bar = lo; velocity = Math.Max(0, velocity); }
                if (bar > hi) { bar = hi; velocity = Math.Min(0, velocity); }
                if (Math.Abs(bar - FishAt(simulated)) > width / 2) fishOutside++;
                for (int n = 0; n < offsets.Length; n++)
                    if ((int)LandsAt(n) == simulated)
                    {
                        landed++;
                        log.Add($"{n}: bar {bar - width / 2:0}..{bar + width / 2:0} fish {FishAt(simulated):0} note {NoteX(n):0}");
                        if (Math.Abs(bar - NoteX(n)) > width / 2) { missed.Add(n); width *= .85; }
                    }
            }
            if (simulated >= end) running?.Stop();
        }

        using var frames = new Frames(() =>
        {
            Advance();
            using var reel = band.Clone();
            int left = (int)Math.Round(bar - width / 2), fish = (int)Math.Round(FishAt(simulated));
            var body = new Rect(left, axis - 38, (int)width, 77);
            Cv2.Rectangle(reel, body, new Scalar(250, 185, 200), -1);
            Cv2.Rectangle(reel, body, new Scalar(255, 238, 225), 3);
            using (var at = new Mat(reel, new Rect(fish - 8, 95, stem.Width, stem.Height))) stem.CopyTo(at);
            Cv2.Rectangle(reel, new Rect(377, 254, (int)(105 + 550 * simulated / (double)end), 11), Scalar.All(255), -1);
            var full = WindowShapeTests.Frame(reel, windowWidth, windowHeight);
            // Frame repeats the crop's first row upwards, which would leave streaks of light above the reel.
            using (var above = full.RowRange(0, (int)(railY - 154 * scale) - 1)) above.SetTo(new Scalar(48, 40, 38));
            for (int n = 0; n < offsets.Length; n++)
                if (LandsAt(n) - simulated is >= 0 and < fallMs and var left2)
                    PinionsAriaTests.DrawNote(full, note, windowWidth / 2.0 + (NoteX(n) - 752) * scale, railY - left2 * 1.43 * scale, scale);
            return full;
        }, clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false, EnableHumanizedJitter = false }, frames, frames,
            clock: clock, desktop: new Desktop { ClientWidth = windowWidth, ClientHeight = windowHeight }, hardware: input);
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
        string result = $"{simulated} ms, fish outside {fishOutside} ms, left the reel {leftEarly}, missed {string.Join(",", missed)}; {string.Join(" | ", log)}";
        Assert.True(simulated >= end * .9 && landed == offsets.Length && leftEarly == 0, result);
        Assert.True(fishOutside == 0 && missed.All(n => n is 2 or 5), result);
    }
}
