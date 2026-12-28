using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace PromptHannis;

public sealed partial class VoiceSettingsWindow : Window
{
    private readonly LoginStartup _startup = new();

    internal VoiceSettingsWindow(VoiceOptions settings, double scale, PromptSync cloud, MainWindow owner)
    {
        _owner = owner;
        _cloud = cloud;
        InitializeComponent();
        ProductVersion.Text = $"PromptHannis  v{typeof(App).Assembly.GetName().Version?.ToString(3)}";
        _cloud.Changed += OnHistoryChanged;
        Closed += (_, _) =>
        {
            _active = false;
            FileIndexService.Shared.Detach(IndexChanged);
            _queryStop?.Cancel();
            StopPreview();
            _cloud.Changed -= OnHistoryChanged;
        };
        Activated += (_, args) =>
        {
            _active = args.WindowActivationState != WindowActivationState.Deactivated;
            UpdatePreview();
            if (_active) _cloud.Refresh();
        };
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Caption);
        AppWindow.TitleBar.PreferredHeightOption = Microsoft.UI.Windowing.TitleBarHeightOption.Tall;
        AppWindow.IsShownInSwitchers = true;
        AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        ConfigurePlacement(scale);
        ConfigureZones();
        Tabs.SelectedIndex = 0;
        Tabs.SelectionChanged += (_, _) =>
        {
            Feedback.Text = "";
            bool history = Tabs.SelectedIndex == 1;
            bool zones = Tabs.SelectedIndex == 2;
            bool files = Tabs.SelectedIndex == 3;
            FilesPage.Visibility = files ? Visibility.Visible : Visibility.Collapsed;
            SettingsFooter.Visibility = files ? Visibility.Collapsed : Visibility.Visible;
            PageTitle.Text = files ? "文件搜索" : zones ? "FancyZones" : history ? "提示词历史" : "常规";
            Scroller.Visibility = files || history || zones ? Visibility.Collapsed : Visibility.Visible;
            HistoryPage.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
            ZonesPage.Visibility = zones ? Visibility.Visible : Visibility.Collapsed;
            SaveSettings.Visibility = zones || history ? Visibility.Collapsed : Visibility.Visible;
            if (files)
            {
                FileQuery.Focus(FocusState.Programmatic);
                FileIndexService.Shared.Attach(IndexChanged);
            }
            else if (zones) { LoadZones(); ZonesPage.ChangeView(null, 0, null, true); }
            else if (history) { FilterHistory(); _cloud.Refresh(); }
            else { ReadStartup(); RefreshStorage(); }
            UpdatePreview();
            Scroller.ChangeView(null, 0, null, true);
        };
        ReadStartup();
        RefreshStorage();
        ClipboardMode.SelectionChanged += (_, _) => UpdatePasteControls();
        PasteSwitch.Toggled += (_, _) => UpdatePasteControls();
        Populate(settings);
        InputPicker.SelectionChanged += (_, _) => UpdatePreview();
    }

    private void UpdatePasteControls()
    {
        PasteSeconds.IsEnabled = PasteSwitch.IsOn;
        PasteHint.Text = !PasteSwitch.IsOn
            ? "关闭后不会自动粘贴，自动复制设置保持不变。"
            : ClipboardMode.SelectedIndex == 0
                ? "请在下方「语音转写」中开启自动复制，自动粘贴才能生效。"
                : "转写自动复制后，在其他应用的输入位置双击，粘贴一次。按 Esc 取消。";
    }

    private void ReadStartup()
    {
        StartupSwitch.Toggled -= StartupChanged;
        try
        {
            var state = _startup.Read();
            StartupSwitch.IsOn = state == LoginStartup.Registration.Current;
            StartupSwitch.IsEnabled = true;
            StartupHint.Text = state == LoginStartup.Registration.Other
                ? "另一版本已设置自启。开启后将改为启动当前版本。"
                : "更改立即生效，仅适用于当前 Windows 用户。移动或更换程序后，请重新开启。";
        }
        catch
        {
            StartupSwitch.IsEnabled = false;
            StartupHint.Text = "无法读取 Windows 启动项，请检查系统权限。";
        }
        finally { StartupSwitch.Toggled += StartupChanged; }
    }

    private void StartupChanged(object sender, RoutedEventArgs e)
    {
        try { _startup.Set(StartupSwitch.IsOn); Feedback.Text = ""; }
        catch (PathTooLongException) { Feedback.Text = "程序路径过长，请移到较短的路径后重试。"; }
        catch { Feedback.Text = "无法修改 Windows 启动项，请检查系统权限。"; }
        ReadStartup();
    }

    private void RefreshStorage()
    {
        try
        {
            long bytes = Directory.Exists(MainWindow.Recordings)
                ? RecordingStorage.List(MainWindow.Recordings).Sum(file => file.Length) : 0;
            StorageUsage.Text = $"{bytes / 1048576d:0.0} / {RecordingStorage.Limit / 1048576} MB";
            StorageBar.Value = Math.Min(100, 100d * bytes / RecordingStorage.Limit);
            StorageBar.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StorageUsage.Text = "暂时无法读取 · 上限 50 MB";
            StorageBar.Visibility = Visibility.Collapsed;
        }
    }

    private void Populate(VoiceOptions settings)
    {
        LoadInputs(settings.InputDevice);
        ChatUrl.Text = settings.ChatBase;
        ChatSecret.Password = settings.ChatKey;
        ModelBox.Text = settings.Model;
        CleanBox.Text = settings.Clean;
        ClipboardMode.SelectedIndex = Math.Clamp(settings.AutoCopy, 0, 3);
        PasteSwitch.IsOn = settings.ClickPaste;
        PasteSeconds.Value = settings.PasteSeconds;
        UpdatePasteControls();
        BriefBox.Text = settings.Brief;
        Rate.SelectedIndex = settings.Bitrate switch { 24 => 0, 48 => 2, 0 => 3, _ => 1 };
        OriginBox.Text = settings.Origin;
        Secret.Password = settings.Key;
        EnabledSwitch.IsOn = settings.Enabled;
    }

    private Microphone? SelectedInput => (InputPicker.SelectedItem as ComboBoxItem)?.Tag as Microphone;

    private void RefreshInputs_Click(object sender, RoutedEventArgs e) => LoadInputs(SelectedInput);

    private void LoadInputs(Microphone? selected)
    {
        InputPicker.Items.Clear();
        InputPicker.Items.Add(new ComboBoxItem { Content = "跟随系统默认麦克风" });
        int index = 0;
        var inputs = Microphones.List().ToList();
        foreach (var (number, device) in inputs)
        {
            string label = inputs.Count(x => x.Device.Name == device.Name) > 1
                ? $"{device.Name}（设备 {number + 1}）" : device.Name;
            if (device.Id == selected?.Id) index = InputPicker.Items.Count;
            InputPicker.Items.Add(new ComboBoxItem { Content = label, Tag = device });
        }
        if (selected != null && index == 0)
        {
            index = InputPicker.Items.Count;
            InputPicker.Items.Add(new ComboBoxItem { Content = $"未连接 · {selected.Name}", Tag = selected });
        }
        InputPicker.SelectedIndex = index;
    }

    private readonly PromptSync _cloud;

    private void OnHistoryChanged()
    {
        if (HistoryPage.Visibility == Visibility.Visible) FilterHistory();
    }

    private void RefreshHistory_Click(object sender, RoutedEventArgs e) => _cloud.Refresh();

    private void SearchHistory_Changed(object sender, TextChangedEventArgs e) => FilterHistory();

    private void FilterHistory()
    {
        string query = SearchHistory.Text.Trim();
        var results = _cloud.Items.Where(item => item.Matches(query)).ToList();
        HistoryCount.Text = $"项目历史  {results.Count} 条  ·  {_cloud.Status}  ·  待同步 {_cloud.PendingCount} 条";
        if (HistoryList.ItemsSource is List<CloudPrompt> current && current.SequenceEqual(results)) return;
        var selected = HistoryList.SelectedItem as CloudPrompt;
        HistoryList.ItemsSource = results;
        HistoryList.SelectedItem = results.FirstOrDefault(x => x.Id == selected?.Id) ?? results.FirstOrDefault();
        if (HistoryList.SelectedItem != null) HistoryList.ScrollIntoView(HistoryList.SelectedItem);
    }

    private void History_Selected(object sender, SelectionChangedEventArgs e)
    {
        var item = HistoryList.SelectedItem as CloudPrompt;
        CopyHistory.IsEnabled = EditHistory.IsEnabled = RemoveHistory.IsEnabled = item != null;
        HistoryTitle.Text = item?.Title ?? "";
        HistoryBody.Text = item?.Content ?? "";
        HistoryBody.SelectionStart = 0;
        Feedback.Text = "";
    }

    private void CopyHistory_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is not CloudPrompt item) return;
        try { MainWindow.CopyText(item.Content); Feedback.Text = "已复制到剪贴板。"; }
        catch { Feedback.Text = "复制失败，请重试。"; }
    }

    private async void EditHistory_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is not CloudPrompt item) return;
        var editor = new TextBox { Text = item.Content, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            MinHeight = 180, MaxHeight = 380, MinWidth = 300 };
        var dialog = new ContentDialog
        {
            XamlRoot = HistoryPage.XamlRoot, Title = "编辑提示词", Content = editor,
            PrimaryButtonText = "保存并同步", CloseButtonText = "取消"
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (_cloud.Find(item.Id) != item || string.IsNullOrWhiteSpace(editor.Text))
            {
                args.Cancel = true;
                dialog.Title = _cloud.Find(item.Id) != item ? "记录已变更，请复制草稿后重新打开" : "正文不能为空";
            }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            if (_cloud.Find(item.Id) == item) _cloud.Edit(item, editor.Text);
            else Feedback.Text = "记录已变更，请重新打开。";
        }
        catch { Feedback.Text = "保存失败，请检查缓存目录。"; }
    }

    private async void RemoveHistory_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is not CloudPrompt item) return;
        var dialog = new ContentDialog
        {
            XamlRoot = HistoryPage.XamlRoot, Title = "删除这条提示词？",
            Content = "这会从云端和同步设备的历史列表删除该记录。原始录音和本地转写文件保留。\n\n" + item.Preview,
            PrimaryButtonText = "删除", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            if (_cloud.Find(item.Id) == item) _cloud.Delete(item);
            else Feedback.Text = "记录已变更，请重新确认。";
        }
        catch { Feedback.Text = "删除失败，请检查缓存目录。"; }
    }
    private void HistoryFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(TranscriptHistory.Folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(TranscriptHistory.Folder) { UseShellExecute = true });
        }
        catch { Feedback.Text = "无法打开历史目录。"; }
    }
    private VoiceOptions? Read(bool testing)
    {
        if (!VoiceOptions.ValidStation(OriginBox.Text.Trim(), out var origin) ||
            (origin == "" && (testing || EnabledSwitch.IsOn || Secret.Password.Trim() != "")))
        {
            Feedback.Text = "请填写有效的 HTTP 或 HTTPS 站点地址。";
            return null;
        }
        if ((testing || EnabledSwitch.IsOn) && string.IsNullOrWhiteSpace(Secret.Password))
        {
            Feedback.Text = "请填写 API Key。";
            return null;
        }
        if (!PasteSwitch.IsOn && !double.IsFinite(PasteSeconds.Value)) PasteSeconds.Value = 15;
        if (!double.IsFinite(PasteSeconds.Value) || PasteSeconds.Value != Math.Truncate(PasteSeconds.Value)
            || PasteSeconds.Value is < 1 or > 120)
        {
            Feedback.Text = "有效时间请输入 1 到 120 之间的整数。";
            return null;
        }
        var options = new VoiceOptions(origin, Secret.Password.Trim(), EnabledSwitch.IsOn)
        {
            InputDevice = SelectedInput, ClickPaste = PasteSwitch.IsOn, PasteSeconds = (int)PasteSeconds.Value,
            ChatBase = ChatUrl.Text.Trim(), ChatKey = ChatSecret.Password.Trim(), Model = ModelBox.Text.Trim(),
            Clean = CleanBox.Text.Trim(), AutoCopy = ClipboardMode.SelectedIndex, Brief = BriefBox.Text.Trim(),
            Bitrate = Rate.SelectedIndex switch { 0 => 24, 2 => 48, 3 => 0, _ => 32 }
        };
        if (!testing && !options.ValidChat())
        {
            Feedback.Text = "请检查润色接口、模型和提示词。";
            return null;
        }
        return options;
    }

    private async void Manage_Click(object sender, RoutedEventArgs e)
    {
        if (!VoiceOptions.ValidStation(OriginBox.Text.Trim(), out var origin) || origin == "")
        {
            Feedback.Text = "请先填写中转站地址。";
            return;
        }
        try { await Windows.System.Launcher.LaunchUriAsync(new Uri(origin + "/settings/relay")); }
        catch { Feedback.Text = "无法打开中转站。"; }
    }
    private async void ChatCheck_Click(object sender, RoutedEventArgs e)
    {
        if (Read(false) is not { } options) return;
        if (options.EffectiveChatKey.Length == 0) { Feedback.Text = "请填写润色 API Key。"; return; }
        ChatCheck.IsEnabled = false;
        Feedback.Text = "正在测试润色…";
        try
        {
            string sample = await options.Polish(options.Clean, "嗯，明天啊，我们下午三点开会。", default);
            Feedback.Text = sample.Length == 0 ? "模型未返回文字。" : "测试结果  " + sample[..Math.Min(80, sample.Length)];
        }
        catch { Feedback.Text = "润色失败，请检查接口、密钥和模型。"; }
        finally { ChatCheck.IsEnabled = true; }
    }

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (Read(true) is not { } options) return;
        CheckButton.IsEnabled = false;
        Feedback.Text = "正在连接…";
        try { Feedback.Text = await options.Check() ? "连接成功，ASR 已启用。" : "请检查中转站是否已启用 ASR。"; }
        catch { Feedback.Text = "连接失败，请检查站点地址、密钥和网络。"; }
        finally { CheckButton.IsEnabled = true; }
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        try { MainWindow.OpenRecordings(); }
        catch { Feedback.Text = "无法打开录音文件夹。"; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Read(false) is not { } options) return;
        try { _owner.ApplyConfig(_owner.CaptureConfig(options)); Close(); }
        catch { Feedback.Text = "保存失败，请检查本地目录权限。"; }
    }
}
