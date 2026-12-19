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
    private const string Extension = ".phconfig";

    private async Task<string?> PasswordAsync(bool export)
    {
        var password = new PasswordBox { Header = "配置包密码", PasswordRevealMode = PasswordRevealMode.Peek };
        var confirm = new PasswordBox { Header = "确认密码" };
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = export
            ? "包含接口密钥、模型、提示词和偏好设置。请使用至少 8 位独立密码，换机导入时需要此密码。"
            : "导入会替换当前设置和密钥，不会替换正文、历史或录音。" };
        var stack = new StackPanel { Spacing = 12, Children = { message, password } };
        if (export) stack.Children.Add(confirm);
        var dialog = new ContentDialog
        {
            Title = export ? "加密导出配置" : "导入配置", XamlRoot = Caption.XamlRoot,
            Content = stack, PrimaryButtonText = export ? "选择保存位置" : "解密并应用",
            CloseButtonText = "取消", DefaultButton = ContentDialogButton.Primary
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(password.Password) || (export && password.Password.Length < 8))
            {
                message.Text = export ? "密码至少需要 8 位。" : "请输入配置包密码。";
                args.Cancel = true;
            }
            else if (export && password.Password != confirm.Password)
            {
                message.Text = "两次密码不一致，请重新输入。";
                args.Cancel = true;
            }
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
            if (await PasswordAsync(true) is not { } password) return;
            byte[] encrypted = await Task.Run(() => config.Encrypt(password));
            var picker = new FileSavePicker
            {
                SuggestedFileName = $"PromptHannis-{DateTime.Now:yyyyMMdd-HHmmss}",
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary
            };
            picker.FileTypeChoices.Add("PromptHannis 加密配置", new[] { Extension });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var target = await picker.PickSaveFileAsync();
            if (target == null) return;
            await Windows.Storage.FileIO.WriteBytesAsync(target, encrypted);
            Feedback.Text = "已导出加密配置，请单独保管密码。";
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
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var source = await picker.PickSingleFileAsync();
            if (source == null) return;
            if ((await source.GetBasicPropertiesAsync()).Size > PortableConfig.MaxBytes) throw new InvalidDataException();
            if (await PasswordAsync(false) is not { } password) return;
            var bytes = await File.ReadAllBytesAsync(source.Path);
            var config = await Task.Run(() => PortableConfig.Decrypt(bytes, password));
            VoiceOptions? existing = null;
            try { existing = VoiceOptions.Load(); }
            catch { }
            config = config with { Voice = config.Voice with { InputDevice = existing?.InputDevice } };
            string existingOrigin = existing?.Origin ?? "";
            if (config.Voice.Origin != existingOrigin && config.Voice.Origin.Length > 0)
            {
                var confirm = new ContentDialog
                {
                    XamlRoot = Caption.XamlRoot, Title = "确认同步站点",
                    Content = "导入后，提示词同步和待上传的记录将使用以下站点，请确认地址可信。\n\n" + config.Voice.Origin,
                    PrimaryButtonText = "应用配置", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close
                };
                if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
            }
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
