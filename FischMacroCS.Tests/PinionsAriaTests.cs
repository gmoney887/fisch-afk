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

    [Theory]
    [InlineData(3440, 1369)]
    [InlineData(1920, 1080)]
    public void TheNameOfTheCaughtFishIsNotTheBar(int width, int height)
    {
        // Its violet letters stand where the bar was a moment before.
        var vision = new VisionProcessor();
        using (var seen = Window(105, width, height))
            for (int i = 0; i < 2; i++) using (Read(vision, seen, MinigameTheme.AutoCalibrate, out _)) { }
        using var band = Load("caught-550");
        using var caught = WindowShapeTests.Frame(band, width, height);
        for (int i = 0; i < 40; i++)
        {
            using var next = Read(vision, caught, MinigameTheme.AutoCalibrate, out _, acquiring: false);
            Assert.False(next.BarFound || next.HasLiveReel, $"{i}: bar {next.BarLeft}..{next.BarRight}, {next.DetectorPath}");
        }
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

    [Theory]
    [InlineData(3440, 1369)]
    [InlineData(1920, 1009)]
    [InlineData(1366, 768)]
    public void FindsNotesThatAreStillComingIntoView(int width, int height)
    {
        var layout = new ReelLayout(width, height);
        var region = PinionsAriaReelDetector.NoteRegion(layout);
        double scale = layout.ReelHeight / 1369;
        foreach (string name in new[] { "note-142", "note-159" })
            foreach (double y in new[] { 0.0, 20, 40 })
            {
                using var note = Load(name);
                using var window = new Mat(height, width, MatType.CV_8UC3, new Scalar(48, 40, 38));
                using var area = new Mat(window, region);
                double x = width * .55;
                DrawNote(window, note, x, y * scale, scale);
                var found = Assert.Single(PinionsAriaReelDetector.FindNotes(area, layout.ReelHeight));
                Assert.InRange(region.X + found.X + found.Width / 2.0, x - 20 * scale, x + 20 * scale);
                Assert.InRange(region.Y + found.Y + found.Height / 2.0, (y - 10) * scale - 1, (y + 10) * scale + 1);
            }
    }

    [Fact]
    public void KnowsWhenTheFishFollowsTheBar()
    {
        // Widths of the long reel of session 205410: seven notes in a row, then the bar shrinks evenly.
        var planner = new AriaPlanner();
        var noise = new Random(1);
        double t = 0;
        void Hold(double from, double to, double ms)
        {
            for (double end = t + ms, start = t; t < end; t += 24)
            {
                double width = from + (to - from) * (t - start) / ms + noise.Next(-5, 6);
                planner.Observe(t, 1000 - width / 2, 1000 + width / 2, 58, 1443);
            }
        }
        // Caught notes, a missed one and a stab of the fish.
        Hold(430, 430, 1500); Hold(430, 460, 150); Hold(460, 460, 1500); Hold(460, 390, 200); Hold(390, 390, 1200);
        Hold(390, 520, 300); Hold(520, 650, 200); Hold(650, 650, 600);
        Assert.False(planner.FishFollows);
        Hold(650, 550, 1330);
        Assert.True(planner.FishFollows);
        Hold(550, 235, 4200); Hold(235, 235, 1500);
        Assert.True(planner.FishFollows);
        Hold(235, 430, 200); Hold(430, 430, 300);
        Assert.False(planner.FishFollows);
        Hold(650, 500, 2000);
        planner.Reset();
        Assert.False(planner.FishFollows);
    }

    // How the notes of the live reels fall: height above the rail, in reel heights, some time before the landing.
    internal static double NoteHeight(double leftMs) => 1.126 * leftMs / 1000 - .475 * leftMs * leftMs / 2e6;

    [Fact]
    public void OnlyFallingNotesAreFollowedAndTheirLandingIsKnownEarly()
    {
        const double rail = 1166, height = 1369;
        var notes = new AriaNotes();
        (double X, double Y, double Width) Note(double x, double leftMs) => (x, rail - NoteHeight(leftMs) * height, 100);
        // Scenery in the color of a note stands still, and something moving sideways is no note either.
        Assert.Null(notes.Observe(0, [(1500, 600, 100), (2000, 200, 100)], rail, height));
        Assert.Null(notes.Observe(80, [(1500, 600, 100), (2100, 300, 100)], rail, height));
        Assert.Null(notes.Observe(160, [(1500, 600, 100), (2200, 400, 100)], rail, height));
        Assert.Empty(notes.Falling(400));
        Assert.Null(notes.Observe(240, [(1500, 600, 100)], rail, height));
        // A note counts from its first sight, and the next look confirms it.
        Assert.Null(notes.Observe(400, [(1500, 600, 100), Note(1300, 860)], rail, height));
        Assert.True(notes.Undecided && notes.ShouldLook(401));
        Assert.Equal(1300, Assert.Single(notes.Falling(400)).X);
        Assert.InRange(notes.Falling(400)[0].LandsMs, 1240, 1280);
        Assert.NotNull(notes.Observe(440, [(1500, 600, 100), Note(1300, 820)], rail, height));
        // A second one can appear while the first is still falling.
        Assert.Null(notes.Observe(1000, [(1500, 600, 100), Note(1300, 260), Note(2100, 850)], rail, height));
        Assert.NotNull(notes.Observe(1040, [(1500, 600, 100), Note(1300, 220), Note(2100, 810)], rail, height));
        var both = notes.Falling(1050);
        Assert.Equal([1300, 2100], both.Select(n => n.X));
        Assert.InRange(both[0].LandsMs, 1245, 1275);
        Assert.InRange(both[1].LandsMs, 1835, 1865);
        Assert.Equal(2100, Assert.Single(notes.Falling(1400)).X);
        Assert.Empty(notes.Falling(2000));
        // One that is not seen again was none.
        Assert.Null(notes.Observe(2960, [], rail, height));
        Assert.Null(notes.Observe(3000, [Note(1700, 860)], rail, height));
        Assert.Single(notes.Falling(3050));
        Assert.Null(notes.Observe(3060, [], rail, height));
        Assert.Empty(notes.Falling(3250));
        // The next reel starts from nothing.
        notes.Reset();
        Assert.Null(notes.Observe(4000, [Note(1700, 860)], rail, height));
        Assert.Empty(notes.Falling(4000));
    }

    [Theory]
    [InlineData(1386)] [InlineData(516)] // Rails of a 3440 and a 1280 px wide window.
    public void TheBarReachesNotesFarAwayAndComesBackToTheFish(int rail)
    {
        double left = 100, right = left + rail, unit = rail / 1386.0;
        foreach (bool mirrored in new[] { false, true })
        {
            double Side(double x) => mirrored ? left + right - x : x;
            var planner = new AriaPlanner();
            double fish = Side(left + 1000 * unit), bar = fish, velocity = 0, width = 430 * unit;
            var inputs = new List<(double At, bool Held)> { (-1000, false) };
            // Two notes at the far end and then near the other one, 900 ms apart.
            (double X, double LandsMs)[] notes = [(Side(left + 130 * unit), 3000), (Side(left + 1000 * unit), 3900)];
            for (int t = 0; t < 6000; t++)
            {
                bool held = inputs.Last(i => i.At <= t - 50).Held;
                velocity += (held ? 2200 : -2050) * unit / 1000;
                bar = Math.Clamp(bar + velocity / 1000, left + width / 2, right - width / 2);
                if (bar <= left + width / 2) velocity = Math.Max(0, velocity);
                if (bar >= right - width / 2) velocity = Math.Min(0, velocity);
                foreach (var note in notes)
                    if (t == note.LandsMs) Assert.True(Math.Abs(bar - note.X) <= width / 2, $"{rail} {mirrored} {t}: bar {bar:0}, note {note.X:0}");
                if (t is > 1000 and < 2100 or > 5000) Assert.True(Math.Abs(bar - fish) <= width / 2, $"{rail} {mirrored} {t}: bar {bar:0}, fish {fish:0}");
                if (t % 24 == 0) planner.Observe(t, bar - width / 2, bar + width / 2, left, right);
                if (t % 16 != 0) continue;
                bool press = planner.Decide(t, fish, 0, notes.Where(n => n.LandsMs - t is > -40 and < 820).ToArray(), t < 2180 ? 2180 : 9000);
                planner.Input(t, press);
                if (inputs[^1].Held != press) inputs.Add((t, press));
            }
        }
    }
}
public partial class FishingEngineReplayTests
{
    // Live reels of 2026-12-30, two of them lost: their fish, their notes, and the bar's measured speed. In the
    // simulation notes change the bar as they did there, and after seven in a row the fish follows the bar.
    [Theory]
    [InlineData("live-reel", 3440, 1369, false)] [InlineData("live-reel", 3440, 1369, true)]
    [InlineData("live-reel", 1920, 1080, false)] [InlineData("live-reel", 1366, 768, false)]
    [InlineData("live-reel-megalodon", 3440, 1369, false)] [InlineData("live-reel-megalodon", 1920, 1080, true)]
    [InlineData("live-reel-long", 3440, 1369, false)] [InlineData("live-reel-long", 1920, 1080, true)]
    [InlineData("live-reel-resonance", 3440, 1369, false)] [InlineData("live-reel-resonance", 1366, 768, true)]
    public async Task PinionsAriaCatchesTheNotesOfLiveReels(string reelName, int windowWidth, int windowHeight, bool mirrored)
    {
        const int axis = 153;
        const double railLeft = 58, railRight = 1443, pull = 2200, fall = 2050;
        var recorded = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "pinions-aria", reelName + ".txt"));
        double Side(double x) => mirrored ? 1504 - x : x;
        double[] path = recorded[0].Split(' ').Select(x => Side(double.Parse(x))).ToArray();
        (int At, double X)[] notes = recorded[1].Split(' ').Select(n => n.Split(':')).Select(n => (int.Parse(n[0]), Side(double.Parse(n[1])))).ToArray();
        int end = Math.Min(notes[^1].At + 100, path.Length * 50);
        notes = notes.Where(n => n.At < end).ToArray();
        var layout = new ReelLayout(windowWidth, windowHeight);
        double scale = windowWidth / 3440.0, railY = PinionsAriaReelDetector.RailY(layout);
        // Reel positions are pixels of the recorded crop.
        double FishAt(double ms) => path[Math.Min(path.Length - 1, (int)(ms / 50))] is var a && path[Math.Min(path.Length - 1, (int)(ms / 50) + 1)] is var b
            ? a + (b - a) * (ms % 50) / 50 : 0;

        // Notes that follow each other closely also fall faster.
        double Pace(int n) => n == 0 ? 1 : Math.Clamp(.75 + (notes[n].At - notes[n - 1].At - 950) / 3000.0, .75, 1);

        using var band = PinionsAriaTests.Load("frame_00000105");
        Mat[] shapes = [PinionsAriaTests.Load("note-142"), PinionsAriaTests.Load("note-159")];
        using var stem = new Mat(band, new Rect(744, 95, 17, 115)).Clone();
        // Plain rail over the recorded bar.
        using (var plain = new Mat(band, new Rect(978, 0, 448, 245)).Clone())
        using (var over = new Mat(band, new Rect(530, 0, 448, 245))) plain.CopyTo(over);

        var clock = new Clock { CaptureMs = 14 };
        var input = new Input(clock);
        var edges = new List<(long At, bool Held)> { (0, false) };
        input.AfterDown = (_, _) => edges.Add((clock.Timestamp, true));
        input.AfterUp = () => edges.Add((clock.Timestamp, false));
        long start = -1, simulated = 0;
        double bar = 752, velocity = 0, width = 430;
        int inside = 0, landed = 0, caught = 0, row = 0;
        double fish = path[0];
        var log = new List<string>();
        FishingEngine? running = null;

        void Advance()
        {
            while (start >= 0 && simulated < clock.Timestamp - start)
            {
                simulated++;
                bool held = edges.LastOrDefault(e => e.At <= start + simulated - 45).Held;
                velocity += (held ? pull : -fall) / 1000;
                bar += velocity / 1000;
                double lo = railLeft + width / 2, hi = railRight - width / 2;
                if (bar < lo) { bar = lo; velocity = Math.Max(0, velocity); }
                if (bar > hi) { bar = hi; velocity = Math.Min(0, velocity); }
                if (row >= 7) { fish += Math.Clamp(bar - fish, -.6, .6); width = Math.Max(160, width - .068); }
                else fish = FishAt(simulated);
                if (Math.Abs(bar - fish) <= width / 2) inside++;
                if (landed < notes.Length && notes[landed].At <= simulated)
                {
                    double x = notes[landed++].X;
                    // In the recordings notes up to 40 px beside the bar were still caught.
                    bool hit = Math.Abs(bar - x) <= width / 2 + 25;
                    log.Add($"{landed}: {(hit ? "caught" : $"missed by {Math.Abs(bar - x) - width / 2:0}")}, bar {width:0}");
                    if (hit) caught++;
                    if (row >= 7) width = hit ? width : 430;
                    else width = hit ? Math.Min(650, width * 1.05) : Math.Max(150, width * .86);
                    row = hit ? row + 1 : 0;
                }
            }
            if (simulated >= end) running?.Stop();
        }

        using var frames = new Frames(() =>
        {
            Advance();
            using var reel = band.Clone();
            var body = new Rect((int)Math.Round(bar - width / 2), axis - 38, (int)width, 77);
            Cv2.Rectangle(reel, body, new Scalar(250, 185, 200), -1);
            Cv2.Rectangle(reel, body, new Scalar(255, 238, 225), 3);
            using (var at = new Mat(reel, new Rect((int)Math.Round(fish) - 8, 95, stem.Width, stem.Height) & new Rect(0, 0, reel.Width, reel.Height)))
                stem.CopyTo(at);
            Cv2.Rectangle(reel, new Rect(377, 254, (int)(105 + 550 * simulated / (double)end), 11), Scalar.All(255), -1);
            var full = WindowShapeTests.Frame(reel, windowWidth, windowHeight);
            // Frame repeats the crop's first row upwards, which would leave streaks of light above the reel.
            using (var above = full.RowRange(0, (int)(railY - 154 * scale) - 1)) above.SetTo(new Scalar(48, 40, 38));
            for (int n = 0; n < notes.Length; n++)
                if ((notes[n].At - simulated) / Pace(n) is >= 0 and < 1000 and var left)
                    PinionsAriaTests.DrawNote(full, shapes[n % 2], windowWidth / 2.0 + (notes[n].X - 752) * scale,
                        railY - PinionsAriaTests.NoteHeight(left) * layout.ReelHeight, scale);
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
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(90)); }
        finally { engine.Stop(); foreach (var shape in shapes) shape.Dispose(); }
        string result = $"{simulated} ms, fish inside {inside * 100.0 / simulated:0}%, caught {caught} of {landed}, bar {width:0}, left the reel {leftEarly}; {string.Join(" | ", log)}";
        Assert.True(simulated >= end * .9 && landed == notes.Length && leftEarly == 0, result);
        // The longest one has 29 notes, up to 640 px and less than a second apart, with a bar of 160 px.
        Assert.True(caught >= landed - (reelName == "live-reel-resonance" ? 1 : 0) && inside >= simulated * (reelName == "live-reel" ? .75 : .55), result);
    }
}
