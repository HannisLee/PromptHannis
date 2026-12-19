using System.Collections.Generic;

namespace PromptHannis;

// Keep the first half second in memory until this is a real recording.
internal sealed class RecordingStart(int bytesPerSecond)
{
    private readonly Queue<byte[]> _frames = new();
    private int _bytes;

    public bool Push(byte[] frame)
    {
        _frames.Enqueue(frame);
        _bytes += frame.Length;
        return _bytes >= bytesPerSecond / 2;
    }

    public IEnumerable<byte[]> Drain()
    {
        while (_frames.TryDequeue(out var frame)) yield return frame;
    }
}
