using System.Diagnostics;
using System.IO;
using FischMacroCS.Core;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public partial class FishingEngineReplayTests
{
    // Live recordings of 2026-12-24 (3440x1369) showed one to three seconds between a
    // button and its click, because each search of a frame without a button took that long.
    [Fact]
    [Trait("Category", "Latency")]
    public async Task ShakeButtonThatAppearsDuringTheWaitIsClickedPromptly()
    {
        using var waiting = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "nates-opening-nov08", "frame_00000070.png"));
        using var source = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "shake_companion_26.png"));
        Assert.Equal(new Size(3440, 1369), waiting.Size());
        using var button = new Mat(source, new Rect(2536, 395, 160, 160));
        using var equipped = RodRecoveryFrame(2546);
        // Each click moves the button, as in the game.
        Point[] places = [new(700, 300), new(2500, 850), new(1500, 200), new(2900, 500)];
        var wall = Stopwatch.StartNew(); var input = new Input(new Clock());
        FishingEngine? engine = null; double? started = null, shown = null;
        int place = 0; var delays = new List<double>();
        Mat Render()
        {
            double now = wall.Elapsed.TotalMilliseconds;
            var image = waiting.Clone();
            if (engine!.CurrentState == MacroState.Luring)
            {
                started ??= now;
                // The gap between buttons varies so that they do not line up with the search.
                if (shown is null && now - started >= 700 + place * 130) shown = now;
                if (shown.HasValue && place < places.Length)
                {
                    using var target = new Mat(image, new Rect(places[place], button.Size()));
                    button.CopyTo(target);
                }
            }
            else if (engine.CurrentState == MacroState.Casting)
            {
                var band = new Rect(0, image.Height - 90, image.Width, 90);
                using var from = new Mat(equipped, band); using var to = new Mat(image, band); from.CopyTo(to);
            }
            return image;
        }
        using var frames = new Frames(Render, new Clock());
        using var running = engine = new FishingEngine(new Settings
        {
            EnableRecording = false, EnableAutoClaimAquarium = false, EnableAntiAfk = false,
            EnableWatchdogRecovery = false, EnableHumanizedJitter = false, EnableDynamicCastRelease = false,
            CastHoldMs = 80, PostCastDelayMs = 0, EnableShakeClicks = true, ShakeMode = "Visual"
        }, frames, frames, clock: new MonotonicClock(), desktop: new Desktop { ClientWidth = 3440, ClientHeight = 1369 }, hardware: input);
        input.AfterDown = (x, y) =>
        {
            if (engine.CurrentState != MacroState.Luring || shown is null || place >= places.Length) return;
            if (!new Rect(places[place], button.Size()).Contains(new Point(x, y))) return;
            double now = wall.Elapsed.TotalMilliseconds;
            delays.Add(now - shown.Value);
            shown = null; started = now;
            if (++place == places.Length) engine.Stop();
        };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(30)); }
        finally { engine.Stop(); }
        string measured = string.Join(", ", delays.Select(d => $"{d:F0}ms"));
        Assert.Equal(places.Length, delays.Count);
        // Tests run side by side, so one click can be held up by its neighbours.
        Assert.True(delays.Max() <= LatencyBudget.Ms(1000), $"Shake clicks took {measured}.");
        Assert.True(delays.Order().ElementAt(delays.Count / 2) <= LatencyBudget.Ms(400), $"Shake clicks took {measured}.");
        Console.WriteLine($"Shake clicks took {measured}.");
    }
}
