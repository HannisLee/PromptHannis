using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace PromptHannis;

public sealed record TranscriptHistory(string Title, string Text)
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

    public static List<TranscriptHistory> Load()
    {
        var list = new List<TranscriptHistory>();
        if (!Directory.Exists(Folder)) return list;
        foreach (string file in Directory.EnumerateFiles(Folder, "*.txt").OrderDescending(StringComparer.Ordinal))
        {
            string[] fields = Path.GetFileNameWithoutExtension(file).Split('_', 2);
            if (fields.Length != 2 || !DateTime.TryParseExact(fields[0], Stamp,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            try
            {
                string body = File.ReadAllText(file);
                if (!string.IsNullOrWhiteSpace(body))
                    list.Add(new($"{date:yyyy-MM-dd HH:mm:ss}   ·   {fields[1]}", body));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return list;
    }

    public bool Matches(string query) => Title.Contains(query, StringComparison.OrdinalIgnoreCase)
        || Text.Contains(query, StringComparison.OrdinalIgnoreCase);

    public string Preview => Text[..Math.Min(90, Text.Length)].ReplaceLineEndings(" ");
}
