using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace PromptHannis;

internal static class RecordingStorage
{
    internal const long Limit = 50L * 1024 * 1024;

    // Compression changes modification times. The timestamp in the name is the recording time.
    internal static FileInfo[] List(string folder) => new DirectoryInfo(folder).EnumerateFiles()
        .Where(file => file.Extension is ".wav" or ".opus" &&
            DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "yyyyMMdd-HHmmss-fff",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        .OrderBy(file => file.Name, StringComparer.Ordinal).ToArray();

    internal static void Trim(string folder)
    {
        if (!Directory.Exists(folder)) return;
        var files = List(folder);
        long total = files.Sum(file => file.Length);
        foreach (var file in files)
        {
            if (total <= Limit) break;
            long size = file.Length;
            // Stop on a locked file instead of deleting newer recordings in its place.
            file.Delete();
            total -= size;
        }
    }
}
