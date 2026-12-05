namespace FischMacroCS.Core;

public enum ReelOverrideAction
{
    None,
    CoastRight,
    BrakeLeft,
    EmergencyRight,
    EmergencyLeft
}

/// <summary>
/// Arbitrates edge recovery vs kinetic anti-overshoot braking so narrow bars
/// do not hold emergency thrusts past their stopping distance.
/// </summary>
public static class ReelOverridePolicy
{
    public static ReelOverrideAction Decide(
        double error, double dynDeadzone,
        double targetBarLeft, double targetBarRight, double dynEdgeMargin,
        double projectedFishLeft, double projectedFishRight,
        double controlVelocity, double fishVelocity,
        double aPull, double aFall)
    {
        double vRel = controlVelocity - fishVelocity;
        double coastDist = (vRel > 0 && aFall > 0) ? (vRel * vRel) / (2.0 * aFall) : 0;
        double brakeDist = (vRel < 0 && aPull > 0) ? (vRel * vRel) / (2.0 * aPull) : 0;

        if (error > dynDeadzone && coastDist >= (error + dynDeadzone) && vRel > 250.0)
            return ReelOverrideAction.CoastRight;
        if (error < -dynDeadzone && brakeDist >= (-error + dynDeadzone) && vRel < -250.0)
            return ReelOverrideAction.BrakeLeft;
        if (projectedFishRight >= targetBarRight - dynEdgeMargin)
            return ReelOverrideAction.EmergencyRight;
        if (projectedFishLeft <= targetBarLeft + dynEdgeMargin)
            return ReelOverrideAction.EmergencyLeft;

        return ReelOverrideAction.None;
    }
}
