using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;

namespace PromptHannis;

public sealed partial class MainWindow
{
    private const uint TrayMessage = 0x8000 + 101;
    private uint _taskbarCreated;
    private SubclassProc? _trayProc;
    private NotifyIconData _tray;

    private void InitializeTray(string path)
    {
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _tray = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(), Window = _hwnd, Id = 1,
            Flags = 7, Callback = TrayMessage, // NIF_MESSAGE | NIF_ICON | NIF_TIP
            Icon = LoadImage(0, path, 1, 0, 0, 0x50), // IMAGE_ICON, FROMFILE | DEFAULTSIZE
            Tip = "PromptHannis · 单击打开，右键显示菜单"
        };
        if (_tray.Icon == 0) return;
        _trayProc = TrayWindowProc;
        if (!SetWindowSubclass(_hwnd, _trayProc, 1, 0))
        {
            DestroyIcon(_tray.Icon);
            return;
        }
        Closed += (_, _) =>
        {
            Shell_NotifyIcon(2, ref _tray);
            RemoveWindowSubclass(_hwnd, _trayProc, 1);
            DestroyIcon(_tray.Icon);
        };
        RegisterTray();
    }

    private void RegisterTray()
    {
        // Keep the taskbar available if Explorer cannot accept the icon.
        bool fallback = !Shell_NotifyIcon(0, ref _tray) && !Shell_NotifyIcon(1, ref _tray);
        AppWindow.IsShownInSwitchers = fallback;
        if (_settings != null) _settings.AppWindow.IsShownInSwitchers = fallback;
    }

    private nint TrayWindowProc(nint hwnd, uint msg, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (msg == _taskbarCreated && msg != 0)
            DispatcherQueue.TryEnqueue(RegisterTray);
        if (msg != TrayMessage || wParam != _tray.Id)
            return DefSubclassProc(hwnd, msg, wParam, lParam);

        if (lParam == 0x202) DispatcherQueue.TryEnqueue(RestoreFromTray); // WM_LBUTTONUP
        if (lParam == 0x205) DispatcherQueue.TryEnqueue(ShowTrayMenu); // WM_RBUTTONUP
        return 0;
    }

    private void RestoreFromTray()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p)
            p.Restore();
        Activate();
        SetForegroundWindow(_hwnd);
    }

    private void ShowTrayMenu()
    {
        if (!GetCursorPos(out var point)) return;
        nint menu = CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            AppendMenu(menu, 0, 1, "打开 PromptHannis");
            AppendMenu(menu, 0, 2, "设置");
            AppendMenu(menu, 0, 4, "打开录音日志目录");
            AppendMenu(menu, 0x800, 0, null);
            AppendMenu(menu, _mic == null ? 0u : 1u, 3, "退出");
            SetForegroundWindow(_hwnd);
            uint command = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, _hwnd, 0);
            if (command == 1) RestoreFromTray();
            if (command == 2) { RestoreFromTray(); ShowSettings(); }
            if (command == 4)
            {
                try
                {
                    System.IO.Directory.CreateDirectory(VoiceLog.Folder);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(VoiceLog.Folder) { UseShellExecute = true });
                }
                catch { RestoreFromTray(); Status("无法打开录音日志目录"); }
            }
            if (command == 3 && _mic == null) Close();
        }
        finally { DestroyMenu(menu); }
    }

    // NOTIFYICONDATAW through szTip, with the remaining fields zeroed (x64 and ARM64).
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Size = 976)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
    }

    private delegate nint SubclassProc(nint hwnd, uint msg, nuint wParam, nint lParam, nuint id, nuint data);
    [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("shell32", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint action, ref NotifyIconData icon);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint LoadImage(nint instance, string path, uint type, int cx, int cy, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] private static extern bool GetCursorPos(out System.Drawing.Point point);
    [DllImport("user32")] private static extern nint CreatePopupMenu();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32")] private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
    [DllImport("user32")] private static extern bool DestroyMenu(nint menu);
}
