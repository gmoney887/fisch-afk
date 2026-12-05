using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;
using System.IO;

namespace FischMacroCS.Tests;

public class CatchFailureTests
{
    [Theory]
    [InlineData("reel_losing_control.png")]
    [InlineData("reel_losing_control_dim.png")]
    public void RedEffectDoesNotMakeAnActiveReelDisappear(string name)
    {
        using var image = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
        using var detected = new VisionProcessor().ProcessTrack(image, 968, 1013, 1369 / 1080.0, MinigameTheme.AutoCalibrate, false);
        Assert.True(detected.FishFound);
        Assert.True(detected.ReelProgressFound);
        Assert.True(detected.BarFound);
        Assert.True(detected.HasLiveReel);
        Assert.InRange(detected.BarWidth, 760, 825);
    }
    [Theory]
    [InlineData(720)] [InlineData(1080)] [InlineData(1369)] [InlineData(2160)]
    public void StreakEndedIsFailureEvidenceAtDifferentScales(int height)
    {
        using var source = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reel_streak_ended.png"));
        using var image = new Mat();
        Cv2.Resize(source, image, new Size((int)Math.Round(source.Width * height / 1369.0), (int)Math.Round(source.Height * height / 1369.0)));
        Assert.True(CatchFailureDetector.Detect(image, height));
        Assert.False(new VisionProcessor().DetectCatchNotification(image, height));
        var tracker = new CatchOutcomeTracker();
        tracker.Observe(false, CatchFailureDetector.Detect(image, height));
        Assert.Equal(ActionOutcome.ConfirmedFailure, tracker.FinalizeOnce(true));
        Assert.Null(tracker.FinalizeOnce(true));
    }
    [Theory]
    [InlineData("reel_losing_control.png")]
    [InlineData("reel_losing_control_dim.png")]
    [InlineData("reel_catch_banner.png")]
    [InlineData("reel_catch_live.png")]
    public void ActiveOrSuccessfulReelIsNotALoss(string name)
    {
        using var image = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
        Assert.False(CatchFailureDetector.Detect(image, 1369));
    }
    [Theory]
    [InlineData(4, 1, 0, 80)]
    [InlineData(53, 1, 0, 98.148148)]
    [InlineData(53, 0, 1, 98.148148)]
    [InlineData(0, 0, 0, 0)]
    public void SuccessRateIncludesUnconfirmedAttempts(int caught, int lost, int unknown, double expected) =>
        Assert.Equal(expected, CatchStatistics.SuccessRate(caught, lost, unknown), 5);
    [Fact]
    public void LingeringFailureCannotBeCountedAgainOnTheNextReel()
    {
        var clock = new Clock();
        var evidence = new FreshFailureEvidence(clock);
        Assert.False(evidence.Observe(true)); Assert.True(evidence.Observe(true));
        for (int i = 0; i < 20; i++) Assert.False(evidence.Observe(true));
        Assert.False(evidence.Observe(false)); Assert.False(evidence.Observe(true));
        Assert.False(evidence.Observe(false)); clock.Timestamp+=500; Assert.False(evidence.Observe(false));
        Assert.False(evidence.Observe(true)); Assert.True(evidence.Observe(true));
    }
    [Fact]
    public void DisplayDoesNotInventAPerfectSession()
    {
        Assert.Equal("—", CatchStatistics.Display(0, 0, 0));
        Assert.DoesNotContain("100", CatchStatistics.Display(9999, 1, 0));
        Assert.DoesNotContain("100", CatchStatistics.Display(9999, 0, 1));
    }
    private sealed class Clock : IClock
    {
        public long Timestamp { get; set; }
        public double ElapsedMilliseconds(long start) => Timestamp - start;
        public void Delay(int ms, CancellationToken token) => Timestamp += ms;
    }

    [Theory]
    [InlineData(20)]
    [InlineData(100)]
    public void DroppedHoldRetriesWhileBarKeepsAcceleratingLeft(int cadence)
    {
        var clock = new Clock(); var guard = new ReelHoldRecovery(clock);
        var retries = new List<long>();
        double previous = 0;
        for (int ms = 0; ms <= 4000; ms += cadence)
        {
            clock.Timestamp = ms;
            double seconds = ms / 1000.0, velocity = -400 * seconds;
            if (guard.Observe(true, true, 5000 - 200 * seconds * seconds, 6000, 100, velocity, previous))
                retries.Add(ms);
            previous = velocity;
        }
        Assert.Equal(2, retries.Count);
        Assert.InRange(retries[0], 450, 800);
        Assert.True(retries[1] - retries[0] >= 1000);
    }
    [Fact]
    public void UnresponsiveHoldRecoveryIsBoundedAndNeedsVerifiedEvidence()
    {
        var clock = new Clock(); var guard = new ReelHoldRecovery(clock);
        Assert.False(guard.Observe(true, true, 100, 200, 80));
        clock.Timestamp = 449; Assert.False(guard.Observe(true, true, 90, 200, 80));
        clock.Timestamp = 450; Assert.True(guard.Observe(true, true, 90, 200, 80));
        clock.Timestamp = 1000; Assert.False(guard.Observe(true, true, 90, 200, 80));
        clock.Timestamp = 1450; Assert.False(guard.Observe(true, true, 90, 200, 80));
        clock.Timestamp = 1900; Assert.True(guard.Observe(true, true, 90, 200, 80));
        clock.Timestamp = 10000; Assert.False(guard.Observe(true, true, 90, 200, 80));
        guard.Reset(); Assert.False(guard.Observe(false, true, 90, 200, 80));
        clock.Timestamp += 500; Assert.False(guard.Observe(false, true, 90, 200, 80));
    }
    [Fact]
    public void RespondingHoldNeverTriggersRecovery()
    {
        var clock = new Clock(); var guard = new ReelHoldRecovery(clock);
        for (int i = 0; i < 30; i++)
        { clock.Timestamp += 100; Assert.False(guard.Observe(true, true, 100 + i * 4, 1000, 80)); }
    }

    [Fact]
    public void VelocityAwareHoldRecoverySuppressesDuringBrakingAndAcceleration()
    {
        var clock = new Clock(); var guard = new ReelHoldRecovery(clock);
        // Bar is swinging left under momentum (-800 px/s) while holding right: must NOT trigger recovery
        Assert.False(guard.Observe(true, true, 1800, 2040, 200, barVelocity: -800, prevBarVelocity: -1200));
        clock.Timestamp = 500;
        Assert.False(guard.Observe(true, true, 1400, 2040, 200, barVelocity: -200, prevBarVelocity: -500));
        clock.Timestamp = 1000;
        // Bar reverses and accelerates right (+150 px/s): must NOT trigger recovery
        Assert.False(guard.Observe(true, true, 1450, 2040, 200, barVelocity: 150, prevBarVelocity: -50));
        clock.Timestamp = 1500;
        Assert.False(guard.Observe(true, true, 1600, 2040, 200, barVelocity: 300, prevBarVelocity: 150));
    }

    [Fact]
    public void UnresponsiveReleaseRecoveryIsBoundedAndRequiresVerifiedEvidence()
    {
        var clock = new Clock(); var guard = new ReelHoldRecovery(clock);
        // Stuck right wall while holdingRight == false and fish is to the left (width=221)
        Assert.False(guard.ObserveRelease(true, false, 2169, 1988, 221));
        clock.Timestamp = 449; Assert.False(guard.ObserveRelease(true, false, 2169, 1988, 221));
        clock.Timestamp = 450; Assert.True(guard.ObserveRelease(true, false, 2169, 1988, 221));
        clock.Timestamp = 1000; Assert.False(guard.ObserveRelease(true, false, 2169, 1988, 221));
        clock.Timestamp = 1450; Assert.False(guard.ObserveRelease(true, false, 2169, 1988, 221));
        clock.Timestamp = 1900; Assert.True(guard.ObserveRelease(true, false, 2169, 1988, 221));
        clock.Timestamp = 10000; Assert.False(guard.ObserveRelease(true, false, 2169, 1988, 221));

        guard.Reset();
        // After Reset(), requires verified evidence and ignores holdingRight == true
        Assert.False(guard.ObserveRelease(false, false, 2169, 1988, 221));
        clock.Timestamp += 500; Assert.False(guard.ObserveRelease(false, false, 2169, 1988, 221));
        Assert.False(guard.ObserveRelease(true, true, 2169, 1988, 221));
        clock.Timestamp += 500; Assert.False(guard.ObserveRelease(true, true, 2169, 1988, 221));
        // Verified stuck release triggers once Reset cleared prior retry budget
        Assert.False(guard.ObserveRelease(true, false, 2169, 1988, 221));
        clock.Timestamp += 450; Assert.True(guard.ObserveRelease(true, false, 2169, 1988, 221));
    }

    [Fact]
    public void RespondingReleaseAndRightwardCoastRespectGraceWindow()
    {
        var clock = new Clock(); var guard = new ReelHoldRecovery(clock);
        // Active leftward motion/acceleration never triggers release recovery
        for (int i = 0; i < 20; i++)
        {
            clock.Timestamp += 100;
            Assert.False(guard.ObserveRelease(true, false, 2100 - i * 15, 1700, 221, barVelocity: -150, prevBarVelocity: -120));
        }

        // Rightward coasting/accelerating receives 750ms grace, then triggers if it keeps accelerating or stays pinned right
        guard = new ReelHoldRecovery(clock);
        long t0 = clock.Timestamp;
        Assert.False(guard.ObserveRelease(true, false, 1900, 1700, 221, barVelocity: 500, prevBarVelocity: 400));
        clock.Timestamp = t0 + 700;
        Assert.False(guard.ObserveRelease(true, false, 2169, 1700, 221, barVelocity: 80, prevBarVelocity: 80));
        clock.Timestamp = t0 + 750;
        Assert.True(guard.ObserveRelease(true, false, 2169, 1700, 221, barVelocity: 80, prevBarVelocity: 80));
    }
}
