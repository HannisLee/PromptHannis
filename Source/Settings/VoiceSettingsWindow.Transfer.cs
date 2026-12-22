using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace PromptHannis;

public sealed partial class VoiceSettingsWindow
{
    private readonly MainWindow _owner;
    private const string Extension = ".config";

    private async Task<string?> LegacyPasswordAsync()
    {
        var password = new PasswordBox { Header = "旧版配置包密码" };
        var dialog = new ContentDialog
        {
            Title = "导入旧版配置", XamlRoot = Caption.XamlRoot, Content = password,
            PrimaryButtonText = "解密", CloseButtonText = "取消"
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? password.Password : null;
    }

    private void TransferBusy(bool busy)
    {
        ImportButton.IsEnabled = ExportButton.IsEnabled = SaveSettings.IsEnabled = !busy;
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (Read(false) is not { } options) return;
        var config = _owner.CaptureConfig(options with { InputDevice = null });
        TransferBusy(true);
        try
        {
            string text = config.ToToml();
            if (text.Length == 0) { Feedback.Text = "所有可导出项均为默认值，无需生成配置文件。"; return; }
            var picker = new FileSavePicker
            {
                SuggestedFileName = $"PromptHannis-{DateTime.Now:yyyyMMdd-HHmmss}",
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary
            };
            picker.FileTypeChoices.Add("PromptHannis TOML 配置", new[] { Extension });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var target = await picker.PickSaveFileAsync();
            if (target == null) return;
            await Windows.Storage.FileIO.WriteTextAsync(target, text);
            Feedback.Text = "已导出 TOML 配置，请妥善保管明文密钥。";
        }
        catch { Feedback.Text = "导出失败，请检查保存位置和文件权限。"; }
        finally { TransferBusy(false); }
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        TransferBusy(true);
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(Extension);
            picker.FileTypeFilter.Add(".phconfig");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var source = await picker.PickSingleFileAsync();
            if (source == null) return;
            if ((await source.GetBasicPropertiesAsync()).Size > PortableConfig.MaxBytes) throw new InvalidDataException();
            PortableConfig config;
            if (source.FileType.Equals(".phconfig", StringComparison.OrdinalIgnoreCase))
            {
                if (await LegacyPasswordAsync() is not { } password) return;
                var bytes = await File.ReadAllBytesAsync(source.Path);
                config = await Task.Run(() => PortableConfig.Decrypt(bytes, password));
            }
            else config = PortableConfig.Parse(await File.ReadAllTextAsync(source.Path, new System.Text.UTF8Encoding(false, true)));
            config = config with { Voice = config.Voice with { InputDevice = SelectedInput } };
            var confirm = new ContentDialog
            {
                XamlRoot = Caption.XamlRoot, Title = "导入配置",
                Content = "将替换设置和密钥，未列出的项恢复默认值。保留本机麦克风、自启、正文、录音和历史。请确认同步站点和润色接口可信。\n\n同步及待上传记录  " +
                    (config.Voice.Origin == "" ? "关闭" : config.Voice.Origin) + "\n润色  " +
                    (config.Voice.ChatBase == "" ? "关闭" : config.Voice.ChatBase),
                PrimaryButtonText = "应用配置", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close
            };
            if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
            _owner.ApplyConfig(config);
            Populate(config.Voice);
            Feedback.Text = "已导入并保存，配置已生效。";
        }
        catch (CryptographicException) { Feedback.Text = "密码错误或文件已损坏，未导入。"; }
        catch (InvalidDataException) { Feedback.Text = "配置格式或版本无效，未导入。"; }
        catch { Feedback.Text = "导入失败，请检查文件和本地目录权限。"; }
        finally { TransferBusy(false); }
    }
}
