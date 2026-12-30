using System;
using System.IO;
using System.Text.Json;

namespace FischMacroCS.Core;

public enum MinigameTheme
{
    AutoCalibrate,
    Default,
    Feline,
    Trident,
    Golden,
    Glorp,
    Ruinous,
    Doomsekkar,
    Duskwire,
    Hammyshork,
    RandomRod = 10,
    Wishkeeper = 11,
    Oppressor = 12,
    HalibutHarpoon = 13,
    Noiseform = 14,
    NeverAfter = 15,
    Fabulous = 16,
    LemonadeSerenade = 17,
    FallenDivinity = 18,
    PinionsAria = 19,
    Fairylight = 20 // 19 is the Pinion's Aria.
}

public class Settings
{
    public bool AfkPerformanceMode { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool PreviewEnabled => ShowVisionPreview && !AfkPerformanceMode;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool JitterEnabled => EnableHumanizedJitter && !AfkPerformanceMode;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool KeepOnTop => AlwaysOnTop;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool MinimizeOnFishingStart => AfkPerformanceMode && !KeepOnTop;
    public string DiagnosticsRepository { get; set; } = "";
    public bool EnableAdaptiveRodDynamics { get; set; } = false;
    public string RodSlot { get; set; } = "1";
    public int CastHoldMs { get; set; } = 760; // Calibrated universal sweet spot for 100% PERFECT! cast
    public int PostCastDelayMs { get; set; } = 1000;
    public int PostCatchDelayMs { get; set; } = 1500; // 1500ms allows Roblox catch celebration & rod reset animation to complete
    public int LureTimeoutMs { get; set; } = 40000;
    public int ReelTimeoutMs { get; set; } = 35000;
    // Dodge telegraphed reel attacks (Olympian Devil violet beam, sun block, "!" lightning).
    public bool EnableHazardDodge { get; set; } = true;

    // Autonomous Self-Healing Watchdog
    public bool EnableWatchdogRecovery { get; set; } = true;
    // Opt-in: after the fishing view changes or drifts, tap movement keys in short, verified
    // steps to line the saved post-catch view back up. Off by default until accepted live.
    public bool EnableReturnToSpot { get; set; } = false;
    public int WatchdogStallTimeoutSeconds { get; set; } = 50;

    public bool EnableShakeClicks { get; set; } = true;
    public string ShakeMode { get; set; } = "Navigation"; // "Navigation" (recommended UI Key Shake), "Visual", "Disabled"
    public int ShakeClickIntervalMs { get; set; } = 50;
    public int ShakeRepeatBypass { get; set; } = 8;

    public int HoverDownMs { get; set; } = 22;
    public int HoverUpMs { get; set; } = 30;

    public string ToggleHotkey { get; set; } = "F6";
    public string AppraisalItem { get; set; } = "Driftwood";
    public string AppraisalMutation { get; set; } = "Poisoned";
    public int AppraisalLimit { get; set; }
    public string ReEquipHotkey { get; set; } = "F7";

    public bool ShowVisionPreview { get; set; } = true;
    public bool EnableRecording { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public MinigameTheme SelectedTheme { get; set; } = MinigameTheme.Default;
    /// <summary>Where recordings, clips and logs go. Empty means the app's own folder in AppData.</summary>
    public string StorageFolder { get; set; } = "";
    public int MaxRecordingsToKeep { get; set; } = 25;
    public bool AutoRunPreFlightOnStart { get; set; } = true;

    // Advanced AFK & Humanization
    public string RodProfile { get; set; } = "Standard";
    public bool EnableHumanizedJitter { get; set; } = true;
    public bool EnableAntiAfk { get; set; } = true;
    // Legacy persisted preference. Runtime clamps to 1–2 minutes to leave recovery margin.
    public int AntiAfkIntervalMinutes { get; set; } = 2;

    // Aquarium Auto-Claim
    public bool EnableAutoClaimAquarium { get; set; } = false;
    public int AquariumClaimIntervalMinutes { get; set; } = 55;
    public DateTime LastAquariumClaimUtc { get; set; } = DateTime.MinValue;
    public DateTime LastAquariumCheckUtc { get; set; } = DateTime.MinValue;

    // Auto Crate Opener ('G' Equipment Menu)
    public bool EnableAutoOpenCrates { get; set; } = false;
    public int CrateIntervalCatches { get; set; } = 15;
    public string OpenItemsSearch { get; set; } = "present"; // Last search of "Open items"
    public int CrateMaxTypes { get; set; } = 0; // Maximum stack-opening batches; 0 = until empty (safety limit 999 batches)

    // Dynamic Perfect Cast Vision & Auto-Tuning
    public bool EnableDynamicCastRelease { get; set; } = true;
    public bool EnableAutoTuneCastDelay { get; set; } = true;
    public int CastPredictiveLeadMs { get; set; } = 25; // Player's trim of the release: 25 = none, higher releases earlier
    public double LearnedCastLeadMs { get; set; } = CastReleasePredictor.DefaultLeadMs; // Release-to-stop delay, corrected after each cast

    private static readonly string ConfigPath = AppDataPaths.FilePath("config.json");
    private static readonly object SaveGate = new();

    private static Settings Normalize(Settings settings)
    {
        // Default migration if empty or legacy
        if (string.IsNullOrEmpty(settings.ToggleHotkey) || settings.ToggleHotkey == "F2")
            settings.ToggleHotkey = "F6";
        if (string.IsNullOrEmpty(settings.ReEquipHotkey) || settings.ReEquipHotkey == "F3")
            settings.ReEquipHotkey = "F7";
        if (settings.PostCatchDelayMs < 800 || settings.PostCatchDelayMs == 2000)
            settings.PostCatchDelayMs = 1500;
        if (settings.CastHoldMs <= 0)
            settings.CastHoldMs = 760;
        if (settings.CastPredictiveLeadMs <= 0)
            settings.CastPredictiveLeadMs = 25;
        if (!(settings.LearnedCastLeadMs >= 0 && settings.LearnedCastLeadMs <= CastReleasePredictor.MaxLeadMs))
            settings.LearnedCastLeadMs = CastReleasePredictor.DefaultLeadMs;
        if (string.IsNullOrEmpty(settings.ShakeMode))
            settings.ShakeMode = settings.EnableShakeClicks ? "Navigation" : "Disabled";
        if (string.IsNullOrEmpty(settings.RodProfile))
            settings.RodProfile = "Standard";
        if (settings.LureTimeoutMs < 15000)
            settings.LureTimeoutMs = 40000;
        if (settings.LureTimeoutMs > 90000)
            settings.LureTimeoutMs = 60000;
        if (settings.ReelTimeoutMs > 40000)
            settings.ReelTimeoutMs = 35000;
        if (settings.WatchdogStallTimeoutSeconds <= 0)
            settings.WatchdogStallTimeoutSeconds = 50;
        return settings;
    }

    public static Settings Load()
    {
        try
        {
            string sourcePath = File.Exists(ConfigPath) ? ConfigPath : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
            if (File.Exists(sourcePath))
            {
                string json = File.ReadAllText(sourcePath);
                var settings = JsonSerializer.Deserialize<Settings>(json) ?? throw new JsonException("Configuration must contain settings, not null.");
                if (settings != null)
                {
                    Normalize(settings);
                    if (sourcePath != ConfigPath) settings.Save();
                    return settings;
                }
            }
        }
        catch
        {
            // Preserve unreadable configuration for recovery instead of silently destroying it.
            try
            {
                if (File.Exists(ConfigPath)) File.Copy(ConfigPath, ConfigPath + $".unreadable-{DateTime.UtcNow:yyyyMMddHHmmssfff}", false);
                if (File.Exists(ConfigPath + ".backup"))
                {
                    var backup = JsonSerializer.Deserialize<Settings>(File.ReadAllText(ConfigPath + ".backup"));
                    if (backup != null) return Normalize(backup);
                }
            }
            catch { }
            return new Settings();
        }

        var def = new Settings();
        def.Save();
        return def;
    }

    public void Save()
    {
        lock (SaveGate)
        {
        try
        {
            string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ConfigPath + ".tmp", json);
            if (File.Exists(ConfigPath))
            {
                // Never replace a recoverable backup with the damaged primary we just recovered from.
                bool validPrimary = false;
                try { validPrimary = JsonSerializer.Deserialize<Settings>(File.ReadAllText(ConfigPath)) != null; }
                catch (JsonException) { }
                if (validPrimary) File.Copy(ConfigPath, ConfigPath + ".backup", true);
            }
            File.Move(ConfigPath + ".tmp", ConfigPath, true);
        }
        catch { }
        }
    }
}
