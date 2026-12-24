using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace PromptHannis;

internal sealed class VoiceLog
{
    internal static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromptHannis", "Logs");
    private static readonly Channel<string> Lines = Channel.CreateBounded<string>(1024);
    private static readonly Task Writer = Task.Run(WriteLoop);
    private readonly string session = Guid.NewGuid().ToString("N")[..12];
    private readonly Stopwatch clock = Stopwatch.StartNew();

    internal void Add(string message)
    {
        Lines.Writer.TryWrite($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {session} +{clock.ElapsedMilliseconds}ms {message}\n");
    }

    internal void Error(string stage, Exception ex)
    {
        string detail = ex switch
        {
            HttpRequestException http => $"http={(int?)http.StatusCode} network={http.HttpRequestError}",
            OperationCanceledException => "timeout_or_cancelled",
            _ => $"code={ex.HResult:X8}"
        };
        Add($"{stage} error={ex.GetType().Name} {detail}");
    }

    internal static void Close()
    {
        Lines.Writer.TryComplete();
        Writer.Wait(500);
    }

    private static async Task WriteLoop()
    {
        string path = Path.Combine(Folder, "voice.log");
        await foreach (string line in Lines.Reader.ReadAllAsync())
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var file = new FileInfo(path);
                if (file.Exists && file.Length >= 2 * 1024 * 1024)
                {
                    for (int i = 4; i >= 1; i--)
                    {
                        string from = i == 1 ? path : $"{path}.{i - 1}";
                        if (File.Exists(from)) File.Move(from, $"{path}.{i}", true);
                    }
                }
                File.AppendAllText(path, line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Diagnostics must never interrupt recording.
            }
        }
    }
}
