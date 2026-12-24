using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace PromptHannis;

// Feed 50 ms frames on the UI thread. Only the current sentence and pre-roll stay in memory.
internal sealed class Dictation(VoiceOptions options, Action<string> show, Action<string> status, VoiceLog log)
{
    private const int BytesPerSecond = 32000;
    private readonly Queue<byte[]> lead = new();
    private readonly MemoryStream sentence = new();
    private readonly SortedDictionary<int, string> pending = new();
    private CancellationTokenSource? preview;
    private Task commits = Task.CompletedTask;
    private int silence, lastPreview, index;
    private string committed = "";
    private bool failed;
    private long bytes;
    private int voiced, peak, queued;

    private static string Join(string left, string right) =>
        left.Length > 0 && right.Length > 0 && char.IsAsciiLetterOrDigit(left[^1]) && char.IsAsciiLetterOrDigit(right[0])
            ? left + " " + right : left + right;

    private void Display()
    {
        string text = committed;
        foreach (var fragment in pending.Values) text = Join(text, fragment);
        show(text);
        log.Add($"display chars={text.Length} incomplete={failed}");
        if (failed) status("实时识别不完整，停止后将完整转写");
    }

    public void Feed(byte[] frame)
    {
        double energy = 0;
        var samples = MemoryMarshal.Cast<byte, short>(frame);
        foreach (short s in samples) energy += (double)s * s;
        bool speech = energy > samples.Length * Math.Pow(32768 * 0.012, 2);
        bytes += frame.Length;
        if (speech) voiced++;
        peak = Math.Max(peak, (int)Math.Sqrt(energy / Math.Max(1, samples.Length)));
        if (bytes % (2 * BytesPerSecond) < frame.Length)
        {
            log.Add($"audio ms={bytes / 32} voicedFrames={voiced} peakRms={peak} preview={preview != null} queued={queued}");
            voiced = peak = 0;
        }
        if (sentence.Length == 0)
        {
            if (!speech)
            {
                lead.Enqueue(frame);
                if (lead.Count > 7) lead.Dequeue();
                return;
            }
            while (lead.TryDequeue(out var previous)) sentence.Write(previous);
        }
        sentence.Write(frame);
        silence = speech ? 0 : silence + frame.Length;
        if (silence >= BytesPerSecond * .75 || sentence.Length >= BytesPerSecond * 12)
            FinalizeSentence();
        else if (preview == null && sentence.Length >= BytesPerSecond * .45 &&
                 (lastPreview == 0 || sentence.Length - lastPreview >= BytesPerSecond * .9))
        {
            lastPreview = (int)sentence.Length;
            preview = new CancellationTokenSource();
            _ = Preview(index, Wav(), preview);
        }
    }

    private byte[] Wav()
    {
        using var output = new MemoryStream();
        using (var writer = new WaveFileWriter(output, new WaveFormat(16000, 16, 1)))
            writer.Write(sentence.GetBuffer(), 0, (int)sentence.Length);
        return output.ToArray();
    }

    private async Task Preview(int id, byte[] wav, CancellationTokenSource source)
    {
        string stage = $"preview sentence={id} audioMs={lastPreview / 32}";
        log.Add(stage + " start");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            string text = await options.Recognize(wav, source.Token);
            source.Token.ThrowIfCancellationRequested();
            log.Add($"{stage} elapsedMs={timer.ElapsedMilliseconds} chars={text.Length}");
            pending[id] = text;
            Display();
        }
        catch when (source.IsCancellationRequested) { log.Add($"{stage} cancelled elapsedMs={timer.ElapsedMilliseconds}"); }
        catch (Exception ex) { log.Error($"{stage} elapsedMs={timer.ElapsedMilliseconds}", ex); status("预览不可用，仍在录音"); }
        finally
        {
            if (preview == source) preview = null;
            source.Dispose();
        }
    }

    private void FinalizeSentence()
    {
        preview?.Cancel();
        preview = null;
        if (sentence.Length >= BytesPerSecond / 4)
        {
            queued++;
            log.Add($"enqueue sentence={index} audioMs={sentence.Length / 32} queued={queued}");
            commits = Commit(commits, index++, Wav());
        }
        sentence.SetLength(0);
        silence = lastPreview = 0;
    }

    private async Task Commit(Task previous, int id, byte[] wav)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await previous;
        string stage = $"commit sentence={id}";
        log.Add($"{stage} waitMs={timer.ElapsedMilliseconds}");
        timer.Restart();
        try
        {
            string text = await options.Recognize(wav, default);
            log.Add($"{stage} elapsedMs={timer.ElapsedMilliseconds} chars={text.Length}");
            committed = Join(committed, text);
        }
        catch (Exception ex) { log.Error($"{stage} elapsedMs={timer.ElapsedMilliseconds}", ex); failed = true; }
        queued--;
        pending.Remove(id);
        Display();
    }

    public async Task<(string Text, bool Incomplete)> Finish()
    {
        log.Add($"finish audioMs={bytes / 32} queued={queued}");
        FinalizeSentence();
        await commits;
        log.Add($"realtime complete chars={committed.Length} incomplete={failed}");
        return (committed, failed);
    }
}
