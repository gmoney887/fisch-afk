using FischMacroCS.Core;
using FischMacroCS.Native;
using OpenCvSharp;
using System.IO;
using System.Text.Json;

namespace FischMacroCS.Tests;

public partial class FishingEngineReplayTests
{
    [Theory]
    [InlineData("oath_red_45.png")]
    [InlineData("nate_24.png")]
    [InlineData("nov04-reel/blade_57.png")]
    [InlineData("nov04-reel/oath_236.png")]
    [InlineData("random-rod/frame_00000045.png")]
    [InlineData("hammyshork-nov09/frame_00000215.png")]
    [InlineData("hammyshork-bite/frame_00000076.png", false)]
    [InlineData("hammyshork-empyrean/frame_00000504.png", false)]
    [InlineData("hammyshork-empyrean/frame_00000508.png")]
    public async Task GeometryWorkerEntersReelingAndPullsTowardFish(string fixture, bool fishToRight = true)
    {
        var clock = new Clock(); var input = new Input(clock);
        using var source = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        using var reel = new Mat();
        double ratio = Desktop.Height / 1369.0;
        Cv2.Resize(source, reel, new Size((int)Math.Round(source.Width * ratio), (int)Math.Round(source.Height * ratio)));
        using var frames = new Frames(() =>
        {
            var frame = new Mat(Desktop.Height, Desktop.WideWidth, MatType.CV_8UC3, Scalar.All(20));
            using var target = new Mat(frame, new Rect((frame.Width - reel.Width) / 2, (int)Math.Round(1013 * ratio), reel.Width, reel.Height));
            reel.CopyTo(target);
            return frame;
        }, clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false }, frames, frames, clock: clock, desktop: new Desktop {ClientWidth=Desktop.WideWidth}, hardware: input);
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
        Assert.NotNull(action);
        Assert.Contains(fishToRight ? "RIGHT" : "LEFT", action);
        Assert.Equal(fishToRight, held);
        Assert.False(input.Held);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AquariumYieldsToReelBeforeAndDuringWorkflow(int arrival)
    {
        var clock = new Clock();
        var input = new Input(clock);
        var desktop = new Desktop { ClientWidth = 3424 };
        var settings = new Settings { EnableRecording = false };
        bool live = arrival == 0;
        int clicks = 0;
        using var background = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "aquarium_1.png"));
        using var reel = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reel_active_recovery_21.png"));
        using var frames = new Frames(() =>
        {
            var frame = background.Clone();
            if (live)
            {
                using var target = new Mat(frame, new Rect((frame.Width - reel.Width) / 2, 1015, reel.Width, reel.Height));
                reel.CopyTo(target);
            }
            return frame;
        }, clock);
        input.AfterRelative = () => { if (arrival == 1) live = true; };
        input.AfterDown = (_, _) => { clicks++; if (arrival == 2) live = true; };
        using var engine = new FishingEngine(settings, frames, frames, clock: clock, desktop: desktop, hardware: input);
        Assert.False(engine.ExecuteAquariumClaim());
        Assert.Contains("Live reel", engine.LastAquariumEvidence!);
        Assert.Equal(arrival == 2 ? 1 : 0, clicks);
        Assert.Equal(DateTime.MinValue, settings.LastAquariumCheckUtc);
        Assert.False(input.Held);
    }

    [Fact]
    public async Task AquariumReelArrivalReturnsControlToFishingWorker()
    {
        var clock = new Clock();
        var input = new Input(clock);
        var desktop = new Desktop { ClientWidth = 3424 };
        FishingEngine? engine = null;
        bool secondReel = false, resumed = false;
        int rewardClicks = 0;
        using var background = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "aquarium_1.png"));
        using var reel = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reel_active_recovery_21.png"));
        using var caught = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reel_catch_live.png"));
        using var frames = new Frames(() =>
        {
            var frame = background.Clone();
            var strip = secondReel || clock.Timestamp < 4000 ? reel : caught;
            using var target = new Mat(frame, new Rect((frame.Width - strip.Width) / 2, 1015, strip.Width, strip.Height));
            strip.CopyTo(target);
            int left = frame.Width / 2 - (69 * 8 + 68) / 2;
            for (int i = 0; i < 9; i++)
                Cv2.Rectangle(frame, new Rect(left + i * 69, Desktop.Height - 70, 68, 68), i == 0 ? Scalar.White : Scalar.All(60), 1);
            return frame;
        }, clock);
        using var running = engine = new FishingEngine(new Settings { EnableRecording = false,
            EnableAutoClaimAquarium = true, EnableAntiAfk = false, EnableWatchdogRecovery = false,
            ShakeMode = "Disabled" }, frames, frames, clock: clock, desktop: desktop, hardware: input);
        input.AfterRelative = () => { if (engine.CurrentState == MacroState.PostCatch) secondReel = true; };
        input.AfterDown = (_, _) => { if (engine.CurrentState == MacroState.PostCatch) rewardClicks++; };
        engine.OnTelemetry += t =>
        {
            if (secondReel && t.State == MacroState.Reeling) { resumed = true; engine.Stop(); }
            t.Dispose();
        };
        clock.Tick = () => { if (clock.Timestamp > 18000) engine.Stop(); };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(30)); }
        finally { engine.Stop(); }
        Assert.True(secondReel);
        Assert.True(resumed);
        Assert.Equal(0, rewardClicks);
        Assert.Equal(1, engine.TotalCatches);
        Assert.False(input.Held);
    }

    [Theory]
    [InlineData("crate")]
    [InlineData("workshop present")]
    public void ManualCrateFailureCreatesOneRecordingWithSettingsAndOutcome(string search)
    {
        string root = Path.Combine(Path.GetTempPath(), "fisch-crate-recording-" + Guid.NewGuid().ToString("N"));
        string recordings = Path.Combine(root, "recordings");
        var clock = new Clock();
        var input = new Input(clock);
        using var frames = new Frames(() => new Mat(Desktop.Height, Desktop.Width, MatType.CV_8UC3, Scalar.Black), clock);
        try
        {
            using (var engine = new FishingEngine(new Settings { EnableRecording = true },
                frames, frames, clock: clock, desktop: new Desktop(), hardware: input,
                workflowTemplateDirectory: Path.Combine(root, "missing-templates"), recordingDirectory: recordings))
            {
                Assert.False(engine.ExecuteOpenItems(search, 1, null, default));
                Assert.Contains("missing", engine.LastCrateEvidence!);
            }
            string session = Assert.Single(Directory.GetDirectories(recordings, "session_*"));
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "manifest.json")));
            Assert.True(manifest.RootElement.GetProperty("Demonstration").GetBoolean());
            Assert.True(manifest.RootElement.GetProperty("Metadata").TryGetProperty("Settings", out _));
            Assert.True(File.Exists(Path.Combine(session, "completed.json")));
            string events = File.ReadAllText(Path.Combine(session, "events.jsonl"));
            Assert.Contains("crate-outcome", events);
            Assert.Contains($"\"{search}\"", events);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedViewDuringOrAfterCatchAllowsProductiveFishing(bool changeAfterCatch)
    {
        var clock = new Clock();
        var input = new Input(clock);
        using var texture = new Mat(Desktop.Height, Desktop.Width, MatType.CV_8UC1);
        using var other = new Mat(Desktop.Height, Desktop.Width, MatType.CV_8UC1);
        var rng = new RNG(123); rng.Fill(texture, DistributionType.Uniform, 0, 255);
        rng.Fill(other, DistributionType.Uniform, 0, 255);
        using var reel = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reel_active_recovery_21.png"));
        using var caught = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reel_catch_live.png"));
        FishingEngine? engine = null;
        bool resumed = false;
        long? firstCatchAt = null;
        using var cachedFrame = new Mat();
        (bool Changed, Mat? Strip)? cachedScene = null;
        Mat Render()
        {
            if (engine!.TotalCatches > 0) firstCatchAt ??= clock.Timestamp;
            bool changed = changeAfterCatch ? firstCatchAt.HasValue : clock.Timestamp >= 5000;
            bool nextReel = changeAfterCatch && firstCatchAt.HasValue &&
                clock.Timestamp - firstCatchAt.Value >= 6000 && clock.Timestamp - firstCatchAt.Value < 10000;
            Mat? strip = clock.Timestamp < 10000 || nextReel ? reel :
                engine.CurrentState == MacroState.PostCatch ? caught : null;
            if (cachedScene == (changed, strip))
                return cachedFrame.RowRange(0, cachedFrame.Rows);

            using var frame = new Mat(Desktop.Height, Desktop.Width, MatType.CV_8UC3, Scalar.All(20));
            var area = new Rect(0, (int)(Desktop.Height * .44), Desktop.Width, (int)(Desktop.Height * .29));
            using var source = new Mat(changed ? other : texture, area);
            using var destination = new Mat(frame, area);
            Cv2.CvtColor(source, destination, ColorConversionCodes.GRAY2BGR);
            if (strip is not null)
            {
                using var target = new Mat(frame, new Rect((frame.Width - strip.Width) / 2, 1015, strip.Width, strip.Height));
                strip.CopyTo(target);
            }
            int left = Desktop.Width / 2 - (69 * 8 + 68) / 2;
            for (int i = 0; i < 9; i++)
                Cv2.Rectangle(frame, new Rect(left + i * 69, Desktop.Height - 70, 68, 68), i == 0 ? Scalar.White : Scalar.All(60), 1);
            frame.AssignTo(cachedFrame);
            cachedScene = (changed, strip);
            return cachedFrame.RowRange(0, cachedFrame.Rows);
        }
        using var frames = new Frames(Render, clock);
        using var running = engine = new FishingEngine(new Settings { EnableRecording = false,
            EnableAutoClaimAquarium = false, EnableAntiAfk = false, EnableWatchdogRecovery = false,
            ShakeMode = "Disabled" }, frames, frames, clock: clock, desktop: new Desktop(), hardware: input);
        clock.Tick = () =>
        {
            int targetCatches = changeAfterCatch ? 2 : 1;
            if (engine.TotalCatches >= targetCatches && engine.CurrentState == MacroState.Casting) { resumed = true; engine.Stop(); }
            if (clock.Timestamp > 26000) engine.Stop();
        };
        engine.Start();
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(30)); }
        finally { engine.Stop(); }
        Assert.Null(engine.PauseReason);
        Assert.True(resumed);
        Assert.Equal(changeAfterCatch ? 2 : 1, engine.TotalCatches);
        Assert.False(input.Held);
        Assert.Empty(input.HeldKeys);
        Assert.Equal(0, engine.WatchdogRecoveryCount);
    }

    [Fact]
    public async Task PersistentViewChangeWaitsWithReleasedInputsUntilExplicitStop()
    {
        var clock = new Clock();
        var input = new Input(clock);
        using var texture = new Mat(Desktop.Height, Desktop.Width, MatType.CV_8UC1);
        using var other = new Mat(Desktop.Height, Desktop.Width, MatType.CV_8UC1);
        var rng = new RNG(123); rng.Fill(texture, DistributionType.Uniform, 0, 255);
        rng.Fill(other, DistributionType.Uniform, 0, 255);
        Mat Render()
        {
            var frame = new Mat(Desktop.Height, Desktop.Width, MatType.CV_8UC3, Scalar.All(20));
            var area = new Rect(0, (int)(Desktop.Height * .44), Desktop.Width, (int)(Desktop.Height * .29));
            using var source = new Mat(clock.Timestamp < 5000 ? texture : other, area);
            using var destination = new Mat(frame, area);
            Cv2.CvtColor(source, destination, ColorConversionCodes.GRAY2BGR);
            int left = Desktop.Width / 2 - (69 * 8 + 68) / 2;
            for (int i = 0; i < 9; i++)
                Cv2.Rectangle(frame, new Rect(left + i * 69, Desktop.Height - 70, 68, 68), i == 0 ? Scalar.White : Scalar.All(60), 1);
            return frame;
        }
        using var frames = new Frames(Render, clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false, EnableAutoClaimAquarium = false,
            EnableAntiAfk = false, EnableWatchdogRecovery = false, ShakeMode = "Disabled" },
            frames, frames, clock: clock, desktop: new Desktop(), hardware: input);
        clock.Tick = () => { if (clock.Timestamp > 15000) engine.Stop(); };
        engine.Start();
        // The first change is answered with one prompt cast, whose frames take real time. This is only a hang guard.
        try { await engine.Completion.WaitAsync(HostTimeout.Seconds(60)); }
        finally { engine.Stop(); }
        Assert.Null(engine.PauseReason);
        Assert.True(clock.Timestamp >= 15000);
        Assert.False(input.Held);
        Assert.Empty(input.HeldKeys);
        Assert.Equal(0, engine.WatchdogRecoveryCount);
        Assert.DoesNotContain(input.KeyEdges, edge => edge.Flags == 0 && edge.Key is 0x57 or 0x41 or 0x53 or 0x44 or 0x20);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AquariumEngineUsesBundledAssetsAndPersistsOnlyVerifiedChecks(bool alreadyEmpty, bool loseFocus)
    {
        var clock = new Clock();
        var desktop = new Desktop { ClientWidth = 3424 };
        var input = new Input(clock);
        var settings = new Settings { EnableRecording = false };
        int stage = 0, clicks = 0;
        using var frames = new Frames(() => Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures",
            $"aquarium_{(stage == 0 ? 1 : stage == 3 ? 9 : stage == 2 || alreadyEmpty ? 5 : 4)}.png")), clock);
        input.AfterDown = (_, y) =>
        {
            clicks++;
            stage = y < 70 ? 1 : y < 250 ? 3 : 2;
            if (loseFocus) desktop.Focused = false;
        };
        using var engine = new FishingEngine(settings, frames, frames, clock: clock, desktop: desktop, hardware: input);
        bool success = engine.ExecuteAquariumClaim();
        Assert.Equal(!loseFocus, success);
        Assert.False(input.Held);
        Assert.Equal(loseFocus ? 1 : alreadyEmpty ? 2 : 3, clicks);
        Assert.All(input.MouseTargets, p => Assert.Equal((-1, -1), p));
        Assert.Equal(clicks * 2, input.RelativeMoves.Count);
        Assert.Equal(loseFocus, settings.LastAquariumCheckUtc == DateTime.MinValue);
        Assert.Equal(loseFocus || alreadyEmpty, settings.LastAquariumClaimUtc == DateTime.MinValue);
        if (!loseFocus) Assert.Equal(ActionOutcome.ConfirmedSuccess, engine.LastAquariumOutcome);
    }

    [Fact]
    public async Task ResetWhileStoppedDoesNotStartTheSessionClock()
    {
        var clock = new Clock();
        using var frames = new Frames(() => throw new Exception("Reset must not capture"), clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false }, frames, frames,
            clock: clock, desktop: new Desktop(), hardware: new Input(clock));
        engine.ResetStats();
        await Task.Delay(30);
        Assert.Equal(0, engine.SessionUptimeSeconds);
        Assert.False(engine.IsRunning);
        Assert.Equal(0, engine.TotalCatches + engine.TotalFails + engine.UnknownCatches);
    }

    private sealed class Desktop : GameDesktop
    {
        public const int Width = 2254, Height = 1353;
        // The reel is sized from the window's width. Reels captured on the ultrawide
        // PC only exist at this height in a window of that shape.
        public const int WideWidth = 3424;
        public int ClientWidth = Width;
        public int ClientHeight = Height;
        public uint Dpi = 96;
        public Win32.POINT Cursor = new() { X = Width / 2, Y = 500 };
        public IntPtr Window = (IntPtr)99;
        public bool Minimized;
        public int Restores;
        public int BeginPeriods, EndPeriods;
        public uint PointProcessId { get; set; }
        public Func<Win32.POINT, bool>? MacroCoversPoint;
        public bool Focused = true;
        public int Activations;
        public int DenyNextActivations;
        public override IntPtr FindRobloxWindow() => Window;
        public override bool IsIconic(IntPtr window) => Minimized;
        public override IntPtr GetForegroundWindow() => Focused ? Window : (IntPtr)55;
        public override bool GetClientRect(IntPtr window, out Win32.RECT rect)
        { rect = new() { Right = ClientWidth, Bottom = ClientHeight }; return window != IntPtr.Zero && window == Window; }
        public override uint GetDpiForWindow(IntPtr window) => Dpi;
        public override void ForceSetForegroundWindow(IntPtr window)
        { Activations++; if (DenyNextActivations > 0) DenyNextActivations--; else Focused = true; }
        public override void ShowWindowAsync(IntPtr window, int command) { Minimized = false; Restores++; }
        public override bool ClientToScreen(IntPtr window, ref Win32.POINT point) => true;
        public override bool ScreenToClient(IntPtr window, ref Win32.POINT point) => true;
        public override bool GetCursorPos(out Win32.POINT point) { point = Cursor; return true; }
        public override IntPtr WindowFromPoint(Win32.POINT point) => MacroCoversPoint?.Invoke(point) == true ? (IntPtr)0x7F00 : Window;
        public override void GetWindowThreadProcessId(IntPtr window, out uint process) => process = window == (IntPtr)0x7F00 ? (uint)Environment.ProcessId : PointProcessId;
        public override bool SanitizeGameCoordinate(IntPtr window, int x, int y, out int cx, out int cy, out int sx, out int sy)
        { cx = sx = x; cy = sy = y; return true; }
        public override void timeBeginPeriod(uint period) => BeginPeriods++;
        public override void timeEndPeriod(uint period) => EndPeriods++;
    }

    private sealed class Clock : IClock
    {
        public long Timestamp { get; private set; } = 1;
        public Action? Tick;
        public Action<long>? OnElapsed;
        public int CaptureMs = 5;
        public int RecoveryPollMs = 200;
        public bool WaitForCancellation;
        public TaskCompletionSource Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void CaptureElapsed() => Timestamp += CaptureMs;
        public double ElapsedMilliseconds(long since) { OnElapsed?.Invoke(since); return Timestamp - since; }
        public void Delay(int milliseconds, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Timestamp += milliseconds == 200 ? RecoveryPollMs : milliseconds;
            if (WaitForCancellation)
            {
                Waiting.TrySetResult();
                if (!cancellation.WaitHandle.WaitOne(TimeSpan.FromSeconds(5))) throw new TimeoutException("Shutdown did not cancel the worker wait");
                cancellation.ThrowIfCancellationRequested();
            }
            Tick?.Invoke(); cancellation.ThrowIfCancellationRequested();
        }
    }

    private sealed class Input(Clock clock) : IInputSink
    {
        public bool Held;
        public HashSet<byte> HeldKeys = new();
        public string? RejectOperation;
        public int RejectRemaining, Rejections;
        public List<string> Events = new();
        public List<(byte Key, uint Flags, long At)> KeyEdges = new();
        public List<(int Flags, long At)> MouseEdges = new();
        public List<(int X, int Y, bool Held, long At)> RelativeMoves = new();
        public Action? AfterRelative;
        public Action<byte, uint>? AfterKey;
        public Action<int, int>? AfterDown;
        public Action? AfterUp;
        public List<(int X, int Y)> MouseTargets = new();
        public Action<int, int>? AfterMove;
        public Action<int>? AfterMouseEvent;
        private void Reject(string operation)
        {
            if (RejectOperation != operation || RejectRemaining <= 0) return;
            RejectRemaining--; Rejections++; Events.Add("rejected:" + operation);
            throw new GameplayInterruptedException("Injected hardware rejection: " + operation);
        }
        public void SendHardwareMouseDown(int sx = -1, int sy = -1, int cx = -1, int cy = -1, IntPtr window = default)
        { Reject("down"); Held = true; Events.Add("down"); MouseTargets.Add((cx, cy)); AfterDown?.Invoke(cx >= 0 ? cx : sx, cy >= 0 ? cy : sy); }
        public void SendHardwareMouseUp(int sx = -1, int sy = -1, int cx = -1, int cy = -1, IntPtr window = default)
        { Reject("up"); Held = false; Events.Add("up"); AfterUp?.Invoke(); }
        public void SendHardwareMouseMove(int sx, int sy, int cx = -1, int cy = -1, IntPtr window = default)
        { Reject("move"); Events.Add("move"); AfterMove?.Invoke(sx, sy); }
        public void SendHardwareClick(int sx, int sy, int cx = -1, int cy = -1, IntPtr window = default) => Events.Add("click");
        public void SetCursorPos(int x, int y) => Events.Add("cursor");
        public void SendRelativeMove(int x, int y)
        { Events.Add("relative"); RelativeMoves.Add((x,y,Held,clock.Timestamp)); AfterRelative?.Invoke(); }
        public void SendKeyPress(char key) => Events.Add("key:" + key);
        public void SendKeyString(string text, int delayMs = 40) => Events.Add("text:" + text);
        public void SelectAllAndClear() => Events.Add("clear");
        public void mouse_event(int flags, int x, int y, int data, int extra) { Reject(flags == (int)Win32.MOUSEEVENTF_RIGHTDOWN ? "right-down" : "right-up"); Events.Add("mouse:" + flags); MouseEdges.Add((flags, clock.Timestamp)); AfterMouseEvent?.Invoke(flags); }
        public void keybd_event(byte key, byte scan, uint flags, int extra)
        {
            bool up = (flags & Win32.KEYEVENTF_KEYUP) != 0;
            Reject(up ? "key-up" : "key-down");
            if (up) HeldKeys.Remove(key); else HeldKeys.Add(key);
            Events.Add("key:" + key + ":" + flags); KeyEdges.Add((key, flags, clock.Timestamp)); AfterKey?.Invoke(key, flags);
        }
        public void ReleaseAll() { Held = false; Events.Add("release"); }
    }

    private sealed class Frames(Func<Mat> render, Clock clock) : ICooperativeFrameSource
    {
        public Action<Rect>? BeforeCapture;
        public Mat? CaptureClientRegion(IntPtr window,int x,int y,int width,int height,Action heartbeat)
        {
            BeforeCapture?.Invoke(new Rect(x,y,width,height));using var full=render();
            int remaining=clock.CaptureMs;
            while(remaining>0){int step=Math.Min(16,remaining);clock.Delay(step,CancellationToken.None);remaining-=step;heartbeat();}
            using var roi=new Mat(full,new Rect(x,y,width,height));return roi.Clone();
        }
        public Mat? CaptureClientRegion(IntPtr window, int x, int y, int width, int height)
        { BeforeCapture?.Invoke(new Rect(x,y,width,height)); using var full = render(); clock.CaptureElapsed(); using var roi = new Mat(full, new Rect(x, y, width, height)); return roi.Clone(); }
        public void Dispose() { }
    }

    [Fact]
    public async Task ShutdownCancelsAnUnavailableWindowWaitAndJoinsTheWorker()
    {
        var desktop = new Desktop { Window = IntPtr.Zero };
        var clock = new Clock { WaitForCancellation = true };
        var input = new Input(clock);
        using var frames = new Frames(() => throw new Exception("Absent windows must never be captured"), clock);
        using var engine = new FishingEngine(new Settings { EnableRecording = false }, frames, frames, clock: clock, desktop: desktop, hardware: input);
        engine.Start();
        await clock.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(engine.IsRunning);
        await Task.Run(engine.Dispose).WaitAsync(TimeSpan.FromSeconds(5));
        await engine.Completion;
        Assert.False(engine.IsRunning); Assert.False(input.Held);
        Assert.Null(engine.PauseReason);
        Assert.All(input.Events, action => Assert.Equal("release", action));
        Assert.Equal(1, desktop.BeginPeriods); Assert.Equal(1, desktop.EndPeriods);
        var completed = engine.Completion;
        engine.Start();
        Assert.Same(completed, engine.Completion); Assert.False(engine.IsRunning);
    }

    [Theory]
    [InlineData(true, false, null)]
    [InlineData(false, false, null)]
    [InlineData(true, true, null)]
    [InlineData(true, false, MacroState.Casting)]
    [InlineData(true, false, MacroState.Luring)]
    [InlineData(true, false, MacroState.Reeling)]
    [InlineData(true, false, MacroState.PostCatch)]
    [InlineData(true, true, MacroState.Stopped)] // Stop while recovery is waiting.
    public async Task RealWorkerCastsReelsFinalizesAndStartsNextCycle(bool catchVisible, bool interrupt, MacroState? stopDuring)
        => await RunWorkerScenario(catchVisible, interrupt, stopDuring);

    [Theory]
    [InlineData("resize")]
    [InlineData("lost-fish")]
    [InlineData("dpi")]
    [InlineData("queued-restart")]
    [InlineData("queued-cast")]
    [InlineData("queued-lure")]
    [InlineData("queued-postcatch")]
    [InlineData("queued-postcatch-late")]
    [InlineData("queued-force")]
    [InlineData("queued-timeout")]
    [InlineData("reel-stall")]
    [InlineData("missing-needle")]
    [InlineData("slow-reel")]
    [InlineData("missing-start")]
    [InlineData("replace-window")]
    [InlineData("minimize")]
    [InlineData("idle-enabled")]
    [InlineData("idle-pinned")]
    [InlineData("idle-disabled")]
    [InlineData("navigation-shake")]
    [InlineData("visual-shake")]
    [InlineData("visual-shake-stop")]
    [InlineData("visual-missing")]
    [InlineData("visual-occluded")]
    [InlineData("disabled-shake")]
    [InlineData("stop-shake")]
    [InlineData("failed-casts")]
    [InlineData("missed-meter-delayed-bite")]
    [InlineData("missing-bites")]
    [InlineData("recovery-budget")]
    [InlineData("reject-move")]
    [InlineData("reject-down")]
    [InlineData("reject-up")]
    [InlineData("reject-right-down")]
    [InlineData("reject-right-up")]
    [InlineData("reject-up-twice")]
    [InlineData("crates-unavailable")]
    [InlineData("aquarium-unavailable")]
    [InlineData("crates-unconfirmed")]
    [InlineData("aquarium-unconfirmed")]
    [InlineData("crates-input-error")]
    [InlineData("aquarium-input-error")]
    [InlineData("crates-stop")]
    [InlineData("aquarium-stop")]
    [InlineData("crates-overlay")]
    [InlineData("aquarium-overlay")]
    [InlineData("aquarium-claim-fails")]
    [InlineData("aquarium-focus-after-open")]
    [InlineData("aquarium-close-rejected")]
    [InlineData("aquarium-stuck")]
    [InlineData("aquarium-scene-change")]
    [InlineData("aquarium-scene-unknown")]
    [InlineData("compact-reel")]
    [InlineData("cyan-reel")]
    [InlineData("companion-bonus")]
    [InlineData("maximized-catch")]
    [InlineData("stacked-catch")]
    [InlineData("glorp-avatar-catch")]
    [InlineData("glorp-raven-catch")]
    [InlineData("server-update")]
    [InlineData("server-update-stop")]
    [InlineData("death-wait")]
    [InlineData("death-stop")]
    [InlineData("reconnect")]
    [InlineData("reconnect-retry")]
    [InlineData("reconnect-stop")]
    [InlineData("reconnect-stale")]
    [InlineData("continue")]
    [InlineData("continue-retry")]
    [InlineData("continue-stop")]
    [InlineData("continue-stale")]
    [InlineData("reconnect-chain")]
    [InlineData("reconnect-chain-focus")]
    [InlineData("reconnect-chain-stop")]
    public async Task PrimaryAfkScenariosKeepFishingUntilStopped(string scenario)
        => await RunWorkerScenario(true, false, null, scenario);

    [Theory]
    [InlineData("recording-recovery")]
    [InlineData("recording-disabled")]
    [InlineData("recording-storage-failure")]
    [InlineData("recording-stop")]
    [InlineData("recording-pressure")]
    [InlineData("recording-reset")]
    [InlineData("recording-reset-unknown")]
    public async Task RecordingPreservesEvidenceWithoutPreventingFishingOrShutdown(string scenario)
        => await RunWorkerScenario(scenario != "recording-reset-unknown", scenario == "recording-recovery",
            scenario == "recording-stop" ? MacroState.Reeling : null, scenario);

    private async Task RunWorkerScenario(bool catchVisible, bool interrupt, MacroState? stopDuring, string? scenario = null)
    {
        bool queuedCycle = scenario is "queued-restart" or "queued-cast" or "queued-lure" or "queued-postcatch" or "queued-postcatch-late";
        var queueState = scenario switch { "queued-cast" => MacroState.Casting, "queued-lure" or "queued-timeout" => MacroState.Luring,
            "queued-postcatch" => MacroState.PostCatch, _ => MacroState.Reeling };
        if (scenario is "companion-bonus" or "lost-fish") catchVisible = false;
        var desktop = new Desktop(); var clock = new Clock(); var input = new Input(clock);
        // Captured on the ultrawide PC; see Desktop.WideWidth.
        if (scenario == "cyan-reel") desktop.ClientWidth = Desktop.WideWidth;
        var heartbeatTargets = new List<Win32.POINT>();
        if (scenario == "idle-pinned")
        {
            desktop.MacroCoversPoint = p => Math.Abs(p.X - Desktop.Width / 2) < Desktop.Height * .12;
            input.AfterMove = (x, y) => desktop.Cursor = new Win32.POINT { X = x, Y = y };
            input.AfterMouseEvent = flags =>
            {
                if (flags == (int)Win32.MOUSEEVENTF_RIGHTDOWN)
                    heartbeatTargets.Add(desktop.Cursor);
            };
        }
        bool deathScenario = scenario is "death-wait" or "death-stop";
        bool updateScenario = deathScenario || scenario is "server-update" or "server-update-stop";
        bool continueScenario = scenario?.StartsWith("continue", StringComparison.Ordinal) == true;
        bool chainScenario = scenario?.StartsWith("reconnect-chain", StringComparison.Ordinal) == true;
        bool reconnectScenario = continueScenario || scenario?.StartsWith("reconnect", StringComparison.Ordinal) == true;
        using var disconnectScreen = reconnectScenario ? Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", continueScenario ? "fisch_continue.png" : "disconnect_idle_278.png")) : new Mat();
        if (reconnectScenario) Assert.False(disconnectScreen.Empty());
        using var chainContinue = chainScenario ? Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "fisch_continue.png")) : new Mat();
        if (chainScenario) Assert.False(chainContinue.Empty());
        int chainStage = 0; // Disconnect -> blank loading -> Continue -> blank loading -> gameplay.
        long chainContinueAt = long.MaxValue;
        var chainActions = new List<string>();
        var reconnectClicks = new List<long>();
        int reconnectCaptures = 0;
        bool reconnectHidden = false;
        using var updateScreen = updateScenario
            ? Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", deathScenario ? "death_wasted.png" : "server_update_wait.png")) : new Mat();
        if (updateScenario)
        {
            Assert.False(updateScreen.Empty());
            Assert.Equal(deathScenario ? new Size(838, 541) : new Size(Desktop.Width, Desktop.Height), updateScreen.Size());
        }
        int updateFrames = 0, updateWaits = 0;
        bool recordingScenario = deathScenario || scenario?.StartsWith("recording-", StringComparison.Ordinal) == true;
        bool resetScenario = scenario is "recording-reset" or "recording-reset-unknown";
        bool statsReset = false;
        int beforeReset = -1, afterReset = -1;
        string? recordingDirectory = recordingScenario ? Path.Combine(Path.GetTempPath(), "fisch-recording-replay-" + Guid.NewGuid().ToString("N")) : null;
        if (scenario == "recording-storage-failure") File.WriteAllText(recordingDirectory!, "A file prevents creation of a recording directory.");
        bool rejectScenario = scenario?.StartsWith("reject-", StringComparison.Ordinal) == true;
        if (rejectScenario)
        {
            input.RejectOperation = scenario == "reject-up-twice" ? "up" : scenario![7..];
            input.RejectRemaining = scenario == "reject-up-twice" ? 2 : 1;
        }
        using var reel = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures",
            scenario == "cyan-reel" ? "reel_cyan_left.png" : scenario == "compact-reel" ? "reel_live_false_exit.png" : "reel_active_recovery_21.png"));
        if (scenario == "aquarium-scene-unknown") catchVisible = false;
        using var caught = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures",
            scenario == "glorp-raven-catch" ? "glorp_catch_sea_raven.png" : scenario == "glorp-avatar-catch" ? "glorp_catch_avatar.png" : scenario == "aquarium-scene-change" ? "catch_ultrawide_3424.png" : scenario == "lost-fish" ? "reel_streak_ended.png" : scenario == "companion-bonus" ? "companion_bonus_only.png" : scenario == "stacked-catch" ? "catch_stacked_rewards.png" : scenario == "maximized-catch" ? "catch_maximized_second.png" : "reel_catch_live.png"));
        if (scenario == "cyan-reel")
            Cv2.Resize(reel, reel, new Size((int)Math.Round(reel.Width * Desktop.Height / 1369.0),
                (int)Math.Round(reel.Height * Desktop.Height / 1369.0)));
        if (scenario is "maximized-catch" or "lost-fish")
            Cv2.Resize(caught, caught, new Size((int)Math.Round(caught.Width * Desktop.Height / 1369.0), (int)Math.Round(caught.Height * Desktop.Height / 1369.0)));
        using var shakeStream = typeof(FishingEngine).Assembly.GetManifestResourceStream("FischMacroCS.Assets.shake_template.png")!;
        using var shakeBytes = new MemoryStream(); shakeStream.CopyTo(shakeBytes);
        using var shakeOriginal = Cv2.ImDecode(shakeBytes.ToArray(), ImreadModes.Color);
        using var shake = new Mat();
        Cv2.Resize(shakeOriginal, shake, new Size((int)Math.Round(shakeOriginal.Width * Desktop.Height / 1369.0),
            (int)Math.Round(shakeOriginal.Height * Desktop.Height / 1369.0)));
        if (scenario == "aquarium-scene-change")
        {
            using var center = new Mat(caught, new Rect((caught.Width-1488)/2,0,1488,caught.Height)).Clone();
            center.CopyTo(caught);
        }
        bool aquariumSceneScenario = scenario is "aquarium-scene-change" or "aquarium-scene-unknown";
        using var sceneBefore = new Mat(Desktop.Height, Desktop.Width, MatType.CV_8UC1);
        using var sceneAfter = new Mat(Desktop.Height, Desktop.Width, MatType.CV_8UC1);
        if (aquariumSceneScenario)
        {
            var random = new RNG(321);
            random.Fill(sceneBefore,DistributionType.Uniform,0,255);
            random.Fill(sceneAfter,DistributionType.Uniform,0,255);
        }
        bool sceneChanged = false;
        Assert.False(reel.Empty()); Assert.False(caught.Empty());
        FishingEngine? engine = null;
        long reelStart = 0, unavailableUntil = 0;
        bool interrupted = false, sawLure = false, sawReel = false, sawPostCatch = false, nextCast = false;
        bool captureInterrupted = false;
        bool pressureInjected = false;
        bool windowChanged = false, stopQueued = false;
        int geometryInputStart = -1;
        int prematureCasts = 0;
        int castPresses = 0;
        int cyanReelPresses = 0;
        bool recoveredStall = false;
        bool aquariumCleanupScenario = aquariumSceneScenario || scenario is "aquarium-stuck" or "aquarium-claim-fails" or "aquarium-focus-after-open" or "aquarium-close-rejected";
        bool workflowInputError = scenario is "crates-input-error" or "aquarium-input-error";
        bool workflowStop = scenario is "crates-stop" or "aquarium-stop";
        bool overlayScenario = scenario is "crates-overlay" or "aquarium-overlay";
        long? overlayReturnAt = null;
        int recoveryInputStart = -1;
        bool overlayReturned = false;
        bool workflowScenario = aquariumCleanupScenario || overlayScenario || workflowInputError || workflowStop || scenario is "crates-unavailable" or "aquarium-unavailable" or "crates-unconfirmed" or "aquarium-unconfirmed";
        bool unconfirmedWorkflow = aquariumCleanupScenario || overlayScenario || workflowInputError || workflowStop || scenario is "crates-unconfirmed" or "aquarium-unconfirmed";
        bool aquariumScenario = scenario?.StartsWith("aquarium-", StringComparison.Ordinal) == true;
        bool claimRequested = false;
        int workflowAttempts = 0;
        int postCatchPresses = 0;
        string? emptyWorkflowDirectory = workflowScenario ? Path.Combine(Path.GetTempPath(), "fisch-empty-workflow-" + Guid.NewGuid().ToString("N")) : null;
        using var workflowButton = new Mat();
        using var secondWorkflowButton = new Mat();
        using var closeWorkflowButton = new Mat();
        if (unconfirmedWorkflow)
        {
            Directory.CreateDirectory(emptyWorkflowDirectory!);
            string[] names = aquariumScenario
                ? ["aquarium-navigation", "aquarium-claim", "aquarium-reward", "aquarium-close"]
                : CrateVision.Names.Select(n => "crate-" + n).ToArray();
            for (int i = 0; i < names.Length; i++)
            {
                using var template = new Mat(24, 32, MatType.CV_8UC3, Scalar.All(30));
                Cv2.Rectangle(template, new Rect(3, 3, 24, 17), new Scalar(60 + i * 40, 200 - i * 30, 80 + i * 25), -1);
                Cv2.PutText(template, i.ToString(), new Point(7, 18), HersheyFonts.HersheySimplex, .5, Scalar.White, 1);
                if (aquariumScenario && i == 3)
                {
                    template.SetTo(Scalar.All(30));
                    Cv2.PutText(template, "X", new Point(7, 18), HersheyFonts.HersheySimplex, .5, new Scalar(0, 0, 255), 2);
                }
                Cv2.ImWrite(Path.Combine(emptyWorkflowDirectory!, names[i] + ".png"), template);
                double referenceHeight = aquariumScenario ? 1353 : 1369;
                var scaledSize = new Size((int)Math.Round(32 * Desktop.Height / referenceHeight), (int)Math.Round(24 * Desktop.Height / referenceHeight));
                if (i == 0) Cv2.Resize(template, workflowButton, scaledSize);
                if (i == 1) Cv2.Resize(template, secondWorkflowButton, scaledSize);
                if (i == 3) Cv2.Resize(template, closeWorkflowButton, scaledSize);
            }
        }
        bool retryScenario = scenario is "failed-casts" or "missing-bites" or "recovery-budget";
        bool rodSelected = true;
        int rodToggleCount = 0;
        long? cooldownStarted = null;
        bool shakeScenario = scenario is "navigation-shake" or "visual-shake" or "visual-shake-stop" or "visual-missing" or "visual-occluded" or "disabled-shake" or "stop-shake";
        long lureStart = 0;
        var shakePresses = new List<Point>();
        // Cover the shake button, not every possible casting point in the viewport.
        if (scenario == "visual-occluded") desktop.MacroCoversPoint = p =>
            Math.Abs(p.X - desktop.ClientWidth / 2) < Desktop.Height * .12 &&
            p.Y >= Desktop.Height * .40 && p.Y <= Desktop.Height * .62;
        bool stallScenario = scenario is "reel-stall" or "slow-reel";
        bool windowInterrupted = false, windowReturned = false;
        long returnWindowAt = scenario == "missing-start" ? 2000 : long.MaxValue;
        int missingInputIndex = 0;
        if (scenario == "missing-start") desktop.Window = IntPtr.Zero;
        int run = 1;
        long deadline = 20000;
        if (retryScenario || overlayScenario || aquariumSceneScenario) deadline = 40000;
        if (scenario is "aquarium-stuck" or "recovery-budget") deadline = 120000;
        bool idleScenario = scenario is "idle-enabled" or "idle-disabled";
        if (updateScenario) unavailableUntil = 6000;
        if (reconnectScenario) { unavailableUntil = continueScenario ? 7000 : 26000; deadline = 46000; }
        if (chainScenario) unavailableUntil = long.MaxValue; // Only the verified Continue click allows gameplay to return.
        if (idleScenario)
        {
            unavailableUntil = 26 * 60 * 1000;
            deadline += unavailableUntil;
            clock.RecoveryPollMs = 10000; // Advance idle intervals, preserving 50 ms heartbeat hold timing.
        }
        int stopIndex = -1;
        var inputViolations = new HashSet<string>();
        void StopAtBoundary() { stopIndex = input.Events.Count; engine!.Stop(); }
        var states = new HashSet<MacroState>();
        string lastAction = "";
        bool deathStatusObserved = false;
        Mat Render()
        {
            var state = engine!.CurrentState; states.Add(state);
            if (scenario == "recording-pressure" && !pressureInjected && engine.Recorder.IsRecording)
            {
                pressureInjected = true;
                // Larger than the recorder's 48 MiB pending-frame budget: must drop before cloning.
                using var oversized = new Mat(4097, 4097, MatType.CV_8UC3, Scalar.Black);
                engine.Recorder.RecordFrame(oversized, new Rect(0, 0, 4097, 4097), new Rect(0, 0, 5000, 5000), 0);
            }
            if (aquariumScenario && state == MacroState.Reeling && !claimRequested)
            { claimRequested = true; engine.TriggerImmediateAquariumClaim(); }
            if (!windowInterrupted && state == MacroState.Reeling && scenario is "replace-window" or "minimize")
            {
                windowInterrupted = true;
                reelStart = clock.Timestamp + 3000;
                if (scenario == "replace-window")
                { desktop.Window = IntPtr.Zero; returnWindowAt = clock.Timestamp + 2500; missingInputIndex = input.Events.Count; }
                else { desktop.Minimized = true; desktop.Focused = false; }
            }
            if (!windowChanged && state == MacroState.Reeling && scenario is "resize" or "dpi")
            {
                windowChanged = true;
                geometryInputStart = input.Events.Count;
                desktop.Cursor = new() { X = desktop.ClientWidth - 60, Y = -15 }; // Native title-bar resize leaves cursor outside gameplay.
                reelStart = clock.Timestamp + 1400; // Reel remains live through the recovery cooldown.
                if (scenario == "resize") desktop.ClientWidth += 120;
                else desktop.Dpi = 144;
            }
            if (windowChanged && !sawPostCatch && state == MacroState.Casting) prematureCasts++;
            if ((stallScenario || scenario == "missing-needle") && engine.WatchdogRecoveryCount > 0 && state == MacroState.Casting && !recoveredStall)
            { recoveredStall = true; reelStart = 0; }
            clock.CaptureMs = scenario == "slow-reel" && state == MacroState.Reeling && !recoveredStall ? 120 : 5;
            if (retryScenario) clock.CaptureMs = 30;
            if ((shakeScenario || scenario == "missed-meter-delayed-bite") && state == MacroState.Luring) clock.CaptureMs = 20;
            if (!stopQueued && run == 1 && state == queueState && scenario is not ("queued-postcatch-late" or "queued-cast") && (queuedCycle || scenario is "queued-force" or "queued-timeout"))
            {
                stopQueued = engine.TryQueueStopAfterCycle();
                if (scenario == "queued-force" && !engine.TryQueueStopAfterCycle()) StopAtBoundary();
            }
            var full = new Mat(Desktop.Height, desktop.ClientWidth, MatType.CV_8UC3, new Scalar(35, 20, 15));
            if (aquariumSceneScenario)
            {
                sceneChanged |= state == MacroState.PostCatch;
                var area = new Rect(0,(int)(Desktop.Height*.44),Desktop.Width,(int)(Desktop.Height*.29));
                using var source = new Mat(sceneChanged ? sceneAfter : sceneBefore,area);
                using var target = new Mat(full,area);
                Cv2.CvtColor(source,target,ColorConversionCodes.GRAY2BGR);
            }
            if (interrupt && !interrupted && state == MacroState.Luring)
            { interrupted = true; desktop.Focused = false; desktop.DenyNextActivations = 2; unavailableUntil = clock.Timestamp + 4500; }
            if (stopDuring == state && stopIndex < 0) StopAtBoundary();
            if (clock.Timestamp < unavailableUntil)
            {
                if (chainScenario && chainStage == 1 && clock.Timestamp >= chainContinueAt) chainStage = 2;
                if (reconnectScenario && !reconnectHidden && (!chainScenario || chainStage is 0 or 2))
                {
                    var recoveryScreen = chainScenario && chainStage == 2 ? chainContinue : disconnectScreen;
                    using var target = new Mat(full, new Rect((full.Width-recoveryScreen.Width)/2,
                        (full.Height-recoveryScreen.Height)/2, recoveryScreen.Width, recoveryScreen.Height));
                    recoveryScreen.CopyTo(target);
                }
                if (updateScenario)
                {
                    updateFrames++;
                    if (deathScenario)
                    {
                        // Unmodified central ROI from the overnight recording, at its recorded origin.
                        // Outside the retained ROI is unknown; dark padding is controlled test input.
                        using var target = new Mat(full, new Rect(708, 406, 838, 541));
                        updateScreen.CopyTo(target);
                    }
                    else updateScreen.CopyTo(full);
                }
                if (interrupt && desktop.Focused && !captureInterrupted)
                {
                    captureInterrupted = true; full.Dispose();
                    throw new GameplayInterruptedException("Transient capture failure during recovery");
                }
                return full;
            }
            int left = desktop.ClientWidth / 2 - (69 * 8 + 68) / 2;
            void Paste(Mat source)
            {
                int top = (scenario == "compact-reel" && ReferenceEquals(source, reel)) || (scenario is "maximized-catch" or "stacked-catch" && ReferenceEquals(source, caught)) ? 1001 : 1015;
                if (scenario == "cyan-reel" && ReferenceEquals(source, reel)) top = (int)Math.Round(1013 * Desktop.Height / 1369.0);
                using var target = new Mat(full, new Rect((full.Width-source.Width)/2, top, source.Width, source.Height));
                source.CopyTo(target);
            }
            bool hideCast = scenario == "missed-meter-delayed-bite" || scenario == "failed-casts" && rodToggleCount < 2 ||
                scenario == "recovery-budget" && cooldownStarted == null;
            if (state == MacroState.Casting && input.Held && !hideCast)
            {
                // Synthetic near-full cast bar; real CV and predictive release still execute.
                DrawnCastMeter.Draw(full, new Rect(full.Width / 2 - 7, 410, 13, 318), 98);
            }
            if (state == MacroState.Luring)
            {
                sawLure = true;
                if (lureStart == 0) lureStart = clock.Timestamp;
                if (hideCast && scenario != "missed-meter-delayed-bite" || scenario == "missing-bites" && engine.WatchdogRecoveryCount == 0 || scenario == "queued-timeout") { }
                else if (scenario == "missed-meter-delayed-bite" && clock.Timestamp - lureStart < 3000) { }
                else if (!shakeScenario || clock.Timestamp - lureStart >= 1200) Paste(reel);
                else if (scenario != "visual-missing")
                {
                    using var button = new Mat(full, new Rect(full.Width/2 - shake.Width/2, 650, shake.Width, shake.Height));
                    shake.CopyTo(button);
                }
            }
            if (state == MacroState.Reeling)
            {
                sawReel = true;
                if (reelStart == 0) reelStart = clock.Timestamp;
                if (scenario == "missing-needle" && !recoveredStall)
                    Cv2.Rectangle(full, new Rect(full.Width / 2 - 100, 1100, 200, 45), Scalar.White, -1);
                else if ((stallScenario && !recoveredStall) || clock.Timestamp - reelStart < (aquariumSceneScenario ? 5000 : 600)) Paste(reel);
                else if (scenario is "lost-fish" or "glorp-avatar-catch" or "glorp-raven-catch") Paste(caught);
            }
            if (state == MacroState.PostCatch) { sawPostCatch = true; if (catchVisible || scenario is "companion-bonus" or "lost-fish") Paste(caught); }
            // Foreground hotbar must stay visible after composing recorded crops, which can overlap its band.
            if (!rodSelected)
            {
                // A deselected slot has no white outline. Render the visible dark
                // container so real vision can distinguish unequipping from a hidden hotbar.
                int hotbarBackdrop = (int)Math.Round(Desktop.Height * .25);
                Cv2.Rectangle(full, new Rect(0, Desktop.Height - hotbarBackdrop, full.Width, hotbarBackdrop), Scalar.All(150), -1);
                Cv2.Rectangle(full, new Rect(left, Desktop.Height - 70, 620, 68), Scalar.All(20), -1);
            }
            Cv2.Rectangle(full, new Rect(left, Desktop.Height - 70, 68, 68), rodSelected ? Scalar.White : Scalar.All(60), 1);
            if (aquariumCleanupScenario && state == MacroState.PostCatch && workflowAttempts == 1)
            {
                int closeAfter = scenario == "aquarium-stuck" ? int.MaxValue : aquariumSceneScenario ? 4 : scenario == "aquarium-focus-after-open" ? 2 : scenario == "aquarium-claim-fails" ? 4 : 3;
                if (postCatchPresses >= closeAfter) return full;
                void PasteControl(Mat image, double x, double y)
                {
                    int cx = full.Width / 2 + (int)(x * Desktop.Height), cy = (int)(y * Desktop.Height);
                    using var region = new Mat(full, new Rect(cx - image.Width / 2, cy - image.Height / 2, image.Width, image.Height));
                    image.CopyTo(region);
                }
                if (postCatchPresses == 0) PasteControl(workflowButton, .0769, .0251);
                else
                {
                    full.SetTo(Scalar.All(20)); // Panel stays open until cleanup actually clicks its X.
                    PasteControl(secondWorkflowButton, -.211, .539);
                    PasteControl(closeWorkflowButton, .560, .121);
                }
                return full;
            }
            if (unconfirmedWorkflow && state == MacroState.PostCatch && workflowAttempts == 1)
            {
                bool openMenu = overlayScenario && postCatchPresses > 0;
                if (openMenu && overlayReturnAt.HasValue && clock.Timestamp >= overlayReturnAt.Value)
                { overlayReturned = true; return full; }
                int buttonX = Desktop.Width / 2 + (int)((aquariumScenario ? .0769 : -.174) * Desktop.Height);
                int buttonY = (int)((aquariumScenario ? .0251 : .681) * Desktop.Height);
                var buttonImage = workflowButton;
                if (openMenu)
                {
                    full.SetTo(Scalar.All(20)); // Open menu hides the hotbar and reel, including during recovery.
                    buttonX = Desktop.Width / 2 + (int)((aquariumScenario ? -.184 : -.174) * Desktop.Height);
                    buttonY = (int)((aquariumScenario ? .5257 : .681) * Desktop.Height);
                    buttonImage = aquariumScenario ? secondWorkflowButton : workflowButton;
                }
                using var target = new Mat(full, new Rect(buttonX - buttonImage.Width / 2, buttonY - buttonImage.Height / 2,
                    buttonImage.Width, buttonImage.Height));
                buttonImage.CopyTo(target); // Reward/result never appears after the second action.
            }
            return full;
        }
        using var frames = new Frames(Render, clock);
        frames.BeforeCapture = region =>
        {
            if (!reconnectScenario || region.Width != (int)(Desktop.Height * .62) || region.Height != (int)(Desktop.Height * .40)) return;
            reconnectCaptures++;
            if (scenario is "reconnect-stale" or "continue-stale" && reconnectCaptures == 2)
            { reconnectHidden = true; unavailableUntil = clock.Timestamp + 3000; }
        };
        using (engine = new FishingEngine(new Settings { EnableRecording = recordingScenario && scenario != "recording-disabled", EnableAntiAfk = scenario is "idle-enabled" or "idle-pinned" or "reject-right-down" or "reject-right-up",
            EnableAutoClaimAquarium = workflowScenario && aquariumScenario, EnableAutoOpenCrates = workflowScenario && !aquariumScenario, CrateIntervalCatches = 1,
            ShakeMode = scenario is "navigation-shake" or "stop-shake" ? "Navigation" :
                scenario is "visual-shake" or "visual-shake-stop" or "visual-missing" or "visual-occluded" ? "Visual" : "Disabled",
            ReelTimeoutMs = stallScenario ? 1800 : 35000,
            LureTimeoutMs = retryScenario || scenario == "queued-timeout" ? 1200 : 25000 },
            frames, frames, clock: clock, desktop: desktop, hardware: input, workflowTemplateDirectory: emptyWorkflowDirectory, recordingDirectory: recordingDirectory))
        {
            engine.OnTelemetry += t => {
                if (scenario == "queued-postcatch-late" && run == 1 && !stopQueued && t.State == MacroState.PostCatch && t.Action.Contains("Resting"))
                    stopQueued = engine.TryQueueStopAfterCycle();
                states.Add(t.State); lastAction = t.Action;
                if (t.Action.Contains("Character died", StringComparison.Ordinal)) deathStatusObserved = true;
                if (t.Action.Contains("Auto-Opening Caught Crates", StringComparison.Ordinal) || t.Action.Contains("Claiming Aquarium Rewards", StringComparison.Ordinal))
                {
                    workflowAttempts++;
                    if (workflowInputError && workflowAttempts == 1) { input.RejectOperation = "down"; input.RejectRemaining = 1; }
                }
                if (t.Action.Contains("cooling down", StringComparison.OrdinalIgnoreCase)) cooldownStarted ??= clock.Timestamp;
                if (overlayScenario && !overlayReturnAt.HasValue && t.Action.Contains("outcome unconfirmed", StringComparison.OrdinalIgnoreCase))
                { overlayReturnAt = clock.Timestamp + 3000; recoveryInputStart = input.Events.Count; }
                t.Dispose();
            };
            input.AfterDown = (x,y) => {
                // Queue this case during an actual held cast, after its press.
                // Requests before the press now stop without starting a cycle.
                if (scenario == "queued-cast" && run == 1 && !stopQueued && engine.CurrentState == MacroState.Casting)
                    stopQueued = engine.TryQueueStopAfterCycle();
                if (scenario == "cyan-reel" && engine.CurrentState == MacroState.Reeling) cyanReelPresses++;
                if (engine.CurrentState == MacroState.Casting && !sawReel) castPresses++;
                if (reconnectScenario && clock.Timestamp < unavailableUntil)
                {
                    reconnectClicks.Add(clock.Timestamp);
                    if (chainScenario && chainStage is not (0 or 2)) inputViolations.Add("Click during blank rejoin loading");
                    if (continueScenario || (chainScenario && chainStage == 2))
                    {
                        var promptSource = chainScenario ? chainContinue : disconnectScreen;
                        var expected = new Rect((Desktop.Width-promptSource.Width)/2+47,
                            (Desktop.Height-promptSource.Height)/2+281,310,36);
                        if (!expected.Contains(new Point(x,y))) inputViolations.Add($"Continue missed prompt: {x},{y}");
                    }
                    else if (Math.Abs(x - (Desktop.Width / 2 + 93)) > 15 || Math.Abs(y - (Desktop.Height / 2 + 87)) > 15)
                        inputViolations.Add($"Reconnect missed button: {x},{y}");
                    if (chainScenario)
                    {
                        if (chainStage == 0)
                        {
                            chainActions.Add("Reconnect"); chainStage = 1; chainContinueAt = clock.Timestamp + 1500;
                            if (scenario == "reconnect-chain-focus") { desktop.Focused = false; desktop.DenyNextActivations = 2; }
                        }
                        else if (chainStage == 2)
                        {
                            chainActions.Add("Continue"); chainStage = 3; reconnectHidden = true;
                            if (scenario == "reconnect-chain-stop") StopAtBoundary();
                            else unavailableUntil = clock.Timestamp + 3000;
                        }
                    }
                    else if (scenario is "reconnect-stop" or "continue-stop") StopAtBoundary();
                    else if (scenario is "reconnect" or "continue") { reconnectHidden = true; unavailableUntil = clock.Timestamp + 3000; }
                    else if (scenario == "continue-retry" && reconnectClicks.Count == 1)
                        unavailableUntil = clock.Timestamp + 7000;
                }
                if (engine.CurrentState == MacroState.Luring) shakePresses.Add(new Point(x,y));
                if (engine.CurrentState == MacroState.PostCatch)
                {
                    postCatchPresses++;
                    if (scenario == "aquarium-focus-after-open" && postCatchPresses == 1)
                    { desktop.Focused = false; desktop.DenyNextActivations = 2; }
                    if (scenario == "aquarium-close-rejected" && postCatchPresses == 2)
                    { input.RejectOperation = "down"; input.RejectRemaining = 1; }
                }
                if (aquariumSceneScenario && workflowAttempts == 1 && engine.CurrentState == MacroState.Casting)
                { nextCast = true; engine.Stop(); } // Require actual cast input, not merely entering Casting.
                if (workflowStop && engine.CurrentState == MacroState.PostCatch && stopIndex < 0) StopAtBoundary();
            };
            input.AfterKey = (key, flags) =>
            {
                if (key == (byte)'1' && flags == Win32.KEYEVENTF_KEYUP)
                { rodSelected = !rodSelected; rodToggleCount++; }
                if (scenario == "stop-shake" && key == 220 && flags == 0 && stopIndex < 0) StopAtBoundary();
            };
            input.AfterRelative = () =>
            {
                if (scenario == "visual-shake-stop" && input.Held && stopIndex < 0) StopAtBoundary();
            };
            clock.Tick = () =>
            {
                if (reconnectScenario && clock.Timestamp < unavailableUntil)
                {
                    if (input.KeyEdges.Any(edge => edge.Flags == 0)) inputViolations.Add("Key press before reconnect gameplay returned");
                    if (engine.TotalCatches + engine.TotalFails + engine.UnknownCatches != 0) inputViolations.Add("Outcome invented during reconnect wait");
                }
                if (updateScenario && clock.Timestamp < unavailableUntil)
                {
                    updateWaits++;
                    if (!engine.IsRunning) inputViolations.Add("Start cleared during unavailable gameplay");
                    if (engine.TotalCatches + engine.TotalFails + engine.UnknownCatches != 0)
                        inputViolations.Add("Outcome invented while gameplay unavailable");
                    foreach (var action in input.Events.Where(action => action is not "release" and not "up"))
                        inputViolations.Add("Server update waiting screen: " + action);
                    if (scenario is "server-update-stop" or "death-stop" && clock.Timestamp >= 2000 && stopIndex < 0)
                        StopAtBoundary();
                }
                if (overlayScenario && overlayReturnAt.HasValue && clock.Timestamp < overlayReturnAt.Value)
                    foreach (var action in input.Events.Skip(recoveryInputStart).Where(action => action is not "release" and not "up"))
                        inputViolations.Add("Open menu during recovery: " + action);
                if (idleScenario && clock.Timestamp < unavailableUntil)
                    foreach (var action in input.Events.Where(action => action is not "release" and not "move" and not "mouse:8" and not "mouse:16"))
                        inputViolations.Add("Unavailable gameplay: " + action);
                if (stopDuring == MacroState.Stopped && interrupted && desktop.Activations >= 2 && stopIndex < 0)
                    StopAtBoundary();
                if (desktop.Window == IntPtr.Zero)
                {
                    // Window absence cannot send gameplay input, even when Start is persistent.
                    foreach (var action in input.Events.Skip(missingInputIndex).Where(action => action is not "release" and not "up"))
                        inputViolations.Add("Missing window: " + action);
                    if (clock.Timestamp >= returnWindowAt)
                    { desktop.Window = (IntPtr)100; windowReturned = true; }
                }
                if (!aquariumSceneScenario && engine.CurrentState == MacroState.Casting && sawPostCatch)
                {
                    if (resetScenario && !statsReset)
                    {
                        beforeReset = engine.TotalCatches + engine.UnknownCatches;
                        engine.ResetStats(); statsReset = true;
                        afterReset = engine.TotalCatches + engine.UnknownCatches;
                        sawPostCatch = false; reelStart = lureStart = 0;
                    }
                    else if (workflowScenario && engine.TotalCatches < 2 && scenario != "aquarium-scene-unknown")
                    { sawPostCatch = false; reelStart = lureStart = 0; }
                    else { nextCast = true; engine.Stop(); }
                }
                if (clock.Timestamp > deadline) engine.Stop(); // Bounded failure, not a passing timeout.
            };
            engine.Start();
            var firstWorker = engine.Completion;
            engine.Start();
            Assert.Same(firstWorker, engine.Completion); // Repeated Start cannot schedule a competing worker.
            // The stuck-panel case intentionally advances two minutes of virtual
            // time. This wall-clock limit is only a host hang guard; the virtual
            // deadline and all input/outcome assertions below remain unchanged.
            var hostWait = HostTimeout.Seconds(scenario == "aquarium-stuck" ? 90 : 30);
            try { await engine.Completion.WaitAsync(hostWait); }
            finally { engine.Stop(); }
            // Assert outside callbacks: worker recovery intentionally catches callback exceptions.
            Assert.Empty(inputViolations);
            if (!workflowScenario)
                Assert.DoesNotContain(input.KeyEdges, edge => edge.Flags == 0 &&
                    edge.Key is 0x57 or 0x41 or 0x53 or 0x44 or 0x20 or 0x25 or 0x26 or 0x27 or 0x28);
            if (scenario == "recovery-budget")
            {
                Assert.Null(engine.PauseReason);
                Assert.NotNull(cooldownStarted);
                Assert.True(clock.Timestamp - cooldownStarted.Value >= 60000);
                Assert.True(nextCast && sawPostCatch);
                Assert.Equal(1, engine.TotalCatches);
                Assert.Equal(3, engine.WatchdogRecoveryCount);
                Assert.False(input.Held);
                Assert.Empty(input.HeldKeys);
                Assert.DoesNotContain(input.KeyEdges, edge => edge.Key == 27 && edge.Flags == 0);
                return;
            }
            if (aquariumSceneScenario)
            {
                Assert.Null(engine.PauseReason);
                Assert.True(nextCast);
                Assert.Equal(1, workflowAttempts);
                Assert.Equal(catchVisible ? 1 : 0, engine.TotalCatches);
                Assert.Equal(catchVisible ? 0 : 1, engine.UnknownCatches);
                Assert.False(input.Held);
                Assert.Empty(input.HeldKeys);
                return;
            }
            if (scenario == "aquarium-stuck")
            {
                Assert.Null(engine.PauseReason);
                Assert.True(clock.Timestamp >= deadline); // Remained requested until the test explicitly stopped it.
                Assert.False(engine.IsRunning);
                Assert.False(input.Held);
                Assert.Empty(input.HeldKeys);
                Assert.Equal(1, engine.TotalCatches);
                Assert.Equal(1, workflowAttempts);
                Assert.False(nextCast);
                return;
            }
            Assert.Null(engine.PauseReason);
            if (idleScenario)
            {
                Assert.True(clock.Timestamp >= unavailableUntil);
                var pulses = input.MouseEdges.Where(edge => edge.Flags == (int)Win32.MOUSEEVENTF_RIGHTDOWN).ToArray();
                if (scenario == "idle-disabled") Assert.Empty(pulses);
                else
                {
                    Assert.InRange(pulses.Length, 12, 14);
                    Assert.Equal(pulses.Length, input.MouseEdges.Count(edge => edge.Flags == (int)Win32.MOUSEEVENTF_RIGHTUP));
                    for (int i = 1; i < pulses.Length; i++) Assert.InRange(pulses[i].At - pulses[i-1].At, 120000, 131000);
                }
                Assert.False(engine.IsRunning);
                Assert.False(input.Held);
                Assert.Empty(input.HeldKeys);
                Assert.Equal(1, engine.TotalCatches);
                Assert.True(nextCast && sawReel);
                return;
            }
            if (reconnectScenario)
            {
                Assert.True(reconnectCaptures >= 2);
                Assert.Equal(chainScenario ? 2 : scenario is "reconnect-stale" or "continue-stale" ? 0 : scenario == "reconnect-retry" ? 3 : scenario == "continue-retry" ? 4 : 1, reconnectClicks.Count);
                if (chainScenario)
                {
                    Assert.Equal(new[] { "Reconnect", "Continue" }, chainActions);
                    Assert.True(reconnectClicks[1] >= chainContinueAt);
                    if (scenario == "reconnect-chain-focus") Assert.True(desktop.Activations >= 3);
                }
                else for (int i = 1; i < reconnectClicks.Count; i++) Assert.True(reconnectClicks[i] - reconnectClicks[i-1] >= (continueScenario ? 2000 : 10000));
            }
            if (updateScenario)
            {
                if (deathScenario) Assert.True(deathStatusObserved, "Death must be explained rather than reported as generic loading");
                Assert.True(updateFrames > 1, "The recorded update screen must actually be observed repeatedly");
                Assert.True(updateWaits > 1, "The worker must retain Start through repeated waits");
                if (scenario is "server-update" or "death-wait") Assert.True(clock.Timestamp >= unavailableUntil);
            }
            if (recordingScenario)
            {
                await Task.Run(engine.Dispose).WaitAsync(TimeSpan.FromSeconds(10));
                Assert.False(engine.Recorder.IsRecording);
                Assert.False(input.Held); Assert.Empty(input.HeldKeys);
                if (scenario == "recording-disabled") Assert.False(Directory.Exists(recordingDirectory));
                else if (scenario == "recording-storage-failure") Assert.False(string.IsNullOrWhiteSpace(engine.Recorder.LastError));
                else
                {
                    Assert.Null(engine.Recorder.LastError);
                    string session = Assert.Single(Directory.GetDirectories(recordingDirectory!, "session_*"));
                    using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "manifest.json")));
                    Assert.Equal(Desktop.Width, manifest.RootElement.GetProperty("Width").GetInt32());
                    using var completion = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "completed.json")));
                    Assert.Equal("Stopped", completion.RootElement.GetProperty("Outcome").GetString());
                    Assert.Equal("Requested", completion.RootElement.GetProperty("Statistics").GetProperty("StopSource").GetString());
                    Assert.Equal("Requested", engine.LastStopSource); // Dispose must preserve the initiating request.
                    if (deathScenario)
                    {
                        var incidents = Directory.GetFiles(session, "incidents*.jsonl").SelectMany(File.ReadLines)
                            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
                        Assert.Single(incidents, row => row.GetProperty("Kind").GetString() == "death-detected");
                    }
                    Assert.Equal(resetScenario && catchVisible ? 2 : engine.TotalCatches, completion.RootElement.GetProperty("Statistics").GetProperty("TotalCatches").GetInt32());
                    if (resetScenario)
                    {
                        Assert.True(statsReset);
                        Assert.Equal(1, beforeReset); Assert.Equal(0, afterReset);
                        Assert.Equal(catchVisible ? 0 : 2, completion.RootElement.GetProperty("Statistics").GetProperty("UnknownCatches").GetInt32());
                        Assert.True(completion.RootElement.GetProperty("Statistics").GetProperty("SessionUptimeSeconds").GetDouble() > 0);
                    }
                    if (scenario == "recording-pressure")
                    {
                        Assert.True(pressureInjected);
                        Assert.True(completion.RootElement.GetProperty("DroppedEntries").GetInt64() >= 1);
                    }
                    using var index = JsonDocument.Parse(File.ReadAllText(Path.Combine(session, "frame-index.json")));
                    Assert.NotEmpty(index.RootElement.EnumerateArray());
                    foreach (var row in index.RootElement.EnumerateArray())
                    {
                        using var saved = Cv2.ImRead(Path.Combine(session, row.GetProperty("File").GetString()!));
                        Assert.False(saved.Empty());
                    }
                    if (scenario == "recording-recovery")
                    {
                        string journal = string.Join("\n", Directory.GetFiles(session, "*.jsonl").Select(File.ReadAllText));
                        Assert.Contains("recovery-context", journal);
                        Assert.Contains("fishing-retry", journal);
                    }
                }
            }
            if (scenario == "queued-timeout")
            {
                Assert.True(stopQueued && sawLure);
                Assert.False(sawReel);
                Assert.Equal("Queued stop after cycle timeout", engine.LastStopSource);
                Assert.Equal(0, engine.WatchdogRecoveryCount);
                Assert.False(engine.IsRunning); Assert.False(input.Held);
                return;
            }
            if (queuedCycle)
            {
                Assert.True(stopQueued && sawPostCatch);
                Assert.Equal("Queued stop after catch", engine.LastStopSource);
                Assert.False(nextCast); // The queued stop must end before another cast.
                Assert.Equal(1, engine.TotalCatches);
                Assert.False(engine.IsStopQueued);
                Assert.False(input.Held);
                run++;
                sawLure = sawReel = sawPostCatch = nextCast = false;
                reelStart = 0;
                deadline = clock.Timestamp + 20000;
                engine.IsStopQueued = true; // Stale queued intent cannot leak into Start.
                engine.Start();
                try { await engine.Completion.WaitAsync(HostTimeout.Seconds(30)); }
                catch (TimeoutException ex)
                { throw new Exception($"Restart stuck: {engine.CurrentState}; clock={clock.Timestamp}; action={lastAction}; held={input.Held}; counts={engine.TotalCatches}/{engine.UnknownCatches}", ex); }
                finally { engine.Stop(); }
                Assert.Null(engine.PauseReason);
                Assert.Equal("Requested", engine.LastStopSource); // Previous run's queued reason must not leak.
            }
            if (stopDuring.HasValue || scenario is "queued-force" or "stop-shake" or "visual-shake-stop" or "server-update-stop" or "death-stop" or "reconnect-stop" or "continue-stop" or "reconnect-chain-stop" || workflowStop)
            {
                Assert.True(stopIndex >= 0, "Requested Stop boundary was never reached");
                Assert.All(input.Events.Skip(stopIndex), action => Assert.True(action is "release" or "up" || action.EndsWith(":2"), action));
                Assert.False(engine.IsRunning); Assert.False(input.Held);
                if (scenario == "visual-shake-stop") Assert.Single(input.RelativeMoves, move => move.Held);
                if (workflowStop)
                {
                    Assert.Equal(1, workflowAttempts); Assert.Equal(1, postCatchPresses);
                    Assert.Equal(ActionOutcome.Unknown, aquariumScenario ? engine.LastAquariumOutcome : engine.LastCrateOutcome);
                    Assert.Empty(input.HeldKeys);
                }
                if (scenario == "stop-shake")
                {
                    Assert.Single(input.KeyEdges, edge => edge.Key == 220 && edge.Flags == 0);
                    Assert.Single(input.KeyEdges, edge => edge.Key == 220 && edge.Flags == Win32.KEYEVENTF_KEYUP);
                    Assert.DoesNotContain(input.KeyEdges, edge => edge.Key == 13 && edge.Flags == 0);
                }
                return;
            }
            Assert.True(sawLure && sawReel && sawPostCatch && nextCast, $"States: {string.Join(',', states)}; clock={clock.Timestamp}; action={lastAction}");
            if (scenario != "minimize") Assert.Equal(0, desktop.Restores);
            if (scenario == "cyan-reel") Assert.True(cyanReelPresses > 0, "The worker must control the cyan bar, not merely wait for the replay catch.");
            if (scenario is "glorp-avatar-catch" or "glorp-raven-catch") Assert.Equal(0, engine.WatchdogRecoveryCount);
            if (scenario == "idle-pinned")
            {
                Assert.NotEmpty(heartbeatTargets);
                Assert.All(heartbeatTargets, point => Assert.False(desktop.MacroCoversPoint!(point),
                    "Anti-idle must not right-click the pinned dashboard."));
            }
            Assert.Equal(catchVisible ? (workflowScenario ? 2 : run) : 0, engine.TotalCatches);
            Assert.Equal(scenario == "lost-fish" ? 0 : !catchVisible || stallScenario || scenario == "missing-needle" ? 1 : 0, engine.UnknownCatches);
            Assert.Equal(scenario == "lost-fish" ? 1 : 0, engine.TotalFails);
            if (scenario == "lost-fish")
            {
                Assert.Equal(0, engine.CurrentStreak);
                Assert.True(SpinWait.SpinUntil(() => engine.MissedFish.Load().Any(m => m.Confirmed), 20000), "The lost fish must be in the missed fish log.");
                Assert.Equal(0, engine.WinRate);
                Assert.DoesNotContain("100", engine.WinRateDisplay);
            }
            Assert.False(engine.IsRunning); Assert.False(input.Held);
            Assert.Empty(input.HeldKeys);
            if (rejectScenario)
            {
                Assert.Equal(scenario == "reject-up-twice" ? 2 : 1, input.Rejections);
                Assert.Equal(0, input.RejectRemaining);
                if (scenario is "reject-right-down" or "reject-right-up")
                    Assert.Contains(input.MouseEdges, edge => edge.Flags == (int)Win32.MOUSEEVENTF_RIGHTDOWN);
            }
            Assert.Contains("down", input.Events); Assert.Contains("up", input.Events);
            if (interrupt) { Assert.True(interrupted); Assert.True(captureInterrupted); Assert.True(desktop.Activations >= 4); }
            if (scenario is "resize" or "dpi")
            {
                Assert.True(windowChanged); Assert.Equal(0, prematureCasts);
                var recoveredInput = input.Events.Skip(geometryInputStart).ToList();
                int firstPress = recoveredInput.IndexOf("down");
                Assert.True(firstPress >= 0);
                Assert.Contains("move", recoveredInput.Take(firstPress));
            }
            if (stallScenario) { Assert.True(recoveredStall); Assert.Equal(1, engine.WatchdogRecoveryCount); }
            if (scenario == "missing-needle")
            {
                Assert.True(recoveredStall);
                Assert.Equal(1, engine.WatchdogRecoveryCount);
                Assert.True(rodToggleCount >= 2, "Missing needle recovery must reset the rod before resuming fishing.");
                Assert.True(clock.Timestamp < 20000, "Recovery must not wait for the 35-second reel timeout.");
            }
            if (workflowScenario)
            {
                Assert.Equal(1, workflowAttempts); // Unavailable optional actions are skipped for the rest of this session.
                Assert.Equal(ActionOutcome.Unknown, aquariumScenario ? engine.LastAquariumOutcome : engine.LastCrateOutcome);
                Assert.Equal(aquariumCleanupScenario ? (scenario == "aquarium-focus-after-open" ? 2 : scenario == "aquarium-claim-fails" || aquariumSceneScenario ? 4 : 3) :
                    overlayScenario && aquariumScenario ? 3 :
                    // The search field, and once beside it when the inventory does not close.
                    scenario is "crates-unconfirmed" or "crates-overlay" ? 2 : unconfirmedWorkflow && !workflowInputError ? 1 : 0, postCatchPresses);
                if (scenario == "aquarium-close-rejected") Assert.Equal(1, input.Rejections);
                if (aquariumCleanupScenario)
                {
                    Assert.Equal(DateTime.MinValue, engine.Config.LastAquariumClaimUtc);
                    Assert.Null(engine.PauseReason);
                }
                if (workflowInputError) Assert.Equal(1, input.Rejections);
                if (aquariumScenario || !unconfirmedWorkflow || workflowInputError) Assert.Empty(input.KeyEdges);
                else Assert.Equal(input.KeyEdges.Count(e => e.Flags == 0), input.KeyEdges.Count(e => e.Flags == Win32.KEYEVENTF_KEYUP));
                if (overlayScenario)
                {
                    Assert.NotNull(overlayReturnAt); Assert.True(overlayReturned);
                    Assert.True(clock.Timestamp >= overlayReturnAt.Value);
                }
                if (scenario == "crates-unavailable") Assert.Contains("missing", engine.LastCrateEvidence!);
                if (scenario == "crates-unconfirmed") Assert.Contains("search text was not confirmed", engine.LastCrateEvidence!);
            }
            if (retryScenario)
            {
                Assert.True(rodSelected);
                Assert.True(rodToggleCount >= 2, "Recovery must actually unequip and re-equip, not only increment a retry counter.");
                Assert.Equal(scenario == "recovery-budget" ? 3 : 1, engine.WatchdogRecoveryCount);
                if (scenario == "recovery-budget")
                { Assert.NotNull(cooldownStarted); Assert.True(clock.Timestamp - cooldownStarted.Value >= 5000); }
            }
            if (scenario == "missed-meter-delayed-bite")
            {
                Assert.True(sawLure && sawReel && sawPostCatch);
                Assert.Equal(0, engine.WatchdogRecoveryCount);
                Assert.DoesNotContain(input.KeyEdges, edge => edge.Key == 0x1B && edge.Flags == 0);
                Assert.Equal(1, castPresses);
            }
            if (scenario is "missing-start" or "replace-window") Assert.True(windowReturned);
            if (scenario == "minimize") { Assert.True(windowInterrupted); Assert.True(desktop.Restores > 0); Assert.False(desktop.Minimized); }
            if (shakeScenario)
            {
                if (scenario == "navigation-shake")
                {
                    foreach (byte key in new byte[] { 220, 13 })
                    {
                        int downs = input.KeyEdges.Count(edge => edge.Key == key && edge.Flags == 0);
                        Assert.True(downs > 0);
                        Assert.Equal(downs, input.KeyEdges.Count(edge => edge.Key == key && edge.Flags == Win32.KEYEVENTF_KEYUP));
                    }
                }
                else Assert.Empty(input.KeyEdges);
                if (scenario == "visual-shake")
                {
                    Assert.True(shakePresses.Count >= 2, "Repeated clicks on the same shake target must each move the mouse.");
                    Assert.Equal(shakePresses.Count * 6, input.RelativeMoves.Count);
                    foreach (var moves in input.RelativeMoves.Chunk(6))
                    {
                        Assert.Equal(new[] { (3,2,false), (-3,-2,false), (-2,2,false), (2,-2,false), (1,0,true), (-1,0,true) },
                            moves.Select(move => (move.X,move.Y,move.Held)).ToArray());
                        for (int i = 1; i < moves.Length; i++) Assert.True(moves[i].At > moves[i-1].At, "Relative motion must be separated for hover processing.");
                    }
                    Assert.All(shakePresses, point => {
                        Assert.InRange(Math.Abs(point.X - Desktop.Width/2), 0, 5);
                        Assert.InRange(Math.Abs(point.Y - (650 + shake.Height/2)), 0, 5);
                    });
                }
                else Assert.Empty(shakePresses);
            }

        }
    }
}
