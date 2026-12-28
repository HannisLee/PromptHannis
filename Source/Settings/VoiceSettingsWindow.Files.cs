using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace PromptHannis;

public sealed partial class VoiceSettingsWindow
{
    private CancellationTokenSource? _indexStop, _queryStop;
    private FileNameIndex _files = new();
    private string _indexState = "";

    private void Reindex_Click(object sender, RoutedEventArgs e) => StartIndex();

    private async void StartIndex()
    {
        _indexStop?.Cancel();
        _indexStop = new();
        var token = _indexStop.Token;
        var index = _files = new FileNameIndex();
        FileResults.ItemsSource = null;
        _indexState = "正在索引本机固定磁盘";
        SearchFiles();
        try
        {
            var scan = Task.Run(() => index.Build(DriveInfo.GetDrives()
                .Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name), token), token);
            while (await Task.WhenAny(scan, Task.Delay(2500, token)) != scan && !token.IsCancellationRequested)
                SearchFiles();
            await scan;
            if (token.IsCancellationRequested) return;
            _indexState = "本机固定磁盘 · 文件变动后请重建索引";
            SearchFiles();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) { _indexState = ex.Message; SearchFiles(); }
        }
    }

    private void FileQuery_Changed(object sender, TextChangedEventArgs e)
    {
        FileResults.ItemsSource = null;
        SearchFiles();
    }

    private async void SearchFiles()
    {
        _queryStop?.Cancel();
        _queryStop = new();
        var token = _queryStop.Token;
        var index = _files;
        var query = FileQuery.Text.Trim();
        var status = $"{_indexState} · {index.Count:N0} 项";
        FileStatus.Text = status;
        if (query.Length == 0) { FileResults.ItemsSource = null; return; }
        try
        {
            await Task.Delay(150, token);
            var hits = await Task.Run(() => index.Find(query, token), token);
            if (token.IsCancellationRequested) return;
            var previous = FileResults.SelectedItem as FileHit;
            FileResults.ItemsSource = hits;
            FileResults.SelectedIndex = hits.Count == 0 ? -1 : Math.Max(0, previous == null ? 0 : hits.IndexOf(previous));
            FileStatus.Text = status + (hits.Count == FileNameIndex.Limit ? $" · 显示前 {hits.Count} 项" : $" · 匹配 {hits.Count} 项");
        }
        catch (OperationCanceledException) { }
    }

    private void FileSelection_Changed(object sender, SelectionChangedEventArgs e) =>
        FileActions.Visibility = FileResults.SelectedItem != null ? Visibility.Visible : Visibility.Collapsed;

    private void FileQuery_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter) { e.Handled = true; RunFileAction("open"); }
        else if (ReferenceEquals(sender, FileQuery) && e.Key == VirtualKey.Down && FileResults.SelectedItem != null)
            FileResults.Focus(FocusState.Keyboard);
    }

    private void FileResults_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is FileHit hit && hit == FileResults.SelectedItem as FileHit)
            RunFileAction("open");
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e) => RunFileAction("open");
    private void LocateFile_Click(object sender, RoutedEventArgs e) => RunFileAction("locate");
    private void CopyPath_Click(object sender, RoutedEventArgs e) => RunFileAction("copy");

    private void RunFileAction(string action)
    {
        if (FileResults.SelectedItem is not FileHit hit) return;
        try
        {
            var path = hit.FullPath;
            if (action == "copy")
            {
                var data = new DataPackage();
                data.SetText(path);
                Clipboard.SetContent(data);
                FileStatus.Text = "已复制路径";
            }
            else if (!Path.Exists(path)) FileStatus.Text = "项目已移动或不可访问，请重建索引";
            else if (action == "locate") Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\"");
            else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { FileStatus.Text = ex.Message; }
    }
}
