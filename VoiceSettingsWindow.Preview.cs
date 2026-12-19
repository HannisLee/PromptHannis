using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using NAudio.Wave;
using Windows.Foundation;

namespace PromptHannis;

public sealed partial class VoiceSettingsWindow
{
    private bool _active;
    private WaveInEvent? _preview;
    private readonly double[] _levels = new double[120];
    private int _signalFrames;

    private void StopPreview()
    {
        var previous = _preview;
        _preview = null;
        previous?.Dispose();
        Array.Clear(_levels);
        _signalFrames = 0;
        WaveShape.Points = new PointCollection();
    }

    private void UpdatePreview()
    {
        StopPreview();
        if (!_active || VoicePage.Visibility != Visibility.Visible || InputPicker.SelectedIndex < 0)
        {
            InputStatus.Text = "麦克风测试已暂停";
            return;
        }
        if (Microphones.Resolve(SelectedInput) is not int number)
        {
            InputStatus.Text = "麦克风未连接，请重新连接后刷新列表。";
            return;
        }

        try
        {
            var input = new WaveInEvent
            {
                DeviceNumber = number, WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 40
            };
            _preview = input;
            var queue = DispatcherQueue;
            input.DataAvailable += (_, e) =>
            {
                // Only peak levels reach the UI. The audio buffer belongs to WinMM.
                var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(
                    e.Buffer.AsSpan(0, e.BytesRecorded));
                int first = 0, second = 0;
                for (int i = 0; i < samples.Length; i++)
                {
                    int amplitude = Math.Abs((int)samples[i]);
                    if (i < samples.Length / 2) first = Math.Max(first, amplitude);
                    else second = Math.Max(second, amplitude);
                }
                queue.TryEnqueue(() =>
                {
                    if (_preview == input) DrawWave(first, second);
                });
            };
            input.RecordingStopped += (_, _) => queue.TryEnqueue(() =>
            {
                if (_preview != input) return;
                StopPreview();
                InputStatus.Text = "麦克风测试中断，请刷新列表后重试。";
            });
            InputStatus.Text = "正在连接麦克风…";
            input.StartRecording();
        }
        catch
        {
            StopPreview();
            InputStatus.Text = "无法打开麦克风，请检查权限或设备占用后刷新列表。";
        }
    }

    private void DrawWave(int first, int second)
    {
        // Show the last 2.4 seconds on a logarithmic scale, from -60 to 0 dBFS.
        static double Level(int peak) => Math.Clamp(1 + Math.Log10(Math.Max(1, peak) / 32768.0) / 3, 0, 1);
        Array.Copy(_levels, 2, _levels, 0, _levels.Length - 2);
        _levels[^2] = Level(first);
        _levels[^1] = Level(second);
        double step = WaveArea.ActualWidth / (_levels.Length - 1);
        double mid = WaveArea.ActualHeight / 2;
        var points = new PointCollection();
        for (int i = 0; i < _levels.Length; i++) points.Add(new Point(i * step, mid * (1 - _levels[i])));
        for (int i = _levels.Length - 1; i >= 0; i--) points.Add(new Point(i * step, mid * (1 + _levels[i])));
        WaveShape.Points = points;
        _signalFrames = Math.Max(first, second) >= 104 ? 20 : Math.Max(0, _signalFrames - 1);
        InputStatus.Text = _signalFrames > 0 ? "检测到声音 · 仅本机测试，不保存" : "请说话，观察波形变化 · 仅本机测试，不保存";
    }
}
