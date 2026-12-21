using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Interop.UIAutomationClient;
using Microsoft.UI.Dispatching;

namespace PromptHannis;

// One short-lived session per recording. Hooks run on the installing UI thread.
// Keep UI Automation calls off that thread, and never read the target's text.
internal sealed class ClickPaste
{
    private readonly Hook _mouse, _keyboard;
    private readonly DispatcherQueueTimer _timer;
    private nint _mouseHandle, _keyHandle;
    private string? _recording;
    private long _deadline;
    private uint _sequence;
    private int _generation;
    private tagPOINT? _down;

    internal ClickPaste()
    {
        _mouse = Mouse;
        _keyboard = Keyboard;
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(150);
        _timer.Tick += (_, _) => { if (!Valid()) Cancel(); };
    }

    internal void Arm(string recording, uint sequence, int seconds)
    {
        if (_recording == recording)
        {
            // A late full transcript may update the clipboard, never restart a spent session.
            if (_mouseHandle != 0) _sequence = sequence;
            return;
        }
        Cancel();
        _recording = recording;
        _sequence = sequence;
        _deadline = Environment.TickCount64 + seconds * 1000L;
        _mouseHandle = SetWindowsHookExW(14, _mouse, GetModuleHandleW(null), 0);
        _keyHandle = SetWindowsHookExW(13, _keyboard, GetModuleHandleW(null), 0);
        if (_mouseHandle == 0 || _keyHandle == 0) { Cancel(); return; }
        _timer.Start();
    }

    internal void Cancel()
    {
        _generation++;
        _down = null;
        _timer.Stop();
        if (_mouseHandle != 0) UnhookWindowsHookEx(_mouseHandle);
        if (_keyHandle != 0) UnhookWindowsHookEx(_keyHandle);
        _mouseHandle = _keyHandle = 0;
    }

    private bool Valid() => _mouseHandle != 0 && Environment.TickCount64 < _deadline &&
        _sequence != 0 && GetClipboardSequenceNumber() == _sequence;

    private nint Keyboard(int code, nint message, nint data)
    {
        if (code >= 0 && message is 0x100 or 0x104)
        {
            _generation++;
            int key = Marshal.ReadInt32(data);
            if (key == 0x1B || (key == 'V' && Held(0x11)) || (key == 0x2D && Held(0x10))) Cancel();
        }
        return CallNextHookEx(0, code, message, data);
    }

    private nint Mouse(int code, nint message, nint data)
    {
        if (code >= 0 && message is 0x201 or 0x202 or 0x204 or 0x207)
        {
            int generation = ++_generation;
            var point = Marshal.PtrToStructure<tagPOINT>(data);
            var start = _down;
            _down = null;
            if ((Marshal.ReadInt32(data, 12) & 1) == 0 && Valid())
            {
                if (message == 0x201) _down = point;
                else if (message == 0x202 && start is { } p && Math.Abs(p.x - point.x) <= 4 && Math.Abs(p.y - point.y) <= 4)
                    _ = TryPaste(point, generation, GetForegroundWindow());
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    private async Task TryPaste(tagPOINT point, int generation, nint window)
    {
        long started = Environment.TickCount64;
        await Task.Delay(120);
        if (generation != _generation || !Valid() || window == 0 || GetForegroundWindow() != window) return;
        GetWindowThreadProcessId(window, out uint process);
        if (process == 0 || process == Environment.ProcessId) return;
        try
        {
            if (!await Task.Run(() => EditableAt(point))) return;
        }
        catch { return; } // Unsupported, inaccessible, or already closed.
        if (generation != _generation || !Valid() || GetForegroundWindow() != window ||
            Environment.TickCount64 - started > 800 || Held(0x10) || Held(0x11) || Held(0x12) || Held(0x5B) || Held(0x5C)) return;
        Cancel();
        Input[] keys = [new(0x11), new('V'), new('V', true), new(0x11, true)];
        SendInput(4, keys, Marshal.SizeOf<Input>());
    }

    private static bool EditableAt(tagPOINT point)
    {
        IUIAutomation automation = new CUIAutomation();
        var hit = automation.ElementFromPoint(point);
        var focus = automation.GetFocusedElement();
        if (hit == null || focus == null || focus.CurrentProcessId == Environment.ProcessId ||
            focus.CurrentIsPassword != 0 || focus.CurrentIsEnabled == 0 ||
            focus.CurrentControlType is not (UIA_ControlTypeIds.UIA_EditControlTypeId or UIA_ControlTypeIds.UIA_DocumentControlTypeId))
            return false;
        // Rich editors may expose a paragraph beneath the clicked point.
        for (int depth = 0; automation.CompareElements(hit, focus) == 0; depth++)
        {
            if (depth >= 4 || hit.CurrentIsPassword != 0 || hit.CurrentControlType != UIA_ControlTypeIds.UIA_TextControlTypeId)
                return false;
            hit = automation.ControlViewWalker.GetParentElement(hit);
            if (hit == null) return false;
        }
        bool writable = focus.GetCurrentPattern(UIA_PatternIds.UIA_ValuePatternId) is IUIAutomationValuePattern value
            ? value.CurrentIsReadOnly == 0
            : focus.GetCurrentPattern(UIA_PatternIds.UIA_TextPatternId) is IUIAutomationTextPattern text &&
              text.DocumentRange.GetAttributeValue(UIA_TextAttributeIds.UIA_IsReadOnlyAttributeId) is false;
        // Some providers report HasKeyboardFocus=false even for GetFocusedElement().
        return writable && automation.CompareElements(focus, automation.GetFocusedElement()) != 0;
    }

    // INPUT contains a union sized to MOUSEINPUT on both x64 and ARM64.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
        internal Input(ushort key, bool up = false) { Type = 1; Key = key; Flags = up ? 2u : 0u; }
    }

    private static bool Held(int key) => GetAsyncKeyState(key) < 0;
    private delegate nint Hook(int code, nint message, nint data);
    [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll")] private static extern nint SetWindowsHookExW(int kind, Hook hook, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
