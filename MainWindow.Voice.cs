using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NAudio.Wave;

namespace PromptHannis;

public sealed partial class MainWindow
{
    private static string Recordings => Path.Combine(SaveDir, "Recordings");
    private VoiceSettingsWindow? _settings;
    private WaveInEvent? _mic;
    private WaveFileWriter? _writer;
    private Dictation? _dictation;
    private string _path = "";
    private bool _closing, _writeError;
    private string _prefix = "";
    private VoiceEntry? _entry;
    private CancellationTokenSource? _retry;
    private static string EntryPath => Path.Combine(SaveDir, "last-recording.json");

    private void RestoreRecording()
    {
        if (!Directory.Exists(Recordings)) return;
        try
        {
            var last = new DirectoryInfo(Recordings).EnumerateFiles()
                .Where(f => f.Length > 46 && f.Extension is ".wav" or ".opus").MaxBy(f => f.Name);
            if (last == null) return;
            _path = last.FullName;
            _clips.Add(Path.GetFileNameWithoutExtension(_path));
            CleanButton.IsEnabled = RetryVoice.IsEnabled = true;
            if (File.Exists(EntryPath))
            {
                var saved = JsonSerializer.Deserialize<VoiceEntry>(File.ReadAllText(EntryPath));
                if (saved != null && Path.GetFileNameWithoutExtension(saved.FileName) == _clips[0])
                {
                    _entry = saved;
                    if (!Directory.Exists(TranscriptHistory.Folder) && saved.Matches(Editor.Text))
                    {
                        string prior = Editor.Text.Substring(saved.Start, saved.Length);
                        if (!prior.StartsWith("录音 · ")) SaveHistory(_clips[0], "上次转写", prior);
                    }
                    if (saved.Clips is { Length: > 0 } clips && clips[^1] == _clips[0])
                    {
                        _clips.Clear();
                        _clips.AddRange(clips);
                    }
                    RestoreComparison(saved);
                }
            }
        }
        catch { Status("无法恢复上次录音信息。"); }
    }

    private void RestoreComparison(VoiceEntry saved)
    {
        var full = TranscriptHistory.Read(_clips[^1], "完整转写");
        if (!string.IsNullOrWhiteSpace(full))
            _prepared = System.Threading.Tasks.Task.FromResult(full);

        // Older builds kept only a fingerprint. Reconstruct the original only if
        // the current range matches the archived full recognition exactly.
        if (saved.OriginalText == null && saved.Matches(Editor.Text)
            && Editor.Text.Substring(saved.Start, saved.Length) == full)
        {
            var parts = _clips.Select(stem => TranscriptHistory.Read(stem, "实时转写")).ToArray();
            if (parts.All(part => !string.IsNullOrWhiteSpace(part)))
            {
                var original = string.Join("\r", parts);
                if (original != full) _entry = saved with { OriginalText = original };
            }
        }
        UpdateRetryButton();
    }

    private void UpdateRetryButton()
    {
        bool restore = _entry?.OriginalText != null && _entry.Matches(Editor.Text);
        RetryVoice.Content = restore ? "恢复原文" : "重新转写";
        ToolTipService.SetToolTip(RetryVoice, restore ? "恢复切换前的文字" : "查看整段录音的转写结果");
    }

    private void ShowPreview(string text)
    {
        Editor.Text = text.Length == 0 ? _original : _prefix + text;
        FollowText();
    }

    private string _original = "";

    private void WriteTranscript(string prefix, string text, string suffix = "",
                                 string? originalText = null, bool addedBreak = false)
    {
        _linked = null;
        text = text.ReplaceLineEndings("\r");
        Editor.Text = prefix + text + suffix;
        if (suffix.Length == 0) FollowText();
        else Editor.SelectionStart = prefix.Length + text.Length;
        ResetUndo();
        RememberEntry(VoiceEntry.At(Path.GetFileName(_path), prefix.Length, text) with
        {
            OriginalText = originalText, AddedBreak = addedBreak
        });
        TrackTranscript();
        Save();
    }

    private async void RetryVoice_Click(object sender, RoutedEventArgs e)
    {
        if (_mic != null || _retry != null) return;
        using var retry = new CancellationTokenSource();
        _retry = retry;
        Busy(true);
        try
        {
            VoiceStatus.Visibility = Visibility.Collapsed;
            if (_entry?.Restore(Editor.Text) is { } original)
            {
                if (_prepared == null)
                    _prepared = System.Threading.Tasks.Task.FromResult(Editor.Text.Substring(_entry.Start, _entry.Length));
                WriteTranscript(original.Prefix, original.Text, original.Suffix);
                if (original.Text.Length == 0) _canAppend = false;
                return;
            }

            string text = _prepared == null ? "" : await _prepared;
            if (text.Length == 0 && !retry.IsCancellationRequested)
            {
                var options = VoiceOptions.Load();
                if (string.IsNullOrWhiteSpace(options.Key))
                {
                    Status("请先在语音设置中填写 API Key。");
                    return;
                }
                await _archiving;
                text = await FullText(options, _clips.ToArray(), retry.Token);
                if (!retry.IsCancellationRequested) SaveHistory(_clips[^1], "完整转写", text);
            }
            if (retry.IsCancellationRequested) return;
            if (text.Length == 0) { Status("未识别到语音，原文已保留。"); return; }
            string document = Editor.Text;
            if (_entry != null && _entry.Matches(document))
            {
                WriteTranscript(document[.._entry.Start], text, document[(_entry.Start + _entry.Length)..],
                                document.Substring(_entry.Start, _entry.Length));
            }
            else
            {
                string prefix = VoiceEntry.Prefix(document);
                WriteTranscript(prefix, text, originalText: "", addedBreak: prefix.Length != document.Length);
            }
            if (_archiving.IsCompleted && Path.GetExtension(_path) == ".wav" && !Editor.Text.Contains(_path))
                _archiving = Archive(_path, _recordOptions?.Bitrate ?? VoiceOptions.Load().Bitrate, null);
            _prepared = System.Threading.Tasks.Task.FromResult(text);
        }
        catch when (retry.IsCancellationRequested) { }
        catch (FileNotFoundException) { Status("找不到上次录音文件。"); }
        catch { Status("重新转写失败，原文已保留。"); }
        finally
        {
            _retry = null;
            if (!retry.IsCancellationRequested)
                Busy(false);
        }
    }

    internal static void OpenRecordings()
    {
        Directory.CreateDirectory(Recordings);
        Process.Start(new ProcessStartInfo(Recordings) { UseShellExecute = true });
    }

    private void SaveHistory(string stem, string kind, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            TranscriptHistory.Save(stem, kind, text);
            _cloud.Record(CloudPrompt.FromTranscript(stem, kind, text));
        }
        catch { if (!_lifetime.IsCancellationRequested) Status("转写历史保存失败，请检查目录权限。"); }
    }

    private void Status(string message)
    {
        VoiceStatus.Visibility = Visibility.Visible;
        VoiceStatus.Text = message;
        ToolTipService.SetToolTip(VoiceStatus, message);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (_settings == null)
        {
            VoiceOptions options;
            try { options = VoiceOptions.Load(); }
            catch
            {
                options = new("", "", false);
                Status("无法读取配置，请重新保存语音设置。");
            }
            _settings = new VoiceSettingsWindow(options, AppTitleBar.XamlRoot.RasterizationScale, _cloud, this);
            SetTopmost(false);
            _settings.Closed += (_, _) =>
            {
                _settings = null;
                SetTopmost(PinButton.IsChecked == true);
            };
        }
        _settings.Activate();
    }

    private void Mic_Click(object sender, RoutedEventArgs e)
    {
        if (_mic != null) { StopVoice(); return; }
        VoiceOptions options;
        try { options = VoiceOptions.Load(); }
        catch { Status("请重新保存语音设置。"); return; }
        try
        {
            Directory.CreateDirectory(Recordings);
            string path = Path.Combine(Recordings, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}.wav");
            _mic = new WaveInEvent { WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 50 };
            _writer = new WaveFileWriter(path, _mic.WaveFormat);
            _writeError = false;
            _dictation = options.Enabled ? new Dictation(options, ShowPreview, Status) : null;

            var queue = DispatcherQueue;
            _mic.DataAvailable += (_, args) =>
            {
                var frame = args.Buffer[..args.BytesRecorded];
                queue.TryEnqueue(() =>
                {
                    if (_writeError || _writer == null) return;
                    try
                    {
                        _writer.Write(frame, 0, frame.Length);
                        _dictation?.Feed(frame);
                    }
                    catch { _writeError = true; StopVoice(); }
                });
            };
            _mic.RecordingStopped += (_, args) => queue.TryEnqueue(() => FinishVoice(args.Exception));
            _mic.StartRecording();
            SavePromptEdit();
            _linked = null;
            BeginBatch(options, path);
            VoiceStatus.Visibility = Visibility.Collapsed;
            Editor.IsReadOnly = options.Enabled;
            ClearEditor.IsEnabled = !options.Enabled;
            CleanButton.IsEnabled = RetryVoice.IsEnabled = false;
            Settings.IsEnabled = false;
            MicIcon.Glyph = "\uE71A";
            MicIcon.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.IndianRed);
            ToolTipService.SetToolTip(Mic, "停止并保存");

        }
        catch
        {
            _mic?.Dispose();
            _mic = null;
            _writer?.Dispose();
            _writer = null;
            Status("录音启动失败，请检查麦克风权限和保存目录。");
        }
    }

    private void StopVoice()
    {
        if (!Mic.IsEnabled) return;
        Mic.IsEnabled = false;

        _mic?.StopRecording();
    }

    private async void FinishVoice(Exception? error)
    {
        Mic.IsEnabled = false;
        try
        {
            _mic?.Dispose();
            _writer?.Dispose();
            _writer = null;
            var options = _recordOptions!;
            string entry = "录音 · " + _path;
            if (_dictation != null)
            {
                _prepared = Prepare(options, _clips.ToArray());
                var (text, incomplete) = await _dictation.Finish();
                entry = _prefix[_batchStart..] + (text.Length > 0 ? text : entry);
                WriteTranscript(_prefix[.._batchStart], entry);
                SaveHistory(_clips[^1], "实时转写", text);
                TrackTranscript();
                _canAppend = text.Length > 0 && !incomplete && !_writeError && error == null;
                if (_canAppend)
                {
                    _archiving = Archive(_path, options.Bitrate, _prepared);
                    _ = AutoCopy(options, text, _clips[^1]);
                }
                else Status("未完整识别，可点击重新转写。");
            }
            else WriteTranscript(VoiceEntry.Prefix(Editor.Text), entry);
            if (_writeError || error != null) Status("录音中断，请检查录音文件。");
        }
        catch { Status("保存或转写失败，请检查录音文件。"); }
        finally
        {
            _writer = null;
            _mic = null;
            _dictation = null;
            _original = _prefix = "";
            Editor.IsReadOnly = false;
            ClearEditor.IsEnabled = true;
            CleanButton.IsEnabled = RetryVoice.IsEnabled = File.Exists(_path);
            MicIcon.Glyph = "\uE720";
            MicIcon.ClearValue(FontIcon.ForegroundProperty);
            ToolTipService.SetToolTip(Mic, "开始录音");
            Settings.IsEnabled = Mic.IsEnabled = true;
            if (_closing) Close();
        }
    }
}
