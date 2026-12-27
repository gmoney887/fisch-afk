namespace FischMacroCS.Core;

/// <summary>Coalesces the hook and WM_HOTKEY copies of one physical press.</summary>
public sealed class HotkeyDispatchGate
{
    /// <summary>
    /// How far the time of a WM_HOTKEY copy can be from the time given to the injected key. Windows
    /// stamps the copy itself, and its clock can tick (about 16 ms) in between. A real press in this
    /// span still stops the app, because the hook sees that it was not injected.
    /// </summary>
    private const int InjectedSpanMs = 100;
    private readonly Dictionary<int, (uint Time, bool Hook)> _last = new();
    private readonly object _gate = new();
    private readonly HashSet<(int Key, uint Time)> _injected = new();
    private readonly Queue<(int Key, uint Time)> _injectedOrder = new();

    public void RecordInjected(int key, uint time)
    {
        lock (_gate)
        {
            var edge = (key, time);
            if (!_injected.Add(edge)) return;
            _injectedOrder.Enqueue(edge);
            while (_injectedOrder.Count > 512) _injected.Remove(_injectedOrder.Dequeue());
        }
    }

    public bool TryDispatch(int key, uint time, bool fromHook)
    {
        lock (_gate)
        {
            // WM_HOTKEY does not carry the low-level injected flag. Compare it with
            // the injected keys so automated End cannot become a stop.
            if (!fromHook && _injected.Any(i => i.Key == key && Math.Abs((long)unchecked((int)(time - i.Time))) <= InjectedSpanMs)) return false;
            if (_last.TryGetValue(key, out var previous))
            {
                long difference = unchecked((int)(time - previous.Time));
                if (difference == 0 || (previous.Hook != fromHook && Math.Abs(difference) <= 50))
                    return false;
            }
            _last[key] = (time, fromHook);
            return true;
        }
    }
}
