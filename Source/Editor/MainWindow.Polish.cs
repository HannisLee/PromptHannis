using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PromptHannis;

public sealed partial class MainWindow
{
    private (string Before, string After, VoiceEntry? Entry)? _undo;


    private void Busy(bool busy)
    {
        Settings.IsEnabled = Mic.IsEnabled = NewMic.IsEnabled = !busy;
        CleanButton.IsEnabled = !busy;
    }

    private void RememberEntry(VoiceEntry? entry)
    {
        if (entry != null) entry = entry with { Clips = _clips.ToArray(), FileName = Path.GetFileName(_path) };
        _entry = entry;
        try { File.WriteAllText(EntryPath, JsonSerializer.Serialize(entry)); }
        catch { Status("录音位置保存失败"); }
    }

    private async void Polish_Click(object sender, RoutedEventArgs e)
    {
        if (_retry != null || _mic != null) return;
        string before = Editor.Text;
        int start = Editor.SelectionStart, length = Editor.SelectionLength;
        bool matches = _entry?.Matches(before) == true;
        if (length == 0)
        {
            if (!matches || _entry == null || before.AsSpan(_entry.Start).StartsWith("录音 · "))
            {
                Status("请先选中文字");
                return;
            }
            start = _entry.Start;
            length = _entry.Length;
        }
        using var request = new CancellationTokenSource();
        _retry = request;
        Busy(true);
        try
        {
            var options = VoiceOptions.Load();
            if (options.EffectiveChatKey.Length == 0) { Status("请填写润色 API Key"); return; }
            string response = await options.Polish(options.Clean, before.Substring(start, length), request.Token);
            if (request.IsCancellationRequested) return;
            if (Editor.Text != before) { Status("正文已变更，取消替换"); return; }
            if (response.Length == 0) { Status("润色无结果，已保留原文"); return; }
            string replacement = response.ReplaceLineEndings("\r");
            string after = before[..start] + replacement + before[(start + length)..];
            if (before == after) { Status("文字无变化"); return; }
            _undo = (before, after, _entry);
            UndoPolish.Visibility = Visibility.Visible;
            Editor.Text = after;
            Editor.SelectionStart = start + replacement.Length;
            if (matches && _entry != null)
            {
                int delta = replacement.Length - length;
                if (start >= _entry.Start && start + length <= _entry.Start + _entry.Length)
                    RememberEntry(VoiceEntry.At(_entry.FileName, _entry.Start, after.Substring(_entry.Start, _entry.Length + delta)));
                else if (start + length <= _entry.Start)
                    RememberEntry(_entry with { Start = _entry.Start + delta });
            }
            if (_entry != null && _entry.Matches(after) && start >= _entry.Start && start < _entry.Start + _entry.Length)
                SaveHistory(_clips[^1], "去语气词", after.Substring(_entry.Start, _entry.Length));
            TrackTranscript();
            Save();
            FollowText();
        }
        catch when (request.IsCancellationRequested) { }
        catch { Status("润色失败，请检查接口设置"); }
        finally
        {
            _retry = null;
            if (!request.IsCancellationRequested) Busy(false);
        }
    }

    private void UndoPolish_Click(object sender, RoutedEventArgs e)
    {
        if (_undo is { } undo && Editor.Text == undo.After)
        {
            Editor.Text = undo.Before;
            RememberEntry(undo.Entry);
            TrackTranscript();
            Save();
            FollowText();
        }
        else Status("正文已变更，无法撤销润色");
        ResetUndo();
    }

    private void ResetUndo()
    {
        _undo = null;
        UndoPolish.Visibility = Visibility.Collapsed;
    }

}
