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
        _pasteAllowed = options.ClickPaste;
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

    private async Task<string> Prepare(VoiceOptions options, string[] clips, VoiceLog log)
    {
        log.Add($"full start clips={clips.Length}");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            string text = await FullText(options, clips, _lifetime.Token);
            log.Add($"full elapsedMs={timer.ElapsedMilliseconds} chars={text.Length}");
            SaveHistory(clips[^1], "完整转写", text);
            return text;
        }
        catch (Exception ex) { log.Error($"full elapsedMs={timer.ElapsedMilliseconds}", ex); return ""; }
    }

    private async Task ApplyPrepared(VoiceOptions options, Task<string> prepared, VoiceEntry expected,
                                     string stem, bool interrupted, bool realtimeOk)
    {
        string text = await prepared;
        if (_lifetime.IsCancellationRequested || _mic != null || _retry != null || _prepared != prepared) return;
        if (_clips.Count == 0 || _clips[^1] != stem) return;
        string document = Editor.Text;
        if (_entry == null || _entry.Start != expected.Start || _entry.Length != expected.Length
            || _entry.Digest != expected.Digest || !_entry.Matches(document)) return;
        if (text.Length == 0)
        {
            if (!realtimeOk) Status("完整转写失败，已保留当前内容");
            return;
        }

        string normalized = text.ReplaceLineEndings("\r");
        string current = document.Substring(_entry.Start, _entry.Length);
        if (normalized != current)
        {
            int caret = Editor.SelectionStart;
            int end = _entry.Start + _entry.Length;
            string prefix = document[.._entry.Start];
            string suffix = document[end..];
            WriteTranscript(prefix, normalized, suffix);
            if (suffix.Length > 0 && caret >= end)
                Editor.SelectionStart = caret + (normalized.Length - current.Length);
            Status("已更新完整转写");
            _ = AutoCopy(options, text, stem, _autoCopySeq);
        }
        else if (!realtimeOk)
        {
            _ = AutoCopy(options, text, stem, _autoCopySeq);
        }

        if (!interrupted) _canAppend = true;
        if (_archiving.IsCompleted && Path.GetExtension(_path) == ".wav" && !Editor.Text.Contains(_path))
            _archiving = Archive(_path, _recordOptions?.Bitrate ?? options.Bitrate, null);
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
            if (_path == source && !_lifetime.IsCancellationRequested) Status("压缩失败，已保留 WAV");
        }
        finally { _files.Release(); }
    }

    private readonly DoubleClickPaste _paste = new();
    private bool _pasteAllowed;
    private int _copyVersion;
    private uint _autoCopySeq;

    private async Task AutoCopy(VoiceOptions options, string text, string stem, uint expectedSeq)
    {
        // A background replacement can supersede the realtime copy while its polish request is pending.
        int version = ++_copyVersion;
        bool Current() => version == _copyVersion && !_lifetime.IsCancellationRequested
            && _clips.Count > 0 && _clips[^1] == stem;
        if (options.AutoCopy == 0 || string.IsNullOrWhiteSpace(text)) return;
        if (GetClipboardSequenceNumber() != expectedSeq) return;
        try
        {
            if (options.AutoCopy is 2 or 3)
                text = await options.Polish(options.AutoCopy == 2 ? options.Clean : options.Brief, text, _lifetime.Token);
            if (Current() && text.Length > 0 && GetClipboardSequenceNumber() == expectedSeq)
            {
                CopyText(text);
                _autoCopySeq = GetClipboardSequenceNumber();
                if (_pasteAllowed) _paste.Arm(stem, _autoCopySeq, options.PasteSeconds);
            }
        }
        catch { if (Current()) Status("复制失败，请检查润色设置"); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
}
