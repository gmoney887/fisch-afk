using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public partial class FishingEngineReplayTests
{
    // 53: the sword is at the right end of the bar. 69: at the left end.
    [Theory]
    [InlineData(53, 3424, 1353, "RIGHT")]
    [InlineData(53, 1920, 1080, "RIGHT")]
    [InlineData(69, 3424, 1353, "LEFT")]
    [InlineData(69, 1920, 1080, "LEFT")]
    public async Task WorkerTakesControlOfTheFallenDivinity(int id, int width, int height, string direction)
    {
        var clock = new Clock(); var input = new Input(clock);
        using var view = FallenDivinityTests.Window(id, width, height);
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
        Assert.True(action?.Contains(direction) == true, $"{id}: {action}");
        Assert.False(input.Held);
    }
}
