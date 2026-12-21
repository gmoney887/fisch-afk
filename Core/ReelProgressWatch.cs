namespace FischMacroCS.Core;

/// <summary>A reel stalls when its verified fill stops advancing, not when a slow catch ages.</summary>
public sealed class ReelProgressWatch(IClock clock)
{
    private long _lastAdvance;
    private double? _highWater, _candidate, _lowWater, _lowCandidate;
    private const double Step = .0025; // About 3.4 pixels at the recorded 1369px viewport.
    // Ground won back after the fish pulled the meter down. Hard fights (Olympian
    // Devil, Godbreaker) can sit below their early high for longer than the reel
    // timeout while the player is still winning. About 16 px at 1369 px.
    private const double Regain = .012;

    public void Reset() { _lastAdvance=clock.Timestamp; _highWater=_candidate=_lowWater=_lowCandidate=null; }
    public bool IsStalled(int timeoutMs) => clock.ElapsedMilliseconds(_lastAdvance)>Math.Max(1,timeoutMs);

    public bool Observe(double? fill)
    {
        if(!fill.HasValue || !double.IsFinite(fill.Value) || fill<=0 || fill>.57)
        { _candidate=_lowCandidate=null; return false; }
        double f=fill.Value;
        if(!_highWater.HasValue) { _highWater=_lowWater=f; return false; }
        // A lower reading only becomes the regain baseline once two fresh frames
        // agree on it, so one occluded/split fill cannot fake a later "regain".
        if(f<_lowWater-.001)
        {
            if(_lowCandidate.HasValue && Math.Abs(f-_lowCandidate.Value)<=.002) _lowWater=Math.Max(f,_lowCandidate.Value);
            _lowCandidate=f;
        }
        else _lowCandidate=null;
        double target=Math.Min(_highWater.Value+Step, _lowWater!.Value+Regain);
        if(f<target) { _candidate=null; return false; }
        // Two fresh observations must agree on forward progress. One spurious
        // fill jump, bar motion, or small oscillation cannot keep a
        // frozen/struggling reel alive indefinitely.
        if(_candidate.HasValue && f>=_candidate-.001)
        {
            double confirmed=Math.Min(f,_candidate.Value);
            _highWater=Math.Max(_highWater.Value,confirmed);
            _lowWater=confirmed;
            _candidate=_lowCandidate=null;
            _lastAdvance=clock.Timestamp;
            return true;
        }
        _candidate=f;
        return false;
    }
}
