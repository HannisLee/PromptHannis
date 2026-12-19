using System;
using System.Security.Cryptography;
using System.Text;

namespace PromptHannis;

// The fingerprint protects manual edits before background full transcription replaces the range.
internal sealed record VoiceEntry(string FileName, int Start, int Length, string Digest, string[]? Clips = null)
{
    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static string Prefix(string document) =>
        document.Length == 0 || document.EndsWith('\r') || document.EndsWith('\n')
            ? document : document + "\r";

    public static VoiceEntry At(string fileName, int start, string text) =>
        new(fileName, start, text.Length, Hash(text));

    public bool Matches(string document) =>
        Start >= 0 && Length > 0 && Start <= document.Length - Length &&
        Hash(document.Substring(Start, Length)) == Digest;
}
