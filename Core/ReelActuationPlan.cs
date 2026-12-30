namespace FischMacroCS.Core;

/// <summary>
/// Bounded execution of a command from current reel evidence. These positions
/// are control estimates only and never establish detections or reel outcomes.
/// Actual guarded edges, rather than requested pulses, advance the model.
/// </summary>
public sealed class ReelActuationPlan
{
    private bool _ready, _down;
    private double _bar, _velocity, _fish, _fishVelocity, _fishAcceleration, _pull, _fall, _at, _until;
    private double _minimumBar, _maximumBar, _minimumFish, _maximumFish;
    private double _decisionAt;
    private bool? _edgeInput;
    private double _edgeUntil;
    private double _centerNoise;
    private double _disturbance;
    private double _positionGain = 1, _brakeShare = 1;
    // Learned correction to the profile's hover balance, px/s^2. Recorded reels
    // (2026-12-22) hover at a 0.50 duty where the Standard profile asks for 0.43,
    // which parked the bar about 22 px left of the fish in every reel. It carries
    // over between reels, so only the first one has to settle.
    private double _hoverTrim, _trimmedAt = double.NaN;
    internal double HoverTrim => _hoverTrim;
    public bool Active => _ready;

    public void Reset() { _ready = false; _trimmedAt = double.NaN; }
    /// <summary>Forget the learned balance; it belongs to one rod profile.</summary>
    public void ResetHoverTrim() { _hoverTrim = 0; _trimmedAt = double.NaN; }

    public void Configure(double nowMs, double bar, double velocity, double fish, double fishVelocity,
        double pull, double fall, bool held, double fishAcceleration = 0,
        double trackLeft = double.NegativeInfinity, double trackRight = double.PositiveInfinity, double barHalfWidth = 0,
        double disturbanceAcceleration = 0)
    {
        _bar = bar; _velocity = velocity; _fish = fish; _fishVelocity = fishVelocity;
        _pull = pull; _fall = fall; _down = held; _at = nowMs; _until = nowMs + 250;
        _fishAcceleration = fishAcceleration;
        _disturbance = disturbanceAcceleration;
        _decisionAt = nowMs;
        _edgeInput = null; _positionGain = _brakeShare = 1;
        _edgeUntil = nowMs + 32; // At most two 16 ms pulses, superseded by each observation.
        _centerNoise = Math.Clamp(barHalfWidth * .006, .5, 2);
        // Include the independently current positions even if an imperfect
        // measured rail is slightly short. Clamp only subsequent predictions.
        _minimumBar = Math.Min(trackLeft + barHalfWidth, bar); _maximumBar = Math.Max(trackRight - barHalfWidth, bar);
        _minimumFish = Math.Min(trackLeft, fish); _maximumFish = Math.Max(trackRight, fish);
        _ready = double.IsFinite(nowMs + bar + velocity + fish + fishVelocity + pull + fall + fishAcceleration + disturbanceAcceleration) && pull > 0 && fall > 0;
        LearnHover(nowMs, barHalfWidth);
    }

    private void LearnHover(double nowMs, double barHalfWidth)
    {
        double dt = (nowMs - _trimmedAt) / 1000;
        _trimmedAt = nowMs;
        if (!_ready || !(dt > 0 && dt <= .1)) return;
        double error = _fish - _bar;
        // Only a lasting offset in calm tracking says anything about balance.
        // Darts, chases and edge recoveries are not steady state.
        if (Math.Abs(error) > barHalfWidth * .4 || Math.Abs(_velocity - _fishVelocity) > 60 || Math.Abs(_fishVelocity) > 120) return;
        double limit = .12 * (_pull + _fall);
        _hoverTrim = Math.Clamp(_hoverTrim + 2.5 * error * dt, -limit, limit);
    }

    public void Input(double nowMs, bool held)
    {
        if (_ready) Advance(nowMs);
        _down = held;
    }

    /// <summary>Close the distance in a fraction of the usual second, for a spot that must be reached in time.</summary>
    public void Hurry(double gain = 3, double brakeShare = .6) { _positionGain = gain; _brakeShare = brakeShare; }

    public void KeepEdgeInput(bool held) => _edgeInput = held;

    public bool TryDuty(double nowMs, out double duty)
    {
        duty = 0;
        if (!_ready || !double.IsFinite(nowMs) || nowMs < _at || nowMs > _until) { Reset(); return false; }
        double period = Math.Clamp((nowMs - _decisionAt) / 1000, .016, .05); _decisionAt = nowMs;
        Advance(nowMs);
        if (_edgeInput is bool held && nowMs <= _edgeUntil)
        {
            duty = held ? 1 : 0;
            return true;
        }
        double error = _fish - _bar, relativeVelocity = _velocity - _fishVelocity;
        double brake = error >= 0 ? Math.Max(_fall * .5, _fall + _fishAcceleration - _disturbance)
            : Math.Max(_pull * .5, _pull - _fishAcceleration + _disturbance);
        double remaining = Math.Abs(error);
        // Linear PD alone can demand more velocity than bounded release/pull
        // can stop. Keep its desired relative velocity inside the CURRENT
        // stopping-distance envelope, smoothly tapering to exact 0.0px lock.
        const double velocityGain = 4;
        double maxSpeed = Math.Sqrt(2.0 * brake * _brakeShare * remaining);
        double relativeTarget = Math.Sign(error) * Math.Min(_positionGain * remaining, maxSpeed);
        double desiredVelocity = Math.Clamp(_fishVelocity + relativeTarget, -1400, 1400);
        // Damped tracking with margin for delayed input response. Current
        // input/force and stopping limits bound every command.
        duty = Math.Clamp((_fall + _hoverTrim + _fishAcceleration - _disturbance + velocityGain * (desiredVelocity - _velocity)) / (_pull + _fall), 0, 1);
        return true;
    }

    private void Advance(double nowMs)
    {
        if (nowMs < _at || nowMs > _until) { Reset(); return; }
        double dt = (nowMs - _at) / 1000;
        double acceleration = (_down ? _pull : -_fall) + _disturbance;
        _bar += _velocity * dt + acceleration * dt * dt / 2;
        _velocity += acceleration * dt; _fish += _fishVelocity * dt + _fishAcceleration * dt * dt / 2;
        _fishVelocity += _fishAcceleration * dt;
        if (_bar < _minimumBar || _bar > _maximumBar) { _bar = Math.Clamp(_bar, _minimumBar, _maximumBar); _velocity = 0; }
        if (_fish < _minimumFish || _fish > _maximumFish)
        { _fish = Math.Clamp(_fish, _minimumFish, _maximumFish); _fishVelocity = _fishAcceleration = 0; }
        _at = nowMs;
    }
}
