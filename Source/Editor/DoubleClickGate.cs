using System;

namespace PromptHannis;

// Recognises a double-click while its second click can still be withheld. The app
// then sees one ordinary click: the caret moves there, but no word is selected.
internal sealed class DoubleClickGate
{
    private readonly int _dx, _dy;
    private readonly uint _interval;
    private int _x, _y;
    private uint _time;
    private bool _down, _first, _withheld;

    internal DoubleClickGate(int dx, int dy, uint interval) => (_dx, _dy, _interval) = (dx, dy, interval);

    // Returns true when this press must be withheld. accept runs only for a second click.
    internal bool Down(int x, int y, uint time, Func<bool> accept)
    {
        bool second = _first && unchecked(time - _time) <= _interval && Near(x, y);
        _first = false;
        if (second && accept()) return _withheld = true;
        (_x, _y, _time, _down) = (x, y, time, true);
        return false;
    }

    // Returns true for the release that completes a withheld click.
    internal bool Up(int x, int y)
    {
        if (_withheld) { _withheld = false; return true; }
        _first = _down && Near(x, y);
        _down = false;
        return false;
    }

    internal void Reset() => _first = _down = false;

    private bool Near(int x, int y) => Math.Abs(x - _x) <= _dx && Math.Abs(y - _y) <= _dy;
}
