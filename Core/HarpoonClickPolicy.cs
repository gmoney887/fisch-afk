using FischMacroCS.Vision;

namespace FischMacroCS.Core;

/// <summary>
/// Picks the next button to click. PULL! always comes first: each one expires and
/// costs catch progress, while CURSE! is only a bonus that can stay up after a
/// click. Within a kind, unclicked buttons come first, then the longest waiting.
/// A button is not clicked again until its last click has had time to register,
/// but that never delays a different button. A PULL! once seen purple is never picked:
/// pressing it costs progress, and a passing glow can hide its colour. Choosing only selects: the engine waits
/// for the lit rim and reports the press, because a button may vanish before it.
/// </summary>
public sealed class HarpoonClickPolicy
{
    private const double RetryMs = 200, CurseRetryMs = 400;
    private const int MaxCurseClicks = 5; // Enough for its bonus; a stuck one is then left alone.
    private sealed class Seen { public HarpoonButton Button; public double FirstMs, LastMs, ClickedMs = double.NegativeInfinity; public int Clicks; public bool Trap; }
    private readonly List<Seen> _seen = new();
    private Seen? _chosen;

    public HarpoonButton? Choose(IReadOnlyList<HarpoonButton> buttons, double elapsedMs)
    {
        // A button can be hidden for a moment by another one or by the expanding ring.
        _seen.RemoveAll(s => elapsedMs - s.LastMs > 400);
        Seen? best = null;
        foreach (var button in buttons)
        {
            var seen = _seen.Find(s => s.Button.Kind == button.Kind && Near(s.Button, button));
            if (seen == null) _seen.Add(seen = new() { FirstMs = elapsedMs });
            seen.Button = button; seen.LastMs = elapsedMs; seen.Trap |= button.Trap;
            if (seen.Trap) continue;
            bool curse = button.Kind == HarpoonButtonKind.Curse;
            if (elapsedMs - seen.ClickedMs < (curse ? CurseRetryMs : RetryMs) || curse && seen.Clicks >= MaxCurseClicks) continue;
            if (best == null || Order(seen).CompareTo(Order(best)) < 0) best = seen;
        }
        _chosen = best;
        return best?.Button;
    }

    /// <summary>The chosen button was really pressed.</summary>
    public void Pressed(double elapsedMs)
    {
        if (_chosen is not { } pressed) return;
        pressed.ClickedMs = pressed.LastMs = elapsedMs; pressed.Clicks++;
        _chosen = null;
    }

    private static (HarpoonButtonKind, int, double) Order(Seen s) => (s.Button.Kind, s.Clicks, s.FirstMs);

    private static bool Near(HarpoonButton a, HarpoonButton b) =>
        Math.Abs(a.Center.X - b.Center.X) <= b.Bounds.Width / 4 && Math.Abs(a.Center.Y - b.Center.Y) <= b.Bounds.Width / 4;
}
