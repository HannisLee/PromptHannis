using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NAudio.Wave;

namespace PromptHannis;

public sealed partial class MainWindow
{
    internal static string Recordings => Path.Combine(SaveDir, "Recordings");
    private VoiceSettingsWindow? _settings;
    private WaveInEvent? _mic;
    private string _path = "";
    private bool _closing;
    private bool _stopping;
    private string _prefix = "";
    private VoiceEntry? _entry;
    private CancellationTokenSource? _retry;
    private static string EntryPath => Path.Combine(SaveDir, "last-recording.json");

    private void ClearDraft()
    {
        _paste.Cancel();
        SavePromptEdit();
        _linked = null;
        _prepared = null;
        _entry = null;
        _canAppend = false;
        _clips.Clear();
        ResetUndo();
        Editor.Text = string.Empty;
    }

    private void RestoreRecording()
    {
        if (!Directory.Exists(Recordings)) return;
        try
        {
            TrimRecordings();
            var last = RecordingStorage.List(Recordings).LastOrDefault(f => f.Length > 46);
            if (last == null) return;
            _path = last.FullName;
            _clips.Add(Path.GetFileNameWithoutExtension(_path));
            CleanButton.IsEnabled = true;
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
                }
            }
        }
        catch { Status("上次录音信息恢复失败"); }
    }

    private void TrimRecordings()
    {
        try { RecordingStorage.Trim(Recordings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status("录音清理未完成，下次自动重试");
        }
        if (_clips.Any(stem => !File.Exists(ResolveClip(stem)))) _canAppend = false;
    }

    private void ShowPreview(string text)
    {
        Editor.Text = text.Length == 0 ? _original : _prefix + text;
        FollowText();
    }

    private string _original = "";

    private void WriteTranscript(string prefix, string text, string suffix = "")
    {
        _linked = null;
        text = text.ReplaceLineEndings("\r");
        Editor.Text = prefix + text + suffix;
        if (suffix.Length == 0) FollowText();
        else Editor.SelectionStart = prefix.Length + text.Length;
        ResetUndo();
        RememberEntry(VoiceEntry.At(Path.GetFileName(_path), prefix.Length, text));
        TrackTranscript();
        Save();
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
        catch { if (!_lifetime.IsCancellationRequested) Status("转写历史保存失败，请检查目录权限"); }
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => ShowSettings();

    private void ShowSettings(bool files = false)
    {
        if (_settings == null)
        {
            VoiceOptions options;
            try { options = VoiceOptions.Load(); }
            catch
            {
                options = new("", "", false);
                Status("配置读取失败，请重新保存");
            }
            _settings = new VoiceSettingsWindow(options, GetDpiForWindow(_hwnd) / 96.0, _cloud, this);
            _settings.Activated += (sender, args) =>
            {
                bool active = args.WindowActivationState != WindowActivationState.Deactivated;
                if (_settings == null || _settingsActive == active) return;
                _settingsActive = active;
                ApplyTopmost();
                // Unpinning leaves the editor above other normal windows.
                if (active) ((Window)sender).AppWindow.MoveInZOrderAtTop();
            };
            _settings.Closed += (_, _) =>
            {
                _settings = null;
                _settingsActive = false;
                ApplyTopmost();
            };
        }
        if (_settings.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        _settings.Activate();
        if (files) _settings.ShowFiles();
    }

    private void NewMic_Click(object sender, RoutedEventArgs e) => ToggleVoice(clearFirst: true);

    private void Mic_Click(object sender, RoutedEventArgs e) => ToggleVoice(clearFirst: false);

    private void ToggleVoice(bool clearFirst)
    {
        if (_mic != null) { StopVoice(); return; }
        _paste.Cancel();
        _copyVersion++;
        VoiceOptions options;
        var log = new VoiceLog();
        try { options = VoiceOptions.Load(); }
        catch (Exception ex) { log.Error("config", ex); Status("请重新保存语音设置"); return; }
        try
        {
            log.Add($"start enabled={options.Enabled} new={clearFirst}");
            if (Microphones.Resolve(options.InputDevice) is not int number)
            {
                log.Add("device unavailable");
                Status("麦克风未连接，请在设置中切换");
                return;
            }
            var mic = _mic = new WaveInEvent { DeviceNumber = number, WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 50 };
            var pending = new RecordingStart(mic.WaveFormat.AverageBytesPerSecond);
            WaveFileWriter? writer = null;
            Dictation? dictation = null;
            bool writeError = false;
            var queue = DispatcherQueue;
            mic.DataAvailable += (_, args) =>
            {
                var frame = args.Buffer[..args.BytesRecorded];
                queue.TryEnqueue(() =>
                {
                    if (writeError || _mic != mic) return;
                    try
                    {
                        if (writer == null)
                        {
                            if (!pending.Push(frame)) return;
                            Directory.CreateDirectory(Recordings);
                            string path = Path.Combine(Recordings, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}.wav");
                            SavePromptEdit();
                            writer = new WaveFileWriter(path, mic.WaveFormat);
                            _linked = null;
                            BeginBatch(options, path);
                            log.Add("buffer ready");
                            if (options.Enabled) dictation = new Dictation(options, ShowPreview, Status, log);
                            foreach (var buffered in pending.Drain()) WriteFrame(buffered);
                        }
                        else WriteFrame(frame);

                        void WriteFrame(byte[] data)
                        {
                            writer.Write(data, 0, data.Length);
                            dictation?.Feed(data);
                        }
                    }
                    catch (Exception ex) { log.Error("frame", ex); writeError = true; StopVoice(); }
                });
            };
            mic.RecordingStopped += (_, args) => queue.TryEnqueue(() =>
            {
                log.Add($"stopped buffered={writer != null}");
                if (args.Exception != null) log.Error("capture", args.Exception);
                if (_mic == mic) FinishVoice(writer, dictation, writeError || args.Exception != null, log);
            });
            mic.StartRecording();
            if (clearFirst) ClearDraft();
            _stopping = false;
            StatusFade.Stop();
            Editor.IsReadOnly = options.Enabled;
            ClearEditor.IsEnabled = !options.Enabled;
            CleanButton.IsEnabled = false;
            Settings.IsEnabled = false;
            var stopBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.IndianRed);
            if (clearFirst)
            {
                Mic.IsEnabled = false;
                NewMicIcon.Glyph = "\uE71A";
                NewMicIcon.Foreground = stopBrush;
                NewMicText.Text = "停止";
                ToolTipService.SetToolTip(NewMic, "停止并保存");
            }
            else
            {
                NewMic.IsEnabled = false;
                MicIcon.Glyph = "\uE71A";
                MicIcon.Foreground = stopBrush;
                MicText.Text = "停止";
                ToolTipService.SetToolTip(Mic, "停止并保存");
            }
        }
        catch (Exception ex)
        {
            log.Error("start", ex);
            _mic?.Dispose();
            _mic = null;
            Status("录音失败，请检查麦克风权限和目录");
        }
    }

    private void ResetMicButtons()
    {
        NewMicIcon.Glyph = "\uE720";
        NewMicIcon.ClearValue(FontIcon.ForegroundProperty);
        NewMicText.Text = "新录";
        ToolTipService.SetToolTip(NewMic, "清空正文并开始新录音");

        MicIcon.Glyph = "\uE720";
        MicIcon.ClearValue(FontIcon.ForegroundProperty);
        MicText.Text = "增量";
        ToolTipService.SetToolTip(Mic, "在当前正文后增量录音");
    }

    private void StopVoice()
    {
        if (_mic == null || _stopping) return;
        _stopping = true;
        Mic.IsEnabled = NewMic.IsEnabled = false;

        _mic.StopRecording();
    }

    private async void FinishVoice(WaveFileWriter? writer, Dictation? dictation, bool interrupted, VoiceLog log)
    {
        Mic.IsEnabled = NewMic.IsEnabled = false;
        Func<Task>? pendingApply = null;
        try
        {
            _mic?.Dispose();
            if (writer == null)
            {
                Status(interrupted ? "录音失败，请检查麦克风和目录" : "录音太短，请多说一会儿");
                return;
            }
            writer.Dispose();
            var options = _recordOptions!;
            if (!interrupted) Status("录音已保存");
            string entry = "录音 · " + _path;
            if (dictation != null)
            {
                var clips = _clips.ToArray();
                string stem = clips[^1];
                var prepared = Prepare(options, clips, log);
                _prepared = prepared;
                var (text, incomplete) = await dictation.Finish();
                entry = _prefix[_batchStart..] + (text.Length > 0 ? text : entry);
                WriteTranscript(_prefix[.._batchStart], entry);
                var expected = _entry;
                SaveHistory(stem, "实时转写", text);
                TrackTranscript();
                _canAppend = text.Length > 0 && !incomplete && !interrupted;
                _autoCopySeq = GetClipboardSequenceNumber();
                if (_canAppend)
                {
                    _archiving = Archive(_path, options.Bitrate, prepared);
                    _ = AutoCopy(options, text, stem, _autoCopySeq);
                }
                else Status("实时识别不完整，等待完整转写");
                if (expected != null)
                {
                    bool realtimeOk = _canAppend;
                    pendingApply = () => ApplyPrepared(options, prepared, expected, stem, interrupted, realtimeOk);
                }
            }
            else WriteTranscript(VoiceEntry.Prefix(Editor.Text), entry);
            if (interrupted) Status("录音中断，请检查文件");
        }
        catch (Exception ex) { log.Error("finish", ex); Status("保存或转写失败，请检查录音"); }
        finally
        {
            _mic = null;
            _stopping = false;
            _original = _prefix = "";
            Editor.IsReadOnly = false;
            ClearEditor.IsEnabled = true;
            CleanButton.IsEnabled = File.Exists(_path);
            ResetMicButtons();
            Settings.IsEnabled = Mic.IsEnabled = NewMic.IsEnabled = true;
            if (_closing) Close();
            else _ = FinishArchive(pendingApply);
        }
    }

    private async Task FinishArchive(Func<Task>? pendingApply)
    {
        if (pendingApply != null) await pendingApply();
        else if (_prepared != null) await _prepared;
        await _archiving;
        await _files.WaitAsync();
        try
        {
            // A newer batch owns cleanup if it started while this one was transcribing.
            if (_lifetime.IsCancellationRequested || _mic != null || _prepared?.IsCompleted == false ||
                !_archiving.IsCompleted) return;
            TrimRecordings();
            if (!File.Exists(_path)) CleanButton.IsEnabled = false;
        }
        finally { _files.Release(); }
    }
}
