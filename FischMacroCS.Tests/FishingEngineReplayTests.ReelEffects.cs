using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public partial class FishingEngineReplayTests
{
    // The engine used to end these reels after 450 ms and let go of the bar, while the fish was still on.
    [Theory]
    [InlineData("fairylight-clear", "fairylight-gold", 3440, 1369)]
    [InlineData("fairylight-clear", "fairylight-dim-green", 3440, 1369)]
    [InlineData("fairylight-clear", "fairylight-dim-gold", 1920, 1080)]
    [InlineData("blade-clear", "blade-fire", 3440, 1369)]
    [InlineData("blade-clear", "blade-slash", 1920, 1080)]
    public async Task WorkerKeepsTheReelThroughLightsAndFire(string clear, string effect, int width, int height)
    {
        var clock = new Clock(); var input = new Input(clock);
        using var open = ReelEffectsTests.Window(clear, width, height);
        using var covered = ReelEffectsTests.Window(effect, width, height);
        double reelingSince = -1;
        using var frames = new Frames(() => (reelingSince >= 0 && clock.Timestamp - reelingSince > 300 ? covered : open).Clone(), clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false }, frames, frames, clock: clock,
            desktop: new Desktop { ClientWidth = width, ClientHeight = height }, hardware: input);
        MacroState? after = null;
        engine.OnTelemetry += t =>
        {
            if (t.State == MacroState.Reeling && reelingSince < 0) reelingSince = clock.Timestamp;
            else if (after is null && reelingSince >= 0 && (t.State != MacroState.Reeling || clock.Timestamp - reelingSince > 1500))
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
