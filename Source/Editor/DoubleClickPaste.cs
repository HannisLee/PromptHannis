using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Interop.UIAutomationClient;
using Microsoft.UI.Dispatching;

namespace PromptHannis;

// One short-lived session per recording: the first double-click in another app pastes
// once. Hooks run on the installing UI thread, so UI Automation stays off it.
internal sealed class DoubleClickPaste
{
    private readonly Hook _mouse, _keyboard;
    private readonly DispatcherQueueTimer _timer;
    private DoubleClickGate _gate = new(0, 0, 0);
    private nint _mouseHandle, _keyHandle;
    private string? _recording;
    private long _deadline;
    private uint _sequence;
    private int _generation;
    private nint _target;

    internal DoubleClickPaste()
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
        _gate = new(Math.Max(6, GetSystemMetrics(36) / 2), Math.Max(6, GetSystemMetrics(37) / 2), GetDoubleClickTime());
        _mouseHandle = SetWindowsHookExW(14, _mouse, GetModuleHandleW(null), 0);
        _keyHandle = SetWindowsHookExW(13, _keyboard, GetModuleHandleW(null), 0);
        if (_mouseHandle == 0 || _keyHandle == 0) { Cancel(); return; }
        _timer.Start();
    }

    internal void Cancel()
    {
        _generation++;
        _gate.Reset();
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
        if (code >= 0 && message is 0x201 or 0x202 or 0x204 or 0x207 && (Marshal.ReadInt32(data, 12) & 1) == 0)
        {
            var point = Marshal.PtrToStructure<Point>(data);
            if (message == 0x201)
            {
                _generation++;
                if (_gate.Down(point.X, point.Y, (uint)Marshal.ReadInt32(data, 16), () => Accept(point))) return 1;
            }
            else if (message != 0x202) _gate.Reset();
            else if (_gate.Up(point.X, point.Y))
            {
                _ = Paste(point, _generation, _target);
                return 1;
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    private bool Accept(Point point)
    {
        if (!Valid() || ModifierHeld()) return false;
        nint window = WindowFromPoint(point), root = GetAncestor(window, 2);
        if (root == 0 || ProcessOf(root) == Environment.ProcessId) return false;
        if (OpensItems(window, root) || !InClientArea(window, point) || (window != root && !InClientArea(root, point))) return false;
        _target = root;
        // Let a click made in time finish after the deadline.
        _deadline = Math.Max(_deadline, Environment.TickCount64 + 1500);
        return true;
    }

    // Desktop, Explorer, the taskbar and file lists in dialogs keep their own double-click.
    private static bool OpensItems(nint window, nint root)
    {
        if (ClassOf(root) is "Progman" or "WorkerW" or "CabinetWClass" or "ExploreWClass" or "Shell_TrayWnd"
            or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland") return true;
        for (; window != 0 && window != root; window = GetAncestor(window, 1))
            if (ClassOf(window) == "SHELLDLL_DefView") return true;
        return false;
    }

    // Title bars, borders, caption buttons and native scroll bars are not client area.
    // The short timeout keeps a busy app from stalling the mouse.
    private static bool InClientArea(nint window, Point point) =>
        SendMessageTimeoutW(window, 0x84, 0, (nint)(uint)((point.Y << 16) | (point.X & 0xFFFF)), 3, 40, out nint hit) != 0
        && hit is 1 or -1;

    private async Task Paste(Point point, int generation, nint target)
    {
        // The first click may still be moving focus.
        await Task.Delay(80);
        var password = Task.Run(() => IsPassword(point));
        // Apps without usable automation are the reason for double-click, so only a clear yes blocks.
        if (await Task.WhenAny(password, Task.Delay(400)) == password && await password) return;
        nint window = GetForegroundWindow();
        if (generation != _generation || !Valid() || ModifierHeld() || window == 0 ||
            (window != target && ProcessOf(window) != ProcessOf(target))) return;
        Cancel();
        Input[] keys = [new(0x11), new('V'), new('V', true), new(0x11, true)];
        SendInput(4, keys, Marshal.SizeOf<Input>());
    }

    private static bool IsPassword(Point point)
    {
        try
        {
            IUIAutomation automation = new CUIAutomation();
            if (automation.GetFocusedElement() is { } focus && focus.CurrentIsPassword != 0) return true;
            return automation.ElementFromPoint(new tagPOINT { x = point.X, y = point.Y }) is { } hit && hit.CurrentIsPassword != 0;
        }
        catch { return false; } // Unsupported, inaccessible, or already closed.
    }

    private static string ClassOf(nint window)
    {
        var name = new StringBuilder(128);
        GetClassNameW(window, name, name.Capacity);
        return name.ToString();
    }

    private static uint ProcessOf(nint window)
    {
        GetWindowThreadProcessId(window, out uint process);
        return process;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    private static bool Held(int key) => GetAsyncKeyState(key) < 0;
    private static bool ModifierHeld() => Held(0x10) || Held(0x11) || Held(0x12) || Held(0x5B) || Held(0x5C);
    private delegate nint Hook(int code, nint message, nint data);
    [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll")] private static extern nint SetWindowsHookExW(int kind, Hook hook, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern nint SendMessageTimeoutW(nint window, uint message, nint w, nint l, uint flags, uint timeout, out nint result);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
