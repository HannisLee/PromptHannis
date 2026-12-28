using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace PromptHannis;

internal readonly record struct Shortcut(bool Win, bool Ctrl, bool Alt, bool Shift, int Code);

// Records one key chord. The hook exists only while recording, so Win chords and
// hotkeys already registered by the zone engine reach the settings page first.
internal sealed class ShortcutRecorder
{
    private readonly Hook _hook, _mouseHook;
    private readonly HashSet<int> _held = new(), _passed = new();
    private nint _handle, _mouseHandle;
    private bool _trigger;
    private long _pressed;
    private Shortcut? _result;
    private bool _done;
    private Action<Shortcut>? _preview;
    private Action? _rejected;
    private Action<Shortcut?>? _finished;

    internal ShortcutRecorder() => (_hook, _mouseHook) = (Keyboard, Mouse);

    // How long the main key stayed down. Some mouse drivers send an instant tap.
    internal double HeldMilliseconds { get; private set; }
    internal bool Active { get; private set; }

    // A trigger is held while the mouse moves, so mouse buttons and lone function keys are allowed.
    internal bool Start(bool trigger, Action<Shortcut> preview, Action rejected, Action<Shortcut?> finished)
    {
        Stop();
        _handle = SetWindowsHookExW(13, _hook, GetModuleHandleW(null), 0);
        if (_handle == 0) return false;
        if (trigger && (_mouseHandle = SetWindowsHookExW(14, _mouseHook, GetModuleHandleW(null), 0)) == 0)
        {
            Stop();
            return false;
        }
        Begin(trigger, Enumerable.Range(4, 251).Where(key => GetAsyncKeyState(key) < 0), preview, rejected, finished);
        return true;
    }

    // Keys pressed before recording belong to other apps, including their release.
    internal void Begin(bool trigger, IEnumerable<int> alreadyDown, Action<Shortcut> preview, Action rejected, Action<Shortcut?> finished)
    {
        _held.Clear();
        _passed.Clear();
        _passed.UnionWith(alreadyDown);
        _result = null;
        _done = false;
        _trigger = trigger;
        HeldMilliseconds = 0;
        (_preview, _rejected, _finished) = (preview, rejected, finished);
        Active = true;
    }

    internal void Stop() => Finish(null);

    private void Finish(Shortcut? result)
    {
        if (_handle != 0) UnhookWindowsHookEx(_handle);
        if (_mouseHandle != 0) UnhookWindowsHookEx(_mouseHandle);
        _handle = _mouseHandle = 0;
        if (!Active) return;
        Active = false;
        _finished?.Invoke(result);
    }

    // Returns true when the event must not reach any other application.
    internal bool Handle(int key, bool down)
    {
        if (!Active) return false;
        if (_passed.Contains(key))
        {
            if (!down) _passed.Remove(key);
            return false;
        }
        if (!down)
        {
            if (!_held.Remove(key)) return false;
            if (_done && key == _result?.Code) HeldMilliseconds = Stopwatch.GetElapsedTime(_pressed).TotalMilliseconds;
            // Wait for every release so auto-repeat cannot leak into the focused control.
            if (_done) { if (_held.Count == 0) Finish(_result); }
            else _preview?.Invoke(Chord(0));
            return true;
        }
        if (!_held.Add(key) || _done) return true;
        if (IsModifier(key)) { _preview?.Invoke(Chord(0)); return true; }

        var chord = Chord(key);
        bool bare = !chord.Win && !chord.Ctrl && !chord.Alt && !chord.Shift;
        if (bare && key == 0x09)
        {
            _held.Remove(key);
            Stop();
            return false;
        }
        if (bare && key == 0x1B) { _done = true; return true; }
        if (!Valid(chord)) { _rejected?.Invoke(); return true; }
        _result = chord;
        _pressed = Stopwatch.GetTimestamp();
        _done = true;
        _preview?.Invoke(chord);
        return true;
    }

    // A global Shift + letter would make that capital letter impossible to type.
    private bool Valid(Shortcut chord) => (chord.Code is > 7 and < 0xE7 &&
        (chord.Win || chord.Ctrl || chord.Alt || (chord.Shift && chord.Code is >= 0x70 and <= 0x87))) ||
        (_trigger && IsTriggerKey(chord.Code));

    // Middle, back and forward buttons, plus keys nobody types with: Pause, Insert, Menu,
    // F1 to F24, Scroll Lock, browser and media keys.
    private static bool IsTriggerKey(int code) => code is (>= 4 and <= 6) or 0x13 or 0x2D or 0x5D
        or (>= 0x70 and <= 0x87) or 0x91 or (>= 0xA6 and <= 0xB7);

    private Shortcut Chord(int code) => new(Any(0x5B, 0x5C), Any(0x11, 0xA2, 0xA3), Any(0x12, 0xA4, 0xA5), Any(0x10, 0xA0, 0xA1), code);
    private bool Any(params int[] keys) => keys.Any(_held.Contains);
    private static bool IsModifier(int key) => key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);

    private nint Keyboard(int code, nint message, nint data) =>
        code >= 0 && Handle(Marshal.ReadInt32(data), message is 0x100 or 0x104)
            ? 1 : CallNextHookEx(0, code, message, data);

    private nint Mouse(int code, nint message, nint data)
    {
        int key = message is 0x207 or 0x208 ? 4 : message is 0x20B or 0x20C ? 4 + (Marshal.ReadInt32(data, 8) >> 16) : 0;
        return code >= 0 && key != 0 && Handle(key, message is 0x207 or 0x20B) ? 1 : CallNextHookEx(0, code, message, data);
    }

    private delegate nint Hook(int code, nint message, nint data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll")] private static extern nint SetWindowsHookExW(int kind, Hook hook, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
}
