using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;
using System.IO;

namespace FischMacroCS.Tests;

/// <summary>Draws the cast meter the way recorded ones look: black one-pixel borders and a fading green top.</summary>
internal static class DrawnCastMeter
{
    public static void Draw(Mat frame, Rect bounds, double fillPercent)
    {
        int body = bounds.Height - 1, fill = (int)Math.Round(body * Math.Clamp(fillPercent, 0, 100) / 100);
        using (var inside = new Mat(frame, bounds)) Cv2.ConvertScaleAbs(inside, inside, 0.5);
        Cv2.Rectangle(frame, new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height), Scalar.Black, 1);
        if (fill > 0) Cv2.Rectangle(frame, new Rect(bounds.X + 1, bounds.Y + body - fill, bounds.Width - 2, fill), new Scalar(225, 235, 236), -1);
        int zone = Math.Max(1, (int)Math.Round(body * 0.065));
        for (int row = 0; row < zone; row++)
        {
            double strength = 1 - row / (double)zone;
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                double cover = x == bounds.X || x == bounds.Right - 1 ? strength : Math.Clamp((strength - 0.63) / 0.36, 0, 1);
                Vec3b p = frame.At<Vec3b>(bounds.Y + row, x);
                frame.Set(bounds.Y + row, x, new Vec3b((byte)(p.Item0 * (1 - cover) + 76 * cover),
                    (byte)(p.Item1 * (1 - cover) + 175 * cover), (byte)(p.Item2 * (1 - cover) + 99 * cover)));
            }
        }
    }
}

public class CastMeterTests
{
    // The number in each name is the power measured by hand from the pixels of the recorded meter.
    [Theory]
    [InlineData("water-46", 46.6, 2)]
    [InlineData("water-86", 85.6, 2)]
    [InlineData("dusk-87", 87.5, 2)]
    [InlineData("dusk-stopped-97", 96.6, 2)]
    [InlineData("sand-79", 79.0, 2)]
    [InlineData("sand-99", 99.0, 2)]
    [InlineData("zoomed-out-44", 43.5, 5)]
    [InlineData("zoomed-out-83", 83.3, 5)]
    public void RecordedMetersReadTheirTruePower(string name, double power, double tolerance)
    {
        using var crop = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "cast-meter", name + ".png"));
        Assert.False(crop.Empty());
        var reading = new CastMeterReader().Read(crop);
        Assert.NotNull(reading);
        Assert.InRange(reading.Value.FillPercent, power - tolerance, power + tolerance);
    }

    [Theory]
    [InlineData(0.125)]
    [InlineData(0.16)]
    [InlineData(0.19)]
    public void PredictorFindsTheTopAtEveryRecordedSpeedDespiteBadReadings(double rate)
    {
        var predictor = new CastReleasePredictor();
        for (int i = 0; 100 + i * 17 < 100 + 80 / rate; i++)
            predictor.Observe(100 + i * 17, i % 7 == 3 ? 15 + i * 17 * rate : i * 17 * rate);
        Assert.NotNull(predictor.AimAt);
        Assert.InRange(predictor.AimAt.Value, 100 + 99 / rate - 12, 100 + 99 / rate + 12);
    }

    [Fact]
    public void PredictorIgnoresAMeterThatStandsStillOrRunsDown()
    {
        var still = new CastReleasePredictor();
        var falling = new CastReleasePredictor();
        for (int at = 0; at < 400; at += 16) { still.Observe(at, 60); falling.Observe(at, 95 - at * 0.17); }
        Assert.Null(still.AimAt);
        Assert.Null(falling.AimAt);
    }

    [Theory]
    [InlineData(94, false, -1)]
    [InlineData(94, true, 1)]
    [InlineData(98.5, false, 0)]
    public void LeadIsCorrectedTowardTheTop(double stoppedAt, bool pastTop, int direction)
    {
        double lead = CastReleasePredictor.LearnLead(45, 0, 0.16, stoppedAt, pastTop);
        Assert.Equal(direction, Math.Sign(lead - 45));
    }

    [Fact]
    public void TimerNoticeNeedsThreeMissesInARowAndAppearsOnce()
    {
        var notice = new CastTimerNotice();
        bool[] usedTimer = [true, true, false, true, true, true, true, false, true, true, true];
        Assert.Equal([5], usedTimer.Select((used, i) => (Shown: notice.Observe(used), i)).Where(r => r.Shown).Select(r => r.i));
    }

    [Fact]
    public void PlayerTrimIsNotLearnedAway() =>
        Assert.Equal(45, CastReleasePredictor.LearnLead(45, 20, 0.16, CastReleasePredictor.AimPercent - 20 * 0.16, false));
}

public partial class FishingEngineReplayTests
{
    [Theory]
    [InlineData(0.125, 33)]
    [InlineData(0.16, 45)]
    [InlineData(0.19, 60)]
    [InlineData(0.17, 80)]
    [InlineData(0.17, 10)]
    public void CastsStopAtTheTopWhateverTheSpeedAndDelay(double rate, int stopDelay)
    {
        var clock = new Clock { CaptureMs = 14 };
        var input = new Input(clock);
        using var scene = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "idle_stats_18.png"));
        long down = 0, up = 0;
        input.AfterDown = (_, _) => { down = clock.Timestamp; up = 0; };
        input.AfterUp = () => up = clock.Timestamp;
        double Power(long at)
        {
            double travelled = Math.Max(0, at - down - 90) * rate % 200;
            return travelled <= 100 ? travelled : 200 - travelled;
        }
        Mat Render()
        {
            var full = scene.Clone();
            long shown = up > 0 ? Math.Min(clock.Timestamp, up + stopDelay) : clock.Timestamp;
            if (down > 0 && shown - down > 90 && (up == 0 || clock.Timestamp - up < 95))
                DrawnCastMeter.Draw(full, new Rect(1748, 633, 6, 119), Power(shown));
            return full;
        }
        using var frames = new Frames(Render, clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableHumanizedJitter = false }, frames, frames,
            clock: clock, desktop: new Desktop { ClientWidth = 3440, ClientHeight = 1369 }, hardware: input);
        var landed = new List<double>();
        for (int cast = 0; cast < 10; cast++)
        {
            Assert.True(engine.ExecuteAutoTuneCast(recordReplication: false) > 0);
            landed.Add(Power(up + stopDelay));
            Assert.False(input.Held);
        }
        string all = string.Join(" ", landed.Select(p => p.ToString("F1")));
        // Delays seen in recordings are close enough for the first cast; unusual ones settle within a few.
        Assert.True(landed.Skip(stopDelay is >= 33 and <= 60 ? 0 : 5).All(p => p >= 95), all);
    }

    [Fact]
    public async Task HiddenMeterRaisesTheTimerNoticeOnceWhileFishing()
    {
        var clock = new Clock();
        var input = new Input(clock);
        using var scene = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "idle_stats_18.png"));
        using var frames = new Frames(scene.Clone, clock);
        using var engine = new FishingEngine(new Settings
        {
            EnableRecording = false, EnableAutoClaimAquarium = false, EnableAntiAfk = false, EnableWatchdogRecovery = false,
            EnableHumanizedJitter = false, LureTimeoutMs = 1500, ShakeMode = "Disabled"
        }, frames, frames, clock: clock, desktop: new Desktop { ClientWidth = 3440, ClientHeight = 1369 }, hardware: input);
        int casts = 0, notices = 0, castsAtNotice = 0;
        input.AfterUp = () => { if (engine.CurrentState == MacroState.Casting && ++casts == 6) engine.Stop(); };
        engine.OnCastTimerFallback += () => { notices++; castsAtNotice = casts; };
        engine.OnTelemetry += t => t.Dispose();
        clock.Tick = () => { if (clock.Timestamp > 300000) engine.Stop(); };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(30)); }
        finally { engine.Stop(); }
        Assert.Equal(1, notices);
        Assert.Equal(CastTimerNotice.CastsBeforeNotice, castsAtNotice);
    }
}
