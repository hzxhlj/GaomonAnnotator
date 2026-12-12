namespace GaomonAnnotator;

internal enum PointerSource
{
    Mouse,
    Pen
}

/// <summary>
/// Toolbar input can arrive twice for one tap: directly from Wintab packets (always) and as a
/// driver-emulated mouse click (sometimes). The gate lets exactly one source own a press gesture
/// and swallows the other source's duplicate press/release that trails it.
/// </summary>
internal sealed class PointerGate
{
    private const long DuplicateWindowMs = 300;
    private const long StaleGestureMs = 4000;

    private bool _active;
    private PointerSource _source;
    private long _beginTick;
    private long _lastEndTick = -100000;
    private PointerSource _lastSource;

    public bool IsActive => _active && !IsStale;

    private bool IsStale => _active && Environment.TickCount64 - _beginTick > StaleGestureMs;

    public bool IsOwner(PointerSource source) => IsActive && _source == source;

    /// <summary>True when another source currently owns a gesture, so this source should be ignored.</summary>
    public bool IsBlocked(PointerSource source) => IsActive && _source != source;

    public bool TryBegin(PointerSource source)
    {
        long now = Environment.TickCount64;
        if (IsActive && _source != source)
            return false;
        if (!IsActive && source != _lastSource && now - _lastEndTick < DuplicateWindowMs)
            return false;

        _active = true;
        _source = source;
        _beginTick = now;
        return true;
    }

    public bool End(PointerSource source)
    {
        if (!_active || _source != source)
            return false;
        _active = false;
        _lastEndTick = Environment.TickCount64;
        _lastSource = source;
        return true;
    }

    public void Cancel()
    {
        if (!_active)
            return;
        _active = false;
        _lastEndTick = Environment.TickCount64;
        _lastSource = _source;
    }
}
