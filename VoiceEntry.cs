using System;
using System.Security.Cryptography;
using System.Text;

namespace PromptHannis;

// The fingerprint protects manual edits. Only a displayed full transcript needs a restore point.
internal sealed record VoiceEntry(string FileName, int Start, int Length, string Digest, string[]? Clips = null,
                                  string? OriginalText = null, bool AddedBreak = false)
{
    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static string Prefix(string document) =>
        document.Length == 0 || document.EndsWith('\r') || document.EndsWith('\n')
            ? document : document + "\r";

    public static VoiceEntry At(string fileName, int start, string text) =>
        new(fileName, start, text.Length, Hash(text));

    public (string Prefix, string Text, string Suffix)? Restore(string document)
    {
        if (OriginalText == null || !Matches(document)) return null;
        int start = Start;
        if (AddedBreak && start > 0 && document[start - 1] == '\r') start--;
        return (document[..start], OriginalText, document[(Start + Length)..]);
    }

    public bool Matches(string document) =>
        Start >= 0 && Length > 0 && Start <= document.Length - Length &&
        Hash(document.Substring(Start, Length)) == Digest;
}
