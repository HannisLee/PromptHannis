using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace PromptHannis;

public sealed partial class MainWindow : Window
{
    // Minimum window size in DIPs (scaled by DPI).
    private const int MinWidth = 280;
    private const int MinHeight = 180;

    // Text and settings are auto-saved here so they survive restarts.
    private static readonly string SaveDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromptHannis");
    private static readonly string SavePath = Path.Combine(SaveDir, "text.txt");
    private static readonly string OpacityPath = Path.Combine(SaveDir, "opacity.txt");

    private readonly DispatcherQueueTimer _saveTimer;
    private readonly IntPtr _hwnd;

    public MainWindow()
    {
        InitializeComponent();
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        double scale = GetDpiForWindow(_hwnd) / 96.0;
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = (int)(MinWidth * scale);
            p.PreferredMinimumHeight = (int)(MinHeight * scale);
        }
        AppWindow.Resize(new SizeInt32((int)(420 * scale), (int)(320 * scale)));
        SetTopmost(true);

        // Keep the pin button left of the system min/max/close buttons.
        AppTitleBar.Loaded += (_, _) => UpdateTitleBarInset();
        AppWindow.Changed += (_, _) => UpdateTitleBarInset();

        _saveTimer = DispatcherQueue.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(500);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) => Save();

        Load();
        Closed += (_, _) => Save();

        var copyAccel = new KeyboardAccelerator { Key = VirtualKey.C, Modifiers = VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift };
        copyAccel.Invoked += (_, e) => { CopyAll(); e.Handled = true; };
        Editor.KeyboardAccelerators.Add(copyAccel);

        Activated += (_, _) => Editor.Focus(FocusState.Programmatic);
    }

    private void SetTopmost(bool on)
    {
        if (AppWindow.Presenter is OverlappedPresenter p)
            p.IsAlwaysOnTop = on;
    }

    private void UpdateTitleBarInset()
    {
        if (AppTitleBar.XamlRoot is null) return;
        double scale = AppTitleBar.XamlRoot.RasterizationScale;
        PinButton.Margin = new Thickness(0, 0, AppWindow.TitleBar.RightInset / scale + 4, 0);
    }

    private void PinButton_Click(object sender, RoutedEventArgs e) =>
        SetTopmost(PinButton.IsChecked == true);

    private void CopyButton_Click(object sender, RoutedEventArgs e) => CopyAll();

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        Editor.Text = string.Empty;
        Editor.Focus(FocusState.Programmatic);
    }

    private void CopyAll()
    {
        var data = new DataPackage();
        data.SetText(Editor.Text);
        Clipboard.SetContent(data);
    }

    private void Editor_TextChanged(object sender, Microsoft.UI.Xaml.Controls.TextChangedEventArgs e)
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    // ---- Opacity ----

    private void OpacitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_hwnd == IntPtr.Zero) return; // fires during InitializeComponent
        ApplyOpacity(e.NewValue);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void ApplyOpacity(double percent)
    {
        OpacityLabel.Text = $"{percent:0}%";
        int ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
        if ((ex & WS_EX_LAYERED) == 0)
            SetWindowLong(_hwnd, GWL_EXSTYLE, ex | WS_EX_LAYERED);
        byte alpha = (byte)Math.Round(Math.Clamp(percent, 0, 100) * 255 / 100);
        SetLayeredWindowAttributes(_hwnd, 0, alpha, LWA_ALPHA);
    }

    // ---- Persistence ----

    private void Load()
    {
        try
        {
            if (File.Exists(SavePath))
            {
                Editor.Text = File.ReadAllText(SavePath);
                Editor.SelectionStart = Editor.Text.Length;
            }
            if (File.Exists(OpacityPath) &&
                double.TryParse(File.ReadAllText(OpacityPath), NumberStyles.Float, CultureInfo.InvariantCulture, out var op))
            {
                OpacitySlider.Value = Math.Clamp(op, OpacitySlider.Minimum, OpacitySlider.Maximum);
            }
        }
        catch { /* ignore unreadable save files */ }
        ApplyOpacity(OpacitySlider.Value);
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(SaveDir);
            File.WriteAllText(SavePath, Editor.Text);
            File.WriteAllText(OpacityPath, OpacitySlider.Value.ToString(CultureInfo.InvariantCulture));
        }
        catch { /* best effort */ }
    }

    // ---- Win32 ----

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const uint LWA_ALPHA = 0x2;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
}
