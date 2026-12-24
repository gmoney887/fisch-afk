using FischMacroCS.Core;

namespace FischMacroCS.Tests;

public class ReelActuationPlanTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DragonEdgeCommandSurvivesInterFramePulsesAndYieldsToFreshEvidence(bool right)
    {
        // Frame 587 of the Nov 16 dragon and its mirror. A centering pulse
        // briefly released the hold between two consecutive emergency decisions.
        double direction = right ? 1 : -1;
        var plan = new ReelActuationPlan();
        void Configure(double at) => plan.Configure(at, 0, direction * 463, direction * 143,
            direction * 284, 696, 519, right, barHalfWidth: 173);
        Configure(100);
        plan.KeepEdgeInput(right);
        foreach (int at in new[] { 116, 132 })
        {
            Assert.True(plan.TryDuty(at, out double duty));
            Assert.Equal(right ? 1d : 0d, duty);
            plan.Input(at, right);
        }
        Assert.True(plan.TryDuty(148, out double resumed));
        Assert.NotEqual(right ? 1d : 0d, resumed);

        Configure(150);
        plan.KeepEdgeInput(right);
        Configure(158);
        Assert.True(plan.TryDuty(158, out double fresh));
        Assert.NotEqual(right ? 1d : 0d, fresh);
    }

    [Theory]
    [InlineData(608, 608)] // Recorded reels: pull and fall about equal
    [InlineData(696, 519)] // Matches the profile exactly
    [InlineData(580, 650)] // Falls faster than it pulls
    public void LearnsTheBalanceThatCentersTheBar(double gamePull, double gameFall)
    {
        var plan = new ReelActuationPlan();
        double bar = 1720, velocity = 0, late = 0;
        for (int i = 0; i < 1000; i++)
        {
            double now = 100 + i * 20;
            plan.Configure(now, bar, velocity, 1720, 0, 696, 519, false, barHalfWidth: 208);
            Assert.True(plan.TryDuty(now, out double duty));
            double acceleration = duty * gamePull - (1 - duty) * gameFall;
            velocity += acceleration * .02; bar += velocity * .02;
            if (i >= 750) late = Math.Max(late, Math.Abs(bar - 1720));
        }
        Assert.InRange(late, 0, 2);
        plan.ResetHoverTrim();
        Assert.Equal(0, plan.HoverTrim);
    }

    [Fact]
    public void FastFishDoNotTeachTheBalance()
    {
        var plan = new ReelActuationPlan();
        for (int i = 0; i < 100; i++)
            plan.Configure(100 + i * 20, 1720, 0, 1760, 400, 696, 519, false, barHalfWidth: 208);
        Assert.Equal(0, plan.HoverTrim);
    }

    [Fact]
    public void ActuationCannotRenewItsOriginalEvidenceLease()
    {
        var plan = new ReelActuationPlan();
        plan.Configure(100, 500, 20, 510, 0, 600, 400, false);
        for (int time = 100; time <= 340; time += 16)
        {
            Assert.True(plan.TryDuty(time, out double duty));
            Assert.InRange(duty, 0, 1);
            plan.Input(time, duty > .5);
        }
        Assert.True(plan.TryDuty(350, out _));
        Assert.False(plan.TryDuty(351, out _));
        plan.Input(352, true);
        Assert.False(plan.TryDuty(353, out _));
    }

    [Theory]
    [InlineData("reset")]
    [InlineData("clock")]
    public void StopOrClockDiscontinuityRequiresFreshConfiguration(string reason)
    {
        var plan = new ReelActuationPlan();
        plan.Configure(100, 500, 20, 510, 0, 600, 400, true);
        Assert.True(plan.TryDuty(150, out _));
        if (reason == "reset") plan.Reset(); else plan.Input(90, false);
        Assert.False(plan.TryDuty(160, out _));
        plan.Configure(200, 500, 0, 500, 0, 600, 400, false);
        Assert.True(plan.TryDuty(200, out _));
    }

    [Fact]
    public void OverridePolicy_CoastsAndBrakesNarrowBarsBeforeEmergencyEdgeThrusts()
    {
        // Session 1 Reel #9 F873: bar approaching fish rapidly from the left on a narrow bar must coast, not hold emergency right.
        Assert.Equal(ReelOverrideAction.CoastRight, ReelOverridePolicy.Decide(
            error: 77, dynDeadzone: 6,
            targetBarLeft: 1595, targetBarRight: 1840, dynEdgeMargin: 85.75,
            projectedFishLeft: 1831, projectedFishRight: 1846,
            controlVelocity: 1508, fishVelocity: 150, aPull: 1100, aFall: 1180));

        // Session 1 Reel #9 F882: bar falling rapidly past fish from the right must brake left, not drop left.
        Assert.Equal(ReelOverrideAction.BrakeLeft, ReelOverridePolicy.Decide(
            error: -162, dynDeadzone: 6,
            targetBarLeft: 1929, targetBarRight: 2150, dynEdgeMargin: 77.35,
            projectedFishLeft: 1872, projectedFishRight: 1875,
            controlVelocity: -593, fishVelocity: 30, aPull: 1100, aFall: 1180));

        // Dec 20 volcano reel (Empyrean Crested Daybreaker): the bar dropped at
        // -1476 px/s onto a fish 108 px left of center; the edge override released
        // until the bar blew 450 px past it. The stopping distance must win.
        Assert.Equal(ReelOverrideAction.BrakeLeft, ReelOverridePolicy.Decide(
            error: -108, dynDeadzone: 6,
            targetBarLeft: 1248, targetBarRight: 1526, dynEdgeMargin: 33.4,
            projectedFishLeft: 1255, projectedFishRight: 1279,
            controlVelocity: -1492, fishVelocity: -250, aPull: 861, aFall: 544));

        // Nov 16 dragon scenario: relative velocity (+179 px/s) is below braking coast threshold, so edge emergency still fires.
        Assert.Equal(ReelOverrideAction.EmergencyRight, ReelOverridePolicy.Decide(
            error: 143, dynDeadzone: 6,
            targetBarLeft: -173, targetBarRight: 173, dynEdgeMargin: 95,
            projectedFishLeft: 143, projectedFishRight: 188,
            controlVelocity: 463, fishVelocity: 284, aPull: 696, aFall: 519));

        // Stationary/slow edge recovery still fires EmergencyRight / EmergencyLeft.
        Assert.Equal(ReelOverrideAction.EmergencyRight, ReelOverridePolicy.Decide(
            error: 120, dynDeadzone: 6,
            targetBarLeft: 1000, targetBarRight: 1221, dynEdgeMargin: 77,
            projectedFishLeft: 1230, projectedFishRight: 1230,
            controlVelocity: 0, fishVelocity: 0, aPull: 1100, aFall: 1180));
        Assert.Equal(ReelOverrideAction.EmergencyLeft, ReelOverridePolicy.Decide(
            error: -120, dynDeadzone: 6,
            targetBarLeft: 1000, targetBarRight: 1221, dynEdgeMargin: 77,
            projectedFishLeft: 990, projectedFishRight: 990,
            controlVelocity: 0, fishVelocity: 0, aPull: 1100, aFall: 1180));
    }
}
