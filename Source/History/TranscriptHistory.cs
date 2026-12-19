using System;
using System.Globalization;
using System.IO;

namespace PromptHannis;

internal static class TranscriptHistory
{
    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromptHannis", "Transcripts");

    private const string Stamp = "yyyyMMdd-HHmmss-fff";

    public static void Save(string stem, string kind, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!DateTime.TryParseExact(stem, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new InvalidDataException();
        Directory.CreateDirectory(Folder);
        string path = Path.Combine(Folder, $"{stem}_{kind}.txt");
        text = text.ReplaceLineEndings(Environment.NewLine);
        if (File.Exists(path) && File.ReadAllText(path) == text) return;
        string temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, true);
    }

    public static string? Read(string stem, string kind)
    {
        if (!DateTime.TryParseExact(stem, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return null;
        var path = Path.Combine(Folder, $"{stem}_{kind}.txt");
        return File.Exists(path) ? File.ReadAllText(path).ReplaceLineEndings("\r") : null;
    }
}
