using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public partial class FishingEngineReplayTests
{
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)] // The pinned dashboard yields inside the press.
    public async Task HarpoonAssistOnlyClicksPullAndLeavesFishingAlone(bool button, bool loseFocus, bool dashboardOverButton)
    {
        var clock = new Clock();
        var input = new Input(clock);
        var desktop = new Desktop();
        if (dashboardOverButton) desktop.MacroCoversPoint = _ => true;
        using var scene = HarpoonAssistTests.Scene(Desktop.Width, Desktop.Height);
        if (button) HarpoonAssistTests.DrawButton(scene, new Point(1500, 900), 200);
        using var frames = new Frames(() => scene.Clone(), clock);
        using var engine = new FishingEngine(new Settings
        {
            EnableRecording = false, EnableAutoClaimAquarium = true, EnableAutoOpenCrates = true,
            EnableAntiAfk = true, EnableWatchdogRecovery = true
        }, frames, frames, clock: clock, desktop: desktop, hardware: input);
        var states = new HashSet<MacroState>();
        engine.OnTelemetry += telemetry => { lock (states) states.Add(telemetry.State); telemetry.Dispose(); };
        if (loseFocus) input.AfterDown = (_, _) => desktop.Focused = false;
        bool? queued = null, assisting = null;
        // Sample before the first click: losing focus inside it ends the run at once.
        frames.BeforeCapture = _ =>
        {
            assisting ??= engine.IsHarpoonAssist;
            queued ??= engine.TryQueueStopAfterCycle();
        };
        clock.Tick = () =>
        {
            engine.ReEquipRod(clickSlot: true);
            engine.RecoverAndRestart("Must be ignored");
            engine.ExecuteTestCast();
            if (clock.Timestamp > 2500) engine.Stop();
        };
        engine.Start(harpoonAssist: true);
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(20)); }
        finally { engine.Stop(); }

        Assert.True(assisting);
        Assert.False(queued); // The first F6 press stops at once.
        Assert.False(engine.IsRunning); Assert.False(engine.IsHarpoonAssist);
        Assert.False(input.Held);
        Assert.Empty(input.KeyEdges); Assert.Empty(input.MouseEdges);
        Assert.All(input.RelativeMoves, move => { Assert.InRange(move.X, -2, 2); Assert.Equal(0, move.Y); });
        if (!button) Assert.Empty(input.RelativeMoves);
        Assert.DoesNotContain(states, state => state is not (MacroState.HarpoonAssist or MacroState.Stopped));
        Assert.Equal(0, engine.TotalCatches + engine.TotalFails + engine.UnknownCatches + engine.WatchdogRecoveryCount);
        Assert.Equal(0, engine.SessionUptimeSeconds);
        if (!button) Assert.Empty(input.MouseTargets);
        else
        {
            if (loseFocus) Assert.Single(input.MouseTargets); else Assert.InRange(input.MouseTargets.Count, 2, 8);
            Assert.All(input.MouseTargets, point =>
            {
                Assert.InRange(point.X, 1490, 1510);
                Assert.InRange(point.Y, 890, 910);
            });
        }
        if (loseFocus) Assert.Contains("focused", engine.PauseReason); else Assert.Null(engine.PauseReason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // The button vanishes instead: a press on empty water costs progress.
    public async Task HarpoonAssistPointsFirstAndPressesOnlyOnceTheRimIsBlue(bool turnsBlue)
    {
        var clock = new Clock();
        var input = new Input(clock);
        using var empty = HarpoonAssistTests.Scene(Desktop.Width, Desktop.Height);
        using var grey = empty.Clone();
        HarpoonAssistTests.DrawButton(grey, new Point(1500, 900), 200);
        using var blue = empty.Clone();
        HarpoonAssistTests.DrawButton(blue, new Point(1500, 900), 200, active: true);
        long? moved = null, pressed = null;
        input.AfterMove = (_, _) => moved ??= clock.Timestamp;
        input.AfterDown = (_, _) => pressed ??= clock.Timestamp;
        using var frames = new Frames(() =>
            (pressed != null ? empty : moved is not { } at || clock.Timestamp - at < 100 ? grey : turnsBlue ? blue : empty).Clone(), clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false }, frames, frames,
            clock: clock, desktop: new Desktop(), hardware: input);
        clock.Tick = () => { if (clock.Timestamp > 1000) engine.Stop(); };
        engine.Start(harpoonAssist: true);
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(20)); }
        finally { engine.Stop(); }

        Assert.Null(engine.PauseReason);
        Assert.NotNull(moved);
        Assert.False(input.Held);
        if (!turnsBlue) { Assert.Empty(input.MouseTargets); return; }
        var target = Assert.Single(input.MouseTargets);
        Assert.InRange(target.X, 1490, 1510);
        Assert.InRange(target.Y, 890, 910);
        Assert.InRange(pressed!.Value - moved!.Value, 100, 130);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // It only shows its colour once the pointer is on it.
    public async Task HarpoonAssistNeverPressesAPurplePull(bool purpleFromTheStart)
    {
        var clock = new Clock();
        var input = new Input(clock);
        using var grey = HarpoonAssistTests.Scene(Desktop.Width, Desktop.Height);
        using var purple = grey.Clone();
        HarpoonAssistTests.DrawButton(grey, new Point(1200, 700), 200);
        HarpoonAssistTests.DrawButton(purple, new Point(1200, 700), 200, rim: new Scalar(150, 25, 105));
        bool moved = false;
        input.AfterMove = (_, _) => moved = true;
        using var frames = new Frames(() => (purpleFromTheStart || moved ? purple : grey).Clone(), clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false }, frames, frames,
            clock: clock, desktop: new Desktop(), hardware: input);
        clock.Tick = () => { if (clock.Timestamp > 1000) engine.Stop(); };
        engine.Start(harpoonAssist: true);
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(20)); }
        finally { engine.Stop(); }
        Assert.Null(engine.PauseReason);
        Assert.Empty(input.MouseTargets);
        Assert.Equal(!purpleFromTheStart, moved);
    }

    [Fact]
    public async Task HarpoonAssistLeavesAnUnlitPullAndComesBackBeforePressing()
    {
        var clock = new Clock();
        var input = new Input(clock);
        using var grey = HarpoonAssistTests.Scene(Desktop.Width, Desktop.Height);
        using var lit = grey.Clone();
        HarpoonAssistTests.DrawButton(grey, new Point(1500, 900), 200);
        HarpoonAssistTests.DrawButton(lit, new Point(1500, 900), 200, active: true);
        bool left = false, back = false;
        input.AfterMove = (x, _) => { if (Math.Abs(x - 1500) > 100) left = true; else back |= left; };
        bool? litAtPress = null;
        input.AfterDown = (_, _) => litAtPress ??= back;
        using var frames = new Frames(() => (back ? lit : grey).Clone(), clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false }, frames, frames,
            clock: clock, desktop: new Desktop(), hardware: input);
        clock.Tick = () => { if (clock.Timestamp > 600) engine.Stop(); };
        engine.Start(harpoonAssist: true);
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(20)); }
        finally { engine.Stop(); }
        Assert.Null(engine.PauseReason);
        Assert.True(litAtPress);
    }

    [Fact]
    public async Task HarpoonAssistFollowsADriftingPull()
    {
        var clock = new Clock();
        var input = new Input(clock);
        using var empty = HarpoonAssistTests.Scene(Desktop.Width, Desktop.Height);
        // 60 pixels between looks, as recorded; it lights up after a while.
        int looks = 0, x = 1200;
        using var frames = new Frames(() =>
        {
            x = 1200 + 60 * Math.Min(looks++, 6);
            var scene = empty.Clone();
            HarpoonAssistTests.DrawButton(scene, new Point(x, 700), 200, active: looks > 5);
            return scene;
        }, clock);
        var misses = new List<int>();
        input.AfterDown = (at, _) => misses.Add(Math.Abs(at - x));
        using var engine = new FishingEngine(new Settings { EnableRecording = false }, frames, frames,
            clock: clock, desktop: new Desktop(), hardware: input);
        clock.Tick = () => { if (misses.Count > 0 || clock.Timestamp > 2000) engine.Stop(); };
        engine.Start(harpoonAssist: true);
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(20)); }
        finally { engine.Stop(); }
        Assert.Null(engine.PauseReason);
        Assert.InRange(Assert.Single(misses), 0, 10);
        Assert.InRange(looks, 6, 8); // It never went back to waiting at the old spot.
    }

    [Fact]
    public async Task HarpoonAssistStopsInsteadOfRecoveringWhenRobloxIsMissing()
    {
        var clock = new Clock();
        var input = new Input(clock);
        using var frames = new Frames(() => throw new Exception("Absent windows must never be captured"), clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false }, frames, frames,
            clock: clock, desktop: new Desktop { Window = IntPtr.Zero }, hardware: input);
        engine.Start(harpoonAssist: true);
        await engine.Completion.WaitAsync(HostTimeout.Seconds(10));
        Assert.Contains("not found", engine.PauseReason);
        Assert.All(input.Events, action => Assert.Equal("release", action));
    }
}
