using System;
using System.IO;
using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
using NAudio.Wave;

namespace PromptHannis;

internal static class VoiceArchive
{
    // Verify every packet before replacing the original. A failed conversion leaves the WAV intact.
    public static string Compress(string path, int kbps)
    {
        if (kbps is not (24 or 32 or 48) || Path.GetExtension(path) != ".wav") return path;
        var target = Path.ChangeExtension(path, ".opus");
        var temp = target + ".tmp";
        try
        {
            long samples;
            using (var input = new WaveFileReader(path))
            using (var output = File.Create(temp))
            using (var encoder = OpusCodecFactory.CreateEncoder(16000, 1, OpusApplication.OPUS_APPLICATION_AUDIO))
            {
                samples = input.Length / 2;
                encoder.Bitrate = kbps * 1000;
                var writer = new OpusOggWriteStream(encoder, output, null, 16000);
                var bytes = new byte[32000];
                var pcm = new short[16000];
                int read;
                while ((read = input.Read(bytes, 0, bytes.Length)) > 0)
                {
                    Buffer.BlockCopy(bytes, 0, pcm, 0, read);
                    writer.WriteSamples(pcm, 0, read / 2);
                }
                // Include the encoder lookahead even when the input ends on a frame boundary.
                writer.WriteSamples(new short[320], 0, 320);
                writer.Finish();
            }
            if (new FileInfo(temp).Length >= new FileInfo(path).Length) return path;
            long actual = Decode(temp, null);
            if (actual < samples || actual > samples + 1600) throw new InvalidDataException();
            File.Move(temp, target);
            File.Delete(path);
            return target;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static long Decode(string path, WaveFileWriter? output)
    {
        using var input = File.OpenRead(path);
        using var decoder = OpusCodecFactory.CreateDecoder(16000, 1);
        var reader = new OpusOggReadStream(decoder, input);
        long samples = 0;
        while (reader.HasNextPacket)
        {
            var frame = reader.DecodeNextPacket();
            if (frame == null) break; // End-of-stream marker
            output?.WriteSamples(frame, 0, frame.Length);
            samples += frame.Length;
        }
        if (!string.IsNullOrEmpty(reader.LastError) || samples == 0) throw new InvalidDataException();
        return samples;
    }

    public static void Combine(System.Collections.Generic.IEnumerable<string> paths, string wav,
                               System.Threading.CancellationToken token)
    {
        using var writer = new WaveFileWriter(wav, new WaveFormat(16000, 16, 1));
        var buffer = new byte[32000];
        foreach (string path in paths)
        {
            token.ThrowIfCancellationRequested();
            if (Path.GetExtension(path) == ".opus")
                Decode(path, writer);
            else
            {
                using var input = new WaveFileReader(path);
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    writer.Write(buffer, 0, read);
                }
            }
        }
    }
}
