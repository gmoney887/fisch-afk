using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>
/// The Oppressor reel lost on 2026-12-27 (session_20261228_022951_561): a landing
/// spot over a white background, a red "!" warning, then a short bar in chains.
/// chain_* are crops at (968,1027) from 3440x1369.
/// </summary>
public class OppressorChainTests
{
    internal static Mat Load(string name) => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "oppressor", name + ".png"));

    private static DetectionResult Read(VisionProcessor vision, string name, double scale)
    {
        using var source = Load(name); using var crop = new Mat();
        Cv2.Resize(source, crop, new Size(), scale, scale, InterpolationFlags.Area);
        return vision.ProcessTrack(crop, (int)Math.Round(968 * scale), (int)Math.Round(1027 * scale), 1369 * scale / 1080, MinigameTheme.AutoCalibrate, false);
    }

    [Theory]
    [InlineData(1369)] [InlineData(1080)] [InlineData(720)]
    public void FindsTheLandingSpotOverWhiteScenery(int height)
    {
        double scale = height / 1369.0;
        foreach (var (id, center, glowing) in new[] { (2014, 1825.5, false), (2020, 1825.5, false), (2023, 1825.5, true), (2079, 1518.0, false), (2085, 1518.5, true) })
        {
            using var source = Load($"chain_{id:D8}"); using var crop = new Mat();
            Cv2.Resize(source, crop, new Size(), scale, scale, InterpolationFlags.Area);
            var mark = OppressorParryDetector.Find(crop, 0, (int)Math.Round(1027 * scale), height);
            Assert.True(mark is { } m && m.Glowing == glowing && Math.Abs(m.Center / scale + 968 - center) <= 5, $"{id} at {height}: {mark}");
        }
    }

    [Theory]
    [InlineData(1369)] [InlineData(1080)] [InlineData(720)]
    public void FollowsTheBarUnderTheWarningAndInChains(int height)
    {
        double scale = height / 1369.0;
        var vision = new VisionProcessor();
        // 2060 and 2061: the red warning lies over the bar and the blade. 2065, 2070,
        // 2079 and 2085: the blade is outside the bar, which is drawn dark.
        foreach (var (id, left, right, fish) in new[] { (2058, 1082, 1548, 1331), (2060, 1088, 1554, 0), (2061, 1061, 1527, 0),
                     (2064, 1125, 1324, 1328), (2065, 1041, 1231, 1328), (2068, 1169, 1359, 1296), (2070, 1415, 1607, 1237),
                     (2079, 1044, 1232, 1353), (2085, 1023, 1215, 1354) })
        {
            using var result = Read(vision, $"chain_{id:D8}", scale);
            Assert.True(result.ResolvedTheme == MinigameTheme.Oppressor && result.BarFound && result.ReelStillUp &&
                Math.Abs(result.BarLeft / scale - left) <= 9 && Math.Abs(result.BarRight / scale - right) <= 9 &&
                (fish == 0 || result.FishFound && Math.Abs(result.FishX / scale - fish) <= 5),
                $"Frame {id} at {height}: {result.DetectorPath}, bar {result.BarLeft / scale:0}..{result.BarRight / scale:0}, fish {result.FishX / scale:0}");
            Assert.Equal(id != 2058, result.BarAltered);
        }
    }

    [Fact]
    public void ReadsTheWholeBarWhenTheClosedSpotAndAFretHideBothEnds()
    {
        // session_20261228_022504_122, 3424x1353. The bar read 109 px short, so the
        // spot seemed uncovered and the press came one frame too late.
        var vision = new VisionProcessor(); var window = new Size(3424, 1353);
        using var before = Load("covered_00001009"); using var glowing = Load("covered_00001011");
        using (vision.ProcessReel(before, 968, 1001, window, MinigameTheme.AutoCalibrate, false, true)) { }
        using var result = vision.ProcessReel(glowing, 968, 1001, window, MinigameTheme.AutoCalibrate, false);
        Assert.True(result.Parry is { Glowing: true });
        Assert.InRange(result.BarLeft, 1410, 1426);
        Assert.InRange(result.BarRight, 1966, 1976);
        Assert.True(new OppressorParry().Observe(0, result.Parry, result.BarLeft, result.BarRight));
    }

    [Fact]
    public void ANewReelThatStartsWithADarkBarIsStillThisRod()
    {
        using (var fresh = Read(new VisionProcessor(), "chain_00002070", 1)) Assert.NotEqual(MinigameTheme.Oppressor, fresh.ResolvedTheme);
        var vision = new VisionProcessor();
        using (Read(vision, "chain_00002058", 1)) { }
        vision.ResetReelTheme();
        foreach (string name in new[] { "chain_00002070", "frame_00000396" })
        {
            using var next = Read(vision, name, 1);
            Assert.True(next.ResolvedTheme == MinigameTheme.Oppressor && next.HasLiveReel, $"{name}: {next.DetectorPath}");
            vision.ResetReelTheme();
        }
        // Without the neck there is nothing to resume.
        using var caught = Read(vision, "frame_00000350", 1);
        Assert.False(caught.HasLiveReel || caught.ReelStillUp);
    }

    // Snow blends into the blade's colour range. The fish then went unread for about a
    // second as the landing spot appeared, and such a reel could not be taken over.
    [Theory]
    [InlineData(1369)] [InlineData(1080)] [InlineData(720)]
    public void FindsTheFishOverSnowFromAColdStart(int height)
    {
        double scale = height / 1369.0;
        foreach (var (name, fish) in new[] { ("snow2_00000035", 1719), ("snow2_00000040", 1595), ("snow2_00000042", 1550), ("snow1_00000045", 1720) })
        {
            using var source = Load(name); using var crop = new Mat();
            Cv2.Resize(source, crop, new Size(), scale, scale, InterpolationFlags.Area);
            using var result = new VisionProcessor().ProcessTrack(crop, (int)Math.Round(968 * scale), (int)Math.Round(1013 * scale), 1369 * scale / 1080, MinigameTheme.AutoCalibrate, false);
            Assert.True(result.ResolvedTheme == MinigameTheme.Oppressor && result.HasLiveReel && Math.Abs(result.FishX / scale - fish) <= 5,
                $"{name} at {height}: {result.DetectorPath}, fish {result.FishX / scale:0}");
        }
    }

    [Fact]
    public void OnlyTheOppressorsNeckCanStandInForAnUnreadFish()
    {
        using var other = new DetectionResult { BarFound = true };
        using var neck = new DetectionResult { BarFound = true, ReelStillUp = true };
        using var noBar = new DetectionResult { ReelStillUp = true };
        Assert.False(other.CanResumeReel || noBar.CanResumeReel);
        Assert.True(neck.CanResumeReel && !neck.HasLiveReel);
    }
}

public partial class FishingEngineReplayTests
{
    // session_20261228_051203_270: the next fish hooked itself a second after a catch.
    // Its reel hid the hotbar, the app waited for the hotbar, and the parry was lost.
    [Fact]
    public async Task OppressorTakesOverTheNextReelWhileItHidesTheHotbar()
    {
        var clock = new Clock { CaptureMs = 35 }; var input = new Input(clock);
        var desktop = new Desktop { ClientWidth = 3440, ClientHeight = 1369 };
        using var first = OppressorChainTests.Load("snow2_00000035"); using var caught = OppressorChainTests.Load("snow1_00000065");
        using var second = OppressorChainTests.Load("snow2_00000042");
        long? started = null, resumed = null; int catchesAtResume = -1; const int Reel = 1200, Gap = 1000;
        double Elapsed() => clock.Timestamp - (started ?? clock.Timestamp);
        using var frames = new Frames(() =>
        {
            var image = Elapsed() < Reel ? first : Elapsed() < Reel + Gap ? caught : second;
            var full = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(120));
            using var roi = new Mat(full, new Rect(968, 1013, 1504, 273)); image.CopyTo(roi); return full;
        }, clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false }, frames, frames, clock: clock, desktop: desktop, hardware: input);
        engine.OnTelemetry += t =>
        {
            if (t.State == MacroState.Reeling)
            {
                started ??= clock.Timestamp;
                if (Elapsed() >= Reel + Gap && resumed is null) { resumed = clock.Timestamp; catchesAtResume = engine.TotalCatches; }
            }
            t.Dispose();
        };
        clock.Tick = () => { if (resumed is not null || clock.Timestamp > 20000) engine.Stop(); };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(30)); }
        finally { engine.Stop(); }
        Assert.True(resumed is not null, engine.PauseReason);
        Assert.Equal(1, catchesAtResume);
        // The landing spot closes about two seconds after it appears.
        Assert.InRange(resumed!.Value - started!.Value - Reel - Gap, 0, 450);
    }
    // The recorded frames of the lost reel, held for about as long as they lasted.
    // The app used to give up 0.4 s into the warning with the reel four fifths done.
    [Theory]
    [InlineData(35)] [InlineData(70)]
    public async Task OppressorStaysInTheReelThroughTheWarningAndTheChains(int cadence)
    {
        var clock = new Clock { CaptureMs = cadence }; var input = new Input(clock);
        var desktop = new Desktop { ClientWidth = 3440, ClientHeight = 1369 };
        (string Name, int Ms)[] script = [("frame_00000264", 900), ("chain_00002014", 700), ("chain_00002058", 700), ("chain_00002060", 250),
            ("chain_00002061", 250), ("chain_00002064", 250), ("chain_00002065", 600), ("chain_00002068", 300), ("chain_00002070", 900)];
        var images = script.ToDictionary(s => s.Name, s => OppressorChainTests.Load(s.Name));
        long? started = null; string phase = "";
        using var frames = new Frames(() =>
        {
            double elapsed = clock.Timestamp - (started ?? clock.Timestamp), end = 0; phase = script[^1].Name;
            foreach (var (name, ms) in script) { end += ms; if (elapsed < end) { phase = name; break; } }
            var full = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(120));
            using var roi = new Mat(full, new Rect(968, 1027, 1504, 259)); images[phase].CopyTo(roi); return full;
        }, clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false }, frames, frames, clock: clock, desktop: desktop, hardware: input);
        string? left = null; bool covered = false; int chained = 0, steered = 0;
        engine.OnTelemetry += t =>
        {
            if (t.State == MacroState.Reeling)
            {
                started ??= clock.Timestamp;
                covered |= phase == "chain_00002014" && t.Action == "Covering parry spot";
                if (phase is "chain_00002065" or "chain_00002070") { chained++; if (t.ObservedBarCenter is double && t.ObservedFishX is not null) steered++; }
            }
            else if (started is long begun && t.State != MacroState.Stopped) left ??= $"{t.State} during {phase} after {clock.Timestamp - begun} ms: {t.Action}";
            t.Dispose();
        };
        clock.Tick = () => { if (started is long s && clock.Timestamp - s > script.Sum(x => x.Ms) - 150 || clock.Timestamp > 20000) engine.Stop(); };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(30)); }
        finally { engine.Stop(); foreach (var image in images.Values) image.Dispose(); }
        Assert.True(started.HasValue, engine.PauseReason);
        Assert.True(left is null, left);
        Assert.True(covered, "The spot over white scenery was not covered");
        Assert.True(chained > 0 && steered >= chained * .8, $"steered {steered} of {chained} chained frames");
        Assert.False(input.Held);
    }
}
