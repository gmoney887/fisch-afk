using System.IO;
using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public partial class FishingEngineReplayTests
{
    [Theory]
    [InlineData("fabulous/frame_00000048.png", MinigameTheme.Fabulous)]
    [InlineData("lemonade-serenade/frame_00000086.png", MinigameTheme.LemonadeSerenade)]
    public async Task WorkerTakesControlOfThePaintedReels(string fixture, MinigameTheme rod)
    {
        var clock = new Clock(); var input = new Input(clock);
        using var crop = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        using var view = new Mat(1009, 1920, MatType.CV_8UC3, new Scalar(60, 55, 50));
        using (var target = new Mat(view, new Rect(406, 746, crop.Width, crop.Height))) crop.CopyTo(target);
        using var frames = new Frames(() => view.Clone(), clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false }, frames, frames, clock: clock,
            desktop: new Desktop { ClientWidth = 1920, ClientHeight = 1009 }, hardware: input);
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
        Assert.True(action?.Contains("RIGHT") == true, $"{rod}: {action}");
        Assert.True(held);
        Assert.False(input.Held);
    }
}
