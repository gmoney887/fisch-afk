namespace FischMacroCS.Core;

public enum SpotState { Unrecognized, Displaced, Home }

/// <summary>
/// Where the saved fishing scenery appears now, as an image offset in fractions of the
/// window height. It is camera evidence only: it does not prove the rod can fish.
/// </summary>
public readonly record struct SpotReading(SpotState State, double Dx, double Dy, int Inliers, int Landmarks, double Score)
{
    public const int MinimumInliers = 3;
    public double Error => State == SpotState.Unrecognized ? double.PositiveInfinity : Math.Sqrt(Dx * Dx + Dy * Dy);
    public static SpotReading Unrecognized(int landmarks) => new(SpotState.Unrecognized, 0, 0, 0, landmarks, 0);
    public override string ToString() => State == SpotState.Unrecognized
        ? $"Unrecognized ({Inliers}/{Landmarks} landmarks)"
        : $"{State} dx={Dx:+0.000;-0.000} dy={Dy:+0.000;-0.000} ({Inliers}/{Landmarks} landmarks, r={Score:0.00})";
}

public enum MoveKey : byte { Forward = 0x57, Left = 0x41, Back = 0x53, Right = 0x44 }

public enum ReturnResult
{
    /// <summary>The saved scenery was already where it belongs; no input was sent.</summary>
    AlreadyHome,
    /// <summary>Bounded movement brought the saved scenery back into place.</summary>
    Returned,
    /// <summary>The saved place is not visible; no further movement is attempted.</summary>
    Unrecognized,
    /// <summary>No direction reduced the offset, even with the shortest taps.</summary>
    NoProgress,
    /// <summary>The tap or movement-time budget ran out before the offset was removed.</summary>
    BudgetExhausted,
    /// <summary>Earlier attempts since the last confirmed catch used up the allowance.</summary>
    AttemptsExhausted,
}

public sealed record PositionReturnOptions
{
    public int MaxTaps { get; init; } = 16;            // including undo taps
    public int MaxMoveMs { get; init; } = 3000;        // total key-down time per attempt
    public int InitialTapMs { get; init; } = 160;
    public int MinTapMs { get; init; } = 50;
    public double MinImprovement { get; init; } = .006; // of height
    public int MaxAttemptsWithoutCatch { get; init; } = 2;
}

public sealed record ReturnReport(ReturnResult Result, SpotReading Start, SpotReading Final, int Taps, int MoveMs, IReadOnlyList<string> Steps);

/// <summary>
/// Closed-loop return to the saved fishing spot. Every short movement tap is checked against
/// the saved scenery and undone if it did not help, so nothing moves without visual evidence:
/// an unrecognized place (water far away, respawn, teleport) gets no input at all. Success here
/// only means the scenery lines up again; the caller must still verify fishing with a catch.
/// </summary>
public sealed class PositionReturnPlanner(PositionReturnOptions? options = null)
{
    public PositionReturnOptions Options { get; } = options ?? new PositionReturnOptions();
    public int AttemptsSinceCatch { get; private set; }

    /// <summary>A confirmed catch proves the current place fishes, so allow fresh attempts.</summary>
    public void ConfirmCatch() => AttemptsSinceCatch = 0;
    public void Reset() => AttemptsSinceCatch = 0;

    public static MoveKey Opposite(MoveKey key) => key switch
    {
        MoveKey.Forward => MoveKey.Back,
        MoveKey.Back => MoveKey.Forward,
        MoveKey.Left => MoveKey.Right,
        _ => MoveKey.Left,
    };

    /// <summary>
    /// Order in which to try directions. Scenery shifted right in the image (dx &gt; 0) means the
    /// view moved left, so try Right first; scenery higher than saved (dy &lt; 0) usually means the
    /// character backed away, so try Forward first. This is only a first guess: each tap is verified.
    /// </summary>
    public static IReadOnlyList<MoveKey> Preference(SpotReading reading)
    {
        MoveKey horizontal = reading.Dx >= 0 ? MoveKey.Right : MoveKey.Left;
        MoveKey vertical = reading.Dy <= 0 ? MoveKey.Forward : MoveKey.Back;
        return Math.Abs(reading.Dx) >= Math.Abs(reading.Dy)
            ? new[] { horizontal, vertical, Opposite(vertical), Opposite(horizontal) }
            : new[] { vertical, horizontal, Opposite(horizontal), Opposite(vertical) };
    }

    /// <param name="measure">Lets the view settle, captures a fresh frame and compares it with the saved spot.</param>
    /// <param name="tap">Holds one movement key for the given milliseconds, then releases it.</param>
    /// <param name="release">Releases every owned input; always called before returning.</param>
    public ReturnReport Run(Func<SpotReading> measure, Action<MoveKey, int> tap, Action release, CancellationToken cancellation)
    {
        var steps = new List<string>();
        int taps = 0, moveMs = 0;
        SpotReading start = default, current = default;
        ReturnReport Finish(ReturnResult result) => new(result, start, current, taps, moveMs, steps);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (AttemptsSinceCatch >= Options.MaxAttemptsWithoutCatch)
            {
                steps.Add("No attempt: allowance used without a confirmed catch in between");
                return Finish(ReturnResult.AttemptsExhausted);
            }
            AttemptsSinceCatch++;
            start = current = measure();
            steps.Add("Start: " + start);
            if (start.State == SpotState.Unrecognized) return Finish(ReturnResult.Unrecognized);
            if (start.State == SpotState.Home && Confirm()) return Finish(ReturnResult.AlreadyHome);

            int tapMs = Math.Max(Options.MinTapMs, Options.InitialTapMs);
            var rejected = new HashSet<MoveKey>();
            MoveKey? momentum = null;
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                if (current.State == SpotState.Home && Confirm()) return Finish(ReturnResult.Returned);
                var order = new List<MoveKey>();
                if (momentum.HasValue) order.Add(momentum.Value);
                order.AddRange(Preference(current));
                MoveKey? key = null;
                foreach (var candidate in order)
                    if (!rejected.Contains(candidate)) { key = candidate; break; }
                if (key == null)
                {
                    if (tapMs <= Options.MinTapMs) return Finish(ReturnResult.NoProgress);
                    tapMs = Math.Max(Options.MinTapMs, tapMs / 2);
                    rejected.Clear(); momentum = null;
                    steps.Add($"No direction helped; shortening taps to {tapMs} ms");
                    continue;
                }
                if (!Budget(tapMs)) return Finish(ReturnResult.BudgetExhausted);
                Tap(key.Value, tapMs);
                var next = measure();
                if (next.State != SpotState.Unrecognized && next.Error <= current.Error - Options.MinImprovement)
                {
                    steps.Add($"{key} {tapMs} ms helped: {next}");
                    current = next; momentum = key; rejected.Clear();
                    continue;
                }
                // Did not help (or lost the scenery): undo it before trying anything else.
                steps.Add($"{key} {tapMs} ms did not help: {next}");
                rejected.Add(key.Value); momentum = null;
                if (!Budget(tapMs)) { current = next; return Finish(ReturnResult.BudgetExhausted); }
                Tap(Opposite(key.Value), tapMs);
                current = measure();
                steps.Add("Undone: " + current);
                if (current.State == SpotState.Unrecognized) return Finish(ReturnResult.Unrecognized);
            }
        }
        finally { release(); }

        bool Confirm()
        {
            // One extra fresh frame guards against a single coincidental alignment.
            var again = measure();
            steps.Add("Confirm: " + again);
            if (again.State == SpotState.Home) { current = again; return true; }
            current = again;
            return false;
        }
        bool Budget(int ms) => taps < Options.MaxTaps && moveMs + ms <= Options.MaxMoveMs;
        void Tap(MoveKey key, int ms)
        {
            cancellation.ThrowIfCancellationRequested();
            taps++; moveMs += ms;
            tap(key, ms);
        }
    }
}

/// <summary>
/// Gradual drift is only acted on after repeated post-catch readings agree, so a single
/// odd frame (catch animation, passing player, weather) never moves the character.
/// </summary>
public sealed class PositionDriftMonitor(double driftTolerance = .05, int requiredReadings = 2)
{
    public double DriftTolerance { get; } = driftTolerance;
    public int Strikes { get; private set; }
    public bool Observe(SpotReading reading)
    {
        Strikes = reading.State == SpotState.Displaced && reading.Error >= DriftTolerance ? Strikes + 1 : 0;
        return Strikes >= requiredReadings;
    }
    public void Reset() => Strikes = 0;
}
