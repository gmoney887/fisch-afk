using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public partial class FishingEngineReplayTests
{
    // 53: the sword is at the right end of the bar. 69: at the left end. In the devil frames it is right of the bar.
    [Theory]
    [InlineData("frame_00000053", 3424, 1353, "RIGHT")]
    [InlineData("frame_00000053", 1920, 1080, "RIGHT")]
    [InlineData("frame_00000069", 3424, 1353, "LEFT")]
    [InlineData("frame_00000069", 1920, 1080, "LEFT")]
    [InlineData("devil-30", 3424, 1353, "RIGHT")]
    [InlineData("devil-37", 1920, 1080, "RIGHT")]
    public async Task WorkerTakesControlOfTheFallenDivinity(string reel, int width, int height, string direction)
    {
        var clock = new Clock(); var input = new Input(clock);
        using var view = FallenDivinityTests.Window(reel, width, height);
        using var frames = new Frames(() => view.Clone(), clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false }, frames, frames, clock: clock,
            desktop: new Desktop { ClientWidth = width, ClientHeight = height }, hardware: input);
        string? action = null;
        engine.OnTelemetry += t =>
        {
            if (t.State == MacroState.Reeling && t.BarRight > 0) { action = t.Action; engine.Stop(); }
            t.Dispose();
        };
        clock.Tick = () => { if (clock.Timestamp > 10000) engine.Stop(); };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(20)); }
        finally { engine.Stop(); }
        Assert.True(action?.Contains(direction) == true, $"{reel}: {action}");
        Assert.False(input.Held);
    }

    // The engine used to end the reel after 450 ms without the sword and let go of the bar.
    [Theory]
    [InlineData("slash-331")]
    [InlineData("burst-1544")]
    public async Task WorkerKeepsTheReelWhileAnEffectCoversTheSword(string effect)
    {
        var clock = new Clock(); var input = new Input(clock);
        using var open = FallenDivinityTests.Window(42, 3424, 1353);
        using var covered = FallenDivinityTests.Window(effect, 3424, 1353);
        double reelingSince = -1;
        using var frames = new Frames(() => (reelingSince >= 0 && clock.Timestamp - reelingSince > 300 ? covered : open).Clone(), clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false }, frames, frames, clock: clock,
            desktop: new Desktop { ClientWidth = 3424, ClientHeight = 1353 }, hardware: input);
        MacroState? after = null;
        engine.OnTelemetry += t =>
        {
            if (t.State == MacroState.Reeling && reelingSince < 0) reelingSince = clock.Timestamp;
            else if (after is null && reelingSince >= 0 && (t.State != MacroState.Reeling || clock.Timestamp - reelingSince > 1000))
            { after = t.State; engine.Stop(); }
            t.Dispose();
        };
        clock.Tick = () => { if (clock.Timestamp > 15000) engine.Stop(); };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(60)); }
        finally { engine.Stop(); }
        Assert.Equal(MacroState.Reeling, after);
    }
}
