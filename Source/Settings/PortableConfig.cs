using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace PromptHannis;

// PHC1 fixes the KDF parameters, salt, nonce and tag lengths for this file version.
// Only preferences belong here. Keep recordings, documents and the sync queue local.
internal sealed record PortableConfig(VoiceOptions Voice, double Opacity, bool Pinned)
{
    private static ReadOnlySpan<byte> Header => "PHC1"u8;
    private const int Offset = 4 + 16 + 12 + 16;
    public const int MaxBytes = 4 * 1024 * 1024;

    private static byte[] Derive(string password, ReadOnlySpan<byte> salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, 600_000, HashAlgorithmName.SHA256, 32);

    public byte[] Encrypt(string password)
    {
        Validate();
        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(this);
        byte[] key = Array.Empty<byte>();
        try
        {
            if (clear.Length > MaxBytes - Offset) throw new InvalidDataException();
            byte[] file = new byte[Offset + clear.Length];
            Header.CopyTo(file);
            RandomNumberGenerator.Fill(file.AsSpan(4, 28));
            key = Derive(password, file.AsSpan(4, 16));
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(file.AsSpan(20, 12), clear, file.AsSpan(Offset), file.AsSpan(32, 16), Header);
            return file;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static PortableConfig Decrypt(byte[] file, string password)
    {
        if (file.Length is <= Offset or > MaxBytes || !file.AsSpan().StartsWith(Header))
            throw new InvalidDataException();
        byte[] clear = new byte[file.Length - Offset];
        byte[] key = Derive(password, file.AsSpan(4, 16));
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(file.AsSpan(20, 12), file.AsSpan(Offset), file.AsSpan(32, 16), clear, Header);
            var config = JsonSerializer.Deserialize<PortableConfig>(clear) ?? throw new InvalidDataException();
            config.Validate();
            return config;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private void Validate()
    {
        if (Voice == null || Voice.Key == null || Voice.ChatKey == null ||
            Voice.Origin == null || Voice.ChatBase == null || Voice.Model == null ||
            Voice.Bitrate is not (0 or 24 or 32 or 48) || Voice.AutoCopy is < 0 or > 3 ||
            !double.IsFinite(Opacity) || Opacity is < 20 or > 100 ||
            !VoiceOptions.ValidStation(Voice.Origin, out var normalized) || normalized != Voice.Origin ||
            (Voice.Enabled && (Voice.Origin == "" || string.IsNullOrWhiteSpace(Voice.Key))) ||
            (Voice.Origin == "" && Voice.Key != "") || !Voice.ValidChat())
            throw new InvalidDataException();
    }
}
