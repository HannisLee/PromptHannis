using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

namespace PromptHannis;

public sealed record CloudPrompt(string Id, string Content, string RawContent, string PolishedContent,
    string GroupId, bool Favorite, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    private static readonly Dictionary<string, string> Types = new()
    {
        ["实时转写"] = "live", ["完整转写"] = "full", ["去语气词"] = "clean", ["上次转写"] = "prior"
    };

    public static string LocalId(string stem, string kind) => $"prompt_{Types[kind]}_{stem.Replace("-", "")}";

    public static CloudPrompt FromTranscript(string stem, string kind, string text, DateTimeOffset? modified = null)
    {
        var created = DateTimeOffset.ParseExact(stem, "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal).ToUniversalTime();
        var raw = kind == "去语气词" ? TranscriptHistory.Read(stem, "完整转写") ??
            TranscriptHistory.Read(stem, "实时转写") ?? text : text;
        return new(LocalId(stem, kind), text, raw, kind == "去语气词" ? text : "", "", false,
            created, modified ?? DateTimeOffset.UtcNow);
    }

    public static IEnumerable<CloudPrompt> Legacy()
    {
        if (!Directory.Exists(TranscriptHistory.Folder)) yield break;
        foreach (string path in Directory.EnumerateFiles(TranscriptHistory.Folder, "*.txt"))
        {
            string[] fields = Path.GetFileNameWithoutExtension(path).Split('_', 2);
            if (fields.Length != 2 || !Types.ContainsKey(fields[1]) ||
                !DateTime.TryParseExact(fields[0], "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out _)) continue;
            var text = File.ReadAllText(path);
            if (!string.IsNullOrWhiteSpace(text))
                yield return FromTranscript(fields[0], fields[1], text, File.GetLastWriteTimeUtc(path));
        }
    }

    [JsonIgnore] public string Kind => Types.FirstOrDefault(pair =>
        Id.StartsWith("prompt_" + pair.Value + "_", StringComparison.Ordinal)).Key ?? "";
    [JsonIgnore] public bool IsProjectPrompt => Kind.Length != 0 &&
        DateTime.TryParseExact(Id.AsSpan(Id.LastIndexOf('_') + 1), "yyyyMMddHHmmssfff",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out _) && Id.Count(c => c == '_') == 2;
    [JsonIgnore] public string Timestamp => UpdatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    [JsonIgnore] public string Title => Timestamp + "   ·   " + Kind;
    [JsonIgnore] public string Preview => Content.Trim().ReplaceLineEndings(" ");
    public bool Matches(string query) => Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Content.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        (RawContent?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
}
