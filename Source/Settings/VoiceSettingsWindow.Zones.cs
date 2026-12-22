using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace PromptHannis;

public sealed partial class VoiceSettingsWindow
{
    private FancyZonesHost Zones => _owner.Zones;
    private readonly ShortcutRecorder _recorder = new();
    private bool _syncingZones;
    private JsonObject _zoneRoot = new();

    private void ConfigureZones()
    {
        Zones.Changed += RefreshZones;
        Closed += (_, _) => { Zones.Changed -= RefreshZones; _recorder.Stop(); };
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) _recorder.Stop();
            else if (ZonesPage.Visibility == Visibility.Visible) RefreshZones();
        };
        ZoneSwitch.Toggled += async (_, _) =>
        {
            if (_syncingZones) return;
            ZoneSwitch.IsEnabled = false;
            Feedback.Text = "";
            await Zones.EnableAsync(ZoneSwitch.IsOn);
        };
        ZoneEditor.Click += (_, _) =>
        {
            try { Zones.ToggleEditor(); Feedback.Text = ""; }
            catch (Exception ex) { Feedback.Text = "无法打开布局编辑器。" + ex.Message; }
        };
        ImportZones.Click += async (_, _) =>
        {
            if (Zones.HasData)
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = ZonesPage.XamlRoot, Title = "导入 PowerToys 配置？",
                    Content = "当前分区配置将备份到 PromptHannis 数据目录，然后替换为 PowerToys 的布局、快捷键和窗口历史。",
                    PrimaryButtonText = "备份并导入", CloseButtonText = "取消"
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            }
            try
            {
                Zones.Import();
                Feedback.Text = "已导入布局、快捷键和窗口历史。启用 FancyZones 后生效。";
                LoadZones();
            }
            catch (Exception ex) { Feedback.Text = "导入失败。" + ex.Message; }
        };
    }

    private void RefreshZones()
    {
        _syncingZones = true;
        ZoneSwitch.IsOn = Zones.Running || Zones.Enabled;
        ZoneSwitch.IsEnabled = !Zones.Busy;
        _syncingZones = false;
        ZoneStatus.Text = Zones.Error ?? (Zones.Running ? "引擎正在运行。下方设置会自动保存。" :
            "启用后随 PromptHannis 运行。请先关闭 PowerToys 中的 FancyZones。");
        ZoneEditor.IsEnabled = Zones.Running;
        BlankZones.IsOpen = Zones.Running && Zones.BlankLayout;
        ImportZonesRow.Visibility = Zones.CanImport ? Visibility.Visible : Visibility.Collapsed;
        ImportZones.IsEnabled = !Zones.Running && !Zones.Enabled && !Zones.Busy;
        ImportZones.Content = ImportZones.IsEnabled ? "从 PowerToys 导入" : "关闭引擎后可导入";
    }

    private static string SettingName(string key) => key.StartsWith("use_", StringComparison.Ordinal)
        ? key : "fancyzones_" + key;

    private JsonNode? Value(string key) => _zoneRoot["properties"]![SettingName(key)]?["value"];

    private void Change(string key, JsonNode value)
    {
        try
        {
            _zoneRoot["properties"]![SettingName(key)] = new JsonObject { ["value"] = value };
            FancyZonesHost.Save(_zoneRoot);
            Feedback.Text = "分区设置已保存。";
        }
        catch (Exception ex)
        {
            Feedback.Text = "保存分区设置失败。" + ex.Message;
            LoadZones();
        }
    }

    private StackPanel Group(string name, bool open = false)
    {
        var panel = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Stretch };
        ZoneOptions.Children.Add(new Expander
        {
            Header = name, Content = panel, IsExpanded = open,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
        });
        return panel;
    }

    private static void Row(StackPanel group, string label, Control input)
    {
        var row = new Grid { ColumnSpacing = 16 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(input, label);
        Grid.SetColumn(input, 1);
        row.Children.Add(input);
        group.Children.Add(row);
    }

    private void Switch(StackPanel group, string key, string label, bool initial = false)
    {
        var toggle = new ToggleSwitch { IsOn = Value(key)?.GetValue<bool>() ?? initial, OnContent = "开", OffContent = "关", MinWidth = 86 };
        toggle.Toggled += (_, _) => Change(key, JsonValue.Create(toggle.IsOn)!);
        Row(group, label, toggle);
    }

    private void Choice(StackPanel group, string key, string label, int initial, params string[] values)
    {
        var box = new ComboBox { ItemsSource = values, SelectedIndex = Value(key)?.GetValue<int>() ?? initial, Width = 180 };
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) Change(key, JsonValue.Create(box.SelectedIndex)!); };
        Row(group, label, box);
    }

    private void Number(StackPanel group, string key, string label, int initial, int min, int max)
    {
        var box = new NumberBox
        {
            Minimum = min, Maximum = max, Value = Value(key)?.GetValue<int>() ?? initial,
            Width = 150, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline
        };
        box.ValueChanged += (_, args) =>
        {
            if (double.IsFinite(args.NewValue)) Change(key, JsonValue.Create((int)args.NewValue)!);
        };
        Row(group, label, box);
    }

    private void ColorField(StackPanel group, string key, string label, string initial)
    {
        var box = new TextBox { Text = Value(key)?.GetValue<string>() ?? initial, Width = 150, MaxLength = 7 };
        box.LostFocus += (_, _) =>
        {
            if (box.Text == (Value(key)?.GetValue<string>() ?? initial)) return;
            if (Regex.IsMatch(box.Text, "^#[0-9a-fA-F]{6}$")) Change(key, JsonValue.Create(box.Text)!);
            else { box.Text = Value(key)?.GetValue<string>() ?? initial; Feedback.Text = "请输入 #RRGGBB 格式的颜色。"; }
        };
        Row(group, label, box);
    }

    private static string KeyName(int code) => code switch
    {
        >= 48 and <= 57 or >= 65 and <= 90 => ((char)code).ToString(),
        192 => "\u0060", 33 => "PgUp", 34 => "PgDn",
        186 => ";", 187 => "=", 188 => ",", 189 => "-", 190 => ".", 191 => "/",
        219 => "[", 220 => "\\", 221 => "]", 222 => "'",
        4 => "鼠标中键", 5 => "鼠标后退键", 6 => "鼠标前进键", 166 => "浏览器后退", 167 => "浏览器前进",
        173 => "静音", 174 => "音量减", 175 => "音量加", 176 => "下一曲", 177 => "上一曲", 178 => "停止播放", 179 => "播放/暂停",
        _ => Enum.IsDefined((VirtualKey)code) ? ((VirtualKey)code).ToString() : $"按键 {code}"
    };

    private static string DisplayKey(JsonNode combo) => string.Join(" + ",
        new[] { "Win", "Ctrl", "Alt", "Shift" }.Where(m => combo[m.ToLowerInvariant()]?.GetValue<bool>() == true)
            .Append(KeyName(combo["code"]!.GetValue<int>())));

    private static string DisplayPartial(Shortcut chord) => string.Concat(
        new[] { (chord.Win, "Win"), (chord.Ctrl, "Ctrl"), (chord.Alt, "Alt"), (chord.Shift, "Shift") }
            .Where(m => m.Item1).Select(m => m.Item2 + " + ")) + (chord.Code == 0 ? "…" : KeyName(chord.Code));

    private static JsonObject Combo(Shortcut chord) => new()
    {
        ["win"] = chord.Win, ["ctrl"] = chord.Ctrl, ["alt"] = chord.Alt,
        ["shift"] = chord.Shift, ["code"] = chord.Code, ["key"] = ""
    };

    // Older settings only stored whether the two side buttons were swapped.
    private JsonNode CurrentCombo(string key) => Value(key) ?? Combo(key switch
    {
        "gestureTrigger" => new(false, false, false, false, Value("swapSideButtons")?.GetValue<bool>() == true ? 6 : 5),
        "dragTrigger" => new(false, false, false, false, Value("swapSideButtons")?.GetValue<bool>() == true ? 5 : 6),
        _ => Shortcuts[key]
    });

    private string CurrentKey(string key) => DisplayKey(CurrentCombo(key));

    private void Shortcut(StackPanel group, string key, string label)
    {
        bool trigger = Triggers.Contains(key);
        var box = new Button { Width = 218 };
        ToolTipService.SetToolTip(box, trigger ? "点击后按下鼠标侧键、中键或键盘按键，Esc 取消" : "点击后直接按下组合键，Esc 取消");
        void Show()
        {
            string current = CurrentKey(key);
            box.Content = current;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, $"{label}，{current}");
        }
        void Commit(Shortcut chord)
        {
            var combo = Combo(chord);
            var proposed = DisplayKey(combo);
            var note = trigger && _recorder.HeldMilliseconds < 20
                ? $"{proposed} 按下后立即松开，可能无法按住移动。请在鼠标驱动中关闭宏或连发，或换一个键。" : null;
            if (proposed == CurrentKey(key)) { Feedback.Text = note ?? "按键未更改。"; return; }
            foreach (var other in Shortcuts.Keys.Concat(Triggers))
            {
                if (key == other || proposed != CurrentKey(other)) continue;
                if (!trigger || !Triggers.Contains(other))
                {
                    Feedback.Text = $"{proposed} 已用于另一项分区操作，请换一个按键。";
                    return;
                }
                // Choosing the other gesture's trigger exchanges the two.
                _zoneRoot["properties"]![SettingName(other)] = new JsonObject { ["value"] = CurrentCombo(key).DeepClone() };
                note ??= "已互换两个触发键。";
                break;
            }
            Change(key, combo);
            foreach (var refresh in _keyViews) refresh();
            if (note != null && proposed == CurrentKey(key)) Feedback.Text = note;
        }
        box.Click += (_, _) =>
        {
            if (_recorder.Active) { _recorder.Stop(); return; }
            bool started = _recorder.Start(trigger,
                chord => box.Content = DisplayPartial(chord),
                () => Feedback.Text = trigger
                    ? "这个键平时要用来打字或操作，请同时按住 Win、Ctrl 或 Alt，或改用鼠标侧键、中键、F1–F24。"
                    : "请同时按住 Win、Ctrl 或 Alt。Shift 只能单独搭配功能键。",
                chord =>
                {
                    Show();
                    Feedback.Text = "";
                    // Save outside the low-level hook callback.
                    if (chord is { } accepted) DispatcherQueue.TryEnqueue(() => Commit(accepted));
                });
            if (!started) { Feedback.Text = "无法开始录入按键，请重试。"; return; }
            box.Content = trigger ? "请按下触发键…" : "请按下组合键…";
            Feedback.Text = trigger ? "按一下要使用的鼠标键或键盘按键，松开后保存。按 Esc 取消。"
                : "直接按下组合键，松开后保存。按 Esc 取消。";
        };
        box.LostFocus += (_, _) => _recorder.Stop();
        Row(group, label, box);
        _keyViews.Add(Show);
        Show();
    }

    private readonly System.Collections.Generic.List<Action> _keyViews = new();
    private static readonly string[] Triggers = ["gestureTrigger", "dragTrigger"];
    private static readonly System.Collections.Generic.Dictionary<string, Shortcut> Shortcuts = new()
    {
        ["nextTab_hotkey"] = new(true, false, false, false, 34), ["prevTab_hotkey"] = new(true, false, false, false, 33),
        ["editor_hotkey"] = new(true, false, false, true, 192), ["monitorRotation_hotkey"] = new(false, false, true, false, 88)
    };

    private void LoadZones()
    {
        _recorder.Stop();
        RefreshZones();
        ZoneOptions.Children.Clear();
        _keyViews.Clear();
        try
        {
            _zoneRoot = FancyZonesHost.Read();
            var mouse = Group("按住触发键移动鼠标", true);
            var tip = new TextBlock { TextWrapping = TextWrapping.Wrap };
            mouse.Children.Add(tip);
            _keyViews.Add(() => tip.Text = $"按住 {CurrentKey("gestureTrigger")} 向目标方向划动，将焦点窗口送入所在屏幕的分区。按住 {CurrentKey("dragTrigger")} 可从窗口内任意位置拖动，支持跨屏。\n松开触发键确认，Esc 取消。轻点保留按键原功能。");
            _keyViews[0]();
            Switch(mouse, "sideGestures", "方向手势 · 按当前布局选择分区", true);
            Shortcut(mouse, "gestureTrigger", "方向手势触发键");
            Switch(mouse, "sideDrag", "自由拖动 · 按鼠标位置选择分区", true);
            Shortcut(mouse, "dragTrigger", "自由拖动触发键");
            Number(mouse, "sideThreshold", "触发距离（像素）", 32, 8, 200);

            var keys = Group("窗口切换与快捷键", true);
            Switch(keys, "windowSwitching", "在同一分区的窗口之间切换", true);
            Shortcut(keys, "nextTab_hotkey", "下一个窗口");
            Shortcut(keys, "prevTab_hotkey", "上一个窗口");
            Shortcut(keys, "editor_hotkey", "打开布局编辑器");
            Switch(keys, "quickLayoutSwitch", "使用 Win + Ctrl + Alt + 数字键切换布局", true);
            Switch(keys, "flashZonesOnQuickSwitch", "切换布局时短暂显示分区", true);
            Switch(keys, "monitorRotation", "在显示器之间轮换窗口");
            Shortcut(keys, "monitorRotation_hotkey", "轮换快捷键");

            var drag = Group("拖动与分区");
            Switch(drag, "shiftDrag", "拖动时按住 Shift 激活分区", true);
            Switch(drag, "mouseSwitch", "拖动时用鼠标非主键切换分区模式");
            Switch(drag, "mouseMiddleClickSpanningMultipleZones", "使用鼠标中键选择多个分区");
            Switch(drag, "mouseWheelLayoutSwitch", "拖动时滚动鼠标滚轮切换布局");
            Switch(drag, "makeDraggedWindowTransparent", "使拖动中的窗口半透明", true);
            Switch(drag, "show_on_all_monitors", "在所有显示器上显示分区");
            Switch(drag, "span_zones_across_monitors", "允许分区跨越显示器");
            Switch(drag, "use_cursorpos_editor_startupscreen", "在鼠标所在的显示器上打开编辑器", true);
            Choice(drag, "overlappingZonesAlgorithm", "分区重叠时的选择方式", 0, "最小区域", "最大区域", "按相对位置", "最近的中心点");

            var windows = Group("窗口行为");
            Switch(windows, "overrideSnapHotkeys", "使用 Win + 方向键在分区间移动窗口");
            Switch(windows, "moveWindowsBasedOnPosition", "按相对位置移动窗口");
            Switch(windows, "moveWindowAcrossMonitors", "允许使用方向键跨显示器移动");
            Switch(windows, "displayOrWorkAreaChange_moveWindows", "显示分辨率或工作区变化时保持窗口分区", true);
            Switch(windows, "zoneSetChange_moveWindows", "布局变化时调整已分区的窗口");
            Switch(windows, "appLastZone_moveWindows", "将新窗口移至应用上次所在的分区");
            Switch(windows, "openWindowOnActiveMonitor", "在当前活动显示器上打开新窗口");
            Switch(windows, "restoreSize", "移出分区时恢复窗口原始大小");
            Switch(windows, "allowChildWindowSnap", "允许子窗口贴靠分区");
            Switch(windows, "disableRoundCornersOnSnap", "贴靠后禁用窗口圆角");

            var style = Group("分区外观");
            Switch(style, "systemTheme", "使用系统主题颜色", true);
            Switch(style, "showZoneNumber", "显示分区编号", true);
            Number(style, "highlight_opacity", "高亮不透明度（%）", 50, 0, 100);
            ColorField(style, "zoneHighlightColor", "高亮颜色", "#008CFF");
            ColorField(style, "zoneColor", "区域颜色", "#AACDFF");
            ColorField(style, "zoneBorderColor", "边框颜色", "#FFFFFF");
            ColorField(style, "zoneNumberColor", "编号颜色", "#000000");

            var names = Group("布局名称提示");
            Switch(names, "layoutNameLabelEnabled", "切换布局时显示名称", true);
            Choice(names, "layoutNameLabelPlacement", "显示位置", 1, "左上", "顶部居中", "右上", "正中", "左下", "底部居中", "右下");
            Number(names, "layoutNameLabelFontSize", "字号", 36, 8, 128);
            Number(names, "layoutNameLabelPadding", "内边距", 12, 0, 64);
            Number(names, "layoutNameLabelDuration", "持续时间（毫秒）", 1500, 300, 10000);
            ColorField(names, "layoutNameLabelTextColor", "文字颜色", "#FFFFFF");
            ColorField(names, "layoutNameLabelBackgroundColor", "背景颜色", "#262626");

            var excluded = Group("排除的应用程序");
            const string key = "excluded_apps";
            var list = new TextBox
            {
                Text = Value(key)?.GetValue<string>() ?? "", AcceptsReturn = true, MinHeight = 110,
                Header = "每行输入一个程序名或路径，例如 notepad.exe"
            };
            list.LostFocus += (_, _) =>
            {
                if (list.Text != (Value(key)?.GetValue<string>() ?? "")) Change(key, JsonValue.Create(list.Text)!);
            };
            excluded.Children.Add(list);
        }
        catch (Exception ex)
        {
            ZoneOptions.Children.Clear();
            Feedback.Text = "无法读取分区设置。" + ex.Message;
        }
    }
}
