using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FischMacroCS.Core;
using FischMacroCS.Native;
using OpenCvSharp.WpfExtensions;
using Mat = OpenCvSharp.Mat;

namespace FischMacroCS;

public partial class MainWindow : Window
{
    private const int HOTKEY_ID_TOGGLE = 9001;
    private const int HOTKEY_ID_REEQUIP = 9002;
    private const int HOTKEY_ID_END = 9003;

    private readonly Settings _settings;
    private readonly FishingEngine _engine;
    private readonly GlobalKeyboardHook _keyboardHook;

    private IntPtr _hwnd = IntPtr.Zero;
    private HwndSource? _hwndSource = null;
    private readonly System.Windows.Threading.DispatcherTimer _pinTimer = new()
        { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly TelemetryDispatchGate _telemetryGate = new(minimumIntervalMs: 100);
    private WriteableBitmap? _previewBitmap = null;

    public MainWindow()
    {

        try
        {
            _settings = Settings.Load();

            InitializeComponent();
            ApplyAppVersion();

            _engine = new FishingEngine(_settings);
            _engine.OnTelemetry += Engine_OnTelemetry;
            _engine.OnCastTimerFallback += Engine_OnCastTimerFallback;

            _keyboardHook = new GlobalKeyboardHook();
            _keyboardHook.OnToggle += () => Dispatcher.BeginInvoke(ToggleMacro);
            _keyboardHook.OnReEquip += () => Dispatcher.BeginInvoke(new Action(() => { if (!_isDiagnosticRunning && !_closing && _appraisalCts == null) _engine.ReEquipRod(); }));
            _keyboardHook.OnStop += EmergencyStop;

            PopulateSettingsUI();

            Loaded += MainWindow_Loaded;
        }
        catch (Exception ex)
        {
            SessionLogger.Instance.Log("LIFECYCLE", $"Exception in MainWindow constructor: {ex}");
            throw;
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        if (!Capture.CaptureExclusion.Register(_hwnd))
            SessionLogger.Instance.Log("DISPLAY", "Capture exclusion unavailable; overlapping windows will still pause capture.");
        Capture.CaptureExclusion.SetPinned(_hwnd, _settings.KeepOnTop);
        _pinTimer.Tick += (_, _) =>
        {
            if (!_closing && _settings.KeepOnTop && WindowState != WindowState.Minimized)
                Capture.CaptureExclusion.SetPinned(_hwnd, true);
        };
        _pinTimer.Start();

        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(HwndHook);

        RegisterHotkeys();
    }

    private void RegisterHotkeys()
    {
        if (_hwnd == IntPtr.Zero) return;

        // Unregister any previous hotkeys
        Win32.UnregisterHotKey(_hwnd, HOTKEY_ID_TOGGLE);
        Win32.UnregisterHotKey(_hwnd, HOTKEY_ID_REEQUIP);
        Win32.UnregisterHotKey(_hwnd, HOTKEY_ID_END);

        uint toggleVk = Win32.ParseVirtualKey(_settings.ToggleHotkey);
        uint reequipVk = Win32.ParseVirtualKey(_settings.ReEquipHotkey);

        // Update low-level keyboard hook targets (immune to Error 1409 conflicts)
        if (_keyboardHook != null)
        {
            _keyboardHook.ToggleVk = toggleVk;
            _keyboardHook.ReEquipVk = reequipVk;
            _keyboardHook.StopVk = (uint)Win32.VK_END;
        }

        // Secondary fallback to Win32 RegisterHotKey
        Win32.RegisterHotKey(_hwnd, HOTKEY_ID_TOGGLE, 0x4000, toggleVk);
        Win32.RegisterHotKey(_hwnd, HOTKEY_ID_REEQUIP, 0x4000, reequipVk);
        Win32.RegisterHotKey(_hwnd, HOTKEY_ID_END, 0x4000, (uint)Win32.VK_END);

        // Update UI labels
        TxtHeaderHotkey.Text = $"[{_settings.ToggleHotkey.ToUpperInvariant()}] START/STOP";
        if (BtnToggle.Template?.FindName("txtBtnSub", BtnToggle) is TextBlock subTxt)
            subTxt.Text = $"Press {_settings.ToggleHotkey.ToUpperInvariant()}";
    }

    private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_HOTKEY)
        {
            // A nonzero hook handle does not prove Windows is still delivering callbacks.
            // Suppress only a duplicate of a press actually dispatched by the hook.
            int key = (int)((lParam.ToInt64() >> 16) & 0xffff);
            if (!_keyboardHook.TryDispatchFallback(key, unchecked((uint)Win32.GetMessageTime())))
            { handled = true; return IntPtr.Zero; }
            int id = wParam.ToInt32();
            if (id == HOTKEY_ID_TOGGLE)
            {
                ToggleMacro();
                handled = true;
            }
            else if (id == HOTKEY_ID_REEQUIP)
            {
                if (!_isDiagnosticRunning && !_closing && _appraisalCts == null) _engine.ReEquipRod();
                handled = true;
            }
            else if (id == HOTKEY_ID_END)
            {
                EmergencyStop();
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private void PopulateSettingsUI()
    {
        TxtRodSlot.Text = _settings.RodSlot;
        ChkAdaptiveDynamics.IsChecked = _settings.EnableAdaptiveRodDynamics;
        TxtPostCatch.Text = _settings.PostCatchDelayMs.ToString();
        TxtCastLead.Text = _settings.CastPredictiveLeadMs.ToString();

        SelectComboItem(CmbToggleKey, _settings.ToggleHotkey);
        SelectComboItem(CmbReEquipKey, _settings.ReEquipHotkey);
        ChkEnableRecording.IsChecked = _settings.EnableRecording;
        TxtMaxRecordings.Text = _settings.MaxRecordingsToKeep.ToString();
        ShowStorageFolder();
        if (!string.IsNullOrEmpty(_settings.ShakeMode))
        {
            if (_settings.ShakeMode.Equals("Navigation", StringComparison.OrdinalIgnoreCase))
                SelectComboItem(CmbShakeMode, "UI Navigation (Key Shake)");
            else if (_settings.ShakeMode.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                SelectComboItem(CmbShakeMode, "Disabled");
            else
                SelectComboItem(CmbShakeMode, "Visual (Auto-Click Icon)");
        }
        else
        {
            SelectComboItem(CmbShakeMode, _settings.EnableShakeClicks ? "UI Navigation (Key Shake)" : "Disabled");
        }

        // Anti-AFK & Jitter
        ChkAntiAfk.IsChecked = _settings.EnableAntiAfk;
        ChkJitter.IsChecked = _settings.EnableHumanizedJitter;

        // Aquarium Auto-Claim
        ChkAutoClaimAquarium.IsChecked = _settings.EnableAutoClaimAquarium;
        TxtAquariumInterval.Text = _settings.AquariumClaimIntervalMinutes.ToString();
        CmbMinigameTheme.SelectedValue = _settings.SelectedTheme;

        // Auto-Open Crates ('g' Inventory)
        ChkAutoOpenCrates.IsChecked = _settings.EnableAutoOpenCrates;
        ChkAutoPreFlight.IsChecked = _settings.AutoRunPreFlightOnStart;
        ChkWatchdog.IsChecked = _settings.EnableWatchdogRecovery;
        TxtCrateInterval.Text = _settings.CrateIntervalCatches.ToString();
        TxtCrateMaxTypes.Text = _settings.CrateMaxTypes.ToString();

        // Session Analytics Initial State
        TxtTotalCatches.Text = _engine.TotalCatches.ToString();
        TxtCatchRate.Text = $"{_engine.CatchesPerHour:F1}/hr";
        TxtWinRate.Text = _engine.WinRateDisplay;
        TxtWinRate.ToolTip = _engine.OutcomeSummary;
        TxtSessionUptime.Text = TimeSpan.FromSeconds(_engine.SessionUptimeSeconds).ToString(@"hh\:mm\:ss");
        TxtStreakBadge.Text = $"🔥 Streak: {_engine.CurrentStreak}";
        TxtWatchdogBadge.Text = $"🛡️ Retries: {_engine.WatchdogRecoveryCount}";

        ChkAlwaysOnTop.IsChecked = _settings.AlwaysOnTop;
        this.Topmost = _settings.KeepOnTop;
        ChkAfkPerformance.IsChecked = _settings.AfkPerformanceMode;
        ApplyAfkDisplay();
    }

    private void ApplyAppVersion()
    {
        try
        {
            var asm = System.Reflection.Assembly.GetExecutingAssembly();
            var infoVerAttr = (System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(asm, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
            string rawVer = infoVerAttr?.InformationalVersion?.Split('+')[0]
                            ?? asm.GetName().Version?.ToString(3)
                            ?? "1.0.0";
            if (!rawVer.StartsWith("v", StringComparison.OrdinalIgnoreCase)) rawVer = "v" + rawVer;

            Title = $"Fat Dad's Fisch AFK Pro {rawVer}";
            if (TxtAppVersionBadge != null) TxtAppVersionBadge.Text = $"{rawVer} PRO";
            if (TxtSplashVersion != null) TxtSplashVersion.Text = $"ROBLOX FISCH • {rawVer}";
            if (TxtFooterVersion != null) TxtFooterVersion.Text = $"Fat Dad's Fisch AFK Pro {rawVer}";
        }
        catch { }
    }

    private void SelectComboItem(ComboBox combo, string target)
    {
        if (string.IsNullOrEmpty(target)) return;
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem cbi && cbi.Content != null)
            {
                string text = cbi.Content.ToString()!;
                if (string.Equals(text, target, StringComparison.OrdinalIgnoreCase) ||
                    text.StartsWith(target, StringComparison.OrdinalIgnoreCase) ||
                    target.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedItem = cbi;
                    return;
                }
            }
        }
    }

    private bool _isStopping = false;
    private bool _isObserving;
    private WindowState? _windowStateBeforeHarpoon;
    private void HarpoonAssist_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.IsRunning || _closing || _isStopping || _isDiagnosticRunning || _appraisalCts != null || _aquariumCts != null || _crateCts != null) return;
        _isObserving = false;
        // As with Appraise and Claim, keep the pinned app off the game while it clicks.
        _windowStateBeforeHarpoon = WindowState;
        WindowState = WindowState.Minimized;
        _engine.Start(harpoonAssist: true);
        UpdateUIState(_engine.IsRunning);
    }
    private void Observe_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.IsRunning || _closing || _isDiagnosticRunning || _appraisalCts != null || _aquariumCts != null || _crateCts != null) return;
        _isObserving = true;
        _engine.Start(observeOnly: true);
        UpdateUIState(_engine.IsRunning);
    }

    private void AdaptiveDynamicsChanged(object sender, RoutedEventArgs e)
    {
        if (_settings == null || _engine == null) return;
        _settings.EnableAdaptiveRodDynamics = ChkAdaptiveDynamics.IsChecked == true;
        _settings.Save();
    }

    private async void ToggleMacro()
    {
        SessionLogger.Instance.Log("HOTKEY", $"Toggle received: running={_engine.IsRunning}, queued={_engine.IsStopQueued}");
        if (_closing || _isStopping || _isDiagnosticRunning) return; // Prevent double-clicks while shutting down or during pre-flight
        if (_appraisalCts != null || _aquariumCts != null || _crateCts != null)
        {
            _appraisalCts?.Cancel();
            _aquariumCts?.Cancel();
            _crateCts?.Cancel();
            return;
        }

        if (_engine.IsRunning)
        {
            // First press completes the current cast/bite/reel cycle; a second forces Stop.
            if (_engine.TryQueueStopAfterCycle())
            {
                if (BtnToggle.Template.FindName("btnBorder", BtnToggle) is Border border)
                    border.Background = CachedBrush(Color.FromRgb(245, 158, 11)); // Amber
                if (BtnToggle.Template.FindName("txtBtnState", BtnToggle) is TextBlock txt)
                    txt.Text = "QUEUED STOP";
                if (BtnToggle.Template.FindName("txtBtnSub", BtnToggle) is TextBlock subTxt)
                    subTxt.Text = $"Finishing cycle ({_settings.ToggleHotkey.ToUpperInvariant()} forces stop)";
                return;
            }

            _isStopping = true;
            _engine.IsStopQueued = false;

            // Instantly transition UI to "STOPPING..." state
            if (BtnToggle.Template.FindName("btnBorder", BtnToggle) is Border borderStop)
                borderStop.Background = CachedBrush(Color.FromRgb(245, 158, 11)); // Amber
            if (BtnToggle.Template.FindName("txtBtnState", BtnToggle) is TextBlock txtStop)
                txtStop.Text = "STOPPING...";
            if (BtnToggle.Template.FindName("txtBtnSub", BtnToggle) is TextBlock subTxtStop)
                subTxtStop.Text = "Please wait";

            // Queue actual shutdown asynchronously so UI thread doesn't hang
            await Task.Run(() =>
            {
                _engine.Stop("Start/Stop control or toggle hotkey");
                _isStopping = false;
            });
            UpdateUIState(false);
        }
        else
        {
            SyncSettingsFromUI(showNotification: false);

            if (_settings.AutoRunPreFlightOnStart && !_hasPreFlightPassed)
            {
                if (BtnToggle.Template.FindName("txtBtnState", BtnToggle) is TextBlock txtPre)
                    txtPre.Text = "STARTING...";
                if (BtnToggle.Template.FindName("txtBtnSub", BtnToggle) is TextBlock subTxtPre)
                    subTxtPre.Text = "Running pre-flight";

                bool passed = await RunPreFlightDiagnosticAsync();
                if (!passed || _closing)
                {
                    UpdateUIState(false);
                    return;
                }
            }

            // An explicit pin preference takes precedence over AFK auto-minimize.
            if (_settings.MinimizeOnFishingStart) WindowState = WindowState.Minimized;
            _engine.Start();
            UpdateUIState(true);
        }
    }

    private void UpdateUIState(bool running)
    {
        Dispatcher.Invoke(() =>
        {
            BtnToggle.IsEnabled = true;
            BtnToggle.Opacity = 1.0;
            if (running)
            {
                if (BtnToggle.Template.FindName("btnBorder", BtnToggle) is Border border)
                    border.Background = CachedBrush(Color.FromRgb(239, 68, 68)); // Friendly coral/red (#EF4444)
                if (BtnToggle.Template.FindName("txtBtnState", BtnToggle) is TextBlock txt)
                    txt.Text = _engine.IsHarpoonAssist ? "STOP ASSIST" : _isObserving ? "STOP RECORDING" : "STOP FISHING";
                if (BtnToggle.Template.FindName("txtBtnSub", BtnToggle) is TextBlock subTxt)
                    subTxt.Text = $"Press {_settings.ToggleHotkey.ToUpperInvariant()}";

                if (TxtTasksIdleBadge != null)
                {
                    TxtTasksIdleBadge.Text = _engine.IsHarpoonAssist ? "(Harpoon Assist)" : _isObserving ? "(Recording)" : "(Busy Fishing)";
                    TxtTasksIdleBadge.Foreground = CachedBrush(Color.FromRgb(239, 68, 68));
                }

                SetIdleButtonsEnabled(false);
            }
            else
            {
                _isObserving = false;
                if (_windowStateBeforeHarpoon is { } previous && !_engine.IsRunning)
                {
                    _windowStateBeforeHarpoon = null;
                    if (!_closing) WindowState = previous;
                }
                if (BtnToggle.Template.FindName("btnBorder", BtnToggle) is Border border)
                    border.Background = CachedBrush(Color.FromRgb(16, 185, 129)); // Friendly emerald green (#10B981)
                if (BtnToggle.Template.FindName("txtBtnState", BtnToggle) is TextBlock txt)
                    txt.Text = "START FISHING";
                if (BtnToggle.Template.FindName("txtBtnSub", BtnToggle) is TextBlock subTxt)
                    subTxt.Text = $"Press {_settings.ToggleHotkey.ToUpperInvariant()}";

                if (TxtTasksIdleBadge != null)
                {
                    TxtTasksIdleBadge.Text = "(Idle Only)";
                    TxtTasksIdleBadge.Foreground = CachedBrush(Color.FromRgb(52, 211, 153));
                }

                SetIdleButtonsEnabled(true);

                TxtState.Text = "READY";
                BadgeState.Background = CachedBrush(Color.FromRgb(55, 65, 81));
                TxtAction.Text = "Idle";
                TxtBarPos.Text = "Waiting...";
                TxtFishPos.Text = "Waiting...";
                TxtLatency.Text = "Vision: -- | Loop: --";

                if (TxtRodState != null && BadgeRodState != null)
                {
                    TxtRodState.Text = "ROD: STANDBY";
                    TxtRodState.Foreground = CachedBrush(Color.FromRgb(100, 116, 139));
                    BadgeRodState.Background = CachedBrush(Color.FromRgb(17, 22, 34));
                    BadgeRodState.BorderBrush = CachedBrush(Color.FromRgb(28, 38, 56));
                }
            }
        });
    }

    private void SetIdleButtonsEnabled(bool enabled)
    {
        BtnObserve.IsEnabled = enabled;
        BtnHarpoonAssist.IsEnabled = enabled;
        BtnAppraise.IsEnabled = enabled;
        string tip = enabled
            ? ""
            : "Cannot run while actively fishing. Stop fishing first.";

        if (BtnClaimAquarium != null)
        {
            BtnClaimAquarium.IsEnabled = enabled;
            BtnClaimAquarium.Opacity = enabled ? 1.0 : 0.45;
            BtnClaimAquarium.ToolTip = enabled ? "Requires NOT Fishing: Opens Aquarium, claims hourly profit (C$ + XP), and returns" : tip;
        }
        if (BtnOpenCrates != null)
        {
            BtnOpenCrates.IsEnabled = enabled;
            BtnOpenCrates.Opacity = enabled ? 1.0 : 0.45;
            BtnOpenCrates.ToolTip = enabled ? "Requires NOT Fishing: Searches the inventory, opens and verifies one crate at a time up to the limit, then re-equips your rod" : tip;
        }
        if (BtnOpenItems != null) BtnOpenItems.IsEnabled = enabled;
        if (BtnTestClaim != null)
        {
            BtnTestClaim.IsEnabled = enabled;
            BtnTestClaim.Opacity = enabled ? 1.0 : 0.45;
            BtnTestClaim.ToolTip = enabled ? "Requires NOT Fishing: Test Aquarium claim sequence immediately" : tip;
        }
        if (BtnTestOpenCrates != null)
        {
            BtnTestOpenCrates.IsEnabled = enabled;
            BtnTestOpenCrates.Opacity = enabled ? 1.0 : 0.45;
            BtnTestOpenCrates.ToolTip = enabled ? "Requires NOT Fishing: Test Crate unpack sequence immediately" : tip;
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Color, SolidColorBrush> BrushCache = new();
    private static SolidColorBrush CachedBrush(Color color) => BrushCache.GetOrAdd(color, static value =>
    {
        var brush = new SolidColorBrush(value); brush.Freeze(); return brush;
    });
    private void ChkAfkPerformance_Changed(object sender, RoutedEventArgs e)
    {
        if (_settings == null || _engine == null) return;
        _settings.AfkPerformanceMode = ChkAfkPerformance.IsChecked == true;
        ApplyAfkDisplay();
        _settings.Save();
    }

    private void ApplyAfkDisplay()
    {
        Topmost = _settings.KeepOnTop;
        ChkJitter.IsEnabled = !_settings.AfkPerformanceMode;
        ChkAlwaysOnTop.IsEnabled = true;
        ChkShowPreview.IsChecked = _settings.PreviewEnabled;
        if (!_settings.PreviewEnabled)
        {
            ImgPreview.Source = null;
            PnlActionOverlay.Visibility = Visibility.Collapsed;
            TxtPreviewPlaceholder.Text = _settings.AfkPerformanceMode
                ? "AFK Performance is on. Enable Live camera to watch."
                : "Live camera is off. Enable it above to watch.";
            TxtPreviewPlaceholder.Visibility = Visibility.Visible;
        }
        else
        {
            TxtPreviewPlaceholder.Text = "Waiting for frames — start fishing or select Record my play.";
            TxtPreviewPlaceholder.Visibility = ImgPreview.Source == null ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ChkShowPreview_Click(object sender, RoutedEventArgs e)
    {
        if (_settings == null || _engine == null) return;
        _settings.ShowVisionPreview = ChkShowPreview.IsChecked == true;
        if (_settings.ShowVisionPreview)
        {
            _settings.AfkPerformanceMode = false;
            ChkAfkPerformance.IsChecked = false;
            ExpanderPreview.IsExpanded = true;
        }
        ApplyAfkDisplay();
        _settings.Save();
    }

    private void Engine_OnCastTimerFallback() =>
        Dispatcher.BeginInvoke(() => BorderCastTimerNotice.Visibility = Visibility.Visible);

    private void BtnCloseCastTimerNotice_Click(object sender, RoutedEventArgs e) =>
        BorderCastTimerNotice.Visibility = Visibility.Collapsed;

    private void Engine_OnTelemetry(TelemetryData t)
    {
        // Drop intermediate frame immediately if UI dispatcher is already processing a frame
        if (!_telemetryGate.TryEnter(t.State, out bool ownsPending, hasPreviewFrame: t.AnnotatedFrame != null))
        {
            t.Dispose();
            return;
        }

        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, new Action(() =>
        {
            try
            {
                // Update State Badge
                TxtState.Text = t.State == MacroState.HarpoonAssist ? "HARPOON ASSIST" : t.State.ToString().ToUpper();
                if (t.State == MacroState.Stopped && !_isStopping)
                {
                    UpdateUIState(false);
                }
                BadgeState.Background = t.State switch
                {
                    MacroState.Reeling => CachedBrush(Color.FromRgb(16, 185, 129)), // Emerald
                    MacroState.Luring => CachedBrush(Color.FromRgb(245, 158, 11)),  // Amber
                    MacroState.Casting => CachedBrush(Color.FromRgb(59, 130, 246)), // Blue
                    MacroState.PostCatch => CachedBrush(Color.FromRgb(139, 92, 246)), // Purple
                    MacroState.HarpoonAssist => CachedBrush(Color.FromRgb(14, 116, 144)), // Cyan
                    _ => CachedBrush(Color.FromRgb(55, 65, 81))
                };

                // Update Rod Vision Status Badge
                bool isRodEquipped = t.IsRodEquipped;
                TxtRodState.Text = t.State == MacroState.HarpoonAssist ? "AIM & FIRE: MANUAL" : isRodEquipped ? "ROD: EQUIPPED" : "ROD: UNEQUIPPED";
                TxtRodState.Foreground = isRodEquipped ? CachedBrush(Color.FromRgb(52, 211, 153)) : CachedBrush(Color.FromRgb(248, 113, 113));
                BadgeRodState.Background = isRodEquipped ? CachedBrush(Color.FromRgb(12, 46, 36)) : CachedBrush(Color.FromRgb(69, 26, 26));
                BadgeRodState.BorderBrush = isRodEquipped ? CachedBrush(Color.FromRgb(16, 185, 129)) : CachedBrush(Color.FromRgb(239, 68, 68));

                // Update Action
                TxtAction.Text = string.IsNullOrEmpty(t.Action) ? "Tracking..." : t.Action;

                // Update Bar & Fish Stats
                if (t.BarWidth > 0)
                    TxtBarPos.Text = $"[{t.BarLeft}..{t.BarRight}] ({t.BarCenter:F0})";
                else
                    TxtBarPos.Text = "Not Detected";

                if (t.FishX > 0)
                    TxtFishPos.Text = $"{t.FishX}px (Err: {t.Error:+0;-0;0}px)";
                else
                    TxtFishPos.Text = "Searching...";

                // Update Latency & Rod Acceleration
                TxtLatency.Text = $"Vision: {t.VisionLatencyMs:F1}ms | Rod: {t.RodPullAccel:F0}px/s²";

                // Update Session Analytics
                TxtTotalCatches.Text = _engine.TotalCatches.ToString();
                TxtCatchRate.Text = $"{_engine.CatchesPerHour:F1}/hr";
                TxtWinRate.Text = _engine.WinRateDisplay;
                TxtWinRate.ToolTip = _engine.OutcomeSummary;
                TxtSessionUptime.Text = TimeSpan.FromSeconds(_engine.SessionUptimeSeconds).ToString(@"hh\:mm\:ss");
                TxtStreakBadge.Text = $"🔥 Streak: {_engine.CurrentStreak}";
                if (TxtWatchdogBadge != null)
                {
                    TxtWatchdogBadge.Text = $"🛡️ Retries: {_engine.WatchdogRecoveryCount}";
                    if (_engine.WatchdogRecoveryCount > 0 && BadgeWatchdog != null)
                    {
                        BadgeWatchdog.Background = CachedBrush(Color.FromRgb(12, 46, 36));
                        BadgeWatchdog.BorderBrush = CachedBrush(Color.FromRgb(16, 185, 129));
                        TxtWatchdogBadge.Foreground = CachedBrush(Color.FromRgb(52, 211, 153));
                    }
                }

                // Update Recording Indicator
                TxtRecordingIndicator.Visibility = _engine.Recorder.IsRecording ? Visibility.Visible : Visibility.Collapsed;
                if (_engine.Recorder.LastError is string recorderError)
                {
                    TxtRecordingIndicator.Visibility = Visibility.Visible;
                    TxtRecordingIndicator.Text = "REC ERROR";
                    TxtRecordingIndicator.Foreground = CachedBrush(Color.FromRgb(239, 68, 68));
                    TxtRecordingIndicator.ToolTip = recorderError;
                }
                else if (_engine.Recorder.IncidentArchiveWarning is string archiveWarning)
                {
                    TxtRecordingIndicator.Visibility = Visibility.Visible;
                    TxtRecordingIndicator.Text = _engine.Recorder.IsRecording ? "REC · CLIPS" : "CLIP WARNING";
                    TxtRecordingIndicator.Foreground = CachedBrush(Color.FromRgb(245, 158, 11));
                    TxtRecordingIndicator.ToolTip = archiveWarning + (_engine.Recorder.IsRecording
                        ? " Rolling recording continues." : " Recorder is stopped.");
                }
                else
                {
                    TxtRecordingIndicator.Text = "● REC";
                    TxtRecordingIndicator.Foreground = CachedBrush(Color.FromRgb(239, 68, 68));
                    TxtRecordingIndicator.ToolTip = null;
                }

                // Update Live Action Overlay on Camera Preview
                if (t.State == MacroState.Reeling && !string.IsNullOrEmpty(t.Action))
                {
                    PnlActionOverlay.Visibility = Visibility.Visible;
                    TxtOverlayAction.Text = t.Action.ToUpper();
                    BadgeOverlayAction.Background = t.Action switch
                    {
                        var a when a.Contains("EMERGENCY") => CachedBrush(Color.FromRgb(220, 38, 38)), // Crimson
                        var a when a.Contains("RIGHT")     => CachedBrush(Color.FromRgb(239, 68, 68)), // Red
                        var a when a.Contains("LEFT")      => CachedBrush(Color.FromRgb(59, 130, 246)),// Blue
                        var a when a.Contains("Locked")    => CachedBrush(Color.FromRgb(16, 185, 129)),// Emerald
                        var a when a.Contains("Coast")     => CachedBrush(Color.FromRgb(168, 85, 247)),// Purple
                        var a when a.Contains("Brake")     => CachedBrush(Color.FromRgb(249, 115, 22)), // Orange
                        _ => CachedBrush(Color.FromRgb(6, 182, 212))                                    // Cyan Tracking
                    };

                    TxtOverlayStats.Text = $"Fish: {t.FishX}px | Center: {t.BarCenter:F0}px | Err: {t.Error:+0;-0;0}px | Rod: {t.RodPullAccel:F0}px/s²";

                    bool isMouseDown = t.IsMouseDown;
                    TxtOverlayMouse.Text = isMouseDown ? "● CLICK DOWN" : "○ RELEASED";
                    BadgeOverlayMouse.Background = isMouseDown
                        ? CachedBrush(Color.FromRgb(220, 38, 38))
                        : CachedBrush(Color.FromRgb(31, 41, 55));
                    TxtOverlayMouse.Foreground = isMouseDown
                        ? Brushes.White
                        : CachedBrush(Color.FromRgb(156, 163, 175));
                }
                else
                {
                    PnlActionOverlay.Visibility = Visibility.Collapsed;
                }

                // Update Live Camera Preview with ZERO heap allocation (reusing single D3D WriteableBitmap backbuffer)
                if (!_settings.PreviewEnabled) PnlActionOverlay.Visibility = Visibility.Collapsed;
                if (_settings.PreviewEnabled && t.AnnotatedFrame != null && !t.AnnotatedFrame.Empty())
                {
                    RenderPreviewFrame(t.AnnotatedFrame);
                }
            }
            finally
            {
                t.Dispose();
                _telemetryGate.Complete(ownsPending);
            }
        }));
    }

    private void BtnToggle_Click(object sender, RoutedEventArgs e)
    {
        ToggleMacro();
    }

    private void BtnReEquip_Click(object sender, RoutedEventArgs e)
    {
        if (!_isDiagnosticRunning && !_closing && _appraisalCts == null) _engine.ReEquipRod();
    }

    private void BtnOpenRecordings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string dir = _engine.Recorder.RecordingsDirectory;
            if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show("Unable to open recordings folder: " + ex.Message);
        }
    }

    private void BtnSubmitRecording_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new SubmitRecordingDialog(_engine)
            {
                Owner = this
            };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Unable to open submission dialog: " + ex.Message, "Submit Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnSnapSideBySide_Click(object sender, RoutedEventArgs e)
    {
        IntPtr robloxHwnd = Win32.FindRobloxWindow();
        if (robloxHwnd == IntPtr.Zero)
        {
            MessageBox.Show("Roblox window was not detected. Please ensure Roblox is running and in windowed mode (press F11 in Roblox to exit full screen if needed).", "Fat Dad's Fisch AFK Pro", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Expand settings expander in side-by-side mode where there is plenty of vertical room
        if (ExpanderSettings != null)
        {
            ExpanderSettings.IsExpanded = true;
        }

        IntPtr macroHwnd = new WindowInteropHelper(this).Handle;
        Win32.SnapWindowsSideBySide(robloxHwnd, macroHwnd);
        ChkAlwaysOnTop.IsChecked = true;
        this.Topmost = true;
    }

    private void BtnWindowed_Click(object sender, RoutedEventArgs e)
    {
        IntPtr robloxHwnd = Win32.FindRobloxWindow();
        if (robloxHwnd == IntPtr.Zero)
        {
            MessageBox.Show("Roblox window was not detected. Please ensure Roblox is running.", "Fat Dad's Fisch AFK Pro", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Collapse configuration drawer so the floating window is compact with zero scroll
        if (ExpanderSettings != null)
        {
            ExpanderSettings.IsExpanded = false;
        }

        // Calculate DPI-aware pixel dimensions for comfortable readable windowed mode (465 x 585 DIPs)
        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        int targetPixelW = (int)Math.Round(465 * dpiX);
        int targetPixelH = (int)Math.Round(585 * dpiY);

        this.Width = 465;
        this.Height = 585;

        IntPtr macroHwnd = new WindowInteropHelper(this).Handle;
        Win32.DockFullScreenAndTopRight(robloxHwnd, macroHwnd, targetPixelW, targetPixelH);
        ChkAlwaysOnTop.IsChecked = true;
        this.Topmost = true;
    }

    private void ExpanderSettings_Expanded(object sender, RoutedEventArgs e)
    {
        // If window is currently in compact mode, expand height smoothly so settings fit without scrolling
        if (this.Height < 700)
        {
            var source = PresentationSource.FromVisual(this);
            double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
            if (Win32.SystemParametersInfo(Win32.SPI_GETWORKAREA, 0, out Win32.RECT rcWork, 0))
            {
                int maxH = (int)(rcWork.Height / dpiY * 0.92);
                this.Height = Math.Min(910, maxH);
            }
            else
            {
                this.Height = 880;
            }
        }
    }

    private void ExpanderSettings_Collapsed(object sender, RoutedEventArgs e)
    {
        // When settings drawer is closed, return to sleek compact dashboard height
        if (this.Height > 620 && this.Height < 1000)
        {
            this.Height = 585;
        }
    }

    private void BtnFullScreenTopRight_Click(object sender, RoutedEventArgs e) => BtnWindowed_Click(sender, e);

    private void ChkAlwaysOnTop_Changed(object sender, RoutedEventArgs e)
    {
        bool onTop = ChkAlwaysOnTop.IsChecked == true;
        this.Topmost = onTop;
        Capture.CaptureExclusion.SetPinned(_hwnd, onTop);
        // XAML's default Checked event fires before saved settings are populated.
        if (_settings != null && _engine != null)
        {
            _settings.AlwaysOnTop = onTop;
            _settings.Save();
        }
    }


    public void SyncSettingsFromUI(bool showNotification = false)
    {
        if (_settings == null || _engine == null) return;

        if (TxtRodSlot != null && !string.IsNullOrWhiteSpace(TxtRodSlot.Text))
        {
            string slotText = TxtRodSlot.Text.Trim();
            if (slotText.Length > 0 && char.IsDigit(slotText[0]))
            {
                int slotVal = Math.Clamp(slotText[0] - '0', 1, 9);
                _settings.RodSlot = slotVal.ToString();
                _engine.Config.RodSlot = _settings.RodSlot;
            }
        }

        if (TxtPostCatch != null && int.TryParse(TxtPostCatch.Text, out int pc))
        {
            _settings.PostCatchDelayMs = pc;
            _engine.Config.PostCatchDelayMs = pc;
        }

        if (TxtCastLead != null && int.TryParse(TxtCastLead.Text, out int cl))
        {
            _settings.CastPredictiveLeadMs = cl;
            _engine.Config.CastPredictiveLeadMs = cl;
        }

        if (CmbToggleKey?.SelectedItem is ComboBoxItem toggleItem && toggleItem.Content != null)
            _settings.ToggleHotkey = toggleItem.Content.ToString()!;

        if (CmbReEquipKey?.SelectedItem is ComboBoxItem reequipItem && reequipItem.Content != null)
            _settings.ReEquipHotkey = reequipItem.Content.ToString()!;

        if (ChkEnableRecording != null)
            _settings.EnableRecording = ChkEnableRecording.IsChecked == true;

        if (CmbShakeMode?.SelectedItem is ComboBoxItem shakeItem && shakeItem.Content != null)
        {
            string sm = shakeItem.Content.ToString()!;
            if (sm.Contains("Navigation", StringComparison.OrdinalIgnoreCase))
            {
                _settings.ShakeMode = "Navigation";
                _settings.EnableShakeClicks = true;
            }
            else if (sm.Contains("Disabled", StringComparison.OrdinalIgnoreCase))
            {
                _settings.ShakeMode = "Disabled";
                _settings.EnableShakeClicks = false;
            }
            else
            {
                _settings.ShakeMode = "Visual";
                _settings.EnableShakeClicks = true;
            }
            _engine.Config.ShakeMode = _settings.ShakeMode;
            _engine.Config.EnableShakeClicks = _settings.EnableShakeClicks;
        }

        if (ChkAntiAfk != null)
        {
            _settings.EnableAntiAfk = ChkAntiAfk.IsChecked == true;
            _engine.Config.EnableAntiAfk = _settings.EnableAntiAfk;
        }

        if (ChkJitter != null)
        {
            _settings.EnableHumanizedJitter = ChkJitter.IsChecked == true;
            _engine.Config.EnableHumanizedJitter = _settings.EnableHumanizedJitter;
        }

        _settings.EnableDynamicCastRelease = true;
        _engine.Config.EnableDynamicCastRelease = true;

        if (ChkAutoClaimAquarium != null)
        {
            _settings.EnableAutoClaimAquarium = ChkAutoClaimAquarium.IsChecked == true;
            _engine.Config.EnableAutoClaimAquarium = _settings.EnableAutoClaimAquarium;
        }

        if (TxtAquariumInterval != null && int.TryParse(TxtAquariumInterval.Text, out int ai) && ai >= 5)
        {
            _settings.AquariumClaimIntervalMinutes = ai;
            _engine.Config.AquariumClaimIntervalMinutes = ai;
        }

        if (ChkAutoOpenCrates != null)
        {
            _settings.EnableAutoOpenCrates = ChkAutoOpenCrates.IsChecked == true;
            _engine.Config.EnableAutoOpenCrates = _settings.EnableAutoOpenCrates;
        }

        if (ChkAutoPreFlight != null)
            _settings.AutoRunPreFlightOnStart = ChkAutoPreFlight.IsChecked == true;

        if (ChkWatchdog != null)
        {
            _settings.EnableWatchdogRecovery = ChkWatchdog.IsChecked == true;
            _engine.Config.EnableWatchdogRecovery = _settings.EnableWatchdogRecovery;
        }

        if (TxtCrateInterval != null && int.TryParse(TxtCrateInterval.Text, out int ci) && ci >= 1)
        {
            _settings.CrateIntervalCatches = ci;
            _engine.Config.CrateIntervalCatches = ci;
        }

        if (TxtCrateMaxTypes != null && int.TryParse(TxtCrateMaxTypes.Text, out int cmt) && cmt >= 0 && cmt <= 999)
        {
            _settings.CrateMaxTypes = cmt;
            _engine.Config.CrateMaxTypes = cmt;
        }

        if (TxtMaxRecordings != null && int.TryParse(TxtMaxRecordings.Text, out int mr) && mr > 0)
        {
            _settings.MaxRecordingsToKeep = mr;
            _engine.Recorder.MaxRecordingsToKeep = mr;
        }

        if (CmbMinigameTheme?.SelectedValue is MinigameTheme theme)
        {
            _settings.SelectedTheme = theme;
            _engine.Config.SelectedTheme = _settings.SelectedTheme;
        }

        _settings.Save();
        RegisterHotkeys();

        if (showNotification)
        {
            MessageBox.Show($"Configuration saved!\nRod Slot: [{_settings.RodSlot}]\nCasting: 100% Dynamic Vision Auto-Cast\nAuto-Shake: [{_settings.ShakeMode}]\nAnti-AFK Kick: [{(_settings.EnableAntiAfk ? "Enabled" : "Disabled")}]\nHuman Jitter: [{(_settings.EnableHumanizedJitter ? "Enabled" : "Disabled")}]\nAuto-Heal Watchdog: [{(_settings.EnableWatchdogRecovery ? "Enabled" : "Disabled")}]\nAuto-Claim Aquarium: [{(_settings.EnableAutoClaimAquarium ? $"Every {_settings.AquariumClaimIntervalMinutes}m" : "Disabled")}]\nAuto-Open Crates: [{(_settings.EnableAutoOpenCrates ? $"Every {_settings.CrateIntervalCatches} catches (max {_settings.CrateMaxTypes} crates)" : "Disabled")}]\nStart/Stop Hotkey: [{_settings.ToggleHotkey}]\nRe-equip Hotkey: [{_settings.ReEquipHotkey}]\nTheme: [{_settings.SelectedTheme}]", "Fat Dad's Fisch AFK Pro", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void TxtRodSlot_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _settings == null || _engine == null || TxtRodSlot == null) return;
        string txt = TxtRodSlot.Text.Trim();
        if (txt.Length > 0 && char.IsDigit(txt[0]))
        {
            int slot = Math.Clamp(txt[0] - '0', 1, 9);
            _settings.RodSlot = slot.ToString();
            _engine.Config.RodSlot = _settings.RodSlot;
            _settings.Save();
        }
    }

    private void TxtRodSlot_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _settings == null || _engine == null || TxtRodSlot == null) return;
        string txt = TxtRodSlot.Text.Trim();
        int slot = 1;
        if (txt.Length > 0 && char.IsDigit(txt[0]))
            slot = Math.Clamp(txt[0] - '0', 1, 9);
        _settings.RodSlot = slot.ToString();
        _engine.Config.RodSlot = _settings.RodSlot;
        TxtRodSlot.Text = _settings.RodSlot;
        _settings.Save();
    }

    private void BtnSaveSettings_Click(object sender, RoutedEventArgs e)
    {
        SyncSettingsFromUI(showNotification: true);
    }

    private void CmbMinigameTheme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || CmbMinigameTheme?.SelectedValue is not MinigameTheme theme || _settings == null || _engine == null) return;
        _settings.SelectedTheme = theme;
        _engine.Config.SelectedTheme = _settings.SelectedTheme;
    }

    private void ShowStorageFolder()
    {
        string next = _settings.StorageFolder.Length > 0 ? _settings.StorageFolder : AppDataPaths.Root;
        TxtStorageFolder.Text = AppDataPaths.StorageProblem is { } problem ? $"{AppDataPaths.Storage}\n{problem}"
            : string.Equals(next, AppDataPaths.Storage, StringComparison.OrdinalIgnoreCase) ? next
            : $"{AppDataPaths.Storage}\nAfter a restart: {next}";
    }

    private void BtnChangeStorage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Where should recordings, clips and logs go?", InitialDirectory = AppDataPaths.Storage };
        if (dialog.ShowDialog(this) != true) return;
        string folder = AppDataPaths.StorageFolderIn(dialog.FolderName);
        try { AppDataPaths.CheckWritable(folder); }
        catch (Exception ex) { MessageBox.Show(this, "That folder can't be used: " + ex.Message, "Storage folder"); return; }
        ChangeStorage(folder);
    }

    private void BtnDefaultStorage_Click(object sender, RoutedEventArgs e) => ChangeStorage("");

    private void ChangeStorage(string folder)
    {
        _settings.StorageFolder = folder;
        _settings.Save();
        ShowStorageFolder();
        MessageBox.Show(this, "The new folder is used after you restart the app. Files that are already saved stay where they are.", "Storage folder");
    }

    private void BtnMissedFish_Click(object sender, RoutedEventArgs e)
    {
        try { new MissedFishDialog(_engine.MissedFish) { Owner = this }.ShowDialog(); }
        catch (Exception ex) { MessageBox.Show("Unable to open the missed fish log: " + ex.Message); }
    }

    private void BtnResetStats_Click(object sender, RoutedEventArgs e)
    {
        _engine.ResetStats();
        TxtTotalCatches.Text = "0";
        TxtCatchRate.Text = "0.0/hr";
        TxtWinRate.Text = "—";
        TxtWinRate.ToolTip = _engine.OutcomeSummary;
        TxtSessionUptime.Text = "00:00:00";
        TxtStreakBadge.Text = "🔥 Streak: 0";
        if (TxtWatchdogBadge != null)
        {
            TxtWatchdogBadge.Text = "🛡️ Retries: 0";
            if (BadgeWatchdog != null)
            {
                BadgeWatchdog.Background = CachedBrush(Color.FromRgb(12, 25, 41));
                BadgeWatchdog.BorderBrush = CachedBrush(Color.FromRgb(2, 132, 199));
                TxtWatchdogBadge.Foreground = CachedBrush(Color.FromRgb(56, 189, 248));
            }
        }
    }

    private void ChkWatchdog_Changed(object sender, RoutedEventArgs e)
    {
        if (_settings == null || _engine == null) return;
        bool val = ChkWatchdog.IsChecked == true;
        _settings.EnableWatchdogRecovery = val;
        _engine.Config.EnableWatchdogRecovery = val;
    }

    private void ChkAntiAfk_Changed(object sender, RoutedEventArgs e)
    {
        if (_settings == null || _engine == null) return;
        bool val = ChkAntiAfk.IsChecked == true;
        _settings.EnableAntiAfk = val;
        _engine.Config.EnableAntiAfk = val;
    }

    private void ChkJitter_Changed(object sender, RoutedEventArgs e)
    {
        if (_settings == null || _engine == null) return;
        bool val = ChkJitter.IsChecked == true;
        _settings.EnableHumanizedJitter = val;
        _engine.Config.EnableHumanizedJitter = val;
    }

    private void ChkAutoClaimAquarium_Changed(object sender, RoutedEventArgs e)
    {
        if (_settings == null || _engine == null) return;
        bool val = ChkAutoClaimAquarium.IsChecked == true;
        _settings.EnableAutoClaimAquarium = val;
        _engine.Config.EnableAutoClaimAquarium = val;
    }

    private void ChkAutoOpenCrates_Changed(object sender, RoutedEventArgs e)
    {
        if (_settings == null || _engine == null) return;
        bool val = ChkAutoOpenCrates.IsChecked == true;
        _settings.EnableAutoOpenCrates = val;
        _engine.Config.EnableAutoOpenCrates = val;
    }



    private CancellationTokenSource? _appraisalCts;

    private async void BtnAppraise_Click(object sender, RoutedEventArgs e)
    {
        if (_appraisalCts != null || _engine.IsRunning || _closing || _isDiagnosticRunning ||
            _aquariumCts != null || _crateCts != null) return;
        // The hotkeys also work while the dialog is open, and End is a natural key to press in its text boxes.
        // There is nothing to stop yet, so that must not call off the run started from it.
        using var asking = new CancellationTokenSource();
        using var source = new CancellationTokenSource();
        _appraisalCts = asking;
        var previousState = WindowState;
        string lastProgress = "0 confirmed paid appraisals.";
        string outcome = "";
        try
        {
            var dialog = new AppraisalDialog(_settings) { Owner = this };
            if (dialog.ShowDialog() != true || _closing) return;
            _appraisalCts = source;
            _settings.AppraisalItem = dialog.ItemName;
            _settings.AppraisalMutation = dialog.Mutation;
            _settings.AppraisalLimit = dialog.Limit;
            _settings.Save();
            string item = dialog.ItemName, mutation = dialog.Mutation;
            int limit = dialog.Limit;
            SetIdleButtonsEnabled(false);
            WindowState = WindowState.Minimized;
            outcome = await Task.Run(() => _engine.ExecuteAppraisals(item, mutation, limit, message =>
            {
                lastProgress = message;
                SessionLogger.Instance.Log("APPRAISAL", message);
            }, source.Token));
            outcome = _engine.PauseReason ?? outcome;
            if (source.IsCancellationRequested) outcome = "Stopped. " + lastProgress;
        }
        catch (Exception ex) { outcome = "Appraisal stopped. " + ex.Message; }
        finally
        {
            _appraisalCts = null;
            if (!_closing)
            {
                WindowState = previousState;
                SetIdleButtonsEnabled(!_engine.IsRunning);
            }
        }
        if (!_closing)
        {
            TxtAction.Text = outcome;
            SessionLogger.Instance.Log("APPRAISAL", outcome);
            MessageBox.Show(this, outcome, "Appraisal", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private CancellationTokenSource? _aquariumCts;

    private async void BtnClaimAquarium_Click(object sender, RoutedEventArgs e)
    {
        if (_engine == null || _isDiagnosticRunning || _closing || _appraisalCts != null || _crateCts != null) return;
        if (_aquariumCts != null)
        {
            _aquariumCts.Cancel();
            BtnClaimAquarium.Content = BtnTestClaim.Content = "Stopping...";
            return;
        }
        if (_engine.IsRunning)
        {
            MessageBox.Show("Stop fishing [F6] before running a standalone aquarium claim.", "Claim Aquarium", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        IntPtr roblox = Win32.FindRobloxWindow();
        if (roblox == IntPtr.Zero)
        {
            MessageBox.Show("Roblox window was not found. Please launch Roblox and join Fisch first.", "Claim Aquarium", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        using var source = new CancellationTokenSource();
        _aquariumCts = source;
        var claimContent = BtnClaimAquarium.Content;
        var testContent = BtnTestClaim.Content;
        BtnClaimAquarium.Content = BtnTestClaim.Content = "⏹ Stop";
        BtnToggle.IsEnabled = false;
        BtnToggle.Opacity = 0.5;
        BtnOpenCrates.IsEnabled = BtnOpenItems.IsEnabled = BtnTestOpenCrates.IsEnabled = BtnHarpoonAssist.IsEnabled = false;
        bool success = false;
        var previousWindowState = WindowState;
        try
        {
            // Capture exclusion hides our pixels, but does not make the window click-through.
            WindowState = WindowState.Minimized;
            // Let the initiating button event finish before transferring foreground ownership.
            await Dispatcher.InvokeAsync(() => Win32.ForceSetForegroundWindow(roblox), System.Windows.Threading.DispatcherPriority.Background);
            success = await Task.Run(() => _engine.ExecuteAquariumClaim(ct: source.Token), source.Token);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (!_closing) WindowState = previousWindowState;
            _aquariumCts = null;
            BtnClaimAquarium.Content = claimContent;
            BtnTestClaim.Content = testContent;
            BtnToggle.IsEnabled = true;
            BtnToggle.Opacity = 1;
            BtnOpenCrates.IsEnabled = BtnOpenItems.IsEnabled = BtnTestOpenCrates.IsEnabled = BtnHarpoonAssist.IsEnabled = true;
        }
        if (_closing || source.IsCancellationRequested) return;
        string message = success ? _engine.LastAquariumEvidence ?? "Aquarium check completed."
            : _engine.PauseReason ?? _engine.LastAquariumEvidence ?? "Aquarium reward was not confirmed; no claim was counted.";
        TxtAction.Text = message;
        MessageBox.Show(message, "Aquarium Auto-Claim", MessageBoxButton.OK,
            success ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void ChkAutoPreFlight_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _settings == null) return;
        _settings.AutoRunPreFlightOnStart = ChkAutoPreFlight.IsChecked == true;
        if (_settings.AutoRunPreFlightOnStart)
        {
            _hasPreFlightPassed = false;
        }
        _settings.Save();
    }

    private void BtnClosePreFlight_Click(object sender, RoutedEventArgs e)
    {
        BorderPreFlightResults.Visibility = Visibility.Collapsed;
    }

    private CancellationTokenSource? _diagnosticCts;
    private Task<PreFlightReport>? _diagnosticTask;
    private void EmergencyStop()
    {
        _appraisalCts?.Cancel();
        _aquariumCts?.Cancel();
        _crateCts?.Cancel();
        _diagnosticCts?.Cancel();
        _hasPreFlightPassed = false;
        if (!_closing) SessionLogger.Instance.Log("STOP", "Emergency stop (End)");
        _engine.Stop(_closing ? "Window closing" : "Emergency stop");
    }

    private bool _isDiagnosticRunning = false;
    private bool _hasPreFlightPassed = false;

    private async void BtnPreFlight_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.IsRunning || _isDiagnosticRunning || _closing) return;
        SyncSettingsFromUI(showNotification: false);
        await RunPreFlightDiagnosticAsync();
    }

    private void BtnTogglePreFlightDetails_Click(object sender, RoutedEventArgs e)
    {
        if (PanelPreFlightSteps.Visibility == Visibility.Visible)
        {
            PanelPreFlightSteps.Visibility = Visibility.Collapsed;
            BtnTogglePreFlightDetails.Content = "Details ▾";
        }
        else
        {
            PanelPreFlightSteps.Visibility = Visibility.Visible;
            BtnTogglePreFlightDetails.Content = "Details ▴";
        }
    }

    private async Task<bool> RunPreFlightDiagnosticAsync()
    {
        if (_isDiagnosticRunning || _closing || _appraisalCts != null || _aquariumCts != null || _crateCts != null) return false;
        _isDiagnosticRunning = true;
        _hasPreFlightPassed = false;
        using var diagnosticCts = new CancellationTokenSource();
        _diagnosticCts = diagnosticCts;
        SetIdleButtonsEnabled(false);

        BtnPreFlight.IsEnabled = false;
        BtnPreFlight.Opacity = 0.5;
        BtnToggle.IsEnabled = false;
        BtnToggle.Opacity = 0.5;
        if (BtnToggle.Template.FindName("txtBtnState", BtnToggle) is TextBlock txtPre)
            txtPre.Text = "PRE-FLIGHT...";
        if (BtnToggle.Template.FindName("txtBtnSub", BtnToggle) is TextBlock subTxtPre)
            subTxtPre.Text = "Verifying setup";

        BorderPreFlightResults.Visibility = Visibility.Visible;
        PanelPreFlightSteps.Visibility = Visibility.Collapsed;
        BtnTogglePreFlightDetails.Content = "Details ▾";
        TxtPreFlightDuration.Text = "(Running...)";

        // Reset Verdict Banner to Running Blue
        BannerPreFlightVerdict.Background = CachedBrush(Color.FromRgb(15, 56, 84));
        BannerPreFlightVerdict.BorderBrush = CachedBrush(Color.FromRgb(2, 132, 199));
        TxtPreFlightVerdictIcon.Text = "⏳";
        TxtPreFlightVerdict.Text = "RUNNING IN-GAME PRE-FLIGHT DIAGNOSTIC...";
        TxtPreFlightVerdict.Foreground = CachedBrush(Color.FromRgb(56, 189, 248));

        char slotKey = (!string.IsNullOrEmpty(_settings.RodSlot) && char.IsDigit(_settings.RodSlot[0])) ? _settings.RodSlot[0] : '1';

        // Reset step items to pending
        ResetStepUI(StepItemWindow, IconStepWindow, MetricStepWindow, DescStepWindow, "Checking for active Roblox client...");
        ResetStepUI(StepItemCapture, IconStepCapture, MetricStepCapture, DescStepCapture, "Measuring BitBlt latency (target sub-3ms)...");
        ResetStepUI(StepItemHotbar, IconStepHotbar, MetricStepHotbar, DescStepHotbar, "Locating CoreGui hotbar container...");
        ResetStepUI(StepItemToggle, IconStepToggle, MetricStepToggle, DescStepToggle, $"Sending momentary '{slotKey}' keypress and verifying CV detection...");
        ResetStepUI(StepItemSafety, IconStepSafety, MetricStepSafety, DescStepSafety, "Auditing water target, slot click, and dialog coordinates...");

        try
        {
            using var diag = new PreFlightDiagnostic(_settings);

            _diagnosticTask = Task.Run(async () =>
            {
                return await diag.RunDiagnosticAsync(step =>
                {
                    Dispatcher.Invoke(() => UpdateStepUI(step));
                }, diagnosticCts.Token);
            });
            PreFlightReport report = await _diagnosticTask;
            if (diagnosticCts.IsCancellationRequested || _closing)
            {
                report.AnnotatedSnapshot?.Dispose();
                diagnosticCts.Token.ThrowIfCancellationRequested();
                return false;
            }

            // Update overall verdict
            TxtPreFlightDuration.Text = $"({report.TotalDurationMs / 1000.0:F1}s)";

            if (report.OverallPass)
            {
                BannerPreFlightVerdict.Background = CachedBrush(Color.FromRgb(12, 46, 36));
                BannerPreFlightVerdict.BorderBrush = CachedBrush(Color.FromRgb(16, 185, 129));
                TxtPreFlightVerdictIcon.Text = "✅";
                TxtPreFlightVerdict.Text = "5/5 SYSTEMS NOMINAL — READY TO FISH 🎣";
                TxtPreFlightVerdict.Foreground = CachedBrush(Color.FromRgb(52, 211, 153));
                PanelPreFlightSteps.Visibility = Visibility.Collapsed;
                BtnTogglePreFlightDetails.Content = "Details ▾";
            }
            else
            {
                BannerPreFlightVerdict.Background = CachedBrush(Color.FromRgb(69, 26, 26));
                BannerPreFlightVerdict.BorderBrush = CachedBrush(Color.FromRgb(239, 68, 68));
                TxtPreFlightVerdictIcon.Text = "⚠️";
                TxtPreFlightVerdict.Text = "ATTENTION: " + report.Summary;
                TxtPreFlightVerdict.Foreground = CachedBrush(Color.FromRgb(248, 113, 113));
                PanelPreFlightSteps.Visibility = Visibility.Visible;
                BtnTogglePreFlightDetails.Content = "Details ▴";
            }

            // Render annotated snapshot on live preview monitor if available
            if (report.AnnotatedSnapshot != null && !report.AnnotatedSnapshot.Empty())
            {
                if (_settings.PreviewEnabled) RenderPreviewFrame(report.AnnotatedSnapshot);
                report.AnnotatedSnapshot.Dispose();
            }

            _hasPreFlightPassed = report.OverallPass;
            // A reviewed disconnect can enter guarded recovery; it is not a
            // successful readiness check and must not be cached as one.
            return report.OverallPass || report.ReconnectAvailable || report.ContinueAvailable;
        }
        catch (Exception ex)
        {
            string reason = ex is OperationCanceledException ? "Pre-flight cancelled. Start again explicitly." : ex.Message;
            TxtPreFlightVerdictIcon.Text = "⚠";
            TxtPreFlightVerdict.Text = reason;
            TxtPreFlightDuration.Text = "(Stopped)";
            SessionLogger.Instance.Log("PREFLIGHT", $"Diagnostic stopped: {reason}");
            _hasPreFlightPassed = false;
            return false;
        }
        finally
        {
            BtnPreFlight.IsEnabled = true;
            BtnPreFlight.Opacity = 1.0;
            BtnToggle.IsEnabled = true;
            BtnToggle.Opacity = 1.0;
            _diagnosticCts = null;
            _diagnosticTask = null;
            _isDiagnosticRunning = false;
            SetIdleButtonsEnabled(!_closing);
            UpdateUIState(false);
        }
    }

    private void ResetStepUI(Border item, TextBlock icon, TextBlock metric, TextBlock desc, string defaultDesc)
    {
        item.Background = CachedBrush(Color.FromRgb(17, 22, 34));
        item.BorderBrush = CachedBrush(Color.FromRgb(28, 38, 56));
        icon.Text = "⏳";
        metric.Text = "Pending...";
        metric.Foreground = CachedBrush(Color.FromRgb(100, 116, 139));
        desc.Text = defaultDesc;
    }

    private void UpdateStepUI(DiagnosticStep step)
    {
        Border item;
        TextBlock icon;
        TextBlock metric;
        TextBlock desc;

        switch (step.Id)
        {
            case "window":
                item = StepItemWindow; icon = IconStepWindow; metric = MetricStepWindow; desc = DescStepWindow;
                break;
            case "capture":
                item = StepItemCapture; icon = IconStepCapture; metric = MetricStepCapture; desc = DescStepCapture;
                break;
            case "hotbar":
                item = StepItemHotbar; icon = IconStepHotbar; metric = MetricStepHotbar; desc = DescStepHotbar;
                break;
            case "tool_toggle":
                item = StepItemToggle; icon = IconStepToggle; metric = MetricStepToggle; desc = DescStepToggle;
                break;
            case "coordinates":
                item = StepItemSafety; icon = IconStepSafety; metric = MetricStepSafety; desc = DescStepSafety;
                break;
            default:
                return;
        }

        if (step.Status == DiagnosticStatus.Running)
        {
            item.Background = CachedBrush(Color.FromRgb(15, 31, 46));
            item.BorderBrush = CachedBrush(Color.FromRgb(2, 132, 199));
            icon.Text = "⏳";
            metric.Text = "Testing...";
            metric.Foreground = CachedBrush(Color.FromRgb(56, 189, 248));
        }
        else if (step.Status == DiagnosticStatus.Pass)
        {
            item.Background = CachedBrush(Color.FromRgb(10, 31, 24));
            item.BorderBrush = CachedBrush(Color.FromRgb(16, 185, 129));
            icon.Text = "✅";
            metric.Text = step.Metric;
            metric.Foreground = CachedBrush(Color.FromRgb(52, 211, 153));
            desc.Text = step.Details;
        }
        else if (step.Status == DiagnosticStatus.Warning)
        {
            item.Background = CachedBrush(Color.FromRgb(36, 26, 10));
            item.BorderBrush = CachedBrush(Color.FromRgb(245, 158, 11));
            icon.Text = "⚠️";
            metric.Text = step.Metric;
            metric.Foreground = CachedBrush(Color.FromRgb(251, 191, 36));
            desc.Text = step.Details;
        }
        else if (step.Status == DiagnosticStatus.Fail)
        {
            item.Background = CachedBrush(Color.FromRgb(46, 16, 16));
            item.BorderBrush = CachedBrush(Color.FromRgb(239, 68, 68));
            icon.Text = "❌";
            metric.Text = step.Metric;
            metric.Foreground = CachedBrush(Color.FromRgb(248, 113, 113));
            desc.Text = step.Details;
        }
    }

    private void RenderPreviewFrame(Mat? frame)
    {
        if (frame == null || frame.Empty()) return;

        try
        {
            int fw = frame.Width;
            int fh = frame.Height;

            if (_previewBitmap == null || _previewBitmap.PixelWidth != fw || _previewBitmap.PixelHeight != fh)
            {
                _previewBitmap = new WriteableBitmap(fw, fh, 96, 96, PixelFormats.Bgr24, null);
            }
            // AFK/preview toggles detach the source while retaining the reusable bitmap.
            if (!ReferenceEquals(ImgPreview.Source, _previewBitmap)) ImgPreview.Source = _previewBitmap;

            if (TxtPreviewPlaceholder.Visibility != Visibility.Collapsed)
            {
                TxtPreviewPlaceholder.Visibility = Visibility.Collapsed;
            }

            _previewBitmap.Lock();
            try
            {
                unsafe
                {
                    int srcStride = (int)frame.Step();
                    int dstStride = _previewBitmap.BackBufferStride;
                    byte* pSrc = (byte*)frame.Data;
                    byte* pDst = (byte*)_previewBitmap.BackBuffer;

                    if (srcStride == dstStride)
                    {
                        long totalBytes = (long)dstStride * fh;
                        Buffer.MemoryCopy(pSrc, pDst, totalBytes, totalBytes);
                    }
                    else
                    {
                        int bytesPerRow = Math.Min(srcStride, dstStride);
                        for (int r = 0; r < fh; r++)
                        {
                            Buffer.MemoryCopy(pSrc + (r * srcStride), pDst + (r * dstStride), bytesPerRow, bytesPerRow);
                        }
                    }
                }
                _previewBitmap.AddDirtyRect(new Int32Rect(0, 0, fw, fh));
            }
            finally
            {
                _previewBitmap.Unlock();
            }
        }
        catch { }
    }

    private CancellationTokenSource? _crateCts;

    private async void BtnOpenCrates_Click(object sender, RoutedEventArgs e)
    {
        int maxTypes = 25;
        if (int.TryParse(TxtCrateMaxTypes?.Text, out int m) && m >= 0 && m <= 999) maxTypes = m;
        await OpenFromInventory(() => (CrateWorkflow.CrateSearch, maxTypes));
    }

    private async void BtnOpenItems_Click(object sender, RoutedEventArgs e) => await OpenFromInventory(() =>
    {
        var dialog = new OpenItemsDialog(_settings) { Owner = this };
        if (dialog.ShowDialog() != true) return null;
        _settings.OpenItemsSearch = dialog.Search;
        _settings.Save();
        return (dialog.Search, 0);
    });

    /// <param name="choose">What to search the inventory for, and how many stacks to open (0 for all). Null cancels.</param>
    private async Task OpenFromInventory(Func<(string Search, int Limit)?> choose)
    {
        if (_engine == null || _isDiagnosticRunning || _closing || _appraisalCts != null || _aquariumCts != null) return;
        if (_engine.IsRunning)
        {
            MessageBox.Show("Fishing is currently running!\n\nPlease stop fishing [F6] before opening items from the inventory.", "Open items", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // If currently running, stop immediately
        if (_crateCts != null)
        {
            _crateCts.Cancel();
            if (BtnOpenCrates != null) BtnOpenCrates.Content = "Stopping...";
            if (BtnTestOpenCrates != null) BtnTestOpenCrates.Content = "Stopping...";
            BtnOpenItems.Content = "Stopping...";
            return;
        }

        IntPtr roblox = Win32.FindRobloxWindow();
        if (roblox == IntPtr.Zero)
        {
            MessageBox.Show("Roblox window was not found. Please launch Roblox and join Fisch first.", "Open Crates", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (choose() is not var (search, limit)) return;
        // The dialog lets hotkeys through, so look again.
        if (_engine.IsRunning || _closing || _crateCts != null || _aquariumCts != null || _appraisalCts != null || _isDiagnosticRunning) return;
        bool crates = search == CrateWorkflow.CrateSearch;

        _crateCts = new CancellationTokenSource();
        BtnOpenItems.Content = "⏹ Stop";
        BtnHarpoonAssist.IsEnabled = false;
        var ct = _crateCts.Token;

        if (BtnOpenCrates != null)
        {
            BtnOpenCrates.Content = "⏹ Stop";
            BtnOpenCrates.Background = CachedBrush(Color.FromRgb(127, 29, 29)); // Crimson red
        }
        if (BtnTestOpenCrates != null)
        {
            BtnTestOpenCrates.Content = "⏹ Stop";
            BtnTestOpenCrates.Background = CachedBrush(Color.FromRgb(127, 29, 29));
        }

        if (BtnToggle != null)
        {
            BtnToggle.IsEnabled = false;
            BtnToggle.Opacity = 0.5;
        }

        bool success = false;
        var previousWindowState = WindowState;

        try
        {
            // Keep the pinned app from intercepting inventory and confirmation clicks.
            WindowState = WindowState.Minimized;
            await Dispatcher.InvokeAsync(() => Win32.ForceSetForegroundWindow(roblox), System.Windows.Threading.DispatcherPriority.Background);
            await Task.Run(() =>
            {
                success = _engine.ExecuteOpenItems(search, limit, (progress) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        if (TxtAction != null)
                        {
                            TxtAction.Text = progress;
                        }
                    });
                }, ct);
            }, ct);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (!_closing) WindowState = previousWindowState;
            _crateCts?.Dispose();
            _crateCts = null;
            BtnHarpoonAssist.IsEnabled = true;
            BtnOpenItems.Content = "Open items…";

            if (BtnOpenCrates != null)
            {
                BtnOpenCrates.Content = "📦 Open Crates";
                BtnOpenCrates.Background = CachedBrush(Color.FromRgb(33, 21, 8));
            }
            if (BtnTestOpenCrates != null)
            {
                BtnTestOpenCrates.Content = "Open Now";
                BtnTestOpenCrates.Background = CachedBrush(Color.FromRgb(46, 27, 14));
            }

            if (BtnToggle != null)
            {
                BtnToggle.IsEnabled = true;
                BtnToggle.Opacity = 1.0;
            }

        }

        bool stopped = ct.IsCancellationRequested;
        string outcome = success ? crates ? "Finished opening crates." : $"Finished opening \"{search}\"."
            : stopped ? "Stopped."
            : _engine.PauseReason ?? _engine.LastCrateEvidence
                ?? "Opening was not confirmed. Review the local recording for details.";
        if (!success && !stopped) TxtAction.Text = outcome;
        if (_closing) return;
        if (_engine.LastCrateSummary is { } summary)
            new CrateSummaryDialog(outcome, summary) { Owner = this, Title = crates ? "Crate summary" : "Open items summary" }.ShowDialog();
        else if (!success && !stopped)
            MessageBox.Show(outcome, crates ? "Auto Crate Opener" : "Open items", MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (success && !crates)
            MessageBox.Show($"Nothing in the inventory matches \"{search}\".", "Open items", MessageBoxButton.OK, MessageBoxImage.Information);
    }


    private void CmbShakeMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settings == null) return;
        if (CmbShakeMode?.SelectedItem is ComboBoxItem item && item.Content != null)
        {
            string mode = item.Content.ToString()!;
            if (mode.Contains("Navigation", StringComparison.OrdinalIgnoreCase))
            {
                _settings.ShakeMode = "Navigation";
                _settings.EnableShakeClicks = true;
            }
            else if (mode.Contains("Disabled", StringComparison.OrdinalIgnoreCase))
            {
                _settings.ShakeMode = "Disabled";
                _settings.EnableShakeClicks = false;
            }
            else
            {
                _settings.ShakeMode = "Visual";
                _settings.EnableShakeClicks = true;
            }

            if (_engine != null)
            {
                _engine.Config.ShakeMode = _settings.ShakeMode;
                _engine.Config.EnableShakeClicks = _settings.EnableShakeClicks;
            }
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {

        _ = CheckForUpdatesAsync();

        await System.Threading.Tasks.Task.Delay(2600); // Display startup splash for 2.6s
        DismissSplash();
    }

    private string _latestReleaseUrl = "https://github.com/gmoney887/fisch-afk/releases/latest";

    private async Task CheckForUpdatesAsync()
    {
        try
        {
            using var client = new System.Net.Http.HttpClient();
            client.Timeout = TimeSpan.FromSeconds(4);
            client.DefaultRequestHeaders.Add("User-Agent", "FatDadsFischAFK");

            string apiUrl = "https://api.github.com/repos/gmoney887/fisch-afk/releases/latest";
            var response = await client.GetAsync(apiUrl);
            if (!response.IsSuccessStatusCode) return;

            string json = await response.Content.ReadAsStringAsync();
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("tag_name", out var tagElem)) return;
            string? tagName = tagElem.GetString()?.Trim();
            if (string.IsNullOrEmpty(tagName)) return;

            if (root.TryGetProperty("html_url", out var urlElem))
            {
                string? htmlUrl = urlElem.GetString();
                if (!string.IsNullOrEmpty(htmlUrl))
                    _latestReleaseUrl = htmlUrl;
            }

            // Parse version strings for semantic comparison
            string remoteVerClean = tagName.TrimStart('v', 'V').Split('-')[0];
            var localVer = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            if (localVer == null) return;

            if (Version.TryParse(remoteVerClean, out var remoteVer))
            {
                Version normRemote = new Version(Math.Max(0, remoteVer.Major), Math.Max(0, remoteVer.Minor), Math.Max(0, remoteVer.Build));
                Version normLocal = new Version(Math.Max(0, localVer.Major), Math.Max(0, localVer.Minor), Math.Max(0, localVer.Build));

                if (normRemote > normLocal)
                {
                    Dispatcher.Invoke(() =>
                    {
                        TxtUpdateBanner.Text = $"🚀 Update Available: {tagName} — Click to download";
                        BorderUpdateBanner.Visibility = Visibility.Visible;
                    });
                }
            }
        }
        catch
        {
            // Silently ignore network / rate-limit failures
        }
    }

    private void BorderUpdateBanner_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_latestReleaseUrl)
            {
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void OverlaySplash_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        DismissSplash();
    }

    private void DismissSplash()
    {
        if (OverlaySplash.Visibility != Visibility.Visible) return;
        OverlaySplash.Visibility = Visibility.Collapsed;
    }

    private void Avatar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        OverlaySplash.Visibility = Visibility.Visible;
        TxtSplashStatus.Text = $"Active Rod Pull Power: {_engine.EstimatedRodPull:F0} px/s²";
    }

    private bool _closing;
    private bool _shutdownComplete;
    private async void Window_Closing(object sender, CancelEventArgs e)
    {
        if (_shutdownComplete) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        EmergencyStop();
        IsEnabled = false;

        _keyboardHook?.Dispose();
        _pinTimer.Stop();
        Win32.UnregisterHotKey(_hwnd, HOTKEY_ID_TOGGLE);
        Win32.UnregisterHotKey(_hwnd, HOTKEY_ID_REEQUIP);
        Win32.UnregisterHotKey(_hwnd, HOTKEY_ID_END);
        _crateCts?.Cancel();
        _engine.OnTelemetry -= Engine_OnTelemetry;
        _engine.OnCastTimerFallback -= Engine_OnCastTimerFallback;
        // Keep the dispatcher pumping until coordinator callbacks and recorder writes finish.
        if (_diagnosticTask != null)
        {
            try { await _diagnosticTask; } catch (Exception) { /* cancellation/error is shown by diagnostic UI */ }
        }
        await Task.Run(_engine.Dispose);
        Capture.CaptureExclusion.Unregister(_hwnd);
        _shutdownComplete = true;
        Close();
    }
}
