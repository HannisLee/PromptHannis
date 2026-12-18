using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NAudio.Wave;

namespace PromptHannis;

public sealed partial class MainWindow
{
    // Only consecutive, unchanged recordings in this session may be combined automatically.
    private readonly List<string> _clips = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _files = new(1);
    private Task<string>? _prepared;
    private Task _archiving = Task.CompletedTask;
    private VoiceOptions? _recordOptions;
    private int _batchStart;
    private bool _canAppend;
    private ScrollViewer? _editorScroll;

    private void FollowText()
    {
        Editor.SelectionStart = Editor.Text.Length;
        Editor.LayoutUpdated -= ScrollAfterLayout;
        Editor.LayoutUpdated += ScrollAfterLayout;
        Editor.InvalidateMeasure();
    }

    private void ScrollAfterLayout(object? sender, object e)
    {
        Editor.LayoutUpdated -= ScrollAfterLayout;
        _editorScroll ??= FindScroll(Editor);
        _editorScroll?.ChangeView(null, _editorScroll.ScrollableHeight, null, true);
    }

    private static ScrollViewer? FindScroll(DependencyObject root)
    {
        if (root is ScrollViewer scroll) return scroll;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindScroll(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }

    private void BeginBatch(VoiceOptions options, string path)
    {
        _prepared = null;
        if (_recordOptions?.Origin != options.Origin) _canAppend = false;
        _recordOptions = options;
        _archiving = Task.CompletedTask;
        _original = Editor.Text;
        _prefix = VoiceEntry.Prefix(_original);
        if (options.Enabled && _canAppend && _entry != null && _entry.Matches(_original)
            && _entry.Start + _entry.Length == _original.Length)
            _batchStart = _entry.Start;
        else
        {
            _clips.Clear();
            _batchStart = _prefix.Length;
        }
        _canAppend = false;
        _clips.Add(Path.GetFileNameWithoutExtension(path));
        _path = path;
        _entry = null;
        UpdateRetryButton();
    }

    private static string ResolveClip(string stem)
    {
        if (stem.Length == 0 || stem.Any(c => !char.IsAsciiDigit(c) && c != '-'))
            throw new InvalidDataException();
        string wav = Path.Combine(Recordings, stem + ".wav");
        return File.Exists(wav) ? wav : Path.ChangeExtension(wav, ".opus");
    }

    private async Task<string> FullText(VoiceOptions options, string[] clips, CancellationToken token)
    {
        string? temp = null;
        try
        {
            string path;
            await _files.WaitAsync(token);
            try
            {
                path = ResolveClip(clips[^1]);
                if (clips.Length > 1 || Path.GetExtension(path) == ".opus")
                {
                    temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".wav");
                    await Task.Run(() => VoiceArchive.Combine(clips.Select(ResolveClip), temp, token), token);
                    path = temp;
                }
            }
            finally { _files.Release(); }
            return await options.RecognizeFile(path, token);
        }
        finally { if (temp != null) File.Delete(temp); }
    }

    private async Task<string> Prepare(VoiceOptions options, string[] clips)
    {
        try
        {
            string text = await FullText(options, clips, _lifetime.Token);
            SaveHistory(clips[^1], "完整转写", text);
            return text;
        }
        catch { return ""; } // A manual click can retry a failed prefetch.
    }

    private async Task Archive(string source, int rate, Task<string>? pending)
    {
        if (rate == 0 || Path.GetExtension(source) != ".wav") return;
        if (pending != null) await pending;
        if (_lifetime.IsCancellationRequested) return;
        await _files.WaitAsync();
        try
        {
            string compressed = await Task.Run(() => VoiceArchive.Compress(source, rate));
            if (compressed == source || _path != source || _lifetime.IsCancellationRequested) return;
            _path = compressed;
            if (_entry != null) RememberEntry(_entry);
        }
        catch
        {
            if (_path == source && !_lifetime.IsCancellationRequested) Status("压缩失败，已保留 WAV。");
        }
        finally { _files.Release(); }
    }

    private async Task AutoCopy(VoiceOptions options, string text, string stem)
    {
        if (options.AutoCopy == 0 || string.IsNullOrWhiteSpace(text)) return;
        uint sequence = GetClipboardSequenceNumber();
        try
        {
            if (options.AutoCopy is 2 or 3)
                text = await options.Polish(options.AutoCopy == 2 ? options.Clean : options.Brief, text, _lifetime.Token);
            if (!_lifetime.IsCancellationRequested && _clips[^1] == stem && text.Length > 0
                && GetClipboardSequenceNumber() == sequence) CopyText(text);
        }
        catch { if (!_lifetime.IsCancellationRequested && _clips[^1] == stem) Status("自动复制失败，请检查润色设置。"); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
}
