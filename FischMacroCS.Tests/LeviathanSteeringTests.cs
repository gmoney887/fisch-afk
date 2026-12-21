using FischMacroCS.Core;
using OpenCvSharp;
using System.IO;

namespace FischMacroCS.Tests;

// Closed-loop steering replays. The fish marker follows the path recorded from a live reel
// (Garret's Skeletal Leviathan reels at 21:52 and 21:53 on 2026-12-20, where progress ran at
// -80%, and two ordinary volcano reels from earlier that night). The bar moves under simple
// hold/release physics measured from the same recordings, so the engine's own inputs decide
// where the bar goes. The picture is the recorded reel band, re-drawn with the bar and the
// marker where the simulation puts them.
public partial class FishingEngineReplayTests
{
    internal sealed record SteeringResult(double OutsidePercent, double OvershootPx, double MeanErrorPx, int Crossings);

    private const int BandX = 968, BandY = 1013, BarWidth = 278;
    private const int TrackLeft = 1025, TrackRight = 2415;

    internal static async Task<SteeringResult> SimulateRecordedReel(string trajectory, double pull = 1100, double fall = 1150,
        int latencyMs = 40, int captureMs = 20)
    {
        var path = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "leviathan", trajectory)).Skip(1)
            .Select(l => l.Split(',')).Select(p => (Ms: double.Parse(p[0]), X: double.Parse(p[1]))).ToArray();
        double FishAt(double ms)
        {
            if (ms <= path[0].Ms) return path[0].X;
            for (int i = 1; i < path.Length; i++)
                if (ms <= path[i].Ms)
                    return path[i - 1].X + (path[i].X - path[i - 1].X) * (ms - path[i - 1].Ms) / Math.Max(1, path[i].Ms - path[i - 1].Ms);
            return path[^1].X;
        }

        using var band = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "leviathan", "reel-band.png"));
        // The recorded band has the bar at x 674..960 and the marker at 365..465. Cover both with
        // empty track and scene taken from further right, above the progress meter.
        var barRect = new Rect(674, 110, 286, 86);
        var markerRect = new Rect(365, 0, 100, 235);
        using var background = band.Clone();
        using (var from = new Mat(band, new Rect(1000, 0, 286, 235))) from.CopyTo(new Mat(background, new Rect(674, 0, 286, 235)));
        using (var from = new Mat(band, new Rect(1150, 0, 100, 235))) from.CopyTo(new Mat(background, markerRect));
        Mat SpriteMask(Rect r)
        {
            using var diff = new Mat();
            Cv2.Absdiff(new Mat(band, r), new Mat(background, r), diff);
            using var gray = new Mat();
            Cv2.CvtColor(diff, gray, ColorConversionCodes.BGR2GRAY);
            var mask = new Mat();
            Cv2.Threshold(gray, mask, 18, 255, ThresholdTypes.Binary);
            return mask;
        }
        using var barSprite = new Mat(band, barRect).Clone();
        using var barMask = SpriteMask(barRect);
        using var markerSprite = new Mat(band, markerRect).Clone();
        using var markerMask = SpriteMask(markerRect);
        // Where the detector put them on the recorded frame: bar centre 1794, marker 1374.
        // Calibrated so the detector reads the simulated positions back within a few pixels.
        const int barShift = 1794 - (BandX + 674 + 143) - 10, markerShift = 1374 - (BandX + 415) + 9;

        var clock = new Clock { CaptureMs = captureMs };
        var input = new Input(clock);
        var edges = new List<(long At, bool Held)> { (0, false) };
        input.AfterDown = (_, _) => edges.Add((clock.Timestamp, true));
        input.AfterUp = () => edges.Add((clock.Timestamp, false));

        long start = -1, simulated = 0;
        double bar = 1720, velocity = 0, fish = FishAt(0);
        double outsideMs = 0, errorSum = 0, overshoot = 0, peak = 0;
        int side = 0, crossings = 0;
        double endMs = path[^1].Ms;
        FishingEngine? engineRef = null;
        int looks = 0, seen = 0; double detectError = 0;

        void Advance()
        {
            if (start < 0) return;
            while (simulated < clock.Timestamp - start)
            {
                simulated++;
                long at = start + simulated - latencyMs;
                bool held = edges.LastOrDefault(e => e.At <= at).Held;
                velocity += (held ? pull : -fall) / 1000.0;
                bar += velocity / 1000.0;
                double lo = TrackLeft + BarWidth / 2.0, hi = TrackRight - BarWidth / 2.0;
                if (bar < lo) { bar = lo; velocity = Math.Max(0, velocity); }
                if (bar > hi) { bar = hi; velocity = Math.Min(0, velocity); }
                fish = FishAt(simulated);
                double error = bar - fish;
                errorSum += Math.Abs(error);
                if (Math.Abs(error) > BarWidth / 2.0) outsideMs++;
                int now = Math.Sign(error);
                if (now != 0 && now != side)
                {
                    if (side != 0) { overshoot += peak; crossings++; }
                    side = now; peak = 0;
                }
                peak = Math.Max(peak, Math.Abs(error));
            }
            if (simulated >= endMs) engineRef?.Stop();
        }

        using var frames = new Frames(() =>
        {
            Advance();
            var full = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(20));
            using var target = new Mat(full, new Rect(BandX, BandY, band.Width, band.Height));
            background.CopyTo(target);
            int bx = (int)Math.Round(bar - barShift - BandX - 143);
            int mx = (int)Math.Round(fish - markerShift - BandX - 50);
            void Draw(Mat sprite, Mat mask, int x, int y)
            {
                var place = new Rect(x, y, sprite.Width, sprite.Height) & new Rect(0, 0, band.Width, band.Height);
                if (place.Width <= 0) return;
                var source = new Rect(place.X - x, place.Y - y, place.Width, place.Height);
                using var dst = new Mat(target, place);
                new Mat(sprite, source).CopyTo(dst, new Mat(mask, source));
            }
            Draw(barSprite, barMask, bx, barRect.Y);
            Draw(markerSprite, markerMask, mx, markerRect.Y);
            return full;
        }, clock);
        var desktop = new Desktop { ClientWidth = 3440, ClientHeight = 1369 };
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false, EnableHumanizedJitter = false }, frames, frames,
            clock: clock, desktop: desktop, hardware: input);
        engineRef = engine;
        engine.OnTelemetry += t =>
        {
            if (start < 0 && t.State == MacroState.Reeling) start = clock.Timestamp;
            if (start >= 0) { looks++; if (t.BarWidth > 0 && t.BarCenter > 0) { seen++; detectError += Math.Abs(t.BarCenter - bar) ; } }

            t.Dispose();
        };
        clock.Tick = () => { Advance(); if (clock.Timestamp > 120000) engine.Stop(); };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(120)); }
        finally { engine.Stop(); }
        Assert.True(simulated > endMs * .9, $"The reel ended early, after {simulated} of {endMs} ms");
        var result = new SteeringResult(100.0 * outsideMs / simulated, overshoot, errorSum / simulated, crossings);
        File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "steering-results.txt"),
            $"{DateTime.Now:HH:mm:ss} {trajectory}: outside {result.OutsidePercent:0.0}%, overshoot {result.OvershootPx:0} px over {result.Crossings} crossings, mean |error| {result.MeanErrorPx:0} px; bar seen {seen}/{looks}, mean bar read error {detectError / Math.Max(1, seen):0} px{Environment.NewLine}");
        return result;
    }

    // Limits sit just above the steering with ReelOverridePolicy (21:52 28.8%, 3608 px, 119 px;
    // 21:53 38.2%, 1465 px, 130 px), so a change that brings back the overshoot fails here. Before: 21:52 47% outside, 5169 px overshoot,
    // 169 px mean error; 21:53 46%, 1856 px, 196 px; normal-a 13.6%, 83 px; normal-b 0%, 43 px.
    [Theory]
    [InlineData("fish-2152.csv", 33.0, 4100.0, 135.0)]
    [InlineData("fish-2153.csv", 43.0, 1700.0, 150.0)]
    [InlineData("fish-normal-a.csv", 15.0, 3500.0, 90.0)]
    [InlineData("fish-normal-b.csv", 1.0, 50.0, 50.0)]
    public async Task SteersRecordedReelPaths(string trajectory, double maxOutside, double maxOvershoot, double maxError)
    {
        var result = await SimulateRecordedReel(trajectory);
        Assert.True(result.OutsidePercent <= maxOutside, $"{trajectory}: fish outside the bar {result.OutsidePercent:0.0}% of the time");
        Assert.True(result.OvershootPx <= maxOvershoot, $"{trajectory}: {result.OvershootPx:0} px of overshoot");
        Assert.True(result.MeanErrorPx <= maxError, $"{trajectory}: mean error {result.MeanErrorPx:0} px");
    }
}
