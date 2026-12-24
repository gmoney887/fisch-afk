using System.IO;
using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public partial class FishingEngineReplayTests
{
    [Theory]
    [InlineData("nate_24.png", 1920, 1080)]
    [InlineData("oath_red_45.png", 1920, 1080)]
    [InlineData("oath_red_45.png", 1920, 1009)]
    [InlineData("random-rod/frame_00000045.png", 1920, 1080)]
    [InlineData("random-rod/frame_00000045.png", 2560, 1440)]
    public async Task WorkerReelsTowardFishInWidescreenWindows(string fixture, int width, int height)
    {
        var clock = new Clock(); var input = new Input(clock);
        using var band = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        using var view = WindowShapeTests.Frame(band, width, height);
        using var frames = new Frames(() => view.Clone(), clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false }, frames, frames, clock: clock,
            desktop: new Desktop { ClientWidth = width, ClientHeight = height }, hardware: input);
        string? action = null; bool held = false;
        engine.OnTelemetry += t =>
        {
            if (t.State == MacroState.Reeling && t.BarRight > 0)
            { action = t.Action; held = input.Held; engine.Stop(); }
            t.Dispose();
        };
        clock.Tick = () => { if (clock.Timestamp > 10000) engine.Stop(); };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(20)); }
        finally { engine.Stop(); }
        Assert.Contains("RIGHT", action);
        Assert.True(held);
        Assert.False(input.Held);
    }
}
