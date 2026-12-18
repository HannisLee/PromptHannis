using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace PromptHannis;

// Feed 50 ms frames on the UI thread. Only the current sentence and pre-roll stay in memory.
internal sealed class Dictation(VoiceOptions options, Action<string> show, Action<string> status)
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

    private static string Join(string left, string right) =>
        left.Length > 0 && right.Length > 0 && char.IsAsciiLetterOrDigit(left[^1]) && char.IsAsciiLetterOrDigit(right[0])
            ? left + " " + right : left + right;

    private void Display()
    {
        string text = committed;
        foreach (var fragment in pending.Values) text = Join(text, fragment);
        show(text);
        if (failed) status("部分文字未识别，可点击重新转写。");
    }

    public void Feed(byte[] frame)
    {
        double energy = 0;
        var samples = MemoryMarshal.Cast<byte, short>(frame);
        foreach (short s in samples) energy += (double)s * s;
        bool speech = energy > samples.Length * Math.Pow(32768 * 0.012, 2);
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
        try
        {
            string text = await options.Recognize(wav, source.Token);
            if (!source.IsCancellationRequested) { pending[id] = text; Display(); }
        }
        catch when (source.IsCancellationRequested) { }
        catch { status("预览暂不可用，继续录音中"); }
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
            commits = Commit(commits, index++, Wav());
        sentence.SetLength(0);
        silence = lastPreview = 0;
    }

    private async Task Commit(Task previous, int id, byte[] wav)
    {
        await previous;
        try { committed = Join(committed, await options.Recognize(wav, default)); }
        catch { failed = true; }
        pending.Remove(id);
        Display();
    }

    public async Task<(string Text, bool Incomplete)> Finish()
    {
        FinalizeSentence();
        await commits;
        return (committed, failed);
    }
}
