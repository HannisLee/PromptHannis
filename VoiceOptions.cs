using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PromptHannis;

internal sealed partial record VoiceOptions(string Origin, string Key, bool Enabled)
{
    public Microphone? InputDevice { get; init; }

    private static readonly string FileName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromptHannis", "voice.dat");

    public static VoiceOptions Load() => File.Exists(FileName)
        ? JsonSerializer.Deserialize<VoiceOptions>(ProtectedData.Unprotect(
            File.ReadAllBytes(FileName), null, DataProtectionScope.CurrentUser)) ?? throw new InvalidDataException()
        : new("", "", false);

    public static bool ValidStation(string address, out string origin)
    {
        origin = "";
        if (address.Length == 0) return true;
        if (!ValidUrl(address, out var uri) ||
            uri!.AbsolutePath.TrimEnd('/') is not ("" or "/settings/relay" or "/relay/v1" or "/relay/asr/realtime"))
            return false;
        origin = uri.GetLeftPart(UriPartial.Authority);
        return true;
    }

    private static bool ValidUrl(string address, out Uri? uri) =>
        Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.Scheme is "http" or "https"
        && uri.Host.Length > 0 && uri.UserInfo == "" && uri.Query == "" && uri.Fragment == "";

    public bool ValidChat() => !string.IsNullOrWhiteSpace(Clean) && !string.IsNullOrWhiteSpace(Brief) &&
        (ChatBase == "" ? ChatKey == "" : ValidUrl(ChatBase, out _) && !string.IsNullOrWhiteSpace(Model));

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        File.WriteAllBytes(FileName + ".tmp", ProtectedData.Protect(
            JsonSerializer.SerializeToUtf8Bytes(this), null, DataProtectionScope.CurrentUser));
        File.Move(FileName + ".tmp", FileName, true);
    }

    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(60) };

    private async Task<JsonElement> Send(string path, HttpContent? body, CancellationToken token, string? chatKey = null)
    {
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, chatKey == null ? Origin + path : path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", chatKey ?? Key);
        request.Content = body;
        using var response = await Client.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(token);
    }

    public async Task<bool> Check()
    {
        var result = await Send("/relay/asr/health", null, default);
        return result.TryGetProperty("ok", out var ok) && ok.GetBoolean()
            && (!result.TryGetProperty("enabled", out var enabled) || enabled.GetBoolean());
    }

    public async Task<string> Recognize(byte[] wav, CancellationToken token)
    {
        using var audio = new ByteArrayContent(wav);
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        var result = await Send("/relay/asr/realtime", audio, token);
        return result.GetProperty("text").GetString()?.Trim() ?? "";
    }

    public async Task<string> RecognizeFile(string path, CancellationToken token = default)
    {
        using var audio = new StreamContent(File.OpenRead(path));
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        using var form = new MultipartFormDataContent
        {
            { audio, "file", "recording.wav" },
            { new StringContent("whisper-1"), "model" },
            { new StringContent("json"), "response_format" }
        };
        var result = await Send("/relay/v1/audio/transcriptions", form, token);
        return result.GetProperty("text").GetString()?.Trim() ?? "";
    }
}
