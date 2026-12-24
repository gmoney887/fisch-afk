namespace FischMacroCS.Core;

/// <summary>
/// Decides when to tell the player that casts are running on the timer because the power meter can't be read.
/// Raised at most once for as long as the app is open.
/// </summary>
public sealed class CastTimerNotice
{
    /// <summary>One or two misses happen when the game is slow to start a cast.</summary>
    public const int CastsBeforeNotice = 3;
    private int _timerCasts;
    private bool _raised;

    /// <summary>True exactly once, on the cast that should raise the notice.</summary>
    public bool Observe(bool usedTimer)
    {
        _timerCasts = usedTimer ? _timerCasts + 1 : 0;
        if (_raised || _timerCasts < CastsBeforeNotice) return false;
        return _raised = true;
    }
}
