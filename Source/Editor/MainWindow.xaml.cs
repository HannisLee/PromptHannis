using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace PromptHannis;

public sealed partial class MainWindow : Window
{
    // Minimum window size in DIPs (scaled by DPI).
    private const int MinWidth = 320;
    private const int MinHeight = 180;

    // Text and settings are auto-saved here so they survive restarts.
    private static readonly string SaveDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromptHannis");
    private static readonly string SavePath = Path.Combine(SaveDir, "text.txt");
    private bool _windowDirty;

    private readonly DispatcherQueueTimer _saveTimer;
    private readonly IntPtr _hwnd;
    private readonly PromptSync _cloud;
    private readonly DispatcherQueueTimer _cloudTimer;

    internal FancyZonesHost Zones { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        AppWindow.SetIcon(icon);
        InitializeTray(icon);
        var indexTimer = DispatcherQueue.CreateTimer();
        indexTimer.Interval = TimeSpan.FromMinutes(30);
        indexTimer.Tick += (_, _) => FileIndexService.Shared.Check();
        indexTimer.Start();
        DispatcherQueue.TryEnqueue(() => FileIndexService.Shared.Check());
        Closed += (_, _) => { indexTimer.Stop(); FileIndexService.Shared.Stop(); };
        new VoiceLog().Add($"app version={typeof(MainWindow).Assembly.GetName().Version}");
        Closed += (_, _) => VoiceLog.Close();
        if (Zones.Enabled) _ = Zones.EnableAsync(true);
        Closed += (_, _) => Zones.Dispose();

        double scale = GetDpiForWindow(_hwnd) / 96.0;
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = (int)(MinWidth * scale);
            p.PreferredMinimumHeight = (int)(MinHeight * scale);
        }
        AppWindow.Resize(new SizeInt32((int)(420 * scale), (int)(320 * scale)));
        ApplyTopmost();

        // Keep the pin button left of the system min/max/close buttons.
        AppTitleBar.Loaded += (_, _) => UpdateTitleBarInset();
        AppWindow.Changed += (_, _) => UpdateTitleBarInset();

        _saveTimer = DispatcherQueue.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(500);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) => Save();

        Load();
        _cloud = new PromptSync(SaveDir, _lifetime.Token);
        RestoreRecording();
        TrackTranscript();
        _cloud.Refresh();
        _cloudTimer = DispatcherQueue.CreateTimer();
        _cloudTimer.Interval = TimeSpan.FromSeconds(45);
        _cloudTimer.Tick += (_, _) => _cloud.Refresh();
        _cloudTimer.Start();
        AppWindow.Closing += (_, args) =>
        {
            if (_mic == null) return;
            args.Cancel = true;
            _closing = true;
            StopVoice();
        };
        Closed += (_, _) => { _paste.Cancel(); _cloudTimer.Stop(); Save(); _lifetime.Cancel(); _retry?.Cancel(); _settings?.Close(); };

        var copyAccel = new KeyboardAccelerator { Key = VirtualKey.C, Modifiers = VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift };
        copyAccel.Invoked += (_, e) => { CopyAll(); e.Handled = true; };
        Editor.KeyboardAccelerators.Add(copyAccel);

        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) return;
            Editor.Focus(FocusState.Programmatic);
            _cloud.Refresh();
        };
    }

    private bool _settingsActive;

    // The pin button is the only source of truth. The editor steps behind the
    // settings window only while that window has focus.
    private void ApplyTopmost()
    {
        if (AppWindow.Presenter is OverlappedPresenter p)
            p.IsAlwaysOnTop = PinButton.IsChecked == true && !_settingsActive;
    }

    private void UpdateTitleBarInset()
    {
        if (AppTitleBar.XamlRoot is null) return;
        double scale = AppTitleBar.XamlRoot.RasterizationScale;
        PinButton.Margin = new Thickness(0, 0, AppWindow.TitleBar.RightInset / scale + 4, 0);
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        ApplyTopmost();
        _windowDirty = true;
        Save();
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e) => CopyAll();

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        ClearDraft();
        Editor.Focus(FocusState.Programmatic);
    }

    private Storyboard StatusFade => (Storyboard)StatusOverlay.Resources["StatusFade"];

    private void Status(string message)
    {
        var fade = StatusFade;
        fade.Stop();
        StatusText.Text = message;
        fade.SpeedRatio = message.Length <= 6 ? 1.8 : 1;
        fade.Begin();
    }

    private void CopyAll()
    {
        try { CopyText(Editor.Text); Status("已复制"); }
        catch { Status("复制失败，请重试"); }
    }

    internal static void CopyText(string text)
    {
        var data = new DataPackage();
        data.SetText(text);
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
        _windowDirty = true;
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

    internal PortableConfig CaptureConfig(VoiceOptions voice) =>
        new(voice, OpacitySlider.Value, PinButton.IsChecked == true);

    internal void ApplyConfig(PortableConfig config)
    {
        config.Save();
        _copyVersion++;
        _pasteAllowed = false;
        _paste.Cancel();
        PinButton.IsChecked = config.Pinned;
        ApplyTopmost();
        OpacitySlider.Value = config.Opacity;
        _windowDirty = false;
        _cloud.Refresh();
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
            var config = PortableConfig.Load();
            PinButton.IsChecked = config.Pinned;
            ApplyTopmost();
            OpacitySlider.Value = config.Opacity;
            _windowDirty = false;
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
            SavePromptEdit();
            if (_windowDirty)
            {
                CaptureConfig(VoiceOptions.Load()).Save();
                _windowDirty = false;
            }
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
