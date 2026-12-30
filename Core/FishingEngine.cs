using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OpenCvSharp;
using FischMacroCS.Capture;
using FischMacroCS.Native;
using FischMacroCS.Vision;

namespace FischMacroCS.Core;

public enum MacroState
{
    Stopped,
    Casting,
    Luring,
    Reeling,
    PostCatch,
    HarpoonAssist
}

public class TelemetryData : IDisposable
{
    // timing-only begin
    public double CaptureLatencyMs { get; set; }
    public double DetectionLatencyMs { get; set; }
    public double FamilyProbeLatencyMs { get; set; }
    public string DetectorPath { get; set; } = "AGY";
    public long ObservationTimestampTicks { get; set; }
    public long DecisionTimestampTicks { get; set; }
    // timing-only end
    public MacroState State { get; set; }
    public string Action { get; set; } = "";
    public int BarLeft { get; set; }
    public int BarRight { get; set; }
    public double BarCenter { get; set; }
    public int BarWidth { get; set; }
    public int FishX { get; set; }
    public double Error { get; set; }
    public double? ObservedBarCenter { get; set; }
    public int? ObservedFishX { get; set; }
    public double? ControlFishX { get; set; }
    public double? ControlBarCenter { get; set; }
    public double? ControlBarVelocity { get; set; }
    public double ObservationAgeMs { get; set; }
    public double BarVelocity { get; set; }
    public double FishVelocity { get; set; }
    public double RodPullAccel { get; set; }
    public double LoopLatencyMs { get; set; }
    public double VisionLatencyMs { get; set; }
    public bool IsMouseDown { get; set; }
    public Mat? AnnotatedFrame { get; set; }

    // Session Analytics
    public int TotalCatches { get; set; }
    public int TotalFails { get; set; }
    public int CurrentStreak { get; set; }
    public double SessionUptimeSeconds { get; set; }
    public double CatchesPerHour { get; set; }
    public double WinRate { get; set; }
    public int AntiAfkCount { get; set; }

    // Tool & Rod Vision Status
    public bool IsRodEquipped { get; set; } = false;
    public string RodStatusText { get; set; } = "ROD: STANDBY";

    // Autonomous Self-Healing Watchdog Status
    public int WatchdogRecoveryCount { get; set; } = 0;
    public bool IsWatchdogActive { get; set; } = true;
    public string WatchdogStatusText { get; set; } = "WATCHDOG: ARMED";

    public void Dispose()
    {
        AnnotatedFrame?.Dispose();
        AnnotatedFrame = null;
    }
}

public class FishingEngine : IDisposable
{
    public Settings Config { get; set; }
    public MacroState CurrentState { get; private set; } = MacroState.Stopped;
    public bool IsRunning => CurrentState != MacroState.Stopped;
    private volatile bool _harpoonAssist;
    /// <summary>The player aims and fires; only verified PULL! and CURSE! buttons are clicked.</summary>
    public bool IsHarpoonAssist => IsRunning && _harpoonAssist;

    public event Action<TelemetryData>? OnTelemetry;
    /// <summary>Raised once when casts are being released by the timer because the power meter can't be read.</summary>
    public event Action? OnCastTimerFallback;
    private readonly CastTimerNotice _castTimerNotice = new();

    private readonly IFrameSource _capture;
    private readonly IFrameSource _shakeCapture;
    private readonly VisionProcessor _vision = new();
    private readonly FlightRecorder _recorder;

    public FlightRecorder Recorder => _recorder;
    public double EstimatedRodPull => _estRodPullAccel;

    public string? LastCastReplicationDir { get; private set; }
    public string? LastAquariumReplicationDir { get; private set; }
    private volatile bool _isStopQueued;
    private volatile bool _cycleStarted;
    public bool IsStopQueued { get => _isStopQueued; set => _isStopQueued = value; }
    public bool TryQueueStopAfterCycle()
    {
        lock (_lifecycle)
        {
            // Harpoon Assist has no fishing cycle to finish: the first press stops it.
            if (!IsRunning || IsStopQueued || _harpoonAssist) return false;
            IsStopQueued = true;
            _recorder.RecordEvent("stop-queued", new { State = CurrentState.ToString() });
            SessionLogger.Instance.Log("STOP", $"Stop queued during {CurrentState}; finishing the current cycle.");
            return true;
        }
    }
    public string? LastStopSource { get; private set; }

    // Feature 1: Session Analytics & Catch Tracking
    public int TotalCatches { get; private set; } = 0;
    public int TotalFails { get; private set; } = 0;
    public int CurrentStreak { get; private set; } = 0;
    public int WatchdogRecoveryCount { get; private set; } = 0;
    private readonly Stopwatch _sessionStopwatch = new();
    private readonly object _statistics = new();
    // Worker-owned cumulative counters are never reset by the display's Reset button.
    private int _lifetimeCatches, _lifetimeFails, _lifetimeUnknown, _lifetimeRecoveries;
    private bool _lastKnownRodEquipped = false;
    private bool _lastHotbarGeometryConfirmed;
    private string _lastKnownRodStatus = "ROD: STANDBY";
    private bool _catchBannerSeen = false;
    private int _catchBannerFrames;
    private readonly FreshFailureEvidence _failureEvidence;
    private long _lastFailureCheckTicks;
    private bool _catchFailureSeen;
    // A fish that got away, until its name can be read from the chat.
    private (DateTime Time, bool Confirmed)? _missedFish;
    private Mat? _missedFishBanner;
    private long _fightEnd;
    private double _fightMs;
    private int _fightReels;
    private string _fightReel = "";
    internal MissedFishLog MissedFish { get; } = new();
    private ReelHoldRecovery? _holdRecovery;
    private readonly MissingNeedleRecovery _missingNeedleRecovery = new();
    private readonly ReelProgressWatch _reelProgressWatch;
    private long? _lastReelProgressCheck;
    private int _readyHotbarFrames;

    // Feature 6: Autonomous Self-Healing Watchdog
    private long _lastProgressTicks = 0;
    private long _lastProductiveCatchTicks;
    private long? _lastUnproductiveReport;

    private void CheckProductiveDeadline()
    {
        if (_clock.ElapsedMilliseconds(_lastProductiveCatchTicks) < 10 * 60 * 1000) return;
        if (_lastUnproductiveReport.HasValue && _clock.ElapsedMilliseconds(_lastUnproductiveReport.Value) < 60000) return;
        _lastUnproductiveReport = _clock.Timestamp;
        _recorder.RecordEvent("recovery-outcome", new { Reason = "No confirmed catch for ten minutes; recovery remains active", Outcome = "Unknown" });
        SessionLogger.Instance.Log("WATCHDOG", "No confirmed catch for ten minutes; continuing paced recovery.");
    }
    private readonly object _recoveryLock = new();
    private bool _isRecovering = false;
    private readonly AutomationCoordinator _coordinator = new();
    private readonly object _lifecycle = new();
    private bool _disposed;
    private readonly IClock _clock;
    private readonly GameDesktop _desktop;
    private readonly string _workflowTemplateDirectory;
    private readonly bool _useBundledWorkflowTemplates;
    public Task Completion => _workerTask ?? Task.CompletedTask;
    private readonly IInputSink _input;
    private readonly RecoveryBudget _recoveryBudget;
    private readonly FishingViewGuard _fishingView = new();
    private readonly FishingViewSafety _viewSafety;
    // Saved view of the last place a catch was confirmed; kept for the whole Start.
    private readonly HomeSpotAnchor _homeSpot = new();
    private readonly PositionReturnPlanner _positionReturn = new();
    private readonly PositionDriftMonitor _positionDrift = new();
    private bool _homeCheckDue;
    private const int PositionSettleMs = 400;
    private readonly VisionProcessor _viewReelVision = new();
    private long _lastViewCheck;
    private bool _viewChecked;
    private CatchOutcomeTracker _catchOutcome = new();
    private CancellationToken _operationCancellation;
    private CancellationTokenSource? _manualCancellation;
    private CancellationTokenSource? _tailCancellation;
    private IntPtr _activeWindow;
    private Win32.RECT _activeGeometry;
    private uint _activeDpi;
    private int _recordingStartCatches, _recordingStartFails, _recordingStartUnknown;
    private long _recordingStarted;
    private int _recordingStartRecoveries;
    public string? PauseReason { get; private set; }
    public int UnknownCatches { get; private set; }
    public ActionOutcome LastAquariumOutcome { get; private set; }
    public string? LastAquariumEvidence { get; private set; }
    public ActionOutcome LastCrateOutcome { get; private set; }
    public string? LastCrateEvidence { get; private set; }
    /// <summary>Crates and items of the last run, however it ended. Null when it opened nothing.</summary>
    public string? LastCrateSummary { get; private set; }

    private void ValidateGameplay()
    {
        _coordinator.ThrowIfCancelled();
        _operationCancellation.ThrowIfCancellationRequested();
        if (!_coordinator.IsOwner) throw new InvalidOperationException("Input must run on the coordinator.");
        if (_activeWindow == IntPtr.Zero || _desktop.IsIconic(_activeWindow) ||
            _desktop.GetForegroundWindow() != _activeWindow ||
            !_desktop.GetClientRect(_activeWindow, out var geometry) || geometry.Width <= 0 || geometry.Height <= 0)
            throw new GameplayInterruptedException("Roblox must be visible and focused with a valid capture.");
        if (geometry.Width != _activeGeometry.Width || geometry.Height != _activeGeometry.Height ||
            _desktop.GetDpiForWindow(_activeWindow) != _activeDpi)
            throw new GameplayInterruptedException("Window geometry changed; reacquiring the viewport is required.");
    }

    private void BeginGameplay(bool demonstration = false)
    {
        _deathContextRecorded = false;
        _coordinator.ThrowIfCancelled();
        _operationCancellation.ThrowIfCancellationRequested();
        (_activeWindow, _activeGeometry, _activeDpi) = GameplayStartup.Acquire(
            _desktop, _clock, _operationCancellation, _coordinator.ThrowIfCancelled);
        ValidateGameplay();
        _recordingStartCatches = _lifetimeCatches; _recordingStartFails = _lifetimeFails; _recordingStartUnknown = _lifetimeUnknown;
        _recordingStartRecoveries = _lifetimeRecoveries;
        _recordingStarted = _clock.Timestamp;
        if (Config.EnableRecording) _recorder.StartSession(_activeGeometry.Width, _activeGeometry.Height,
            new { Settings = Config, TotalCatches, TotalFails, UnknownCatches, SessionUptimeSeconds, Dpi = _activeDpi,
                Adaptation = Config.EnableAdaptiveRodDynamics ? BoundedRodEstimator.Load(AppDataPaths.FilePath("rod-profile.json"),
                    Config.RodProfile, _activeGeometry.Width, _activeGeometry.Height) : null }, demonstration: demonstration);
    }

    private void WaitForFishingRetry(string reason, int minimumDelayMs = 1000, bool newRecoveryCycle = false)
    {
        // A transient focus/geometry interruption does not finish a dispatched
        // cast. A queued stop still owes that cast its bite/reel/outcome.
        bool finishQueuedCycle = _cycleStarted && !newRecoveryCycle;
        _viewSafety.SuspendRecoveryAttempt();
        long retryStarted = _clock.Timestamp;
        long lastRecoveryEvidence = retryStarted;
        SessionLogger.Instance.Log("WATCHDOG", "Waiting to retry fishing: " + reason);
        _recorder.RecordEvent("fishing-retry", new { Reason = reason });
        _recoveryContextRecorded = false;
        FishingRetryWait.Wait(_clock, () =>
        {
            _coordinator.ThrowIfCancelled();
            CheckProductiveDeadline();
            var window = _desktop.FindRobloxWindow();
            return _afkRecovery.Poll(
                () => window != IntPtr.Zero && !_desktop.IsIconic(window) && _desktop.GetForegroundWindow() == window,
                () => { if (window != IntPtr.Zero) { if (_desktop.IsIconic(window)) _desktop.ShowWindowAsync(window, Win32.SW_RESTORE); _desktop.ForceSetForegroundWindow(window); } },
                () =>
                {
                    if (!_desktop.GetClientRect(window, out var geometry) || geometry.Width < 300 || geometry.Height < 200) return RecoveryView.Unknown;
                    _activeWindow = window; _activeGeometry = geometry; _activeDpi = _desktop.GetDpiForWindow(window);
                    return ObserveRecoveryView();
                }, TryReconnect, _operationCancellation, TryContinueLoading);
        }, () => { _input.ReleaseAll(); _isMouseDown = false; }, () =>
        {
            _coordinator.ThrowIfCancelled();
            if (IsStopQueued && !finishQueuedCycle) { Stop("Queued stop during recovery"); _operationCancellation.ThrowIfCancellationRequested(); }
            _input.ReleaseAll(); // Retry any up edges the OS previously rejected.
            if (_clock.ElapsedMilliseconds(lastRecoveryEvidence) >= 30000)
            {
                lastRecoveryEvidence = _clock.Timestamp;
                _recoveryContextRecorded = false;
                _recorder.RecordEvent("recovery-status", new { Status = _afkRecovery.Status,
                    WaitingMs = _clock.ElapsedMilliseconds(retryStarted), Reason = reason });
            }
            var telemetry = new TelemetryData { State = CurrentState, Action = _afkRecovery.Status + ": " + reason };
            PopulateTelemetryStats(telemetry);
            telemetry.WatchdogStatusText = "WATCHDOG: WAITING TO RETRY";
            if (OnTelemetry != null) OnTelemetry(telemetry); else telemetry.Dispose();
        }, _operationCancellation, finishQueuedCycle && IsStopQueued ? Math.Min(minimumDelayMs, 200) : minimumDelayMs);
        // A visible window alone is not progress. Only verified gameplay exits this wait.
        _lastProgressTicks = _clock.Timestamp;
        if (newRecoveryCycle) _viewSafety.BeginRetryCycle();
        if (_viewSafety.ResumeAfterRecovery(Config.CastHoldMs + Config.PostCastDelayMs +
                (long)Config.LureTimeoutMs + Config.ReelTimeoutMs + Config.PostCatchDelayMs + 10000))
            _recorder.RecordEvent("recovery-fishing-attempt", new { Evidence = "Gameplay reacquired; one bounded fishing cycle allowed without changing the saved view" });
        if (!_recoveryResumedReel)
        {
            if (IsStopQueued && finishQueuedCycle)
            {
                // Releasing a held cast during focus loss can launch its bobber.
                // Watch that existing cast; do not recast or stop underneath it.
                if (CurrentState == MacroState.Casting)
                {
                    Transition(MacroState.Luring, "Finishing dispatched cast before queued stop");
                    _stateStartTime = retryStarted;
                }
                return;
            }
            Transition(MacroState.Casting, "Fishing context reacquired; checking for an active reel before casting");
        }
    }

    private void Delay(int milliseconds)
    {
        int remaining = Math.Max(0, milliseconds);
        do
        {
            ValidateGameplay();
            int slice = Math.Min(20, remaining);
            _clock.Delay(slice, _operationCancellation);
            remaining -= slice;
        } while (remaining > 0);
        ValidateGameplay();
    }

    private T RunManual<T>(Func<T> action, T interrupted, CancellationToken cancellation = default, bool demonstration = false)
    {
        if (IsRunning) return action();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        lock (_lifecycle)
        {
            if (_disposed) return interrupted;
            _manualCancellation = source;
        }
        _operationCancellation = source.Token;
        PauseReason = null;
        try { BeginGameplay(demonstration); return action(); }
        catch (OperationCanceledException) { return interrupted; }
        catch (GameplayInterruptedException ex) { PauseReason = ex.Message; return interrupted; }
        catch (Exception ex) { PauseReason = "Workflow interrupted: " + ex.Message; SessionLogger.Instance.LogError("Manual workflow", ex); return interrupted; }
        finally
        {
            _input.ReleaseAll(); _isMouseDown = false;
            _recorder.StopSession(PauseReason ?? "Manual workflow completed");
            lock (_lifecycle) _manualCancellation = null;
        }
    }

    private T RunQueued<T>(Func<T> action, T interrupted, CancellationToken cancellation = default, bool demonstration = false)
    {
        if (IsHarpoonAssist) return interrupted;
        try { return _coordinator.Enqueue(() => RunManual(action, interrupted, cancellation, demonstration)).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { return interrupted; }
        catch (ObjectDisposedException) { return interrupted; }
        catch (InvalidOperationException ex) { PauseReason = ex.Message; return interrupted; }
    }

    private void Pause(string reason)
    {
        PauseReason = reason;
        SessionLogger.Instance.Log("PAUSED", reason);
        Stop("Automation interruption");
    }

    public double SessionUptimeSeconds => _sessionStopwatch.Elapsed.TotalSeconds;
    public double CatchesPerHour => (SessionUptimeSeconds > 5) ? (TotalCatches * 3600.0 / SessionUptimeSeconds) : 0.0;
    public double WinRate => CatchStatistics.SuccessRate(TotalCatches, TotalFails, UnknownCatches);
    public string WinRateDisplay => CatchStatistics.Display(TotalCatches, TotalFails, UnknownCatches);
    public string OutcomeSummary => $"{TotalCatches} caught, {TotalFails} lost, {UnknownCatches} unconfirmed. Success rate includes all completed attempts.";

    public void ResetStats()
    {
        lock (_statistics)
        {
        _recorder.RecordEvent("statistics-reset", new { TotalCatches, TotalFails, UnknownCatches, SessionUptimeSeconds });
        TotalCatches = 0;
        TotalFails = 0;
        UnknownCatches = 0;
        CurrentStreak = 0;
        WatchdogRecoveryCount = 0;
        bool timing = _sessionStopwatch.IsRunning;
        _sessionStopwatch.Reset();
        if (timing) _sessionStopwatch.Start();
        }
    }

    // Periodic input heartbeat; OS delivery does not prove game acceptance.
    private int _antiAfkCount = 0;
    private readonly AntiIdleHeartbeat _heartbeat;
    private readonly AfkRecovery _afkRecovery;
    private bool _recoveryResumedReel;
    private bool _recoveryContextRecorded;
    private bool _deathContextRecorded;

    private RecoveryView ObserveRecoveryView()
    {
        _recoveryResumedReel = false;
        CheckAntiAfkHeartbeat();
        int h = _activeGeometry.Height, w = _activeGeometry.Width;
        int roiW = Math.Min(w, (int)(h * .62)), roiH = Math.Min(h, (int)(h * .40));
        int x = (w-roiW)/2, y = (h-roiH)/2;
        using var frame = _shakeCapture.CaptureClientRegion(_activeWindow, x, y, roiW, roiH);
        if (frame == null || frame.Empty()) return RecoveryView.Unknown;
        if (!_recoveryContextRecorded)
        {
            _recorder.RecordEvent("recovery-context", new { Status = "Gameplay unavailable", Outcome = ActionOutcome.Unknown });
            if (_recorder.IsRecording)
            {
                using var context = _shakeCapture.CaptureClientRegion(_activeWindow, 0, 0, w, h);
            }
            _recoveryContextRecorded = true;
        }
        // Retain central context while waiting, including update/disconnect screens.
        if (DeathScreenDetector.IsDeathScreen(frame, h))
        {
            if (!_deathContextRecorded)
                _recorder.RecordEvent("death-detected", new { Status = "Waiting for gameplay; fishing location must be restored" });
            _deathContextRecorded = true;
            return RecoveryView.Death;
        }
        _deathContextRecorded = false;
        if (DisconnectDetector.TryFindReconnect(frame, h, out _)) return RecoveryView.Reconnect;
        if (ContinueScreenDetector.IsContinueScreen(frame, h)) return RecoveryView.Continue;
        if (_aquariumCleanupPending && !TryCleanupAquarium()) return RecoveryView.Unknown;
        if (TryResumeVisibleReel()) { _recoveryResumedReel = true; return RecoveryView.Gameplay; }
        bool equipped = IsRodEquipped(_activeWindow, w, h);
        if (equipped || _lastHotbarGeometryConfirmed) return RecoveryView.Gameplay;
        // A rendered window can still be a blank rejoin/loading screen.
        // Require gameplay evidence before allowing equipment inputs.
        return RecoveryView.Loading;
    }

    private int _aquariumCleanupAttempts;
    private bool TryCleanupAquarium()
    {
        int retryDelay = _aquariumCleanupAttempts >= 6 ? 60000 : 5000;
        if (_lastAquariumCleanup.HasValue && _clock.ElapsedMilliseconds(_lastAquariumCleanup.Value) < retryDelay) return false;
        _lastAquariumCleanup = _clock.Timestamp;
        _aquariumCleanupAttempts = Math.Min(6, _aquariumCleanupAttempts + 1);
        try
        {
            using var vision = new TemplateWorkflowVision(_workflowTemplateDirectory, _useBundledWorkflowTemplates);
            var result = AquariumWorkflow.ClosePanel(_clock, vision, () =>
            {
                ValidateGameplay();
                return _capture.CaptureClientRegion(_activeWindow, 0, 0, _activeGeometry.Width, _activeGeometry.Height);
            }, Delay, point =>
            {
                ValidateGameplay();
                var screen = new Win32.POINT { X = point.X, Y = point.Y };
                if (!_desktop.ClientToScreen(_activeWindow, ref screen)) throw new GameplayInterruptedException("Aquarium cleanup coordinate conversion failed.");
                _input.SendHardwareClick(screen.X, screen.Y, window: _activeWindow);
            }, _operationCancellation);
            _recorder.RecordEvent("aquarium-cleanup", result);
            _aquariumCleanupPending = result.Outcome != ActionOutcome.ConfirmedSuccess;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            // Optional reward cleanup must not clear the user's persistent fishing request.
            SessionLogger.Instance.Log("AQUARIUM", "Cleanup will retry: " + ex.Message);
        }
        if (!_aquariumCleanupPending) _aquariumCleanupAttempts = 0;
        return !_aquariumCleanupPending;
    }

    private void TryReconnect()
    {
        ValidateGameplay();
        int h = _activeGeometry.Height, w = _activeGeometry.Width;
        int rw = Math.Min(w, (int)(h * .62)), rh = Math.Min(h, (int)(h * .40));
        int x = (w - rw) / 2, y = (h - rh) / 2;
        // Never click coordinates cached by the preceding observation: the dialog
        // may already have closed, changed, or started loading.
        using var frame = _shakeCapture.CaptureClientRegion(_activeWindow, x, y, rw, rh);
        if (frame == null || !DisconnectDetector.TryFindReconnect(frame, h, out var target, out var action)) return;
        var snapped = _vision.DynamicUISnapWithStatus(frame, target.X, target.Y,
            VisionProcessor.UIColorType.WhiteButton, Math.Max(12, (int)(h * .035)));
        if (!snapped.Found || Math.Abs(snapped.Pt.X - target.X) > h * .015 || Math.Abs(snapped.Pt.Y - target.Y) > h * .015) return;
        ValidateGameplay();
        var point = new Point(x + snapped.Pt.X, y + snapped.Pt.Y);
        var screen = new Win32.POINT { X = point.X, Y = point.Y };
        if (!_desktop.ClientToScreen(_activeWindow, ref screen)) throw new GameplayInterruptedException("Reconnect coordinate conversion failed.");
        _recorder.RecordEvent("reconnect-attempt", new { Action = action, X = point.X, Y = point.Y });
        _input.SendHardwareClick(screen.X, screen.Y, point.X, point.Y, _activeWindow);
        // A delivered click is not recovery: AfkRecovery keeps waiting for gameplay.
    }

    private void TryContinueLoading()
    {
        ValidateGameplay();
        int h = _activeGeometry.Height, w = _activeGeometry.Width;
        int rw = Math.Min(w, (int)(h * .62)), rh = Math.Min(h, (int)(h * .40));
        int x = (w-rw)/2, y = (h-rh)/2;
        using var frame = _shakeCapture.CaptureClientRegion(_activeWindow, x, y, rw, rh);
        if (frame == null || !ContinueScreenDetector.TryFindPrompt(frame, h, out var bounds)) return;
        using var prompt = new Mat(frame, bounds);
        var snapped = _vision.DynamicUISnapWithStatus(prompt, prompt.Width/2, prompt.Height/2,
            VisionProcessor.UIColorType.WhiteText, Math.Max(12, (int)(h * .02)));
        if (!snapped.Found || !new Rect(0,0,prompt.Width,prompt.Height).Contains(snapped.Pt)) return;
        ValidateGameplay();
        var point = new Point(x + bounds.X + snapped.Pt.X, y + bounds.Y + snapped.Pt.Y);
        var screen = new Win32.POINT { X = point.X, Y = point.Y };
        if (!_desktop.ClientToScreen(_activeWindow, ref screen)) throw new GameplayInterruptedException("Continue coordinate conversion failed.");
        _recorder.RecordEvent("continue-loading", new { X = point.X, Y = point.Y });
        // Live probes accepted clicking this prompt but ignored Enter and Space.
        // The next recovery observation must still verify gameplay before casting.
        _input.SendHardwareClick(screen.X, screen.Y, point.X, point.Y, _activeWindow);
    }

    private void SendShakeClick(int screenX, int screenY, int clientX, int clientY, IntPtr window)
    {
        // Preserve the native helper's relative hover motion through the guarded sink.
        // Absolute moves alone can leave a stationary shake target unresponsive.
        _input.SendHardwareMouseMove(screenX, screenY, clientX, clientY, window);
        _input.SendRelativeMove(3, 2); Delay(10);
        _input.SendRelativeMove(-3, -2); Delay(10);
        _input.SendRelativeMove(-2, 2); Delay(10);
        _input.SendRelativeMove(2, -2); Delay(15);
        _input.SendHardwareMouseMove(screenX, screenY, clientX, clientY, window);
        _input.SendHardwareMouseDown(screenX, screenY, clientX, clientY, window);
        try
        {
            Delay(20);
            _input.SendRelativeMove(1, 0); Delay(10);
            _input.SendRelativeMove(-1, 0); Delay(15);
        }
        finally { _input.SendHardwareMouseUp(); }
        _input.SendHardwareMouseMove(screenX, screenY, clientX, clientY, window);
    }

    // Feature 3: Humanized Timing Jitter (Anti-Macro Detection)
    private static readonly Random _jitterRng = new();

    public int GetJitteredMs(int baseMs, int jitterRangeMs)
    {
        if (!Config.JitterEnabled || jitterRangeMs <= 0) return baseMs;
        int jitter = _jitterRng.Next(-jitterRangeMs, jitterRangeMs + 1);
        return Math.Max(10, baseMs + jitter);
    }

    // Feature 4: Rod Physics Tuning Presets
    private double _baseRodPullAccel = 550.0;
    private double _gravityFallAccel = 410.0;
    private double _deadzoneFactor = 0.045;
    private double _edgeMarginFactor = 0.16;

    public void ApplyRodProfile(string profileName)
    {
        Config.RodProfile = profileName;
        _detectedRodProfile = null;
        SetRodKinetics(profileName);
    }

    private string? _detectedRodProfile;
    private string _activeRodProfile = "Standard";
    private int? _ruinousHotbarSlot;
    private int RodSlotNumber => !string.IsNullOrEmpty(Config.RodSlot) && char.IsDigit(Config.RodSlot[0])
        ? Math.Clamp(Config.RodSlot[0] - '0', 1, 9) : 1;
    internal MinigameTheme ReelTheme => Config.SelectedTheme == MinigameTheme.AutoCalibrate && _ruinousHotbarSlot == RodSlotNumber
        ? MinigameTheme.Ruinous : Config.SelectedTheme;

    internal RodDetectionResult ReadRodSlot(Mat frame, int viewportHeight)
    {
        int slot = RodSlotNumber;
        var rod = _vision.DetectRodEquipped(frame, slot, generateDebug: false, fullViewportHeight: viewportHeight);
        _ruinousHotbarSlot = Config.SelectedTheme == MinigameTheme.AutoCalibrate && VisionProcessor.ShowsEquippedRuinousOath(frame, rod)
            ? slot : null;
        return rod;
    }

    private void SetRodKinetics(string profileName)
    {
        _activeRodProfile = profileName;
        _centeringPlan.ResetHoverTrim();
        switch (profileName)
        {
            case "Seraphic":
                _baseRodPullAccel = 650.0;
                _gravityFallAccel = 410.0;
                _deadzoneFactor = 0.030;
                _edgeMarginFactor = 0.12;
                break;
            case "Destiny / Mythic":
                _baseRodPullAccel = 720.0;
                _gravityFallAccel = 440.0;
                _deadzoneFactor = 0.035;
                _edgeMarginFactor = 0.14;
                break;
            case "Rod of the Depths":
                _baseRodPullAccel = 620.0;
                _gravityFallAccel = 390.0;
                _deadzoneFactor = 0.040;
                _edgeMarginFactor = 0.15;
                break;
            case "Heaven's / Sunken":
                _baseRodPullAccel = 680.0;
                _gravityFallAccel = 420.0;
                _deadzoneFactor = 0.030;
                _edgeMarginFactor = 0.13;
                break;
            case "Magma / Steady":
                _baseRodPullAccel = 480.0;
                _gravityFallAccel = 360.0;
                _deadzoneFactor = 0.050;
                _edgeMarginFactor = 0.18;
                break;
            case "Rapid / Carbon":
                _baseRodPullAccel = 580.0;
                _gravityFallAccel = 420.0;
                _deadzoneFactor = 0.040;
                _edgeMarginFactor = 0.15;
                break;
            case "Ruinous Oath":
            case "Ruinous":
                _baseRodPullAccel = 680.0;
                _gravityFallAccel = 430.0;
                _deadzoneFactor = 0.025;
                _edgeMarginFactor = 0.12;
                break;
            case "Doomsekkar":
                _baseRodPullAccel = 670.0;
                _gravityFallAccel = 420.0;
                _deadzoneFactor = 0.025;
                _edgeMarginFactor = 0.12;
                break;
            // Measured on 2026-12-30: about 1.6 times the pull and twice the fall of an
            // ordinary rod in the same window. Scaled like the other profiles, which
            // all sit below the real speed.
            case "Pinion's Aria":
                _baseRodPullAccel = 1000.0;
                _gravityFallAccel = 1050.0;
                _deadzoneFactor = 0.045;
                _edgeMarginFactor = 0.16;
                break;
            case "Standard":
            default:
                _baseRodPullAccel = 550.0;
                _gravityFallAccel = 410.0;
                _deadzoneFactor = 0.045;
                _edgeMarginFactor = 0.16;
                break;
        }
        _estRodPullAccel = _baseRodPullAccel;
        _rodEstimator = null;
        _adaptationTrackWidth = 0;
    }

    internal void ConfigureReelDynamics(MinigameTheme observedTheme, int trackWidth, int windowWidth, int windowHeight)
    {
        // Nate's Blade in its ordinary look also resolves as Ruinous.
        if (observedTheme is MinigameTheme.Ruinous or MinigameTheme.NeverAfter) _detectedRodProfile = "Ruinous Oath";
        if (observedTheme == MinigameTheme.Doomsekkar) _detectedRodProfile = "Doomsekkar";
        string profile = Config.RodProfile != "Standard" ? Config.RodProfile : ReelTheme switch
        {
            MinigameTheme.Ruinous or MinigameTheme.NeverAfter => "Ruinous Oath",
            MinigameTheme.Doomsekkar => "Doomsekkar",
            MinigameTheme.PinionsAria => "Pinion's Aria",
            _ => _detectedRodProfile ?? "Standard"
        };
        if (_activeRodProfile != profile) SetRodKinetics(profile);
        if (_adaptationTrackWidth == trackWidth && _adaptiveEnabled == Config.EnableAdaptiveRodDynamics) return;

        _adaptationTrackWidth = trackWidth;
        _adaptiveEnabled = Config.EnableAdaptiveRodDynamics;
        double baseline = _baseRodPullAccel / 1188.0;
        var saved = _adaptiveEnabled
            ? BoundedRodEstimator.Load(AppDataPaths.FilePath("rod-profile.json"), profile, windowWidth, windowHeight)
            : null;
        _rodEstimator = new BoundedRodEstimator(baseline, saved?.PullPerTrackSecondSquared);
        _releaseEstimator = new BoundedRodEstimator(_gravityFallAccel / 1188.0,
            saved is { ReleaseSamples: >= 30, ReleasePerTrackSecondSquared: > 0 } ? saved.ReleasePerTrackSecondSquared : null);
        _estRodPullAccel = _rodEstimator.Pull * trackWidth;
    }

    private void PopulateTelemetryStats(TelemetryData telem)
    {
        telem.TotalCatches = TotalCatches;
        telem.TotalFails = TotalFails;
        telem.CurrentStreak = CurrentStreak;
        telem.SessionUptimeSeconds = SessionUptimeSeconds;
        telem.CatchesPerHour = CatchesPerHour;
        telem.WinRate = WinRate;
        telem.AntiAfkCount = _antiAfkCount;
        telem.WatchdogRecoveryCount = WatchdogRecoveryCount;
        telem.IsWatchdogActive = Config.EnableWatchdogRecovery && IsRunning;
        telem.WatchdogStatusText = _isRecovering ? "WATCHDOG: HEALING" : (Config.EnableWatchdogRecovery ? "WATCHDOG: ARMED" : "WATCHDOG: OFF");

        telem.IsRodEquipped = _lastKnownRodEquipped;
        telem.RodStatusText = _lastKnownRodStatus;
    }

    private void CheckAntiAfkHeartbeat()
    {
        if (_heartbeat.TrySend(Config.EnableAntiAfk, () =>
        {
            ValidateGameplay();
            // An unmapped F15 key was delivered by Windows but did not prevent
            // Roblox's idle kick. Use a real mouse-button pulse without dragging.
            // The pinned dashboard may cover the viewport center. Reuse the
            // uncovered fishing target so this pulse cannot activate our window.
            EnsureCursorInGameView(_activeWindow, _activeGeometry);
            Delay(50);
            _input.mouse_event((int)Win32.MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, 0);
            Delay(50);
        }, () => _input.mouse_event((int)Win32.MOUSEEVENTF_RIGHTUP, 0, 0, 0, 0), _operationCancellation, Config.AntiAfkIntervalMinutes))
        {
            _antiAfkCount = _heartbeat.Completed;
            SessionLogger.Instance.Log("ANTI-AFK", "Stationary right-button heartbeat delivered; idle prevention requires live validation.");
            _recorder.RecordEvent("heartbeat", new { Completed = _antiAfkCount, Method = "StationaryRightClick", GameAcceptance = "Unconfirmed" });
        }
    }

    // Right click works whatever the "Special Action Keybind" setting says: the
    // 2026-12-24 session parried with it while that setting was on Shift. Shift can
    // also toggle Roblox's shift lock.
    private void PressSpecialAction(ParryMark mark, int barLeft, int barRight)
    {
        _input.mouse_event((int)Win32.MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, 0);
        try { Delay(30); }
        finally { _input.mouse_event((int)Win32.MOUSEEVENTF_RIGHTUP, 0, 0, 0, 0); }
        _recorder.RecordEvent("parry", new { mark.Left, mark.Right, BarLeft = barLeft, BarRight = barRight });
    }

    // Feature 5: Personal Aquarium Auto-Claim Rewards (Hourly)
    private readonly AquariumSchedule _aquariumSchedule;
    private bool _isAquariumClaimPending = false;
    private bool _skipAquariumThisSession;
    private bool _aquariumCanRetryWithoutRecovery;
    private bool _aquariumCleanupPending;
    private long? _lastAquariumCleanup;
    private bool _skipCratesThisSession;

    public void CheckAquariumClaimHeartbeat()
    {
        if (!Config.EnableAutoClaimAquarium || _skipAquariumThisSession) return;
        DateTime lastCheck = Config.LastAquariumCheckUtc > Config.LastAquariumClaimUtc
            ? Config.LastAquariumCheckUtc : Config.LastAquariumClaimUtc;
        if (_aquariumSchedule.IsDue(lastCheck, Config.AquariumClaimIntervalMinutes, DateTime.UtcNow))
        {
            _isAquariumClaimPending = true;
        }
    }

    public void TriggerImmediateAquariumClaim()
    {
        _isAquariumClaimPending = true;
    }

    private sealed class RewardReelDetectedException : Exception { }

    private WorkflowResult RunRewardWorkflow(bool aquarium, Action<string>? progress = null, int crateLimit = 1, ICrateObserver? crateObserver = null, string search = CrateWorkflow.CrateSearch, IOpenableText? searchText = null)
    {
        ValidateGameplay();
        int w = _activeGeometry.Width, h = _activeGeometry.Height;
        void GuardReel(Mat frame)
        {
            _viewReelVision.ResetReelTheme();
            using var reel = _viewReelVision.ProcessReelContext(frame,ReelTheme);
            if (reel.HasLiveReel) throw new RewardReelDetectedException();
        }
        void Click(Point point)
        {
            ValidateGameplay();
            var screen = new Win32.POINT { X = point.X, Y = point.Y };
            if (!_desktop.ClientToScreen(_activeWindow, ref screen)) throw new GameplayInterruptedException("Coordinate conversion failed.");
            // Allow Roblox's GUI pointer handling to settle before the hardware click.
            _input.SendHardwareMouseMove(screen.X, screen.Y, window: _activeWindow);
            _input.SendRelativeMove(2, 1);
            // Crate steps verify each click and repeat a missed one, so they need less settling.
            Delay(aquarium ? 25 : 15);
            _input.SendRelativeMove(-2, -1);
            Delay(aquarium ? 100 : 50);
            // A new bite can arrive during GUI settling, including immediately
            // after the previous catch. Never send a reward click into that reel.
            if (aquarium)
            {
                using var fresh = CaptureWorkflow();
                if (fresh == null || fresh.Empty()) throw new GameplayInterruptedException("Invalid pre-click aquarium capture.");
            }
            // Use one hardware click path for both loot workflows. Supplying
            // client coordinates also posts button messages, duplicating input
            // on clients that process both paths (including toggle buttons).
            _input.SendHardwareClick(screen.X, screen.Y, window: _activeWindow);
        }
        Mat? CaptureWorkflow()
        {
            ValidateGameplay();
            var frame = _capture.CaptureClientRegion(_activeWindow, 0, 0, w, h);
            try
            {
                if (aquarium && frame != null && !frame.Empty()) GuardReel(frame);
                return frame;
            }
            catch { frame?.Dispose(); throw; }
        }
        using var workflowVision = new TemplateWorkflowVision(_workflowTemplateDirectory, _useBundledWorkflowTemplates);
        if (aquarium)
        {
            return AquariumWorkflow.Run(_clock, workflowVision,
                CaptureWorkflow, Delay, Click, _operationCancellation,
                message => { SessionLogger.Instance.Log("AQUARIUM", message); _recorder.RecordEvent("workflow-evidence", new { Workflow = "Aquarium", Evidence = message }); progress?.Invoke(message); });
        }
        using var crateVision = new CrateVision(_workflowTemplateDirectory, _useBundledWorkflowTemplates, searchText);
        void Press(byte key)
        {
            _input.keybd_event(key, 0, 0, 0);
            try { Delay(25); } finally { _input.keybd_event(key, 0, Win32.KEYEVENTF_KEYUP, 0); }
            Delay(15);
        }
        void ReplaceText(string text, bool thorough)
        {
            if (thorough) { _input.SelectAllAndClear(); _input.SendKeyString(text); return; }
            // Home, then Shift+End, selects a single-line field; typing replaces the selection.
            Press(0x24);
            _input.keybd_event(0x10, 0, 0, 0);
            try { Delay(20); Press(0x23); } finally { _input.keybd_event(0x10, 0, Win32.KEYEVENTF_KEYUP, 0); }
            Delay(20);
            foreach (char key in text) Press((byte)char.ToUpperInvariant(key));
        }
        return CrateWorkflow.Run(crateVision, CaptureWorkflow, Delay, Click, _input.SendKeyPress, ReplaceText, _operationCancellation,
            message => { SessionLogger.Instance.Log("CRATE-STEP", message); _recorder.RecordEvent("workflow-evidence", new { Workflow = "Crates", Evidence = message }); progress?.Invoke(message); },
            _clock, crateLimit, crateObserver, search);
    }

    public string ExecuteAppraisals(string item, string mutation, int limit, Action<string> progress, CancellationToken ct)
    {
        const string interrupted = "Appraisal stopped.";
        if (IsRunning) return "Stop fishing before appraising.";
        if (!_coordinator.IsOwner)
            return RunQueued(() => ExecuteAppraisals(item, mutation, limit, progress, ct), interrupted, ct);
        Mat CaptureRegion(Rect region)
        {
            ValidateGameplay();
            return _capture.CaptureClientRegion(_activeWindow, region.X, region.Y, region.Width, region.Height)
                ?? throw new GameplayInterruptedException("Appraisal capture unavailable.");
        }
        void Click(Point point)
        {
            ValidateGameplay();
            if (!_desktop.SanitizeGameCoordinate(_activeWindow, point.X, point.Y, out _, out _, out int x, out int y))
                throw new GameplayInterruptedException("Appraisal choice is outside the Roblox window.");
            _input.SendHardwareClick(x, y, window: _activeWindow);
        }
        using var vision = new AppraisalVision(_activeGeometry.Width, _activeGeometry.Height, item, mutation,
            CaptureRegion, _operationCancellation);
        string outcome = AppraisalWorkflow.Run(vision.Held, vision.Balance, vision.Choice, Click, Delay, _clock,
            _operationCancellation, limit, progress);
        if (!outcome.Contains("Found ", StringComparison.Ordinal) && !outcome.Contains("Roll limit reached", StringComparison.Ordinal))
        {
            StorageCleanup.TrimAppraisalProblems(Path.Combine(AppDataPaths.Storage, "appraisal-debug"), StorageCleanup.AppraisalProblems - 1);
            string? saved = vision.SaveProblem(AppDataPaths.StoragePath(Path.Combine("appraisal-debug", DateTime.Now.ToString("yyyyMMdd-HHmmss"))));
            if (vision.LastProblem.Length > 0) outcome += $" Last look: {vision.LastProblem}.";
            if (saved != null) outcome += $" Saved what it saw to {saved}.";
        }
        return outcome;
    }

    public bool ExecuteAquariumClaim(bool recordReplication = true, CancellationToken ct = default)
    {
        if (!_coordinator.IsOwner)
        {
            LastAquariumEvidence = null;
            LastAquariumOutcome = ActionOutcome.Unknown;
            return RunQueued(() => ExecuteAquariumClaim(recordReplication, ct), false, ct);
        }
        ct.ThrowIfCancellationRequested();
        if (IsRunning && CurrentState is MacroState.Casting or MacroState.Luring or MacroState.Reeling)
        {
            _isAquariumClaimPending = true;
            LastAquariumEvidence = "Aquarium deferred until the active fishing cycle finishes.";
            return false;
        }
        _isAquariumClaimPending = false;
        LastAquariumOutcome = ActionOutcome.Unknown;
        LastAquariumEvidence = null;
        _aquariumCanRetryWithoutRecovery = false;
        _aquariumCleanupPending = true;
        _lastAquariumCleanup = null;
        WorkflowResult result;
        try { result = RunRewardWorkflow(true); }
        catch (RewardReelDetectedException)
        {
            _aquariumCleanupPending = false;
            _aquariumCanRetryWithoutRecovery = true;
            _isAquariumClaimPending = true;
            LastAquariumEvidence = "Live reel detected; aquarium deferred until fishing finishes.";
            _recorder.RecordEvent("aquarium-deferred", new { Evidence = LastAquariumEvidence });
            if (IsRunning) TryResumeVisibleReel();
            return false;
        }
        _aquariumCleanupPending = result.Outcome != ActionOutcome.ConfirmedSuccess && !result.RetryableWithoutRecovery;
        if (!_aquariumCleanupPending && IsRunning && _viewSafety.ResumeAfterRecovery(
            Config.CastHoldMs + Config.PostCastDelayMs + (long)Config.LureTimeoutMs +
            Config.ReelTimeoutMs + Config.PostCatchDelayMs + 10000))
            _recorder.RecordEvent("recovery-fishing-attempt", new { Evidence = "Aquarium closure verified; allow one bounded fishing cycle without treating rewards as a catch" });
        _recorder.RecordEvent("aquarium-outcome", result);
        LastAquariumOutcome = result.Outcome;
        LastAquariumEvidence = result.Evidence;
        SessionLogger.Instance.Log("AQUARIUM", result.Evidence);
        if (result.Outcome != ActionOutcome.ConfirmedSuccess)
        {
            _aquariumCanRetryWithoutRecovery = result.RetryableWithoutRecovery;
            if (_aquariumCanRetryWithoutRecovery) _aquariumSchedule.Defer();
            return false;
        }
        _aquariumSchedule.Checked();
        Config.LastAquariumCheckUtc = DateTime.UtcNow;
        if (result.RewardClaimed) Config.LastAquariumClaimUtc = Config.LastAquariumCheckUtc;
        Config.Save();
        return true;
    }

    public bool ExecuteAutoOpenCrates(int maxCrateTypes = 25, Action<string>? onProgress = null, CancellationToken ct = default) =>
        ExecuteOpenItems(CrateWorkflow.CrateSearch, maxCrateTypes, onProgress, ct);

    /// <param name="search">What the inventory is searched for. Everything that it finds is opened.</param>
    /// <param name="maxCrateTypes">How many stacks to open at most, or 0 for all.</param>
    public bool ExecuteOpenItems(string search, int maxCrateTypes, Action<string>? onProgress, CancellationToken ct)
    {
        if (!_coordinator.IsOwner)
        {
            LastCrateEvidence = LastCrateSummary = null;
            LastCrateOutcome = ActionOutcome.Unknown;
            return RunQueued(() => ExecuteOpenItems(search, maxCrateTypes, onProgress, ct), false, ct, demonstration: true);
        }
        LastCrateOutcome = ActionOutcome.Unknown;
        if (!IsRunning && Config.EnableRecording)
        {
            _recorder.RecordEvent("crate-workflow-start", new { Mode = "Manual crate workflow", Search = search });
        }
        // The saved setting name is retained for compatibility; each opening requests the full selected stack.
        int limit = maxCrateTypes > 0 ? Math.Min(maxCrateTypes, 999) : 999;
        LastCrateSummary = null;
        var reader = new Lazy<AppraisalTextReader>();
        bool crates = search == CrateWorkflow.CrateSearch;
        using var tally = new CrateTally((image, scale) => reader.Value.Read(image, scale, CancellationToken.None), crates ? null : search);
        // The tally reads in the background at the same time, so the workflow has its own reader.
        var workflowReader = new Lazy<AppraisalTextReader>();
        using var searchText = crates ? null : new OpenableText(search, (image, scale) => workflowReader.Value.Read(image, scale, CancellationToken.None));
        WorkflowResult result;
        try { result = RunRewardWorkflow(false, onProgress, limit, tally, search, searchText); }
        finally
        {
            // Also after Stop or an interruption: the crates opened until then still count.
            LastCrateSummary = tally.Summary();
            if (LastCrateSummary != null)
            {
                SessionLogger.Instance.Log("CRATES", LastCrateSummary);
                _recorder.RecordEvent("crate-summary", new { Summary = LastCrateSummary });
            }
        }
        LastCrateOutcome = result.Outcome;
        LastCrateEvidence = result.Evidence;
        SessionLogger.Instance.Log("CRATES", result.Evidence);
        _recorder.RecordEvent("crate-outcome", result);
        onProgress?.Invoke(result.Evidence);
        if (result.Outcome != ActionOutcome.ConfirmedSuccess) return false;
        EnsureRodEquipped(_activeWindow, _activeGeometry.Width, _activeGeometry.Height);
        if (maxCrateTypes == 0 && !result.Evidence.StartsWith("Empty inventory", StringComparison.Ordinal))
        {
            LastCrateOutcome = ActionOutcome.Unknown;
            LastCrateEvidence = "Per-command limit reached; empty inventory not confirmed";
            _recorder.RecordEvent("crate-outcome", new { Outcome = "Unknown", Evidence = LastCrateEvidence });
            return false;
        }
        return true;
    }

    private bool IsBagOpen(IntPtr window, int width, int height)
    {
        using var frame = _capture.CaptureClientRegion(window, 0, 0, width, height);
        using var vision = new CrateVision(_workflowTemplateDirectory, _useBundledWorkflowTemplates);
        return frame != null && !frame.Empty() && vision.Find(frame, "bag") != null;
    }

    private int _catchesSinceLastCrateOpen = 0;
    private CancellationTokenSource? _cts;
    private Task? _workerTask;

    private bool _isMouseDown = false;
    // timing-only begin
    private long _diagnosticDecisionCaptureTicks, _diagnosticDecisionTicks;
    // timing-only end
    // pointed-layout begin
    private long _lastPointedAcquisitionTicks;
    // pointed-layout end
    private long _stateStartTime = 0;
    private long _lastBarSeenTime = 0;
    private long _lastFishSeenTime = 0;
    private long _lastBarPosSeenTime = 0;
    private int _prevBarWidth = 0;
    private bool _starburstActive;
    private double _starburstUntilMs;
    // Pale bar width read on clear frames; the burst read rebuilds hidden edges from it.
    private int _paleBarWidth;
    private double _nextPaleWidthMs;
    private StarburstGlowDetector.Glow? _lastGlow;
    private double _lastGlowMs;
    private bool _starburstBarLogged;
    // Last trusted bar observation; blind estimates under a burst integrate inputs from here.
    private double _lastBarObservationMs;
    private double _narrowBarSinceMs;
    private int _narrowBarWidth;
    // A burst sighting keeps the reel alive this long; the blind hold never
    // outlasts StarburstMaxBlindMs without a real bar or needle reading.
    private const double StarburstHoldMs = 900;
    private const double StarburstMaxBlindMs = 2000;
    private int _luringConfirmCount = 0;

    private double _prevBarCenter = 0;
    private double _barVelocity = 0;
    private double _observedBarVelocity, _lastObservedBarMs;
    private double _prevFishX = 0;
    private double _fishVelocity = 0;
    private double _lastReelObservationMs;
    private readonly ReelInputMotion _reelMotion = new();
    private readonly ReelActuationPlan _centeringPlan = new();
    private readonly ReelLaserAvoidance _laserAvoidance = new();
    private readonly ReelHazardAvoidance _hazardAvoidance = new();
    private double _nextHazardScanMs;
    private readonly OppressorParry _parry = new();
    private readonly ReelMarkFollower _markFollower = new();
    private readonly NoiseformZones _noiseformZones = new();
    private readonly AriaNotes _ariaNotes = new();
    private readonly AriaPlanner _ariaPlanner = new();
    private bool _ariaSteering;
    private (double At, double X, double Velocity) _ariaFish;
    private double _nextNoteScanMs;
    private double _nextWarningScanMs;
    private readonly Lazy<AutomationCoordinator> _frameWorker = new(() => new AutomationCoordinator());
    private readonly Lazy<FrameWorkWaiter> _frameWaiter = new(() => new FrameWorkWaiter());
    private double _centeringUntil, _nextCenteringPulse;

    private bool _pulseState = false;
    private long _lastPulseTime = 0;
    private int _pulseDuration = 25;
    private readonly ReelPulseModulator _reelPulses = new();
    private double _estRodPullAccel = 550.0;
    private double _prevBarVelocity = 0;
    private BoundedRodEstimator? _rodEstimator;
    private BoundedRodEstimator? _releaseEstimator;
    private int _adaptationTrackWidth;
    private bool _adaptiveEnabled;

    private long _lastDebugFrameTick = 0;
    private long _lastShakeClickTime = 0;
    private int _shakeMemoryX = 0;
    private int _shakeMemoryY = 0;
    private int _shakeRepeatCounter = 0;

    public FishingEngine(Settings settings, IFrameSource? frameSource = null, IFrameSource? contextSource = null, IInputSink? input = null, IClock? clock = null, GameDesktop? desktop = null, IInputSink? hardware = null, string? workflowTemplateDirectory = null, string? recordingDirectory = null)
    {
        _recorder = new FlightRecorder(recordingDirectory);
        _desktop = desktop ?? new GameDesktop();
        _useBundledWorkflowTemplates = workflowTemplateDirectory == null;
        _workflowTemplateDirectory = workflowTemplateDirectory ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Workflows");
        _capture = new RecordingFrameSource(frameSource ?? new ScreenCapture(), _recorder, () => new Rect(0, 0, _activeGeometry.Width, _activeGeometry.Height), clock, ValidateGameplay);
        _shakeCapture = new RecordingFrameSource(contextSource ?? new ScreenCapture(), _recorder, () => new Rect(0, 0, _activeGeometry.Width, _activeGeometry.Height), clock, ValidateGameplay);
        _clock = clock ?? new MonotonicClock();
        _failureEvidence = new FreshFailureEvidence(_clock);
        _reelProgressWatch = new ReelProgressWatch(_clock);
        _recoveryBudget = new RecoveryBudget(_clock, cooldownMs: 60000);
        _aquariumSchedule = new AquariumSchedule(_clock);
        _viewSafety = new FishingViewSafety(_clock);
        _heartbeat = new AntiIdleHeartbeat(_clock);
        _afkRecovery = new AfkRecovery(_clock);
        _input = input ?? new GameplayInput(ValidateGameplay, Delay, name => _recorder.RecordEvent("input",
            new { Action = name, State = CurrentState.ToString(), Recovering = _isRecovering, Source = "Macro"
                // timing-only begin
                , DecisionCaptureTimestampTicks = CurrentState == MacroState.Reeling ? _diagnosticDecisionCaptureTicks : 0,
                DecisionTimestampTicks = CurrentState == MacroState.Reeling ? _diagnosticDecisionTicks : 0,
                DecisionCaptureAgeMs = CurrentState == MacroState.Reeling && _diagnosticDecisionCaptureTicks != 0
                    ? _clock.ElapsedMilliseconds(_diagnosticDecisionCaptureTicks) : (double?)null
                // timing-only end
            }), hardware);
        Config = settings;
        _recorder.MaxRecordingsToKeep = Config.MaxRecordingsToKeep;
        ApplyRodProfile(Config.RodProfile);
    }

    public void Start(bool observeOnly = false, bool harpoonAssist = false)
    {
        lock (_lifecycle)
        {
        if (_disposed) return;
        if (IsRunning || _workerTask is { IsCompleted: false } || _manualCancellation != null) return;
        harpoonAssist &= !observeOnly;
        _harpoonAssist = harpoonAssist;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        IsStopQueued = false;
        _cycleStarted = false;
        LastStopSource = null;
        var cancellation = _cts.Token;
        PauseReason = null;
        _recoveryBudget.ConfirmProgress();
        _fishingView.Reset();
        _viewSafety.Reset();
        _homeSpot.Reset(); _positionReturn.Reset(); _positionDrift.Reset(); _homeCheckDue = false;
        _lastProductiveCatchTicks = _clock.Timestamp;
        _lastUnproductiveReport = null;
        _aquariumCleanupAttempts = 0;
        _viewChecked = false;
        _catchBannerFrames = 0; _catchBannerSeen = false;
        _failureEvidence.Reset(); _catchFailureSeen = false;
        _lastFailureCheckTicks = 0;
        _skipAquariumThisSession = _skipCratesThisSession = false;
        _isRecovering = false;
        _lastProgressTicks = _clock.Timestamp;
        _vision.ResetReelTheme();
        _viewReelVision.ResetReelTheme();
        _ruinousHotbarSlot = null;
        CurrentState = harpoonAssist ? MacroState.HarpoonAssist : MacroState.Casting;
        _stateStartTime = _clock.Timestamp;
        _heartbeat.Reset();
        _afkRecovery.Reset();
        _antiAfkCount = 0;
        // Harpoon time must not dilute the fishing uptime and catches per hour.
        if (!harpoonAssist) lock (_statistics) _sessionStopwatch.Start();
        _workerTask = _coordinator.Enqueue(() =>
        {
            _operationCancellation = cancellation;
            _desktop.timeBeginPeriod(1);
            try
            {
                while (true)
                {
                    try { BeginGameplay(); break; }
                    catch (GameplayInterruptedException ex) when (!observeOnly && !harpoonAssist)
                    { WaitForFishingRetry(ex.Message); }
                }
                if (observeOnly) ObserveGameplay(cancellation);
                else if (harpoonAssist) AssistHarpoon(cancellation);
                else WorkerLoop(cancellation);
            }
            catch (GameplayInterruptedException ex) { Pause(ex.Message); }
            catch (FishingSafetyException ex) { Pause(ex.Message); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Pause("Automation stopped: " + ex.Message); }
            finally
            {
                _input.ReleaseAll(); _isMouseDown = false;
                RecordMissedFish(readChat: false);
                if (PauseReason != null) CaptureDiagnosticTail();
                double duration = Math.Max(0, _clock.ElapsedMilliseconds(_recordingStarted) / 1000);
                _recorder.StopSession(PauseReason ?? "Stopped", new { TotalCatches = _lifetimeCatches - _recordingStartCatches,
                    TotalFails = _lifetimeFails - _recordingStartFails, UnknownCatches = _lifetimeUnknown - _recordingStartUnknown,
                    SessionUptimeSeconds = duration, CatchesPerHour = duration > 0 ? (_lifetimeCatches - _recordingStartCatches) * 3600 / duration : 0,
                    WatchdogRecoveryCount = _lifetimeRecoveries - _recordingStartRecoveries, LastAquariumOutcome, LastCrateOutcome,
                    StopSource = LastStopSource ?? "Worker exited without a stop request" });
                _desktop.timeEndPeriod(1);
                lock (_statistics) _sessionStopwatch.Stop();
                CurrentState = MacroState.Stopped;
                // Refresh the recording indicator after asynchronous recorder shutdown.
                var finalTelemetry = new TelemetryData { State = MacroState.Stopped, Action = PauseReason ?? "Stopped" };
                PopulateTelemetryStats(finalTelemetry);
                if (OnTelemetry != null) OnTelemetry(finalTelemetry); else finalTelemetry.Dispose();
            }
            return true;
        });
        }
    }

    private static readonly string BuildLabel = ((System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(
        typeof(FishingEngine).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute)))?.InformationalVersion ?? "";

    private void RecordMissedFish(bool readChat)
    {
        if (_missedFish is not { } missed) return;
        double displayScale = Math.Max(1, _activeDpi / 96.0);
        var region = Vision.MissedFishReader.Region(_activeGeometry.Width, _activeGeometry.Height, displayScale);
        Mat? chat = readChat ? _capture.CaptureClientRegion(_activeWindow, region.X, region.Y, region.Width, region.Height) : null;
        // The banner belongs to a confirmed loss only; an older one would name another fish.
        if (!missed.Confirmed) { _missedFishBanner?.Dispose(); _missedFishBanner = null; }
        _ = MissedFish.Add(missed.Time, missed.Confirmed, _missedFishBanner, _activeGeometry.Height, chat, displayScale,
            new(_recorder.IsRecording ? Path.GetFileName(_recorder.CurrentSessionDirectory) : null, _fightEnd, _fightReel,
                Math.Round(_fightMs / 1000, 1), _fightReels, BuildLabel));
        _missedFish = null;
        _missedFishBanner = null;
    }

    public void Stop(string source = "Requested")
    {
        lock (_lifecycle)
        {
            // Preserve the first cause: cleanup/disposal must not relabel a user stop.
            if (LastStopSource == null && (IsRunning || _workerTask is { IsCompleted: false } || _manualCancellation != null))
            {
                LastStopSource = source;
                _recorder.RecordEvent("stop-request", new { Source = source, State = CurrentState.ToString(), IsStopQueued, PauseReason });
            }
            IsStopQueued = false;
            _coordinator.CancelPending();
            _cts?.Cancel();
            _manualCancellation?.Cancel();
            _tailCancellation?.Cancel();
            _input.ReleaseAll();
            _isMouseDown = false;
            _cycleStarted = false;
            lock (_statistics) _sessionStopwatch.Stop();
            CurrentState = MacroState.Stopped;
        }
        var telem = new TelemetryData { State = MacroState.Stopped, Action = PauseReason ?? "Stopped" };
        PopulateTelemetryStats(telem);
        OnTelemetry?.Invoke(telem);
    }

    private void ObserveGameplay(CancellationToken cancellation)
    {
        // Shares coordinator/capture ownership but never sends gameplay input.
        _recorder.StartSession(_activeGeometry.Width, _activeGeometry.Height,
            new { Mode = "Passive", Dpi = _activeDpi }, demonstration: true);
        _recorder.RecordEvent("demonstration-start", new { Evidence = "Manual demonstration" });
        while (!cancellation.IsCancellationRequested)
        {
            ValidateGameplay();
            using var frame = _capture.CaptureClientRegion(_activeWindow, 0, 0, _activeGeometry.Width, _activeGeometry.Height);
            if (!_recorder.IsRecording)
                throw new GameplayInterruptedException(_recorder.LastError ?? "Demonstration recording stopped.");
            var telemetry = new TelemetryData { State = CurrentState, Action = "Passive observation — demonstrate gameplay; End stops recording", AnnotatedFrame = frame?.Clone() };
            PopulateTelemetryStats(telemetry);
            if (OnTelemetry != null) OnTelemetry(telemetry); else telemetry.Dispose();
            Delay(100);
        }
    }

    private void AssistHarpoon(CancellationToken cancellation)
    {
        const string waiting = "Harpoon Assist — aim and fire manually; waiting for PULL! or CURSE!";
        Transition(MacroState.HarpoonAssist, waiting);
        _recorder.RecordEvent("harpoon-assist-start", new { Mode = "Harpoon Assist" });
        var clicks = new HarpoonClickPolicy();
        (Point At, double Ms)? last = null;
        double trapMs = double.NegativeInfinity; int trapPictures = 0;
        long started = _clock.Timestamp;
        while (!cancellation.IsCancellationRequested)
        {
            ValidateGameplay();
            // The button can appear anywhere, so the whole client area is searched.
            using var frame = _capture.CaptureClientRegion(_activeWindow, 0, 0, _activeGeometry.Width, _activeGeometry.Height);
            if (frame == null || frame.Empty()) throw new GameplayInterruptedException("Harpoon capture unavailable.");
            var visible = HarpoonButtonDetector.FindAll(frame);
            double now = _clock.ElapsedMilliseconds(started);
            if (last is { } previous && now - previous.Ms >= 60)
            {
                // Recorded so a review can tell misses from hits; it does not steer anything.
                string? result = HarpoonButtonDetector.FlashAt(frame, previous.At);
                if (result != null || now - previous.Ms > 350)
                {
                    _recorder.RecordEvent("harpoon-result", new { previous.At.X, previous.At.Y, Result = result ?? "unknown" });
                    last = null;
                }
            }
            foreach (var trap in visible.Where(b => b.Trap))
            {
                if (now - trapMs > 500)
                {
                    // A small picture of the button only, so its colours can be checked later.
                    byte[]? picture = null;
                    if (_recorder.IsRecording && trapPictures < 10)
                    {
                        int reach = trap.Bounds.Width;
                        using var cut = new Mat(frame, new Rect(trap.Center.X - reach, trap.Center.Y - reach, 2 * reach, 2 * reach) & new Rect(0, 0, frame.Width, frame.Height));
                        picture = cut.ToBytes(".png"); trapPictures++;
                    }
                    _recorder.RecordEvent("harpoon-avoided", new { trap.Center.X, trap.Center.Y, trap.Look.Colors, Picture = picture });
                }
                trapMs = now;
            }
            HarpoonButton? clicked = null;
            if (clicks.Choose(visible, now) is { } chosen)
            {
                long aiming = _clock.Timestamp;
                clicked = AimAtHarpoonButton(chosen);
                double waitedMs = _clock.ElapsedMilliseconds(aiming);
                if (clicked is { } button)
                {
                    int x = button.Center.X, y = button.Center.Y;
                    var point = HarpoonScreenPoint(button.Center);
                    _input.SendHardwareClick(point.X, point.Y, x, y, _activeWindow);
                    double pressed = _clock.ElapsedMilliseconds(started);
                    clicks.Pressed(pressed);
                    last = (button.Center, pressed);
                    _recorder.RecordEvent("harpoon-click", new { Kind = button.Kind.ToString(), X = x, Y = y, button.Bounds, button.Look.Lit, button.Look.Colors, WaitedMs = waitedMs,
                        Visible = visible.Select(b => $"{b.Kind}:{b.Center.X},{b.Center.Y},{b.Bounds.Width},{(b.Trap ? "purple" : b.Look.Lit ? "lit" : b.Look.Grey ? "grey" : "other")}").ToArray() });
                }
                // A press on empty water costs catch progress, so a vanished button is left alone.
                else _recorder.RecordEvent("harpoon-gone", new { Kind = chosen.Kind.ToString(), chosen.Center.X, chosen.Center.Y, chosen.Look.Colors, WaitedMs = waitedMs });
            }
            var telemetry = new TelemetryData
            {
                State = CurrentState,
                Action = clicked is { } done ? $"Harpoon Assist — clicked {done.Kind.ToString().ToUpperInvariant()}!" : waiting,
                AnnotatedFrame = Config.PreviewEnabled ? frame.Clone() : null
            };
            PopulateTelemetryStats(telemetry);
            if (OnTelemetry != null) OnTelemetry(telemetry); else telemetry.Dispose();
            // Look again soon while a button is up, because each one expires.
            Delay(visible.Count > 0 ? 10 : 50);
        }
    }

    /// <summary>
    /// Points at the button and waits for its rim to light up, which is when the game
    /// accepts a press. The game sometimes does not notice a pointer that jumped there,
    /// so it keeps moving a little and now and then leaves the button and comes back.
    /// If the rim still never lights, a button visible at the deadline is returned
    /// anyway; one that vanished is not.
    /// </summary>
    private HarpoonButton? AimAtHarpoonButton(HarpoonButton button)
    {
        double limitMs = button.Kind == HarpoonButtonKind.Pull ? 700 : 120;
        const double reenterMs = 120, lostMs = 70;
        long started = _clock.Timestamp, entered = started, lastSeen = started;
        int nudge = 2;
        OpenCvSharp.Point? pointedAt = null;
        while (true)
        {
            ValidateGameplay();
            var center = button.Center;
            if (pointedAt is not { } pointed || Math.Abs(center.X - pointed.X) > 5 || Math.Abs(center.Y - pointed.Y) > 5)
            {
                var point = HarpoonScreenPoint(center);
                _input.SendHardwareMouseMove(point.X, point.Y, center.X, center.Y, _activeWindow);
                pointedAt = center;
            }
            // Roblox only notices the pointer over a button on relative movement.
            _input.SendRelativeMove(nudge, 0); nudge = -nudge;
            Delay(5);
            // Only the surroundings of the button, so each look is quick.
            int reach = (int)Math.Max(180, button.Bounds.Width * 1.6);
            var region = new Rect(center.X - reach, center.Y - reach, 2 * reach, 2 * reach) & new Rect(0, 0, _activeGeometry.Width, _activeGeometry.Height);
            using var piece = _capture.CaptureClientRegion(_activeWindow, region.X, region.Y, region.Width, region.Height);
            if (piece == null || piece.Empty()) throw new GameplayInterruptedException("Harpoon capture unavailable.");
            HarpoonButton? seen = null;
            // Buttons can drift by hundreds of pixels a second, so the nearest one is followed.
            double nearest = double.MaxValue;
            foreach (var found in HarpoonButtonDetector.FindAll(piece, new Rect(0, 0, piece.Width, piece.Height), _activeGeometry.Height))
            {
                var moved = found with { Bounds = found.Bounds + region.Location };
                double distance = moved.Center.DistanceTo(center);
                if (found.Kind != button.Kind || distance >= nearest) continue;
                seen = moved; nearest = distance;
            }
            if (seen is { } current)
            {
                // It was an ordinary button before the pointer reached it, so a rim that
                // lights up now is the gun's own colour, even a purple one.
                if (current.Look.Lit && !(current.Trap && current.Look.PurpleDisc)) return current;
                if (current.Trap) return null;
                button = current; lastSeen = _clock.Timestamp;
            }
            // It drifted out of view or expired: search the whole screen again.
            else if (_clock.ElapsedMilliseconds(lastSeen) >= lostMs) return null;
            // Without a lit rim, only an ordinary grey PULL! is safe to press.
            if (_clock.ElapsedMilliseconds(started) >= limitMs) return seen is { Kind: HarpoonButtonKind.Pull, Look.Grey: false } ? null : seen;
            if (seen != null && button.Kind == HarpoonButtonKind.Pull && _clock.ElapsedMilliseconds(entered) >= reenterMs)
            {
                int aside = (int)(button.Bounds.Width * 1.3);
                var off = new OpenCvSharp.Point(button.Center.X + (button.Center.X < _activeGeometry.Width / 2 ? aside : -aside), button.Center.Y);
                var point = HarpoonScreenPoint(off);
                _input.SendHardwareMouseMove(point.X, point.Y, off.X, off.Y, _activeWindow);
                Delay(20); // Long enough for the game to draw a frame without the pointer on it.
                pointedAt = null; entered = _clock.Timestamp;
            }
        }
    }

    private Win32.POINT HarpoonScreenPoint(OpenCvSharp.Point client)
    {
        var point = new Win32.POINT { X = client.X, Y = client.Y };
        if (!_desktop.ClientToScreen(_activeWindow, ref point)) throw new GameplayInterruptedException("Harpoon coordinate conversion failed.");
        var hit = _desktop.WindowFromPoint(point);
        _desktop.GetWindowThreadProcessId(_activeWindow, out uint gameProcess);
        _desktop.GetWindowThreadProcessId(hit, out uint hitProcess);
        // Our own dashboard is invisible to capture and yields inside the press.
        if (hit == IntPtr.Zero || (hitProcess != gameProcess && hitProcess != (uint)Environment.ProcessId))
            throw new GameplayInterruptedException("Harpoon button is covered by another window.");
        return point;
    }

    private void CaptureDiagnosticTail()
    {
        if (!_recorder.IsRecording) return;
        using var source = new CancellationTokenSource();
        lock (_lifecycle)
        {
            if (_disposed) return;
            _tailCancellation = source;
        }
        _recorder.RecordEvent("pause-outcome", new { Outcome = "Unknown", Reason = PauseReason });
        try
        {
            using var capture = new ScreenCapture();
            long start = _clock.Timestamp;
            while (_clock.ElapsedMilliseconds(start) < 5000 && !source.IsCancellationRequested)
            {
                // Do not record another application or keep obsolete geometry after focus/size loss.
                if (_activeWindow == IntPtr.Zero || _desktop.GetForegroundWindow() != _activeWindow || _desktop.IsIconic(_activeWindow) ||
                    !_desktop.GetClientRect(_activeWindow, out var geometry) || geometry.Width != _activeGeometry.Width ||
                    geometry.Height != _activeGeometry.Height || _desktop.GetDpiForWindow(_activeWindow) != _activeDpi)
                {
                    _recorder.RecordEvent("tail-unavailable", new { Reason = "Focus or geometry changed", CapturedMs = _clock.ElapsedMilliseconds(start) });
                    return;
                }
                using var frame = capture.CaptureClientRegion(_activeWindow, 0, 0, geometry.Width, geometry.Height);
                if (frame == null || frame.Empty()) return;
                var viewport = new Rect(0, 0, geometry.Width, geometry.Height);
                _recorder.RecordFrame(frame, viewport, viewport, 0);
                _clock.Delay(100, source.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _recorder.RecordEvent("tail-unavailable", new { Reason = ex.Message }); }
        finally { lock (_lifecycle) _tailCancellation = null; }
    }

    private void ClickHotbarSlot(IntPtr robloxHwnd, int clientW, int clientH, int slotNum)
    {
        slotNum = Math.Clamp(slotNum, 1, 9);
        int slotClientX = -1;
        int slotClientY = -1;

        // Use OpenCV dynamic hotbar locator to target slot with sub-pixel precision
        try
        {
            int bottomH = Math.Max(50, (int)Math.Round(clientH * 0.25));
            int bottomY = clientH - bottomH;
            using var bottomSnap = _shakeCapture.CaptureClientRegion(robloxHwnd, 0, bottomY, clientW, bottomH);
            if (bottomSnap != null && !bottomSnap.Empty())
            {
                using var bgr = new Mat();
                if (bottomSnap.Channels() == 4)
                    Cv2.CvtColor(bottomSnap, bgr, ColorConversionCodes.BGRA2BGR);
                else
                    bottomSnap.CopyTo(bgr);

                var rodRes = _vision.DetectRodEquipped(bgr, slotNum, generateDebug: false, fullViewportHeight: clientH);
                if (rodRes.HotbarFound && rodRes.GeometryConfirmed)
                {
                    slotClientX = rodRes.SlotCenter.X;
                    slotClientY = bottomY + rodRes.SlotCenter.Y;
                }
            }
        }
        catch (GameplayInterruptedException) { throw; }
        catch { }

        if (slotClientX < 0 || slotClientY < 0)
            throw new GameplayInterruptedException("Hotbar target could not be detected. No estimated click was sent.");

        if (_desktop.SanitizeGameCoordinate(robloxHwnd, slotClientX, slotClientY, out int safeX, out int safeY, out int sX, out int sY))
        {
            SessionLogger.Instance.Log("ROD", $"ClickHotbarSlot {slotNum}: Dynamic Client=({safeX}, {safeY}) -> Screen=({sX}, {sY})");
            _input.SendHardwareClick(sX, sY, safeX, safeY, robloxHwnd);
        }
    }

    public bool IsRodEquipped(IntPtr robloxHwnd, int clientW, int clientH)
    {
        _lastHotbarGeometryConfirmed = false;
        _ruinousHotbarSlot = null;
        try
        {
            // Capture the bottom ~25% of Roblox window for dynamic hotbar detection
            int bottomH = Math.Max(50, (int)Math.Round(clientH * 0.25));
            int bottomY = clientH - bottomH;
            using var bottomSnap = _shakeCapture.CaptureClientRegion(robloxHwnd, 0, bottomY, clientW, bottomH);
            if (bottomSnap == null || bottomSnap.Empty())
            {
                _lastKnownRodEquipped = false;
                _lastKnownRodStatus = "ROD: NOT DETECTED";
                return false;
            }

            using var bgr = new Mat();
            if (bottomSnap.Channels() == 4)
                Cv2.CvtColor(bottomSnap, bgr, ColorConversionCodes.BGRA2BGR);
            else
                bottomSnap.CopyTo(bgr);

            var rodRes = ReadRodSlot(bgr, clientH);
            _lastHotbarGeometryConfirmed = rodRes.GeometryConfirmed;
            _lastKnownRodEquipped = rodRes.IsEquipped;
            _lastKnownRodStatus = rodRes.IsEquipped ? "ROD: EQUIPPED" : "ROD: UNEQUIPPED";
            return rodRes.IsEquipped;
        }
        catch (GameplayInterruptedException) { throw; }
        catch
        {
            _lastKnownRodEquipped = false;
            _lastKnownRodStatus = "ROD: STANDBY";
            return false;
        }
    }

    private void EnsureRodEquipped(IntPtr robloxHwnd, int clientW, int clientH, bool force = false)
    {
        bool equipped = IsRodEquipped(robloxHwnd, clientW, clientH);
        if (equipped && !force)
        {
            SessionLogger.Instance.Log("ROD", "EnsureRodEquipped: Rod is ALREADY in hand. No action taken.");
            return;
        }

        SessionLogger.Instance.Log("ROD", equipped
            ? "EnsureRodEquipped: Forced equipment reset requested."
            : "EnsureRodEquipped: Rod is NOT in hand. Equipping rod now...");

        if (!_lastHotbarGeometryConfirmed)
            throw new GameplayInterruptedException("Hotbar is not visible; waiting to detect the reel or rod slot.");

        char rodKey = (!string.IsNullOrEmpty(Config.RodSlot) && char.IsDigit(Config.RodSlot[0])) ? Config.RodSlot[0] : '1';
        int slotNum = Math.Clamp(rodKey - '0', 1, 9);

        if (equipped)
        {
            SessionLogger.Instance.Log("ROD", "Forced reset: unequipping rod before re-equipping.");
            RodResetGuard.Unequip(
                () => _input.SendKeyPress(rodKey),
                () =>
                {
                    bool selected = IsRodEquipped(robloxHwnd, clientW, clientH);
                    return (selected, _lastHotbarGeometryConfirmed);
                }, Delay, _operationCancellation);
            _recorder.RecordEvent("rod-reset", new { Stage = "Unequip confirmed", Slot = slotNum });
        }

        // Ensure Roblox has focus before sending hotkey
        ValidateGameplay();
        Delay(30);

        // Send hotkey once
        _input.SendKeyPress(rodKey);
        Delay(200);

        if (IsRodEquipped(robloxHwnd, clientW, clientH))
        {
            SessionLogger.Instance.Log("ROD", "EnsureRodEquipped: Rod successfully equipped via keypress.");
            EnsureCursorInWater(robloxHwnd, new Win32.RECT { Left = 0, Top = 0, Right = clientW, Bottom = clientH });
            return;
        }

        // If keypress did not equip, click the visually located slot directly if geometry was confirmed.
        if (_lastHotbarGeometryConfirmed)
        {
            SessionLogger.Instance.Log("ROD", $"EnsureRodEquipped: Keypress did not equip. Clicking hotbar slot {slotNum} dynamically...");
            ClickHotbarSlot(robloxHwnd, clientW, clientH, slotNum);
            Delay(250);

            if (IsRodEquipped(robloxHwnd, clientW, clientH))
            {
                SessionLogger.Instance.Log("ROD", "EnsureRodEquipped: Rod successfully equipped via hardware click.");
                EnsureCursorInWater(robloxHwnd, new Win32.RECT { Left = 0, Top = 0, Right = clientW, Bottom = clientH });
                return;
            }
        }

        throw new GameplayInterruptedException("Rod equip was not visually confirmed.");
    }

    /// <summary>
    /// Recognize an existing reel in fresh frames before issuing cast/recovery inputs.
    /// </summary>
    private bool TryResumeVisibleReel()
    {
        ValidateGameplay();
        int width = _activeGeometry.Width, height = _activeGeometry.Height;
        bool confirmed = ReelEntryGuard.Confirm(() =>
        {
            using var frame = _capture.CaptureClientRegion(_activeWindow, 0, 0, width, height);
            if (frame == null || frame.Empty()) throw new GameplayInterruptedException("Invalid reel capture.");
            var reel = _vision.ProcessReelContext(frame, ReelTheme);
            if (reel.HasLiveReel && ReelTheme == MinigameTheme.AutoCalibrate)
                ReadRodSlot(frame, height);
            return reel;
        }, Delay, _operationCancellation);
        if (!confirmed) return false;
        SetMouseDown(false);
        // Resize/focus recovery can leave the cursor on a title bar or outside the
        // client. Re-anchor before resuming button edges for the existing reel.
        EnsureCursorInGameView(_activeWindow, _activeGeometry);
        _lastProgressTicks = _clock.Timestamp;
        _lastKnownRodEquipped = true;
        _lastKnownRodStatus = "ROD: REELING";
        _recorder.RecordEvent("reel-entry", new { Evidence = "Fish and reel bar or progress detected in two fresh frames before cast/recovery" });
        Transition(MacroState.Reeling, "Existing reel detected; skipping cast/re-equip");
        return true;
    }

    private bool TryObserveLuringReel()
    {
        if (CurrentState != MacroState.Luring) return false;
        ValidateGameplay();
        int width = _activeGeometry.Width, height = _activeGeometry.Height;
        var window = new Size(width, height);
        var region = _vision.GetReelCapture(_vision.GetReelLayout(window));
        using var frame = _shakeCapture.CaptureClientRegion(_activeWindow, region.X, region.Y, region.Width, region.Height);
        if (frame == null || frame.Empty()) throw new GameplayInterruptedException("Invalid reel acquisition capture.");
        using var detection = _vision.ProcessReel(frame, region.X, region.Y, window, ReelTheme, false, acquiring: true);
        if (!detection.HasLiveReel) { _luringConfirmCount = 0; return false; }
        if (++_luringConfirmCount >= 2)
        {
            _lastProgressTicks = _clock.Timestamp;
            EnsureCursorInGameView(_activeWindow, _activeGeometry);
            Transition(MacroState.Reeling, "Reel detected while checking fresh luring frames");
        }
        // Even the first witness yields ancillary work so the second comes from
        // the next fresh capture, before another scene or Shake search can run.
        return true;
    }

    public void RecoverAndRestart(string reason)
    {
        if (IsHarpoonAssist) return;
        if (!_coordinator.IsOwner) { _ = _coordinator.Enqueue(() => { RecoverAndRestart(reason); return true; }); return; }
        if (!IsRunning || CurrentState == MacroState.Stopped || (_cts != null && _cts.IsCancellationRequested)) return;

        // A missed cast meter can still lead to a bite. Never toggle the rod during that reel.
        // Keep actual reel-stall recovery bounded; a frozen reel must not reset its timeout forever.
        if (CurrentState != MacroState.Reeling && TryResumeVisibleReel()) return;

        // A timed-out cycle is finished too: a queued stop must not start another cast.
        if (IsStopQueued)
        {
            Stop("Queued stop after cycle timeout");
            return;
        }

        _cycleStarted = false; // A timed-out cycle has ended before recovery inputs.

        lock (_recoveryLock)
        {
            if (_isRecovering) return;
            _isRecovering = true;
        }

        try
        {
            if (!_recoveryBudget.TryBegin())
            {
                _recorder.RecordEvent("recovery-cooldown", new { Reason = reason, Outcome = "Unknown" });
                WaitForFishingRetry("Recovery cooling down; will retry after checking fresh gameplay", 60000, newRecoveryCycle: true);
                _recoveryBudget.ResetAfterCooldown();
                return;
            }
            _recorder.RecordEvent("recovery-attempt", new { Reason = reason, Attempt = _recoveryBudget.Attempts, Outcome = "Unknown" });
            lock (_statistics) WatchdogRecoveryCount++;
            _lifetimeRecoveries++;
            SessionLogger.Instance.Log("WATCHDOG", $"🚨 SELF-HEALING RECOVERY TRIGGERED: {reason} (Total recoveries: {WatchdogRecoveryCount})");

            var telemRecover = new TelemetryData
            {
                State = CurrentState,
                Action = $"🔄 SELF-HEALING: {reason}"
            };
            PopulateTelemetryStats(telemRecover);
            OnTelemetry?.Invoke(telemRecover);

            // Release every input owned by the macro before attempting recovery.
            _input.ReleaseAll();
            _isMouseDown = false;
            Delay(50);

            // Do not blindly toggle Escape: on unobstructed gameplay it opens the pause menu.

            IntPtr robloxHwnd = _desktop.FindRobloxWindow();
            if (robloxHwnd != IntPtr.Zero && _desktop.GetClientRect(robloxHwnd, out Win32.RECT clientRect) && clientRect.Width > 0 && clientRect.Height > 0)
            {
                int winW = clientRect.Width;
                int winH = clientRect.Height;

                // 3. Force Roblox into foreground
                ValidateGameplay();
                Delay(150);

                // 4. Dismiss equipment bag if open
                if (IsBagOpen(robloxHwnd, winW, winH))
                {
                    SessionLogger.Instance.Log("WATCHDOG", "Equipment bag was open. Closing bag via 'g'...");
                    _input.SendKeyPress('g');
                    Delay(250);
                }

                // 5. Reset the failed cycle rather than accepting the stuck equipped rod.
                EnsureRodEquipped(robloxHwnd, winW, winH, force: true);
                Delay(200);

                // 6. Ensure cursor is aimed safely at open water
                EnsureCursorInWater(robloxHwnd, clientRect);
                Delay(150);
            }

            // 7. Reset progress ticks
            _lastProgressTicks = _clock.Timestamp;

            // 8. Transition cleanly to Casting
            Transition(MacroState.Casting, $"Recovery attempt dispatched; awaiting a confirmed catch: {reason}");
            SessionLogger.Instance.Log("WATCHDOG", "Recovery inputs dispatched; success is not yet verified.");
        }
        catch (FishingSafetyException) { throw; }
        catch (GameplayInterruptedException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            SessionLogger.Instance.LogError("RecoverAndRestart error", ex);
        }
        finally
        {
            lock (_recoveryLock)
            {
                _isRecovering = false;
            }
        }
    }

    public void ReEquipRod(bool clickSlot = false)
    {
        if (IsHarpoonAssist) return;
        if (!_coordinator.IsOwner) { _ = _coordinator.Enqueue(() => RunManual(() => { ReEquipRod(clickSlot); return true; }, false)); return; }
        IntPtr robloxHwnd = _desktop.FindRobloxWindow();
        if (robloxHwnd == IntPtr.Zero || !_desktop.GetClientRect(robloxHwnd, out Win32.RECT clientRect) || clientRect.Width <= 0 || clientRect.Height <= 0)
        {
            return;
        }

        if (_desktop.GetForegroundWindow() != robloxHwnd)
        {
            ValidateGameplay();
            Delay(200);
        }

        int winW = clientRect.Width;
        int winH = clientRect.Height;

        if (clickSlot)
        {
            char slotChar = (!string.IsNullOrEmpty(Config.RodSlot) && char.IsDigit(Config.RodSlot[0])) ? Config.RodSlot[0] : '1';
            int slotNum = Math.Clamp(slotChar - '0', 1, 9);
            ClickHotbarSlot(robloxHwnd, winW, winH, slotNum);
        }
        else
        {
            EnsureRodEquipped(robloxHwnd, winW, winH, force: true);
        }
    }

    public void ExecuteTestCast()
    {
        if (IsHarpoonAssist) return;
        if (!_coordinator.IsOwner) { _ = _coordinator.Enqueue(() => RunManual(() => { ExecuteTestCast(); return true; }, false)); return; }
        IntPtr robloxHwnd = _desktop.FindRobloxWindow();
        if (robloxHwnd == IntPtr.Zero || !_desktop.GetClientRect(robloxHwnd, out Win32.RECT clientRect) || clientRect.Width <= 0 || clientRect.Height <= 0)
        {
            return;
        }

        ReEquipRod(clickSlot: true);
        EnsureCursorInWater(robloxHwnd, clientRect);

        SetMouseDown(true);
        Delay(Config.CastHoldMs);
        SetMouseDown(false);
    }

    /// <summary>
    /// Executes a single vision-calibrated test cast, tracks the rising power bar in real-time,
    /// measures the exact millisecond duration to hit 100% peak, updates Config.CastHoldMs,
    /// and returns the calibrated milliseconds (or -1 if window/bar was not detected).
    /// </summary>
    public int ExecuteAutoTuneCast(bool recordReplication = true)
    {
        if (!_coordinator.IsOwner) return RunQueued(() => ExecuteAutoTuneCast(recordReplication), Config.CastHoldMs);
        IntPtr robloxHwnd = _desktop.FindRobloxWindow();
        if (robloxHwnd == IntPtr.Zero || !_desktop.GetClientRect(robloxHwnd, out Win32.RECT clientRect) || clientRect.Width <= 0 || clientRect.Height <= 0)
        {
            return -1;
        }

        if (recordReplication)
        {
            if (!_recorder.IsRecording) _recorder.StartSession(clientRect.Width, clientRect.Height, new { Mode = "Cast observation" });
            LastCastReplicationDir = _recorder.CurrentSessionDirectory;
        }
        ReEquipRod(clickSlot: true);
        EnsureCursorInWater(robloxHwnd, clientRect);

        int winW = clientRect.Width;
        int winH = clientRect.Height;



        SetMouseDown(true);
        long startTicks = _clock.Timestamp;
        int calibratedMs = -1;
        var hold = HoldCastToTop(robloxHwnd, winW, winH, startTicks, recordReplication);
        if (hold.Predicted) calibratedMs = (int)Math.Round(hold.ReleasedAt);
        long releaseMs = (long)GetElapsedMs(startTicks);
        if (calibratedMs > 0)
        {
            Config.CastHoldMs = calibratedMs;
            Config.Save();
        }

        // Post-release capture for 450ms
        if (recordReplication)
        {
            long postReleaseTarget = releaseMs + 450;
            while (GetElapsedMs(startTicks) < postReleaseTarget && !_operationCancellation.IsCancellationRequested)
            {
                double elapsed = GetElapsedMs(startTicks);
                var frame = _shakeCapture.CaptureClientRegion(robloxHwnd, 0, 0, winW, winH);
                if (frame != null && !frame.Empty())
                {
                    var castRes = _vision.DetectCastBar(frame, Config.SelectedTheme, false);
                    _recorder.RecordEvent("cast-observation", new { Stage = "RELEASED", ElapsedMs = elapsed, castRes.Found, castRes.FillPercent });
                    frame.Dispose();
                }
                Delay(20);
            }

            _recorder.RecordEvent("cast-outcome", new { Outcome = "Unknown", CalibratedMs = calibratedMs, ReleaseMs = releaseMs });
        }
        return calibratedMs;
    }

    /// <param name="MeterSeen">The meter was read at least once.</param>
    /// <param name="Predicted">The release was timed from the measured climb, not from a fallback.</param>
    /// <param name="ReleasedAt">Milliseconds since the press.</param>
    /// <param name="UsedTimer">Nothing on screen said when to release.</param>
    private readonly record struct CastHold(bool MeterSeen, bool Predicted, double ReleasedAt, bool UsedTimer);

    /// <summary>
    /// Finishes a cast whose mouse button is already down: follows the power meter, releases so that it stops
    /// at the top, then reads where it stopped to correct the timing of the next cast.
    /// </summary>
    private CastHold HoldCastToTop(IntPtr window, int winW, int winH, long startTicks, bool recordObservations = false)
    {
        // Height-scaled region around the character: a small capture is much faster than the whole window.
        int roiHalfW = (int)Math.Round(winH * 0.28);
        int roiX = Math.Max(0, (winW / 2) - roiHalfW);
        int roiW = Math.Min(winW - roiX, roiHalfW * 2);
        int roiY = (int)Math.Round(winH * 0.25);
        int roiH = (int)Math.Round(winH * 0.50);

        var meter = new CastMeterReader();
        var predictor = new CastReleasePredictor();
        double trimMs = Config.CastPredictiveLeadMs - 25; // The setting's default means "no adjustment".
        double leadMs = Config.LearnedCastLeadMs + trimMs;
        int blindReleaseMs = GetJitteredMs(Config.CastHoldMs, 8);
        double frameMs = 20, lastFill = 0;
        int meterHeight = 0;
        bool seen = false, predicted = false, usedTimer = false;

        double? Read(string stage, out double at)
        {
            using var frame = _shakeCapture.CaptureClientRegion(window, roiX, roiY, roiW, roiH);
            at = GetElapsedMs(startTicks);
            if (frame == null || frame.Empty()) return null;
            var result = _vision.DetectCastBarROI(frame, winH, roiX, roiY, Config.SelectedTheme, Config.PreviewEnabled, meter);
            if (recordObservations)
                _recorder.RecordEvent("cast-observation", new { Stage = stage, ElapsedMs = at, result.Found, result.FillPercent });
            if (result.AnnotatedFrame != null)
            {
                var telem = new TelemetryData { State = MacroState.Casting, Action = $"⚡ CAST: {result.FillPercent:F0}%", AnnotatedFrame = result.AnnotatedFrame };
                PopulateTelemetryStats(telem);
                OnTelemetry?.Invoke(telem);
            }
            if (!result.Found) return null;
            if (stage == "HOLD") meterHeight = result.BarBounds.Height;
            return result.FillPercent;
        }

        while (!_operationCancellation.IsCancellationRequested)
        {
            double now = GetElapsedMs(startTicks);
            if (predictor.AimAt is double aimAt && now >= 200)
            {
                double releaseAt = aimAt - leadMs;
                // Stop looking once another frame would arrive too late, and wait out the remainder exactly.
                // Well past it means the meter is already running down, so wait for the next climb.
                if (releaseAt - now <= frameMs + 4 && now - releaseAt <= 35)
                {
                    while ((now = GetElapsedMs(startTicks)) < releaseAt - 0.5) Delay(1);
                    predicted = true;
                    break;
                }
            }
            // Never seen: use the usual hold time. Seen but not timed: allow for one more climb.
            if (now >= (seen ? Math.Max(Config.CastHoldMs + 220, 2600) : blindReleaseMs)) { usedTimer = true; break; }

            // The meter only appears about 100 ms after the press.
            if (now >= 100 && Read("HOLD", out double at) is double fill)
            {
                seen = true;
                lastFill = fill;
                predictor.Observe(at, fill);
                frameMs = frameMs * 0.7 + (GetElapsedMs(startTicks) - now + 2) * 0.3;
                // First readable only near the top: too late to time the climb, but still good.
                if (at >= 300 && fill >= 95 && predictor.AimAt == null) break;
            }
            Delay(2);
        }
        SetMouseDown(false);
        double releasedAt = GetElapsedMs(startTicks);

        // The meter freezes for a moment before its result animation. That is the true cast power.
        double? stoppedAt = null;
        bool pastTop = false;
        if (seen)
        {
            double highest = lastFill, previousAt = 0;
            while (GetElapsedMs(startTicks) < releasedAt + 95 && !_operationCancellation.IsCancellationRequested)
            {
                double? reading = Read("RELEASED", out double at);
                // The result animation tints and enlarges the meter, which ends the readable moment.
                if (reading == null && stoppedAt != null) break;
                if (reading is double fill)
                {
                    highest = Math.Max(highest, fill);
                    if (at - releasedAt >= 30)
                    {
                        bool settled = stoppedAt is double before && Math.Abs(before - fill) < 0.6 && at - previousAt >= 8;
                        stoppedAt = fill;
                        previousAt = at;
                        pastTop = highest - fill > 2.5;
                        if (settled && at - releasedAt >= 60) break;
                    }
                }
                Delay(2);
            }
        }
        double usedLead = Config.LearnedCastLeadMs;
        if (predicted && stoppedAt is double power && Config.EnableAutoTuneCastDelay)
        {
            Config.LearnedCastLeadMs = Math.Round(CastReleasePredictor.LearnLead(usedLead, trimMs, predictor.Rate, power, pastTop), 1);
            // Only a timed release says how long a full cast takes; it is the fallback when the meter is hidden.
            if (releasedAt is >= 350 and <= 1500) Config.CastHoldMs = (int)Math.Round(Config.CastHoldMs * 0.75 + releasedAt * 0.25);
            Config.Save();
        }
        _recorder.RecordEvent("cast-release", new { MeterSeen = seen, Predicted = predicted, ReleasedMs = Math.Round(releasedAt, 1),
            StoppedAtPercent = stoppedAt, PastTop = pastTop, RatePercentPerMs = Math.Round(predictor.Rate, 4), LeadMs = usedLead + trimMs, MeterHeight = meterHeight });
        SessionLogger.Instance.Log("CAST", !seen ? $"Cast meter never seen; released after {releasedAt:F0}ms."
            : $"Released after {releasedAt:F0}ms ({(predicted ? "timed" : "not timed")}, {predictor.Rate * 100:F1}%/100ms, lead {usedLead + trimMs:F0}ms). " +
              $"Meter stopped at {(stoppedAt is double stop ? $"{stop:F1}%" : "unknown")}{(pastTop ? " on the way down" : "")} ({meterHeight}px tall).");
        return new CastHold(seen, predicted, releasedAt, usedTimer);
    }

    private bool SteerAria(double nowMs, out bool noteInSight)
    {
        var notes = _ariaNotes.Falling(nowMs);
        noteInSight = notes.Length > 0;
        double fish = _ariaFish.X + _ariaFish.Velocity * Math.Clamp((nowMs - _ariaFish.At) / 1000, 0, .1);
        return _ariaPlanner.Decide(nowMs, fish, _ariaFish.Velocity, notes, _ariaNotes.NextNoteMs, _ariaNotes.NoticeMs);
    }

    private void PulseCentering()
    {
        ValidateGameplay();
        if(CurrentState!=MacroState.Reeling || !_centeringPlan.Active)return;
        double now=_clock.ElapsedMilliseconds(0);
        if(now>_centeringUntil){_centeringPlan.Reset();SetMouseDown(false);return;}
        if(now<_nextCenteringPulse)return;
        _nextCenteringPulse+=(Math.Floor((now-_nextCenteringPulse)/16)+1)*16;
        if(_ariaSteering){SetMouseDown(SteerAria(now,out _));return;}
        if(_centeringPlan.TryDuty(now,out double duty))SetMouseDown(_reelPulses.Choose(now,duty));
    }

    private (Mat Crop, DetectionResult Detection, long Ticks, double Ms) ObserveReelFrame(
        Func<Action?,(Mat Crop, DetectionResult Detection, long Ticks, double Ms)> observe)
    {
        ValidateGameplay();
        if(CurrentState!=MacroState.Reeling || _capture is ICooperativeFrameSource || _capture is RecordingFrameSource { SupportsHeartbeat:true })
        {
            var observed=observe(CurrentState==MacroState.Reeling?PulseCentering:null);
            try{ValidateGameplay();return observed;}
            catch{observed.Crop.Dispose();observed.Detection.Dispose();throw;}
        }
        var pending=_frameWorker.Value.Enqueue(()=>observe(null));
        using var completed=((IAsyncResult)pending).AsyncWaitHandle;
        Exception? interrupted=null;
        while(!pending.IsCompleted)
        {
            if(_frameWaiter.Value.WaitForCompletion(completed,4))break;
            try{PulseCentering();}
            catch(Exception ex){_centeringPlan.Reset();_input.ReleaseAll();_isMouseDown=false;interrupted=ex;break;}
        }
        var result=pending.GetAwaiter().GetResult();
        try
        {
            if(interrupted is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(interrupted).Throw();
            ValidateGameplay();return result;
        }
        catch{result.Crop.Dispose();result.Detection.Dispose();throw;}
    }

    private bool TryBeginCast()
    {
        // Serialize the final queue check and cast press with the UI request.
        // A request that wins this boundary prevents the cast; one arriving
        // after the press must finish that newly committed cycle.
        lock (_lifecycle)
        {
            _coordinator.ThrowIfCancelled();
            _operationCancellation.ThrowIfCancellationRequested();
            if (CurrentState != MacroState.Casting) return false;
            if (IsStopQueued) { Stop("Queued stop before next cast"); return false; }
            _cycleStarted = true;
            SetMouseDown(true);
            return true;
        }
    }

    private void SetMouseDown(bool down)
    {
        if (_isMouseDown != down)
        {
            if (down && CurrentState is MacroState.Casting or MacroState.Reeling)
                EnsureCursorInGameView(_activeWindow, _activeGeometry);
            IntPtr robloxHwnd = _desktop.FindRobloxWindow();
            int sx = -1, sy = -1, cx = -1, cy = -1;
            if (_desktop.GetCursorPos(out Win32.POINT pt))
            {
                sx = pt.X;
                sy = pt.Y;
                if (robloxHwnd != IntPtr.Zero && _desktop.ScreenToClient(robloxHwnd, ref pt))
                {
                    cx = pt.X;
                    cy = pt.Y;
                }
            }
            SessionLogger.Instance.LogInput(down ? "MouseDown" : "MouseUp", sx, sy, cx, cy);
            if (down)
            {
                _input.SendHardwareMouseDown(sx, sy, window: robloxHwnd);
            }
            else
            {
                _input.SendHardwareMouseUp(sx, sy, window: robloxHwnd);
            }
            _isMouseDown = down;
        }
        _reelPulses.Input(_clock.ElapsedMilliseconds(0), _isMouseDown);
        _reelMotion.Input(_clock.ElapsedMilliseconds(0), _isMouseDown);
        _centeringPlan.Input(_clock.ElapsedMilliseconds(0), _isMouseDown);
        _ariaPlanner.Input(_clock.ElapsedMilliseconds(0), _isMouseDown);
    }

    private void Transition(MacroState newState, string reason = "")
    {
        // Also catch requests arriving during post-catch rest or optional reward work.
        if (newState == MacroState.Casting && IsStopQueued)
        {
            Stop(CurrentState == MacroState.PostCatch ? "Queued stop after catch" : "Queued stop before next cast");
            return;
        }
        MacroState oldState = CurrentState;
        _recorder.RecordEvent("transition", new { From = oldState.ToString(), To = newState.ToString(), Reason = reason });
        if (newState != MacroState.PostCatch)
        {
            _catchBannerSeen = false;
            _catchFailureSeen = false;
        }

        double elapsed = (_stateStartTime > 0) ? GetElapsedMs(_stateStartTime) : 0;
        SessionLogger.Instance.LogState(oldState, newState, $"{reason} (Elapsed in {oldState}: {elapsed:F0}ms)");

        if (oldState == MacroState.Reeling && newState != MacroState.Reeling)
        { _fightMs += elapsed; _fightReels++; _fightEnd = System.Diagnostics.Stopwatch.GetTimestamp(); }

        SetMouseDown(false);
        CurrentState = newState;
        if (newState == MacroState.Casting) _cycleStarted = false;
        else if (newState is MacroState.Luring or MacroState.Reeling) _cycleStarted = true;
        if (newState == MacroState.Reeling)
        {
            _detectedRodProfile = null;
            _reelProgressWatch.Reset();
            _lastReelProgressCheck = null;
        }
        else _viewSafety.EndReel();
        if (newState is MacroState.Casting or MacroState.Reeling) _holdRecovery?.Reset();
        _missingNeedleRecovery.Reset();
        if (newState is MacroState.Casting or MacroState.PostCatch)
        {
            _ruinousHotbarSlot = null;
            _vision.ResetReelTheme();
            _viewReelVision.ResetReelTheme();
        }
        if (newState == MacroState.PostCatch) { _readyHotbarFrames = 0; }
        else { _catchBannerFrames = 0; }
        _stateStartTime = _clock.Timestamp;
        _lastBarSeenTime = _clock.Timestamp;
        _lastFishSeenTime = _clock.Timestamp;
        _lastBarPosSeenTime = 0;
        _prevBarWidth = 0;
        _lastReelObservationMs = 0; // Velocity samples belong to this reel.
        _prevBarCenter = 0;
        _barVelocity = 0;
        _prevFishX = 0;
        _fishVelocity = 0;
        _luringConfirmCount = 0;
        _pulseState = false;
        _lastPulseTime = 0;
        _reelPulses.Reset();
        _reelMotion.Reset();
        _centeringPlan.Reset();
        _prevBarVelocity = 0;
        _observedBarVelocity = _lastObservedBarMs = 0;
        _laserAvoidance.Reset();
        _hazardAvoidance.Reset();
        _parry.Reset();
        _markFollower.Reset();
        _noiseformZones.Reset();
        _ariaNotes.Reset();
        _ariaPlanner.Reset();
        _ariaSteering = false;
        _nextNoteScanMs = 0;
        _nextWarningScanMs = 0;
        _nextHazardScanMs = 0;
        _starburstUntilMs = 0;
        _starburstActive = false;
        _paleBarWidth = 0;
        _nextPaleWidthMs = 0;
        _lastGlow = null;
        _lastGlowMs = 0;
        _starburstBarLogged = false;
        _lastBarObservationMs = 0;
        _narrowBarSinceMs = 0;
        _narrowBarWidth = 0;
        _prevBarWidth = 0;
        _shakeMemoryX = 0;
        _shakeMemoryY = 0;
        _shakeRepeatCounter = 0;
    }

    private double GetElapsedMs(long startTicks)
    {
        return _clock.ElapsedMilliseconds(startTicks);
    }

    private void EnsureCursorInWater(IntPtr hwnd, Win32.RECT clientRect)
    {
        Win32.POINT clientTopLeft = new Win32.POINT { X = 0, Y = 0 };
        if (_desktop.ClientToScreen(hwnd, ref clientTopLeft))
        {
            // Center-anchored height-scaled targeting: offset to the right of avatar into open water.
            // Avoids avatar center corridor (width / 2), nameplate, level tag, clan tag, and aura bubble.
            int safeClientX = (clientRect.Width / 2) + (int)(clientRect.Height * 0.28);
            int safeClientY = (int)Math.Round(clientRect.Height * 0.42);
            int safeScreenX = clientTopLeft.X + safeClientX;
            int safeScreenY = clientTopLeft.Y + safeClientY;

            IntPtr winAtTarget = _desktop.WindowFromPoint(new Win32.POINT { X = safeScreenX, Y = safeScreenY });
            _desktop.GetWindowThreadProcessId(winAtTarget, out uint targetPid);
            if (targetPid == (uint)Environment.ProcessId)
            {
                // If right side is covered by macro window, offset to the left instead
                safeClientX = (clientRect.Width / 2) - (int)(clientRect.Height * 0.28);
                safeScreenX = clientTopLeft.X + safeClientX;
            }

            _input.SendHardwareMouseMove(safeScreenX, safeScreenY, safeClientX, safeClientY, hwnd);
        }
    }

    private void EnsureCursorInGameView(IntPtr hwnd, Win32.RECT clientRect)
    {
        if (_desktop.GetCursorPos(out Win32.POINT mousePt))
        {
            Win32.POINT clientTopLeft = new Win32.POINT { X = 0, Y = 0 };
            if (_desktop.ClientToScreen(hwnd, ref clientTopLeft))
            {
                int screenLeft = clientTopLeft.X;
                int screenTop = clientTopLeft.Y;
                int screenRight = screenLeft + clientRect.Width;
                int centerX = screenLeft + (clientRect.Width / 2);
                int avatarCorridor = (int)(clientRect.Height * 0.16);

                IntPtr winUnderCursor = _desktop.WindowFromPoint(mousePt);
                _desktop.GetWindowThreadProcessId(winUnderCursor, out uint curPid);
                uint macroPid = (uint)Environment.ProcessId;
                bool isCoveredByMacro = (curPid == macroPid);

                // Safe water zone: upper-middle gameplay area, offset from avatar centerline.
                // Lower 48% (Y > 0.50 * height) contains character avatar, boat deck, tooltips, and hotbars.
                // Upper 22% avoids topbar menu.
                // Center corridor (|X - centerX| < avatarCorridor) contains avatar head, nameplate, clan tag and aura.
                bool isInsideWater = (mousePt.X >= screenLeft + (int)(clientRect.Height * 0.02) &&
                                       mousePt.X <= screenRight - (int)(clientRect.Height * 0.02) &&
                                       Math.Abs(mousePt.X - centerX) >= avatarCorridor &&
                                       mousePt.Y >= screenTop + (int)(clientRect.Height * 0.22) &&
                                       mousePt.Y <= screenTop + (int)(clientRect.Height * 0.50));

                if (isInsideWater && !isCoveredByMacro)
                {
                    // Cursor is already safely inside open water. Do not move it!
                    return;
                }

                var target = FishingPressTarget.Find(clientRect.Width, clientRect.Height, point =>
                {
                    IntPtr hit = _desktop.WindowFromPoint(new Win32.POINT { X = screenLeft + point.X, Y = screenTop + point.Y });
                    _desktop.GetWindowThreadProcessId(hit, out uint pid);
                    return pid != macroPid;
                });
                if (!target.HasValue) throw new GameplayInterruptedException("Dashboard covers the available fishing press points.");
                _input.SendHardwareMouseMove(screenLeft + target.Value.X, screenTop + target.Value.Y,
                    target.Value.X, target.Value.Y, hwnd);
            }
        }
    }

    /// <summary>A place on the round Shake button that this app's own window leaves open: its middle if possible.</summary>
    private Point? FindUncoveredShakePoint(IntPtr window, int centerX, int centerY, int width, int height)
    {
        uint own = (uint)Environment.ProcessId;
        double radius = height * 0.048 * 0.7; // The button is about 66 px in radius in a 1369 px high window.
        for (int i = 0; i <= 8; i++)
        {
            double angle = (i - 1) * Math.PI / 4;
            var point = i == 0 ? new Point(centerX, centerY)
                : new Point((int)Math.Round(centerX + radius * Math.Cos(angle)), (int)Math.Round(centerY + radius * Math.Sin(angle)));
            if (point.X < 0 || point.Y < 0 || point.X >= width || point.Y >= height) continue;
            var screen = new Win32.POINT { X = point.X, Y = point.Y };
            if (!_desktop.ClientToScreen(window, ref screen)) return null;
            _desktop.GetWindowThreadProcessId(_desktop.WindowFromPoint(screen), out uint pid);
            if (pid != own) return point;
        }
        return null;
    }

    private bool CheckFishingView()
    {
        // Scene-only recovery must not preempt the bounded catch-verification
        // window. The catch animation itself changes the camera, and the worker
        // must read its banner before deciding whether fishing stopped working.
        if (CurrentState == MacroState.PostCatch && !_catchOutcome.IsFinalized
            && GetElapsedMs(_stateStartTime) <= 2000) return false;
        bool HoldNewInputs() => _viewSafety.IsSuspected && !_viewSafety.HasLiveReel && !_viewSafety.HasRecentProgress && !_viewSafety.HasRecoveryAttempt &&
            CurrentState is MacroState.Casting or MacroState.Luring;
        if (_viewChecked && GetElapsedMs(_lastViewCheck) < 1000) return HoldNewInputs();
        _viewChecked = true;
        _lastViewCheck = _clock.Timestamp;
        // Full context is needed for separated scene landmarks and pre-incident footage.
        // This runs once a second, not at the reel controller's capture frequency.
        using var frame = _shakeCapture.CaptureClientRegion(_activeWindow, 0, 0,
            _activeGeometry.Width, _activeGeometry.Height);
        if (frame == null || frame.Empty()) throw new GameplayInterruptedException("Invalid fishing view capture.");
        var status = _fishingView.Observe(frame);
        if (status == FishingViewStatus.Stable && _homeCheckDue && CheckHomeSpot(frame)) return true;
        bool liveReel = false;
        if (status is FishingViewStatus.Uncertain or FishingViewStatus.Changed)
        {
            // Separate detector state prevents the safety check from altering the reel controller.
            using var evidence = _viewReelVision.ProcessReelContext(frame,ReelTheme);
            liveReel = evidence.HasLiveReel;
            if (!liveReel && CurrentState == MacroState.Luring && Config.ShakeMode == "Visual")
            {
                var button = _viewReelVision.DetectShakeIcon(frame, 0, 0, frame.Height / 1080.0, false, incremental: true);
                if (button.Found)
                {
                    _viewSafety.ConfirmShakeButton();
                    return false;
                }
            }
            if (!_viewSafety.IsSuspected)
                _recorder.RecordEvent("position-suspected", new { State = CurrentState.ToString(),
                    Evidence = "Scene differs from the learned view; checking fishing evidence", LiveReel = liveReel, Outcome = "Unknown" });
        }
        if (_viewSafety.Observe(status, liveReel, Config.ReelTimeoutMs))
        {
            _input.ReleaseAll(); _isMouseDown = false;
            if (TryReturnToFishingSpot("Fishing view changed", frame))
            {
                WaitForFishingRetry("Returned to the saved fishing spot; verifying gameplay before the next cast", 1000, newRecoveryCycle: true);
                return true;
            }
            WaitForFishingRetry("Fishing view changed; cooling down before another verified fishing attempt", _viewSafety.NextCooldownMs(), newRecoveryCycle: true);
            return true;
        }
        return HoldNewInputs();
    }

    /// <summary>
    /// Post-catch check against the saved spot: saves it the first time, refreshes it while the
    /// character is still there, and records gradual drift. Returns true if it moved the character.
    /// </summary>
    private bool CheckHomeSpot(Mat frame)
    {
        _homeCheckDue = false;
        if (!_homeSpot.IsCaptured)
        {
            if (_homeSpot.Capture(frame))
                _recorder.RecordEvent("position-home-saved", new { Landmarks = _homeSpot.LandmarkCount,
                    Evidence = "Stable view after a confirmed catch" });
            return false;
        }
        var reading = _homeSpot.Measure(frame);
        if (reading.State == SpotState.Home)
        {
            _positionDrift.Reset();
            _homeSpot.RefreshIfHome(frame); // Follow day/night and weather lighting while still in place.
            return false;
        }
        bool drifted = _positionDrift.Observe(reading);
        _recorder.RecordEvent("position-drift", new { Reading = reading.ToString(), Strikes = _positionDrift.Strikes,
            State = CurrentState.ToString(), Outcome = "Unknown" });
        SessionLogger.Instance.Log("POSITION", $"Saved fishing spot check after catch: {reading}");
        // Only between a catch and the bite: never interrupt an active reel.
        if (!drifted || CurrentState is not (MacroState.Casting or MacroState.Luring)) return false;
        if (Config.EnableReturnToSpot) { _input.ReleaseAll(); _isMouseDown = false; }
        if (!TryReturnToFishingSpot("Gradual drift from the saved fishing spot", frame)) return false;
        _positionDrift.Reset();
        WaitForFishingRetry("Returned to the saved fishing spot after drift; verifying gameplay before the next cast", 1000, newRecoveryCycle: true);
        return true;
    }

    /// <summary>
    /// Measures the saved spot and, only when enabled, runs the bounded closed-loop return.
    /// True means the saved scenery lines up again (not that fishing works: a catch must confirm it).
    /// </summary>
    private bool TryReturnToFishingSpot(string reason, Mat current)
    {
        if (!_homeSpot.IsCaptured)
        {
            _recorder.RecordEvent("position-return", new { Reason = reason, Result = "NoSavedSpot", Outcome = "Unknown" });
            return false;
        }
        SpotReading Measure()
        {
            Delay(PositionSettleMs); // Validates focus/geometry and lets the camera catch up.
            using var frame = _shakeCapture.CaptureClientRegion(_activeWindow, 0, 0, _activeGeometry.Width, _activeGeometry.Height);
            if (frame == null || frame.Empty()) throw new GameplayInterruptedException("Invalid position capture.");
            return _homeSpot.Measure(frame);
        }
        if (!Config.EnableReturnToSpot)
        {
            // Evidence only: no settle delay, capture or input when the feature is off.
            var observed = _homeSpot.Measure(current);
            _recorder.RecordEvent("position-return", new { Reason = reason, Result = "Disabled", Reading = observed.ToString(), Outcome = "Unknown" });
            SessionLogger.Instance.Log("POSITION", $"{reason}; return-to-spot is off. Saved spot: {observed}");
            return false;
        }
        void Tap(MoveKey key, int ms)
        {
            byte vk = (byte)key;
            _input.keybd_event(vk, 0, 0, 0);
            try { Delay(ms); }
            finally { _input.keybd_event(vk, 0, Win32.KEYEVENTF_KEYUP, 0); }
        }
        var report = _positionReturn.Run(Measure, Tap, () => { _input.ReleaseAll(); _isMouseDown = false; }, _operationCancellation);
        bool aligned = report.Result is ReturnResult.Returned or ReturnResult.AlreadyHome;
        if (aligned) { _fishingView.Reset(); _viewChecked = false; }
        _recorder.RecordEvent("position-return", new { Reason = reason, Result = report.Result.ToString(),
            Start = report.Start.ToString(), Final = report.Final.ToString(), report.Taps, report.MoveMs,
            Attempt = _positionReturn.AttemptsSinceCatch, report.Steps, Outcome = "Unknown" });
        SessionLogger.Instance.Log("POSITION", $"{reason}: {report.Result} after {report.Taps} taps ({report.MoveMs} ms). {report.Start} -> {report.Final}");
        return aligned;
    }

    private void WorkerLoop(CancellationToken ct)
    {
        Stopwatch loopSw = new Stopwatch();
        Stopwatch visionSw = new Stopwatch();



        while (!ct.IsCancellationRequested)
        {
            try
            {
                CheckProductiveDeadline();
                ValidateGameplay();
                if (TryObserveLuringReel()) continue;
                if (_aquariumCleanupPending)
                {
                    WaitForFishingRetry("Clearing interrupted aquarium panel before resuming fishing");
                    continue;
                }
                if (CheckFishingView())
                {
                    _input.ReleaseAll(); _isMouseDown = false;
                    Delay(100); // Poll evidence while withholding fresh casts/shake clicks.
                    continue;
                }
                if (CurrentState == MacroState.Casting || (CurrentState == MacroState.PostCatch && _catchOutcome.IsFinalized))
                    _coordinator.DrainPending();
                ValidateGameplay();
                if (Config.EnableWatchdogRecovery && GetElapsedMs(_lastProgressTicks) > Math.Max(25, Config.WatchdogStallTimeoutSeconds) * 1000)
                { RecoverAndRestart("Workflow made no progress before its deadline"); continue; }
                loopSw.Restart();
                long nowTicks = _clock.Timestamp;

            IntPtr robloxHwnd = _desktop.FindRobloxWindow();
            if (robloxHwnd == IntPtr.Zero || !_desktop.GetClientRect(robloxHwnd, out Win32.RECT clientRect) || clientRect.Width <= 0 || clientRect.Height <= 0)
            {
                var telem = new TelemetryData
                {
                    State = CurrentState,
                    Action = "Waiting for Roblox window..."
                };
                PopulateTelemetryStats(telem);
                OnTelemetry?.Invoke(telem);
                Delay(200);
                continue;
            }

            int winW = clientRect.Width;
            int winH = clientRect.Height;
            double scaleFactor = winH / 1080.0;

            var window = new Size(winW, winH);
            var reelLayout = _vision.GetReelLayout(window);
            // Region captured for the reel and the catch banner.
            var reelCapture = _vision.GetReelCapture(reelLayout);
            // Track the reel itself moves in. Rod speeds scale with its width.
            var reelTrack = reelLayout.IsReference ? reelCapture : reelLayout.ReelRegion;
            int trackX1 = reelTrack.Left, trackX2 = reelLayout.IsReference ? reelLayout.CaptureRegion.Right : reelTrack.Right;
            int trackW = reelTrack.Width;

            // ==============================================================
            // STATE 1: CASTING
            // ==============================================================
            if (CurrentState == MacroState.Casting)
            {
                if (TryResumeVisibleReel()) continue;
                if (IsStopQueued) { Stop("Queued stop before next cast"); continue; }
                // Capture initial game preview frame so camera monitor is instantly live with dynamic rod vision
                Mat? castFrame = null;
                if (Config.PreviewEnabled)
                {
                    castFrame = _shakeCapture.CaptureClientRegion(robloxHwnd, 0, 0, winW, winH);
                    if (castFrame != null && !castFrame.Empty())
                    {
                        using var bgr = new Mat();
                        if (castFrame.Channels() == 4)
                            Cv2.CvtColor(castFrame, bgr, ColorConversionCodes.BGRA2BGR);
                        else
                            castFrame.CopyTo(bgr);

                        char rodKey = (!string.IsNullOrEmpty(Config.RodSlot) && char.IsDigit(Config.RodSlot[0])) ? Config.RodSlot[0] : '1';
                        int slotNum = Math.Clamp(rodKey - '0', 1, 9);
                        var rodRes = _vision.DetectRodEquipped(bgr, slotNum, generateDebug: true, fullViewportHeight: winH);
                        if (rodRes.AnnotatedFrame != null)
                        {
                            castFrame.Dispose();
                            castFrame = rodRes.AnnotatedFrame;
                        }
                    }
                }

                var telem = new TelemetryData
                {
                    State = MacroState.Casting,
                    Action = "Casting Rod...",
                    AnnotatedFrame = castFrame
                };
                PopulateTelemetryStats(telem);
                OnTelemetry?.Invoke(telem);

                // Ensure Roblox is foreground
                if (_desktop.GetForegroundWindow() != robloxHwnd)
                {
                    ValidateGameplay();
                    Delay(150);
                }

                // 1. Ensure the fishing rod is strictly equipped in hand before casting!
                EnsureRodEquipped(robloxHwnd, winW, winH);
                EnsureCursorInWater(robloxHwnd, clientRect);

                bool barEverFound = false;

                if (Config.EnableDynamicCastRelease)
                {
                    if (!TryBeginCast()) continue;
                    var hold = HoldCastToTop(robloxHwnd, winW, winH, _clock.Timestamp);
                    barEverFound = hold.MeterSeen;
                    if (_castTimerNotice.Observe(hold.UsedTimer))
                    {
                        SessionLogger.Instance.Log("CAST", "Power meter can't be read; casts are on the timer.");
                        OnCastTimerFallback?.Invoke();
                    }
                }
                else
                {
                    if (!TryBeginCast()) continue;
                    Delay(GetJitteredMs(Config.CastHoldMs, 8));
                    SetMouseDown(false);
                }

                // A missed meter is inconclusive: the cast may already be in flight.
                // Let normal shake/reel detection run until the bounded lure deadline
                // instead of sending another cast or recovery input immediately.
                if (Config.EnableDynamicCastRelease && !barEverFound)
                {
                    if (TryResumeVisibleReel()) continue;
                    SessionLogger.Instance.Log("CAST", "Cast meter not detected; waiting for shake/reel before deciding the cast failed.");
                    _lastProgressTicks = _clock.Timestamp;
                    Transition(MacroState.Luring, "Cast released without meter confirmation; waiting for bite");
                    continue;
                }

                _lastProgressTicks = _clock.Timestamp;

                // If bar was found, we are 100% certain the rod is in hand and bobber is in water!
                _lastKnownRodEquipped = true;
                _lastKnownRodStatus = "ROD: EQUIPPED";

                // Cast has finished holding and was released with the verified rod in hand.
                // The bobber is in flight/water. Proceed directly to Luring!
                SessionLogger.Instance.Log("CAST", $"Cast hold completed ({GetElapsedMs(_stateStartTime):F0}ms, barEverFound={barEverFound}). Bobber is in water. Transitioning to Luring.");
                // AFK mode watches for shake/reel immediately after release.
                if (!Config.AfkPerformanceMode) Delay(GetJitteredMs(Config.PostCastDelayMs, 40));
                Transition(MacroState.Luring, "Cast dispatched");
                RecordMissedFish(readChat: true);
                (_fightMs, _fightReels, _fightReel) = (0, 0, "");
                continue;
            }

            // Preview work is independent of the controller cadence (at most 10 Hz).
            bool shouldGenerateDebug = Config.PreviewEnabled && GetElapsedMs(_lastDebugFrameTick) >= 100.0;
            if (shouldGenerateDebug)
            {
                _lastDebugFrameTick = nowTicks;
            }

            // ==============================================================
            // STATE 2: LURING (WAITING FOR BITE)
            // ==============================================================
            if (CurrentState == MacroState.Luring)
            {
                long lastReelProbe = _clock.Timestamp;
                bool ReelArrived()
                {
                    if (GetElapsedMs(lastReelProbe) < 50) return false;
                    lastReelProbe = _clock.Timestamp;
                    return TryObserveLuringReel();
                }
                int safeTrackX1 = Math.Clamp(reelCapture.X, 0, winW - 1);
                int safeTrackY1 = Math.Clamp(reelCapture.Y, 0, winH - 1);
                int safeTrackW = Math.Clamp(reelCapture.Width, 1, winW - safeTrackX1);
                int safeTrackH = Math.Clamp(reelCapture.Height, 1, winH - safeTrackY1);
                bool bobberSettled = GetElapsedMs(_stateStartTime) >= 250;
                bool shakeActive = Config.EnableShakeClicks && Config.ShakeMode != "Disabled" && bobberSettled;
                bool pointedProbeDue = ReelTheme is MinigameTheme.Default or MinigameTheme.AutoCalibrate
                    && (_lastPointedAcquisitionTicks == 0 || GetElapsedMs(_lastPointedAcquisitionTicks) >= 250);
                bool needFullFrame = shouldGenerateDebug || pointedProbeDue || (shakeActive && Config.ShakeMode == "Visual");

                visionSw.Restart();
                using Mat? fullFrame = needFullFrame ? _shakeCapture.CaptureClientRegion(robloxHwnd, 0, 0, winW, winH) : null;
                using Mat? directTrackCrop = !needFullFrame ? _shakeCapture.CaptureClientRegion(robloxHwnd, safeTrackX1, safeTrackY1, safeTrackW, safeTrackH) : null;
                visionSw.Stop();

                DetectionResult luringDetect = new DetectionResult();
                var shakeResult = new ShakeDetectionResult();
                if (fullFrame != null && !fullFrame.Empty())
                {
                    using var trackCrop = new Mat(fullFrame, new Rect(safeTrackX1, safeTrackY1, safeTrackW, safeTrackH));
                    luringDetect = _vision.ProcessReel(trackCrop, safeTrackX1, safeTrackY1, window, ReelTheme, false, acquiring: true);
                    // This frame's reel area has just been checked.
                    lastReelProbe = _clock.Timestamp;
                    // Look for the button before the slower pointed-layout probe, which
                    // can wait while a button is up: the game shows it only before a reel.
                    if (!luringDetect.HasLiveReel && ((shakeActive && Config.ShakeMode == "Visual") || shouldGenerateDebug))
                    {
                        shakeResult = _vision.DetectShakeIcon(fullFrame, 0, 0, scaleFactor, shouldGenerateDebug, ReelArrived, incremental: true);
                        if (shakeResult.Interrupted) { shakeResult.AnnotatedFrame?.Dispose(); luringDetect.Dispose(); continue; }
                    }
                    bool pointedProbeCanWait = shakeActive && shakeResult.Found && _lastPointedAcquisitionTicks != 0
                        && GetElapsedMs(_lastPointedAcquisitionTicks) < 1000;
                    // pointed-layout begin
                    if(!luringDetect.HasLiveReel&&pointedProbeDue&&!pointedProbeCanWait)
                    {
                        _lastPointedAcquisitionTicks=_clock.Timestamp;
                        var pointed=_vision.TryAcquirePointedLayout(fullFrame, 0, _vision.GetReelLayout(window).ToReelY(0));
                        if(pointed is not null){luringDetect.Dispose();luringDetect=pointed;}
                    }
                    // pointed-layout end
                }
                else if (directTrackCrop != null && !directTrackCrop.Empty())
                {
                    luringDetect = _vision.ProcessReel(directTrackCrop, safeTrackX1, safeTrackY1, window, ReelTheme, false, acquiring: true);
                }

                if (!luringDetect.HasLiveReel && ReelArrived()) { shakeResult.AnnotatedFrame?.Dispose(); luringDetect.Dispose(); continue; }
                if (luringDetect.HasLiveReel)
                {
                    shakeResult.AnnotatedFrame?.Dispose();
                    _luringConfirmCount++;
                    if (_luringConfirmCount >= 2)
                    {
                        _lastProgressTicks = _clock.Timestamp;
                        EnsureCursorInGameView(robloxHwnd, clientRect);
                        Transition(MacroState.Reeling, "Reel minigame bar detected");
                        continue;
                    }
                    continue;
                }
                else
                {
                    _luringConfirmCount = 0;
                }

                CheckAquariumClaimHeartbeat();

                // Timeout check: self-heal and re-cast if no bite within LureTimeoutMs
                if (GetElapsedMs(_stateStartTime) > Config.LureTimeoutMs)
                {
                    shakeResult.AnnotatedFrame?.Dispose();
                    RecoverAndRestart($"Lure timeout ({Config.LureTimeoutMs / 1000}s without bite)");
                    continue;
                }

                string luringAction = bobberSettled ? "Luring (Waiting for bite)..." : "Bobber landing in water...";
                Mat? luringDebugFrame = null;

                if ((fullFrame != null && !fullFrame.Empty()) || (directTrackCrop != null && !directTrackCrop.Empty()))
                {
                    luringDebugFrame = shakeResult.AnnotatedFrame;

                    if (shakeActive && GetElapsedMs(_lastShakeClickTime) >= GetJitteredMs(Config.ShakeClickIntervalMs, 4))
                    {
                        _lastShakeClickTime = nowTicks;

                        ValidateGameplay();

                        if (Config.ShakeMode == "Navigation")
                        {
                            // Roblox UI Navigation: Toggle UI focus (Backslash '\' VK_OEM_5 = 0xDC) and activate (Enter VK_RETURN = 0x0D)
                            _input.keybd_event(0xDC, 0, 0, 0); // Backslash Down
                            Delay(10);
                            _input.keybd_event(0xDC, 0, Win32.KEYEVENTF_KEYUP, 0); // Backslash Up
                            Delay(15);
                            _input.keybd_event(0x0D, 0, 0, 0); // Enter Down
                            Delay(10);
                            _input.keybd_event(0x0D, 0, Win32.KEYEVENTF_KEYUP, 0); // Enter Up
                            luringAction = "⚡ KEY SHAKE (Roblox UI Nav: \\ + Enter)";
                        }
                        else if (shakeResult.Found)
                        {
                            int clickClientX = shakeResult.Center.X;
                            int clickClientY = shakeResult.Center.Y;

                            // Memory check: verify if target has moved or is persistent
                            int dx = Math.Abs(clickClientX - _shakeMemoryX);
                            int dy = Math.Abs(clickClientY - _shakeMemoryY);
                            if (dx > 30 || dy > 30)
                            {
                                _shakeMemoryX = clickClientX;
                                _shakeMemoryY = clickClientY;
                                _shakeRepeatCounter = 0;
                            }
                            else
                            {
                                _shakeRepeatCounter++;
                            }

                            // Allow up to ~30 ticks (1.5 seconds) on the same shake circle before bypassing static screen elements
                            int maxBypassTicks = Math.Max(30, Config.ShakeRepeatBypass * 3);
                            if (_shakeRepeatCounter <= maxBypassTicks)
                            {
                                _viewSafety.ConfirmShakeButton();
                                // Strictly clamp click coordinates within the Roblox game client area
                                int safeClickX = Math.Clamp(clickClientX, 0, winW - 1);
                                int safeClickY = Math.Clamp(clickClientY, 0, winH - 1);
                                if (FindUncoveredShakePoint(robloxHwnd, safeClickX, safeClickY, winW, winH) is { } open)
                                    (safeClickX, safeClickY) = (open.X, open.Y);

                                // Convert client coords to physical screen coordinates
                                Win32.POINT screenPt = new Win32.POINT { X = safeClickX, Y = safeClickY };
                                if (_desktop.ClientToScreen(robloxHwnd, ref screenPt))
                                {
                                    IntPtr windowAtPoint = _desktop.WindowFromPoint(screenPt);
                                    _desktop.GetWindowThreadProcessId(windowAtPoint, out uint ptPid);
                                    uint macroPid = (uint)Environment.ProcessId;
                                    bool isOccludedByMacro = (ptPid == macroPid);

                                    if (!isOccludedByMacro)
                                    {
                                        // Execute high-reliability hardware click (DirectInput, RawInput, SendInput, PostMessage)
                                        SendShakeClick(screenPt.X, screenPt.Y, safeClickX, safeClickY, robloxHwnd);
                                        luringAction = $"⚡ SHAKE CLICK @ ({safeClickX},{safeClickY})";

                                        // Visual confirmation on live preview monitor
                                        if (luringDebugFrame != null && !luringDebugFrame.Empty())
                                        {
                                            Cv2.Circle(luringDebugFrame, new Point(clickClientX, clickClientY), 28, Scalar.FromRgb(255, 52, 52), 3);
                                            Cv2.PutText(luringDebugFrame, "CLICKED!", new Point(Math.Max(5, clickClientX - 35), Math.Max(25, clickClientY - 25)),
                                                HersheyFonts.HersheySimplex, 0.65, Scalar.FromRgb(255, 52, 52), 2);
                                        }
                                    }
                                    else
                                    {
                                        luringAction = "⚠️ Shake circle covered by macro window";
                                        if (_shakeRepeatCounter == 0)
                                        {
                                            SessionLogger.Instance.Log("SHAKE", "The Shake button is behind this app's window. Move the window off the game.");
                                            _recorder.RecordEvent("shake-covered", new { X = safeClickX, Y = safeClickY });
                                        }
                                    }
                                }
                            }
                            else
                            {
                                // Persistent static target bypass
                                _shakeRepeatCounter = 0;
                                _shakeMemoryX = 0;
                                _shakeMemoryY = 0;
                                luringAction = "⚡ Bypassing static element...";
                            }
                        }
                        else
                        {
                            luringAction = "Watching for Shake Button...";
                        }
                    }
                }

                var luringTelem = new TelemetryData
                {
                    State = MacroState.Luring,
                    Action = luringAction,
                    VisionLatencyMs = visionSw.Elapsed.TotalMilliseconds,
                    AnnotatedFrame = luringDebugFrame
                };
                PopulateTelemetryStats(luringTelem);

                if (OnTelemetry != null)
                {
                    OnTelemetry.Invoke(luringTelem);
                }
                else
                {
                    luringTelem.Dispose();
                }

                CheckAntiAfkHeartbeat();

                // Throttle luring loop to a steady ~35 FPS to conserve CPU and provide smooth camera feed
                Delay(25);
                continue;
            }

            // Capture track crop directly from the Desktop DWM frame for REELING
            visionSw.Restart();
            Mat? CaptureReel(Rect area, Action? heartbeat) => _capture is RecordingFrameSource recorded
                ? recorded.CaptureReadOnly(robloxHwnd,area.X,area.Y,area.Width,area.Height,heartbeat)
                : heartbeat is not null && _capture is ICooperativeFrameSource cooperative
                ? cooperative.CaptureClientRegion(robloxHwnd,area.X,area.Y,area.Width,area.Height,heartbeat)
                : _capture.CaptureClientRegion(robloxHwnd,area.X,area.Y,area.Width,area.Height);
            (Mat Crop, DetectionResult Detection, long Ticks, double Ms) Observe(Action? heartbeat)
            {
                long ticks = _clock.Timestamp;
                double ms = _clock.ElapsedMilliseconds(0);
                Mat pixels = CaptureReel(reelCapture, heartbeat)
                    ?? throw new GameplayInterruptedException("Invalid gameplay capture. Resume explicitly.");
                try { return (pixels,_vision.ProcessReel(pixels,reelCapture.X,reelCapture.Y,window,ReelTheme,
                    shouldGenerateDebug&&CurrentState==MacroState.Reeling),ticks,ms); }
                catch { pixels.Dispose(); throw; }
            }
            var observation = ObserveReelFrame(Observe);
            using Mat crop=observation.Crop;
            // Every reel measurement below reads this view; banners read the whole crop.
            var reelView = _vision.GetReelView(crop, reelCapture.X, reelCapture.Y, reelLayout);
            using Mat reelCrop = reelView.Pixels;
            using DetectionResult detect=observation.Detection;
            long observationTicks=observation.Ticks;
            double observationMs=observation.Ms;
            visionSw.Stop();
            if (CurrentState == MacroState.Reeling && detect.HasLiveReel) _fightReel = detect.ResolvedTheme.ToString();
            if (CurrentState is MacroState.Reeling or MacroState.PostCatch)
            {
                bool newFailure = false;
                if (_lastFailureCheckTicks == 0 || GetElapsedMs(_lastFailureCheckTicks) >= 80)
                {
                    _lastFailureCheckTicks = _clock.Timestamp;
                    newFailure = _failureEvidence.Observe(CatchFailureDetector.Detect(crop!, winH));
                }
                if (!_catchFailureSeen && newFailure)
                {
                    _catchFailureSeen = true;
                    _missedFishBanner?.Dispose();
                    _missedFishBanner = crop!.RowRange(0, Math.Min(crop.Height, Math.Max(1, (int)(winH * .11)))).Clone();
                    _recorder.RecordEvent("catch-failure-evidence", new { Evidence = "Catch streak ended banner confirmed on two frames" });
                }
                if (CurrentState == MacroState.Reeling && _catchFailureSeen)
                {
                    _catchOutcome = new CatchOutcomeTracker();
                    _catchOutcome.Observe(false, true);
                    Transition(MacroState.PostCatch, "Catch streak ended; verifying loss");
                    continue;
                }
            }
            // ==============================================================
            // STATE 3: REELING (ACTIVE COMPUTER VISION PURSUIT)
            // ==============================================================
            if (CurrentState == MacroState.Reeling)
            {
                // A scenery false positive can survive every rod reset. Recover early,
                // then require fish evidence on fresh frames before re-entering reeling.
                if (_missingNeedleRecovery.Observe(detect.BarFound, detect.FishFound, GetElapsedMs(_stateStartTime)))
                {
                    SetMouseDown(false);
                    _recorder.RecordEvent("missing-needle-recovery", new { Reason = "Bar visible without a fish needle for 3 seconds", detect.BarLeft, detect.BarRight, detect.ReelProgressFound });
                    lock (_statistics) { UnknownCatches++; CurrentStreak = 0; }
                    _lifetimeUnknown++;
                    _missedFish = (DateTime.Now, false);
                    _recorder.RecordEvent("outcome", new { Outcome = "Unknown", Reason = "Fish needle missing during reel; retrying" });
                    RecoverAndRestart("Fish needle missing for 3 seconds; resetting rod and recasting");
                    continue;
                }
                // Slow fish can take longer than the stall deadline while their
                // catch meter keeps advancing. Bar/needle motion alone is not progress.
                if (detect.HasLiveReel && GetElapsedMs(observationTicks) <= 250 &&
                    (!_lastReelProgressCheck.HasValue || GetElapsedMs(_lastReelProgressCheck.Value) >= 250))
                {
                    _lastReelProgressCheck = _clock.Timestamp;
                    var fill = VisionProcessor.MeasureReelProgressFill(reelCrop, reelView.OffsetY, reelView.Height, detect.ResolvedTheme);
                    if (_reelProgressWatch.Observe(fill))
                    {
                        _lastProgressTicks = _clock.Timestamp;
                        _viewSafety.ConfirmReelProgress();
                        _recorder.RecordEvent("reel-progress", new { FillWidthPerViewportHeight = fill });
                    }
                }
                // Deadlines still run when observations are stale or the meter is frozen.
                if (_reelProgressWatch.IsStalled(Config.ReelTimeoutMs))
                {
                    lock (_statistics) { UnknownCatches++; CurrentStreak = 0; }
                    _lifetimeUnknown++;
                    _missedFish = (DateTime.Now, false);
                    _recorder.RecordEvent("outcome", new { Outcome = "Unknown", Reason = "Stall Timeout" });
                    RecoverAndRestart($"Reel progress stalled ({Config.ReelTimeoutMs / 1000}s without verified advance)");
                    continue;
                }
                // Positions are timestamped before capture/readback. Comparing
                // loop-start to analysis-completion can double-count slow work
                // and reject every subsequent otherwise-fresh observation.
                double previousObservationMs = _lastReelObservationMs;
                double dtSec = _lastReelObservationMs > 0 ? (observationMs - _lastReelObservationMs) / 1000 : .01;
                _lastReelObservationMs = observationMs;
                if (dtSec <= 0 || dtSec > .25)
                {
                    _prevBarCenter = _prevFishX = 0;
                    _barVelocity = _fishVelocity = _prevBarVelocity = 0;
                    _observedBarVelocity = _lastObservedBarMs = 0;
                    // Only motion history is invalid. Evaluate current positions
                    // and ordinary safety/deadline checks on this same tick.
                    dtSec = .01;
                }
                if (GetElapsedMs(observationTicks) > 250)
                {
                    _prevBarCenter = _prevFishX = 0;
                    _barVelocity = _fishVelocity = _prevBarVelocity = 0;
                    _observedBarVelocity = _lastObservedBarMs = 0;
                    _centeringPlan.Reset();
                    SetMouseDown(false);
                    Delay(1);
                    continue;
                }
                // Ensure Roblox is foreground
                if (_desktop.GetForegroundWindow() != robloxHwnd)
                {
                    ValidateGameplay();
                }

                // Start recorder session if enabled and not already active
                if (Config.EnableRecording && !_recorder.IsRecording)
                {
                    _recorder.StartSession(reelCapture.Width, reelCapture.Height);
                }

                // An effect can hide the bar while the reel is plainly still running.
                // Bounded, so a misread screen cannot hold the macro here.
                bool reelStillUp = detect.ReelStillUp && !_catchBannerSeen && _lastBarPosSeenTime > 0 && GetElapsedMs(_lastBarPosSeenTime) < 3000;
                if (detect.BarFound || detect.HasLiveReel || detect.ControlStunned || reelStillUp)
                    _lastBarSeenTime = _clock.Timestamp;

                ConfigureReelDynamics(detect.HasLiveReel ? detect.ResolvedTheme : MinigameTheme.Default, trackW, winW, winH);

                // Northstar-mutation fish flash a starburst over their own needle.
                // The needle search then latches onto a false target far away and
                // the bar was dragged off the fish. The burst is centred on the
                // fish, so it stands in for the needle while it covers it; a bar
                // reading whose width collapses under the burst is not trusted.
                if (Config.EnableHazardDodge && _prevFishX > 0 && GetElapsedMs(_lastFishSeenTime) < 1500)
                {
                    // The Oppressor's red "!" warning has a glow too, but its bar is read through it.
                    var glow = detect.BarAltered ? null : StarburstGlowDetector.Find(reelCrop, reelView.X, reelView.Height);
                    if (glow is { }) { _lastGlow = glow; _lastGlowMs = observationMs; }
                    if (glow is { } burst && _prevBarCenter > 0 && _prevBarWidth > 0 &&
                        burst.Right > _prevBarCenter - _prevBarWidth && burst.Left < _prevBarCenter + _prevBarWidth)
                        _starburstUntilMs = observationMs + StarburstHoldMs;
                    if (StarburstGlowDetector.TryCorrectFish(glow, _prevFishX, detect.FishFound, detect.FishX, trackW, out double glowFishX))
                    {
                        if (!_starburstActive)
                            _recorder.RecordEvent("starburst-occlusion", new { ReadFishX = detect.FishFound ? detect.FishX : (int?)null, GlowX = glowFishX, glow!.Value.Left, glow.Value.Right });
                        _starburstActive = true;
                        _starburstUntilMs = observationMs + StarburstHoldMs;
                        detect.FishFound = true;
                        detect.FishX = (int)Math.Round(glowFishX);
                    }
                    else _starburstActive = false;
                }
                else _starburstActive = false;
                // The burst and its fading halo wash out part of the bar, so the
                // bar search clips it or loses it. Until the halo is gone, a bar
                // whose width changed is not trusted, and the last bar is carried
                // forward for longer than an ordinary occlusion.
                bool underStarburst = observationMs < _starburstUntilMs;
                // A burst can clip the bar a frame before the burst itself is
                // recognised; that half-bar dragged the bar estimate far off.
                // A sudden collapse in width is not trusted until it persists
                // (a real width change holds; a clipped read does not).
                // A missed Oppressor parry really does shrink the bar to 0.85x.
                // A wrong Noiseform zone shrinks it to 0.72x.
                // A missed Pinion's Aria note shrinks it to 0.85x.
                double clippedBar = detect.ResolvedTheme switch { MinigameTheme.Oppressor => .8, MinigameTheme.Noiseform => .65, MinigameTheme.PinionsAria => .75, _ => .85 };
                if (detect.BarFound && !detect.BarAltered && _prevBarWidth > 0 && detect.BarWidth < _prevBarWidth * clippedBar)
                {
                    if (_narrowBarSinceMs <= 0 || Math.Abs(detect.BarWidth - _narrowBarWidth) > _narrowBarWidth * .05)
                    { _narrowBarSinceMs = observationMs; _narrowBarWidth = detect.BarWidth; }
                    if (observationMs - _narrowBarSinceMs < 400) detect.BarFound = false;
                }
                else if (detect.BarFound) _narrowBarSinceMs = 0;
                if (underStarburst && detect.BarFound && _prevBarWidth > 0 &&
                    Math.Abs(detect.BarWidth - _prevBarWidth) > _prevBarWidth * .08)
                    detect.BarFound = false;
                // The bar is still plainly visible through the burst, only washed
                // pale. Read it as the pale run on the dark track instead of
                // carrying a stale bar forward while the real one drifts away.
                if (Config.EnableHazardDodge && crop != null)
                {
                    if (!underStarburst && detect.BarFound && observationMs >= _nextPaleWidthMs)
                    {
                        if (StarburstGlowDetector.MeasureBarWidth(reelCrop, reelView.X, detect.BarCenter, detect.BarWidth) is int pale)
                            _paleBarWidth = pale;
                        _nextPaleWidthMs = observationMs + 500;
                    }
                    else if (underStarburst && !detect.BarFound && _paleBarWidth > 0 && _prevBarCenter > 0 && _prevBarWidth > 0 &&
                        _lastGlow is { } recentGlow && observationMs - _lastGlowMs <= StarburstHoldMs &&
                        StarburstGlowDetector.FindBar(reelCrop, reelView.X, recentGlow, _paleBarWidth, _prevBarCenter) is { } paleBar &&
                        Math.Abs((paleBar.Left + paleBar.Right) / 2.0 - _prevBarCenter) <= trackW * .35)
                    {
                        double center = (paleBar.Left + paleBar.Right) / 2.0;
                        detect.BarFound = true;
                        detect.BarWidth = _prevBarWidth;
                        detect.BarCenter = center;
                        detect.BarLeft = (int)Math.Round(center - _prevBarWidth / 2.0);
                        detect.BarRight = detect.BarLeft + _prevBarWidth;
                        if (!_starburstBarLogged)
                            _recorder.RecordEvent("starburst-bar", new { paleBar.Left, paleBar.Right, Center = center, recentGlow.CenterX });
                        _starburstBarLogged = true;
                    }
                }
                if (!underStarburst) _starburstBarLogged = false;

                double previousObservedBarVelocity = _observedBarVelocity;
                if (detect.BarFound)
                {
                    // Input-aware velocity includes expected acceleration even
                    // when two images have exactly the same center. Recovery
                    // must judge delivered response from measured motion only.
                    double measuredMs = observationMs - _lastObservedBarMs;
                    _observedBarVelocity = _lastObservedBarMs > 0 && measuredMs is > 0 and <= 250
                        ? (detect.BarCenter - _prevBarCenter) * 1000 / measuredMs : 0;
                    _lastObservedBarMs = observationMs;
                    _lastBarObservationMs = observationMs;
                    // Bar velocity smoothing (pixels per second)
                    if (_prevBarCenter > 0 && dtSec > 0)
                    {
                        double release = (Config.EnableAdaptiveRodDynamics ? _releaseEstimator?.Pull ?? _gravityFallAccel / 1188.0 : _gravityFallAccel / 1188.0) * trackW;
                        _barVelocity = Math.Clamp(_reelMotion.CaptureVelocity(previousObservationMs, observationMs,
                            _prevBarCenter, detect.BarCenter, _estRodPullAccel, release), -2.1 * trackW, 2.1 * trackW);

                        // Online Adaptive Rod Dynamic Calibration:
                        // Measures actual rod pull acceleration during MouseDown to auto-tune to any rod
                        if (_isMouseDown && _barVelocity > _prevBarVelocity && detect.BarCenter < trackX2 - .067 * trackW && dtSec >= 0.01)
                        {
                            double measuredAccel = (_barVelocity - _prevBarVelocity) / dtSec;
                            _rodEstimator ??= new BoundedRodEstimator(_baseRodPullAccel / 1188.0);
                            _rodEstimator.Observe(measuredAccel / trackW, dtSec, detect.FishFound, visionSw.Elapsed.TotalMilliseconds <= 100);
                            if (Config.EnableAdaptiveRodDynamics) _estRodPullAccel = _rodEstimator.Pull * trackW;
                        }
                        else if (!_isMouseDown && _barVelocity < _prevBarVelocity && detect.BarCenter > trackX1 + .067 * trackW)
                            _releaseEstimator?.Observe((_prevBarVelocity - _barVelocity) / dtSec / trackW,
                                dtSec, detect.FishFound, visionSw.Elapsed.TotalMilliseconds <= 100);
                    }
                    else
                    {
                        _barVelocity = 0;
                    }
                    _prevBarCenter = detect.BarCenter;
                    _prevBarVelocity = _barVelocity;
                }
                else _observedBarVelocity = _lastObservedBarMs = 0;

                // Fish target tracking with seamless trajectory extrapolation
                bool hasFishTarget = false;
                double targetFishX = 0;

                if (detect.FishFound)
                {
                    // Outlier rejection: if fish was recently tracked (< 250ms),
                    // reject sudden teleportations > 175px in a single tick as background clutter
                    double jumpDist = (_prevFishX > 0 && GetElapsedMs(_lastFishSeenTime) < 250)
                        ? Math.Abs(detect.FishX - _prevFishX)
                        : 0;

                    if (jumpDist > .147 * trackW)
                    {
                        // Momentary anomaly / reflection: extrapolate previous continuous trajectory
                        double timeSinceSeenSec = GetElapsedMs(_lastFishSeenTime) / 1000.0;
                        double dampFactor = Math.Max(0, 1.0 - (timeSinceSeenSec / 0.4));
                        targetFishX = _prevFishX + (_fishVelocity * timeSinceSeenSec * dampFactor);
                        targetFishX = Math.Clamp(targetFishX, trackX1 + 10, trackX2 - 10);
                        hasFishTarget = true;
                    }
                    else
                    {
                        _lastFishSeenTime = nowTicks;
                        hasFishTarget = true;
                        targetFishX = detect.FishX;

                        // Fish velocity smoothing with instant response on direction reversals
                        if (_prevFishX > 0 && dtSec > 0)
                        {
                            double rawFVel = (detect.FishX - _prevFishX) / dtSec;
                            rawFVel = Math.Clamp(rawFVel, -2.1 * trackW, 2.1 * trackW);
                            double alpha = (rawFVel * _fishVelocity < 0 && Math.Abs(rawFVel) > 40.0) ? 0.85 : 0.60;
                            _fishVelocity = (_fishVelocity * (1.0 - alpha)) + (rawFVel * alpha);
                        }
                        else
                        {
                            _fishVelocity = 0;
                        }
                        _prevFishX = detect.FishX;
                    }
                }
                else if (_prevFishX > 0 && (GetElapsedMs(_lastFishSeenTime) < 400 ||
                    (underStarburst && GetElapsedMs(_lastFishSeenTime) < StarburstMaxBlindMs) ||
                    // Slashes hide the harpoon for about half a second at a time while its bar stays in view.
                    (detect.BarFound && detect.ResolvedTheme is MinigameTheme.HalibutHarpoon or MinigameTheme.PinionsAria && GetElapsedMs(_lastFishSeenTime) < 1000) ||
                    // Gold bursts and fire hide the Wishkeeper marker the same way; its bar is still read.
                    (detect.BarFound && detect.ResolvedTheme == MinigameTheme.Wishkeeper && GetElapsedMs(_lastFishSeenTime) < 1000)))
                {
                    // Extrapolate needle position during momentary occlusion (water splash, particles)
                    double timeSinceSeenSec = GetElapsedMs(_lastFishSeenTime) / 1000.0;
                    double dampFactor = Math.Max(0, 1.0 - (timeSinceSeenSec / 0.4));
                    targetFishX = _prevFishX + (_fishVelocity * timeSinceSeenSec * dampFactor);
                    targetFishX = Math.Clamp(targetFishX, trackX1 + 10, trackX2 - 10);
                    hasFishTarget = true;
                }

                string action = "";
                double? blindBarVelocity = null;
                bool hasBarTarget = false;
                double targetBarCenter = 0;
                int targetBarLeft = 0;
                int targetBarRight = 0;
                int barW = detect.BarWidth;

                if (detect.BarFound)
                {
                    hasBarTarget = true;
                    targetBarCenter = detect.BarCenter;
                    targetBarLeft = detect.BarLeft;
                    targetBarRight = detect.BarRight;
                    _lastBarPosSeenTime = nowTicks;
                    _prevBarWidth = detect.BarWidth;
                }
                // The catch-progress meter disappears with the reel when the fish is
                // caught, while the catch art can still read as a needle. Carrying the
                // bar forward then pressed through the catch, and releasing that hold
                // threw a fresh cast (seen after F6 stops). Occlusions keep the meter.
                else if (_prevBarCenter > 0 && hasFishTarget && detect.ReelProgressFound &&
                    (GetElapsedMs(_lastBarPosSeenTime) < 300 ||
                    (underStarburst && GetElapsedMs(_lastBarPosSeenTime) < StarburstMaxBlindMs)))
                {
                    // Extrapolate bar position during momentary visual occlusion (e.g. Seraphic rod ability, beam of light, radiant particle burst)
                    double timeSinceSeenSec = GetElapsedMs(_lastBarPosSeenTime) / 1000.0;
                    if (underStarburst && _lastBarObservationMs > 0 && observationMs > _lastBarObservationMs)
                    {
                        // A long blind spell: the bar keeps falling while released and
                        // rising while held, so follow the inputs actually sent. A
                        // frozen estimate let the real bar drop off the fish.
                        double blindSec = (observationMs - _lastBarObservationMs) / 1000.0;
                        double fall = (Config.EnableAdaptiveRodDynamics ? _releaseEstimator?.Pull ?? _gravityFallAccel / 1188.0 : _gravityFallAccel / 1188.0) * trackW;
                        var moved = _reelMotion.Integrate(_lastBarObservationMs, observationMs, _estRodPullAccel, fall);
                        targetBarCenter = _prevBarCenter + _barVelocity * blindSec + moved.Displacement;
                        blindBarVelocity = _barVelocity + moved.Velocity;
                    }
                    else
                    {
                        double dampFactor = Math.Max(0, 1.0 - (timeSinceSeenSec / 0.3));
                        targetBarCenter = _prevBarCenter + (_barVelocity * timeSinceSeenSec * dampFactor);
                    }
                    targetBarCenter = Math.Clamp(targetBarCenter, trackX1 + 20, trackX2 - 20);
                    barW = _prevBarWidth > 0 ? _prevBarWidth : (int)Math.Round(trackW * 0.25);
                    targetBarLeft = (int)Math.Round(targetBarCenter - barW / 2.0);
                    targetBarRight = (int)Math.Round(targetBarCenter + barW / 2.0);
                    hasBarTarget = true;
                    _lastBarSeenTime = _clock.Timestamp;
                }

                if (!hasBarTarget || !hasFishTarget) _centeringPlan.Reset();
                double controlVelocity = blindBarVelocity ?? _barVelocity;
                // timing-only begin
                _diagnosticDecisionCaptureTicks = observationTicks;
                _diagnosticDecisionTicks = _clock.Timestamp;
                // timing-only end
                double decisionMs = _clock.ElapsedMilliseconds(0);
                if (detect.BarFound && detect.FishFound)
                {
                    double release = (Config.EnableAdaptiveRodDynamics ? _releaseEstimator?.Pull ?? _gravityFallAccel / 1188.0 : _gravityFallAccel / 1188.0) * trackW;
                    var current = _reelMotion.Project(observationMs, decisionMs, detect.BarCenter, _barVelocity, _estRodPullAccel, release);
                    targetBarCenter = current.Position;
                    controlVelocity = current.Velocity;
                    targetFishX += _fishVelocity * Math.Clamp((decisionMs - observationMs) / 1000.0, 0, 0.25);
                }
                // The Oppressor's spiked ball must be parried: keep the bar over its
                // landing spot and press the special action when the spot lights up.
                bool coveringParry = false;
                if (Config.EnableHazardDodge && detect.ResolvedTheme == MinigameTheme.Oppressor && !detect.ControlStunned)
                {
                    int spotBarLeft = targetBarLeft, spotBarRight = targetBarRight;
                    // A brief unread bar must not cost the parry: an unanswered spot
                    // is a certain miss, so press on the last evidence there is.
                    if (_parry.Observe(observationMs, detect.Parry, spotBarLeft, spotBarRight, hasBarTarget))
                        PressSpecialAction(detect.Parry!.Value, spotBarLeft, spotBarRight);
                    if (hasBarTarget && _parry.TryTarget(decisionMs, barW, hasFishTarget ? targetFishX : targetBarCenter, out double coverX))
                    { targetFishX = coverX; hasFishTarget = coveringParry = true; }
                }
                // Only the zone with the announced shape helps; the others shrink the
                // bar. They are up for about two seconds, in which losing the fish
                // costs less progress than the right zone gives.
                bool coveringZone = false;
                if (Config.EnableHazardDodge && detect.ResolvedTheme == MinigameTheme.Noiseform)
                {
                    if (_noiseformZones.ObserveZones(observationMs, detect.Zones))
                        _recorder.RecordEvent("noiseform-zones", new { Announced = _noiseformZones.Announced?.ToString(),
                            Zones = detect.Zones!.Select(z => new { Shape = z.Shape.ToString(), z.Left, z.Right }) });
                    double railInset = trackW * .034;
                    if (hasBarTarget && _noiseformZones.TryTarget(decisionMs, barW, hasFishTarget ? targetFishX : targetBarCenter,
                        trackX1 + railInset, trackX2 - railInset, out double zoneX))
                    { targetFishX = zoneX; hasFishTarget = coveringZone = true; }
                }
                bool coveringSpot = coveringParry || coveringZone;
                // Dynamic Bar-Relative Geometry (Calibrated via active Rod Profile)
                double dynEdgeMargin = Math.Clamp(barW * _edgeMarginFactor, 20.0, 95.0);
                double dynDeadzone = Math.Clamp(barW * _deadzoneFactor, 2.0, 6.0);

                _ariaSteering = false;
                if (detect.BarFound && detect.ResolvedTheme == MinigameTheme.PinionsAria)
                    _ariaPlanner.Observe(observationMs, detect.BarLeft, detect.BarRight, trackX1 + trackW * .041, trackX2 - trackW * .041,
                        detect.FishFound ? detect.FishX : null);

                if (hasBarTarget && hasFishTarget)
                {
                    var laser = detect.BarFound && detect.FishFound
                        ? ReelLaserDetector.Find(reelCrop, reelView.X, reelView.OffsetY, reelView.Height) : null;
                    bool avoidingLaser = _laserAvoidance.TryTarget(decisionMs, laser, targetBarCenter, barW,
                        targetFishX, trackX1, trackX2, out double safeTarget);
                    if (avoidingLaser) targetFishX = safeTarget;
                    // Olympian Devil telegraphs (violet beam column, harp sun block,
                    // "!" lightning). The laser escape keeps priority when both exist.
                    // Telegraphs last at least 500ms and the avoidance holds every
                    // zone between scans, so one scan per 40ms is enough and keeps
                    // fast capture cadences from paying for it on every frame.
                    IReadOnlyList<ReelHazard>? hazards = null;
                    if (Config.EnableHazardDodge && !avoidingLaser && !coveringSpot && detect.BarFound && detect.FishFound &&
                        decisionMs >= _nextHazardScanMs)
                    {
                        hazards = OlympianHazardDetector.Find(reelCrop, reelView.X, reelView.OffsetY, reelView.Height);
                        // The Northstar burst halo has the sun block's warm colour.
                        // So do flames over the Halibut Harpoon's gold frame and on the Pinion's Aria.
                        if ((underStarburst || detect.ResolvedTheme is MinigameTheme.HalibutHarpoon or MinigameTheme.PinionsAria) && hazards.Count > 0)
                            hazards = hazards.Where(h => h.Kind != ReelHazardKind.SunBlock).ToList();
                        _nextHazardScanMs = decisionMs + 40;
                    }
                    double hazardTarget = targetFishX;
                    bool avoidingHazard = !avoidingLaser && Config.EnableHazardDodge &&
                        _hazardAvoidance.TryTarget(decisionMs, hazards, targetBarCenter, barW,
                            targetFishX, trackX1, trackX2, out hazardTarget);
                    if (avoidingHazard) { targetFishX = hazardTarget; safeTarget = hazardTarget; }
                    bool dodging = avoidingLaser || avoidingHazard;
                    // The Halibut Harpoon's "!" pays out only inside the bar, so the
                    // bar may sit off-centre from the fish while one is up.
                    double aimX = targetFishX, markTarget = targetFishX;
                    bool holdingMark = !dodging && _markFollower.TryTarget(decisionMs, detect.RailMark, barW,
                        targetFishX, dynEdgeMargin + barW * .03, trackX1, trackX2, out markTarget)
                        && Math.Abs(markTarget - targetFishX) > .5;
                    if (holdingMark) aimX = markTarget;
                    double release = (Config.EnableAdaptiveRodDynamics ? _releaseEstimator?.Pull ?? _gravityFallAccel / 1188.0 : _gravityFallAccel / 1188.0) * trackW;
                    _centeringPlan.Configure(decisionMs, targetBarCenter, controlVelocity, aimX, dodging || coveringSpot || holdingMark ? 0 : _fishVelocity,
                        _estRodPullAccel, release, _isMouseDown, trackLeft: trackX1, trackRight: trackX2, barHalfWidth: barW / 2.0);
                    // The spot closes in about a second and a half; normal centring needs longer.
                    if (coveringSpot) _centeringPlan.Hurry();
                    _centeringUntil = decisionMs + 250;
                    _nextCenteringPulse = decisionMs + 16;

                    double error = aimX - targetBarCenter;

                    // 1. CRITICAL OVERRIDE: Fish near edges of safe zone (immediate recovery)
                    // Velocity-predictive edge defense: anticipate when an agile fish is darting towards the edge
                    double edgeLeadSec = Math.Clamp(Math.Abs(_fishVelocity) / (2.0 * Math.Max(200.0, _estRodPullAccel)), 0.05, 0.16);
                    double projectedFishRight = targetFishX + (_fishVelocity > 0 ? _fishVelocity * edgeLeadSec : 0);
                    double projectedFishLeft = targetFishX + (_fishVelocity < 0 ? _fishVelocity * edgeLeadSec : 0);

                    if (dodging)
                    {
                        // Keep the normal stopping-distance controller, but do
                        // not let its fish-edge override pull back into a hazard.
                        if (avoidingLaser ? _laserAvoidance.Overlaps(targetBarCenter, barW)
                            : _hazardAvoidance.Overlaps(targetBarCenter, barW))
                        {
                            bool escapeRight = safeTarget > targetBarCenter;
                            SetMouseDown(escapeRight);
                            _reelPulses.Force(_clock.ElapsedMilliseconds(0), escapeRight);
                        }
                        else
                        {
                            _centeringPlan.TryDuty(decisionMs, out double duty);
                            SetMouseDown(_reelPulses.Choose(_clock.ElapsedMilliseconds(0), duty));
                        }
                        action = avoidingLaser ? "Avoiding laser pulse" : "Dodging " + _hazardAvoidance.Describe();
                    }
                    else if (detect.ResolvedTheme == MinigameTheme.PinionsAria && Config.EnableHazardDodge && _ariaPlanner.Ready(decisionMs))
                    {
                        // A missed note costs more than leaving the fish for a moment, and
                        // makes the bar smaller for the next one, so the notes come first.
                        _ariaFish = (decisionMs, targetFishX, detect.FishFound ? _fishVelocity : 0);
                        _ariaSteering = true;
                        SetMouseDown(SteerAria(decisionMs, out bool noteInSight));
                        action = noteInSight ? "Catching note" : "Following fish";
                    }
                    else if (coveringSpot)
                    {
                        // Stop on the spot instead of chasing the fish edge.
                        _centeringPlan.TryDuty(decisionMs, out double duty);
                        SetMouseDown(_reelPulses.Choose(_clock.ElapsedMilliseconds(0), duty));
                        action = coveringZone ? $"Covering the {_noiseformZones.Announced} zone" : "Covering parry spot";
                    }
                    else
                    {
                        double aPull = _estRodPullAccel;
                        double aFall = release;
                        double uHover = aFall / (aPull + aFall);
                        switch (ReelOverridePolicy.Decide(error, dynDeadzone,
                            targetBarLeft, targetBarRight, dynEdgeMargin,
                            projectedFishLeft, projectedFishRight,
                            controlVelocity, holdingMark ? 0 : _fishVelocity, aPull, aFall))
                        {
                            case ReelOverrideAction.CoastRight:
                                SetMouseDown(false);
                                action = "Coast Right ->";
                                _reelPulses.Force(_clock.ElapsedMilliseconds(0), false);
                                break;
                            case ReelOverrideAction.BrakeLeft:
                                SetMouseDown(true);
                                action = "<- Brake Left";
                                _reelPulses.Force(_clock.ElapsedMilliseconds(0), true);
                                break;
                            case ReelOverrideAction.EmergencyRight:
                                if (detect.BarFound && detect.FishFound) _centeringPlan.KeepEdgeInput(true);
                                SetMouseDown(true);
                                action = "EMERGENCY RIGHT >>";
                                _reelPulses.Force(_clock.ElapsedMilliseconds(0), true);
                                break;
                            case ReelOverrideAction.EmergencyLeft:
                                if (detect.BarFound && detect.FishFound) _centeringPlan.KeepEdgeInput(false);
                                SetMouseDown(false);
                                action = "<< EMERGENCY LEFT";
                                _reelPulses.Force(_clock.ElapsedMilliseconds(0), false);
                                break;
                            default:
                                _centeringPlan.TryDuty(decisionMs, out double throttle);

                                // Settle desired versus actual held milliseconds;
                                // unequal observation intervals must not bias hover.
                                SetMouseDown(_reelPulses.Choose(_clock.ElapsedMilliseconds(0), throttle));
                                if (Math.Abs(error) <= dynDeadzone)
                                {
                                    action = $"Locked Center [{throttle:P0}]";
                                }
                                else if (throttle > uHover + .05)
                                {
                                    action = $"PULL RIGHT >> [{throttle:P0}]";
                                }
                                else if (throttle < uHover - .05)
                                {
                                    action = $"<< DROP LEFT [{throttle:P0}]";
                                }
                                else
                                {
                                    action = $"Tracking [{(error >= 0 ? "+" : "")}{error:0}px]";
                                }
                                if (holdingMark) action = "Keeping ! in the bar: " + action;
                                break;
                        }
                    }
                }
                else if (hasBarTarget || detect.ResolvedTheme == MinigameTheme.Oppressor && !detect.ControlStunned &&
                    !_catchBannerSeen && (_parry.AwaitingReturn(observationMs) || reelStillUp))
                {
                    // The hit shakes the reel. Hover so the bar stays about where it
                    // is; letting go drops it to the far left before the ball returns.
                    if (!hasBarTarget) _lastBarSeenTime = _clock.Timestamp;
                    action = hasBarTarget ? "Searching for Needle..." : _parry.AwaitingReturn(observationMs) ? "Holding through the parry" : "Holding while the bar is hidden";
                    if (GetElapsedMs(_lastPulseTime) >= _pulseDuration)
                    {
                        _pulseState = !_pulseState;
                        _lastPulseTime = _clock.Timestamp;
                        _pulseDuration = _pulseState ? Config.HoverDownMs : Config.HoverUpMs;
                    }
                    SetMouseDown(_pulseState);
                }
                else
                {
                    action = detect.ControlStunned ? "Bar stunned; waiting" : "Bar Disappeared / Concluding...";
                    SetMouseDown(false);
                }

                _holdRecovery ??= new ReelHoldRecovery(_clock);
                if (_holdRecovery.Observe(detect.BarFound && detect.FishFound && detect.ReelProgressFound,
                    _isMouseDown, detect.BarCenter, detect.FishX, detect.BarWidth, _observedBarVelocity, previousObservedBarVelocity))
                {
                    // A duplicate down cannot repair a game-side held-state
                    // mismatch. Emit one bounded real release/press edge through
                    // the normal validated path, keeping its input histories in sync.
                    _centeringPlan.Reset();
                    SetMouseDown(false);
                    Delay(20);
                    SetMouseDown(true);
                    _recorder.RecordEvent("reel-input-retry", new { Reason = "Released and repressed unresponsive right hold", detect.BarCenter, detect.FishX, BarVelocity = _barVelocity, ObservedBarVelocity = _observedBarVelocity });
                    action = "Repressing unresponsive right hold";
                }
                else if (_holdRecovery.ObserveRelease(detect.BarFound && detect.FishFound && detect.ReelProgressFound,
                    _isMouseDown, detect.BarCenter, detect.FishX, detect.BarWidth, _observedBarVelocity, previousObservedBarVelocity))
                {
                    // A dropped release leaves Roblox holding right even when _isMouseDown is false.
                    // Emit a bounded press/release edge through the normal validated path.
                    _centeringPlan.Reset();
                    SetMouseDown(true);
                    Delay(20);
                    SetMouseDown(false);
                    _recorder.RecordEvent("reel-input-retry", new { Reason = "Pressed and released unresponsive release", detect.BarCenter, detect.FishX, BarVelocity = _barVelocity, ObservedBarVelocity = _observedBarVelocity });
                    action = "Releasing unresponsive right hold";
                }

                // Dynamically check for in-game catch notification banner (confirmed catch)
                if (detect.HasLiveReel) { _catchBannerSeen = false; _catchBannerFrames = 0; }
                else if (crop != null)
                {
                    _catchBannerFrames = (detect.CatchNotificationFound ?? _vision.DetectCatchNotification(crop, winH)) ? _catchBannerFrames + 1 : 0;
                    _catchBannerSeen |= _catchBannerFrames >= 2;
                }

                // A missing control bar is not a finished catch while the fish and progress remain visible.
                if (GetElapsedMs(_lastBarSeenTime) > 450)
                {
                    _catchOutcome = new CatchOutcomeTracker();
                    Transition(MacroState.PostCatch, "Verifying catch outcome");

                    detect.AnnotatedFrame?.Dispose();
                    continue;
                }

                // Ancillary analysis must not age an otherwise current image
                // past the input lease before the final guarded command.
                if (GetElapsedMs(observationTicks) > 250)
                {
                    _centeringPlan.Reset();
                    SetMouseDown(false);
                    action="Stale image / awaiting current evidence";
                }

                // Render dynamic Action & Mouse HUD directly on the live camera frame
                if (detect.AnnotatedFrame != null && !detect.AnnotatedFrame.Empty())
                {
                    int fH = detect.AnnotatedFrame.Height;
                    int fW = detect.AnnotatedFrame.Width;
                    double errVal = (hasBarTarget && hasFishTarget) ? (targetFishX - targetBarCenter) : 0;

                    // Top banner background
                    Cv2.Rectangle(detect.AnnotatedFrame, new Point(0, 0), new Point(fW, Math.Min(34, fH)), Scalar.FromRgb(15, 18, 26), -1);

                    // Action color coding
                    Scalar actionColor = action.Contains("EMERGENCY") ? Scalar.FromRgb(255, 23, 68)     // Bright Crimson Red
                                       : action.Contains("RIGHT")     ? Scalar.FromRgb(255, 82, 82)    // Coral Red
                                       : action.Contains("LEFT")      ? Scalar.FromRgb(33, 150, 243)    // Vibrant Blue
                                       : action.Contains("Locked")    ? Scalar.FromRgb(0, 230, 118)     // Emerald Green
                                       : action.Contains("Coast")     ? Scalar.FromRgb(171, 71, 188)    // Purple
                                       : action.Contains("Brake")     ? Scalar.FromRgb(255, 152, 0)     // Amber / Brake
                                       : Scalar.FromRgb(0, 229, 255);                                   // Cyan Tracking

                    string hudText = $"ACTION: {action} | MOUSE: {(_isMouseDown ? "[DOWN]" : "[UP]")} | ERR: {errVal:+0;-0;0}px";
                    Cv2.PutText(detect.AnnotatedFrame, hudText, new Point(12, 22), HersheyFonts.HersheySimplex, 0.55, actionColor, 2);

                    // Directional arrow on the right side
                    string arrow = action.Contains("EMERGENCY RIGHT") ? ">>>>"
                                 : action.Contains("EMERGENCY LEFT")  ? "<<<<"
                                 : action.Contains("RIGHT")           ? " >>>"
                                 : action.Contains("LEFT")            ? "<<< "
                                 : action.Contains("Coast")           ? "  -> "
                                 : action.Contains("Brake")           ? " <-  "
                                 : action.Contains("Locked")          ? " == "
                                 : " ~~ ";
                    Cv2.PutText(detect.AnnotatedFrame, arrow, new Point(fW - 95, 23), HersheyFonts.HersheyComplex, 0.65, actionColor, 2);
                }

                var telem = new TelemetryData
                {
                    State = MacroState.Reeling,
                    Action = action,
                    BarLeft = hasBarTarget ? targetBarLeft : detect.BarLeft,
                    BarRight = hasBarTarget ? targetBarRight : detect.BarRight,
                    BarCenter = detect.BarCenter,
                    ObservedBarCenter = detect.BarFound ? detect.BarCenter : null,
                    ControlBarCenter = hasBarTarget ? targetBarCenter : null,
                    ControlBarVelocity = controlVelocity,
                    ObservationAgeMs = GetElapsedMs(observationTicks),
                    BarWidth = hasBarTarget ? barW : detect.BarWidth,
                    FishX = detect.FishX,
                    ObservedFishX = detect.FishFound ? detect.FishX : null,
                    ControlFishX = hasFishTarget ? targetFishX : null,
                    Error = (hasBarTarget && hasFishTarget) ? (targetFishX - targetBarCenter) : 0,
                    BarVelocity = _barVelocity,
                    FishVelocity = _fishVelocity,
                    RodPullAccel = _estRodPullAccel,
                    LoopLatencyMs = loopSw.Elapsed.TotalMilliseconds,
                    VisionLatencyMs = visionSw.Elapsed.TotalMilliseconds,
                    IsMouseDown = _isMouseDown,
                    // timing-only begin
                    CaptureLatencyMs = (_capture as RecordingFrameSource)?.LastCaptureLatencyMs ?? 0,
                    DetectionLatencyMs = detect.DetectionLatencyMs,
                    FamilyProbeLatencyMs = detect.FamilyProbeLatencyMs,
                    DetectorPath = detect.DetectorPath,
                    ObservationTimestampTicks = observationTicks,
                    DecisionTimestampTicks = _diagnosticDecisionTicks,
                    // timing-only end
                    AnnotatedFrame = detect.TakeAnnotatedFrame()
                };
                PopulateTelemetryStats(telem);

                if (Config.EnableRecording && _recorder.IsRecording)
                {
                    _recorder.RecordTick(telem, _isMouseDown, detect.AnnotatedFrame);
                }

                if (OnTelemetry != null)
                {
                    OnTelemetry.Invoke(telem);
                }
                else
                {
                    telem.Dispose();
                }

                // The announcement flashes over the middle of the window, outside the
                // reel's capture. Look only after this frame's input has been sent.
                if (Config.EnableHazardDodge && detect.ResolvedTheme == MinigameTheme.Noiseform && detect.HasLiveReel &&
                    !_noiseformZones.ZonesUp(observationMs) && decisionMs >= _nextWarningScanMs)
                {
                    bool pulses = _capture is ICooperativeFrameSource or RecordingFrameSource { SupportsHeartbeat: true };
                    using var middle = CaptureReel(NoiseformReelDetector.WarningRegion(window), pulses ? PulseCentering : null);
                    double warningMs = _clock.ElapsedMilliseconds(0);
                    _nextWarningScanMs = warningMs + 80;
                    if (middle is not null && NoiseformReelDetector.FindWarning(middle, winH) is { } announced)
                    {
                        _noiseformZones.ObserveWarning(warningMs, announced);
                        _recorder.RecordEvent("noiseform-warning", new { Shape = announced.ToString() });
                    }
                }
                // The notes fall from above the reel's capture. Look in the same way.
                if (Config.EnableHazardDodge && detect.ResolvedTheme == MinigameTheme.PinionsAria && detect.HasLiveReel &&
                    decisionMs >= _nextNoteScanMs && _ariaNotes.ShouldLook(decisionMs))
                {
                    bool pulses = _capture is ICooperativeFrameSource or RecordingFrameSource { SupportsHeartbeat: true };
                    var area = PinionsAriaReelDetector.NoteRegion(reelLayout);
                    double beforeMs = _clock.ElapsedMilliseconds(0);
                    using var above = CaptureReel(area, pulses ? PulseCentering : null);
                    double doneMs = _clock.ElapsedMilliseconds(0), noteMs = (beforeMs + doneMs) / 2;
                    if (above is not null && _ariaNotes.Observe(noteMs, PinionsAriaReelDetector.FindNotes(above, reelLayout.ReelHeight)
                        .Select(n => (area.X + n.X + n.Width / 2.0, area.Y + n.Y + n.Height / 2.0, (double)n.Width)),
                        PinionsAriaReelDetector.RailY(reelLayout), reelLayout.ReelHeight) is { } note)
                    {
                        _recorder.RecordEvent("aria-note", new { Left = note.X - note.Width / 2, Right = note.X + note.Width / 2, LandsInMs = note.LandsMs - noteMs,
                            CaptureMs = doneMs - beforeMs, FishX = _prevFishX, Bar = _prevBarCenter, BarWidth = _prevBarWidth });
                    }
                    // Look again with the next frame when something new came into view.
                    _nextNoteScanMs = doneMs + (_ariaNotes.Undecided ? 0 : 40);
                }
            }
            // ==============================================================
            // STATE 4: POST CATCH DELAY
            // ==============================================================
            else if (CurrentState == MacroState.PostCatch)
            {
                // Guard against phantom reel bounce: while verifying catch outcome or during the initial
                // reel UI fade-out window (< 600ms), do not re-enter reeling on residual fading UI elements.
                if (!_catchFailureSeen && _catchOutcome.IsFinalized && GetElapsedMs(_stateStartTime) >= 600 && detect.CanResumeReel && TryResumeVisibleReel())
                {
                    detect.AnnotatedFrame?.Dispose();
                    continue;
                }
                if (!_catchOutcome.IsFinalized)
                {
                    _catchBannerFrames = (detect.CatchNotificationFound ?? _vision.DetectCatchNotification(crop!, winH)) ? _catchBannerFrames + 1 : 0;
                    _catchBannerSeen |= _catchBannerFrames >= 2;
                    _catchOutcome.Observe(_catchBannerSeen, _catchFailureSeen);
                    _readyHotbarFrames = IsRodEquipped(robloxHwnd, winW, winH) && _lastHotbarGeometryConfirmed
                        ? _readyHotbarFrames + 1 : 0;
                    // The Oppressor can hook the next fish by itself about a second after a
                    // catch. That reel hides the hotbar, so waiting for the hotbar would
                    // leave it alone until its first parry is lost.
                    bool nextReelUp = _catchBannerSeen && detect.ResolvedTheme == MinigameTheme.Oppressor &&
                        detect.CanResumeReel && GetElapsedMs(_stateStartTime) >= 600;
                    var outcome = _catchOutcome.FinalizeOnce(nextReelUp ||
                        FishingCyclePolicy.CanFinalize(_catchBannerSeen || _catchFailureSeen, _readyHotbarFrames, GetElapsedMs(_stateStartTime)));
                    if (outcome == null) { Delay(20); continue; }
                    _cycleStarted = false;
                    if (outcome == ActionOutcome.ConfirmedSuccess)
                    {
                        lock (_statistics) { TotalCatches++; CurrentStreak++; }
                        _lifetimeCatches++; _catchesSinceLastCrateOpen++;
                        _missedFish = null; // One long fight can look like several reels before the catch.
                        (_fightMs, _fightReels, _fightReel) = (0, 0, "");
                        _lastProgressTicks = _clock.Timestamp;
                        _recoveryBudget.ConfirmProgress();
                        long nextCycleBudgetMs = Math.Max(120000,
                            (long)(Math.Max(0, Config.PostCatchDelayMs) + Math.Max(0, Config.CastHoldMs) +
                            Math.Max(0, Config.PostCastDelayMs) + Math.Max(0, Config.LureTimeoutMs) +
                            Math.Max(0, Config.ReelTimeoutMs)) * 2);
                        _lastProductiveCatchTicks = _clock.Timestamp;
                        if (_viewSafety.ConfirmCatch(nextCycleBudgetMs))
                        {
                            _fishingView.Reset();
                            _viewChecked = false;
                            _recorder.RecordEvent("position-revalidated", new { Evidence = "Confirmed catch after scene change", Outcome = "ConfirmedSuccess" });
                        }
                        else if (_viewChecked)
                        {
                            // Continuously track natural day/night cycle and weather lighting shifts upon confirmed catches
                            _fishingView.Reset();
                            _viewChecked = false;
                        }
                        _rodEstimator?.ConfirmCatch();
                        // This place demonstrably fishes: save/refresh it once the view settles.
                        _positionReturn.ConfirmCatch();
                        _homeCheckDue = true;
                        _releaseEstimator?.ConfirmCatch();
                        if (Config.EnableAdaptiveRodDynamics && _rodEstimator is { CanPersist: true })
                        {
                            var profile = new AdaptationProfile(1, _activeRodProfile, winW, winH,
                                _rodEstimator.Pull, _rodEstimator.Samples, _rodEstimator.ConfirmedCatches, DateTime.UtcNow,
                                _releaseEstimator is { CanPersist: true } ? _releaseEstimator.Pull : 0,
                                _releaseEstimator is { CanPersist: true } ? _releaseEstimator.Samples : 0);
                            string profilePath = AppDataPaths.FilePath("rod-profile.json");
                            File.WriteAllText(profilePath + ".tmp", System.Text.Json.JsonSerializer.Serialize(profile));
                            File.Move(profilePath + ".tmp", profilePath, true);
                        }
                    }
                    else if (outcome == ActionOutcome.ConfirmedFailure)
                    { lock (_statistics) { TotalFails++; CurrentStreak = 0; } _lifetimeFails++; _missedFish = (DateTime.Now, true); }
                    else { lock (_statistics) { UnknownCatches++; CurrentStreak = 0; } _lifetimeUnknown++; _missedFish = (DateTime.Now, false); }
                    _recorder.RecordEvent("outcome", new { Outcome = outcome.Value.ToString(), TotalCatches, TotalFails, UnknownCatches, SessionUptimeSeconds });
                }

                if (IsStopQueued)
                {
                    RecordMissedFish(readChat: true);
                    Stop("Queued stop after catch");
                    continue;
                }

                // Keep observing during the catch animation rather than clicking
                // a temporarily visible navigation label before the game is ready.
                if (GetElapsedMs(_stateStartTime) < Config.PostCatchDelayMs)
                {
                    Delay(20);
                    continue;
                }

                // Without a loss message the same fish can still be on the line, so that waits for the next cast.
                if (_missedFish is { Confirmed: true }) RecordMissedFish(readChat: true);

                CheckAntiAfkHeartbeat();
                CheckAquariumClaimHeartbeat();

                if (_isAquariumClaimPending)
                {
                    var claimTelem = new TelemetryData
                    {
                        State = MacroState.PostCatch,
                        Action = "🏆 Claiming Aquarium Rewards..."
                    };
                    PopulateTelemetryStats(claimTelem);
                    OnTelemetry?.Invoke(claimTelem);

                    // Input/capture exceptions also leave this optional workflow disabled for the session.
                    _skipAquariumThisSession = true;
                    if (!ExecuteAquariumClaim())
                    {
                        if (CurrentState == MacroState.Reeling)
                        {
                            _skipAquariumThisSession = false;
                            continue;
                        }
                        _skipAquariumThisSession = !_aquariumCanRetryWithoutRecovery;
                        _isAquariumClaimPending = false;
                        if (!_aquariumCanRetryWithoutRecovery)
                        {
                            WaitForFishingRetry("Aquarium outcome unconfirmed; skipping automatic claims for this session");
                            continue;
                        }
                        SessionLogger.Instance.Log("AQUARIUM", "Aquarium panel is clear; continuing fishing and deferring the unconfirmed claim.");
                    }
                    _skipAquariumThisSession = false;
                    Delay(400);
                }

                if (Config.EnableAutoOpenCrates && !_skipCratesThisSession && _catchesSinceLastCrateOpen >= Config.CrateIntervalCatches)
                {
                    var crateTelem = new TelemetryData
                    {
                        State = MacroState.PostCatch,
                        Action = "📦 Auto-Opening Caught Crates..."
                    };
                    PopulateTelemetryStats(crateTelem);
                    OnTelemetry?.Invoke(crateTelem);

                    _skipCratesThisSession = true;
                    bool cratesConfirmed = ExecuteAutoOpenCrates(Config.CrateMaxTypes, (msg) =>
                    {
                        var t = new TelemetryData { State = MacroState.PostCatch, Action = msg };
                        PopulateTelemetryStats(t);
                        OnTelemetry?.Invoke(t);
                    }, ct);

                    if (!cratesConfirmed)
                    {
                        _skipCratesThisSession = true;
                        WaitForFishingRetry("Crate outcome unconfirmed; skipping automatic crates for this session");
                        continue;
                    }
                    _skipCratesThisSession = false;
                    _catchesSinceLastCrateOpen = 0;
                    Delay(400);
                }

                Mat? postCatchFrame = null;
                if (Config.PreviewEnabled && shouldGenerateDebug)
                {
                    postCatchFrame = _shakeCapture.CaptureClientRegion(robloxHwnd, 0, 0, winW, winH);
                    if (postCatchFrame != null && !postCatchFrame.Empty())
                    {
                        using var bgr = new Mat();
                        if (postCatchFrame.Channels() == 4)
                            Cv2.CvtColor(postCatchFrame, bgr, ColorConversionCodes.BGRA2BGR);
                        else
                            postCatchFrame.CopyTo(bgr);

                        char rodKey = (!string.IsNullOrEmpty(Config.RodSlot) && char.IsDigit(Config.RodSlot[0])) ? Config.RodSlot[0] : '1';
                        int slotNum = Math.Clamp(rodKey - '0', 1, 9);
                        var rodRes = _vision.DetectRodEquipped(bgr, slotNum, generateDebug: true, fullViewportHeight: winH);
                        if (rodRes.AnnotatedFrame != null)
                        {
                            postCatchFrame.Dispose();
                            postCatchFrame = rodRes.AnnotatedFrame;
                        }
                    }
                }

                var telem = new TelemetryData
                {
                    State = MacroState.PostCatch,
                    Action = _catchFailureSeen ? "Fish lost. Resting..." : _catchBannerSeen ? "Catch confirmed. Resting..." : "Catch outcome unknown. Resting...",
                    AnnotatedFrame = postCatchFrame
                };
                PopulateTelemetryStats(telem);
                OnTelemetry?.Invoke(telem);

                if ((Config.AfkPerformanceMode && _readyHotbarFrames >= 2) || GetElapsedMs(_stateStartTime) >= Config.PostCatchDelayMs)
                {
                    _lastProgressTicks = _clock.Timestamp;
                    Transition(MacroState.Casting, "PostCatch delay elapsed");
                    continue;
                }
            }

            // Sleep remaining time to maintain ~100Hz (10ms tick rate)
            // Pace with the same monotonic clock used for capture and input;
            // the diagnostic stopwatch must not alter replay/control timing.
            int elapsedLoop = (int)GetElapsedMs(nowTicks);
            int sleepTime = Math.Max(1, 10 - elapsedLoop);
            Delay(sleepTime);
            }
            catch (GameplayInterruptedException ex)
            { WaitForFishingRetry(ex.Message); }
            catch (FishingSafetyException) { throw; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                SessionLogger.Instance.LogError("WorkerLoop Error", ex);
                try
                {
                    string errPath = AppDataPaths.StoragePath("engine_error.log");
                    System.IO.File.AppendAllText(errPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [WorkerLoop Error] {ex}\n");
                }
                catch { }

                // Safe recovery: ensure mouse is released, wait briefly, and resume into Casting
                if (!ct.IsCancellationRequested)
                {
                    WaitForFishingRetry("Unexpected worker error: " + ex.GetType().Name);
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_lifecycle)
        {
            if (_disposed) return;
            _disposed = true;
        }
        Stop("Engine disposal");
        _coordinator.Dispose();
        lock (_lifecycle) { _cts?.Dispose(); _cts = null; }
        _recorder.Dispose();
        _fishingView.Dispose();
        _homeSpot.Dispose();
        _shakeCapture.Dispose();
        if(_frameWorker.IsValueCreated)_frameWorker.Value.Dispose();
        if(_frameWaiter.IsValueCreated)_frameWaiter.Value.Dispose();
        _capture.Dispose();
    }
}
