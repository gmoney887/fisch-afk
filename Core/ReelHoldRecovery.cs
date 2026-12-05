namespace FischMacroCS.Core;

/// <summary>Reassert a potentially dropped held or released input only after sustained lack of response.</summary>
public sealed class ReelHoldRecovery(IClock clock)
{
    private sealed class EdgeTracker
    {
        public long? Started;
        public long? LastRetry;
        public double StartSignedCenter;
        public int Retries;

        public void Reset() { Started = LastRetry = null; Retries = 0; }

        public bool Observe(IClock clock, bool verified, bool activeState, double signedCenter, double signedFish,
            double width, double signedVelocity, double signedPrevVelocity)
        {
            if (!verified || !activeState || width <= 0 || signedFish <= signedCenter + width * .45)
            { Started = null; return false; }
            if (Retries >= 2 || (LastRetry.HasValue && clock.ElapsedMilliseconds(LastRetry.Value) < 1000))
                return false;

            // If bar is actively moving or accelerating toward the target, the requested state reached the game.
            if (signedVelocity > 15 || (signedPrevVelocity != 0 && signedVelocity > signedPrevVelocity + 15))
            {
                Started = clock.Timestamp;
                StartSignedCenter = signedCenter;
                return false;
            }

            if (!Started.HasValue) { Started = clock.Timestamp; StartSignedCenter = signedCenter; return false; }

            // Momentum away from the target alone cannot prove response; grant a bounded grace period.
            if (signedVelocity < -40 && clock.ElapsedMilliseconds(Started.Value) < 750)
            {
                StartSignedCenter = Math.Min(StartSignedCenter, signedCenter);
                return false;
            }

            if (signedCenter < StartSignedCenter)
            {
                StartSignedCenter = signedCenter;
            }
            else if (signedCenter > StartSignedCenter + Math.Max(2, width * .01))
            {
                Started = clock.Timestamp; StartSignedCenter = signedCenter; return false;
            }

            if (clock.ElapsedMilliseconds(Started.Value) < 450) return false;
            Started = null; LastRetry = clock.Timestamp; Retries++;
            return true;
        }
    }

    private readonly EdgeTracker _press = new();
    private readonly EdgeTracker _release = new();

    public void Reset() { _press.Reset(); _release.Reset(); }

    public bool Observe(bool verified, bool holdingRight, double center, double fish, double width, double barVelocity = 0, double prevBarVelocity = 0)
        => _press.Observe(clock, verified, holdingRight, center, fish, width, barVelocity, prevBarVelocity);

    public bool ObserveRelease(bool verified, bool holdingRight, double center, double fish, double width, double barVelocity = 0, double prevBarVelocity = 0)
        => _release.Observe(clock, verified, !holdingRight, -center, -fish, width, -barVelocity, -prevBarVelocity);
}
