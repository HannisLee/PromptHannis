using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tomlyn;
using Tomlyn.Model;

namespace PromptHannis;

internal sealed partial record PortableConfig
{
    internal static readonly PortableConfig Defaults = new(new("", "", false), 100, true);
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromptHannis");
    private const string FileName = "PromptHannis.config";

    internal string ToToml()
    {
        Validate();
        var table = new TomlTable();
        void Add<T>(string key, T value, T fallback) where T : notnull
        {
            if (!value.Equals(fallback)) table.Add(key, value);
        }
        var d = Defaults.Voice;
        Add("origin", Voice.Origin, d.Origin);
        Add("api_key", Voice.Key, d.Key);
        Add("enabled", Voice.Enabled, d.Enabled);
        Add("bitrate", Voice.Bitrate, d.Bitrate);
        Add("auto_copy", Voice.AutoCopy, d.AutoCopy);
        Add("click_paste", Voice.ClickPaste, d.ClickPaste);
        Add("paste_seconds", Voice.PasteSeconds, d.PasteSeconds);
        Add("chat_base", Voice.ChatBase, d.ChatBase);
        Add("chat_key", Voice.ChatKey, d.ChatKey);
        Add("model", Voice.Model, d.Model);
        Add("clean", Voice.Clean, d.Clean);
        Add("brief", Voice.Brief, d.Brief);
        Add("opacity", Opacity, Defaults.Opacity);
        Add("pinned", Pinned, Defaults.Pinned);
        if (Voice.InputDevice is { } device)
        {
            table.Add("microphone_id", device.Id);
            table.Add("microphone_name", device.Name);
        }
        string text = table.Count == 0 ? "" : TomlSerializer.Serialize(table);
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes) throw new InvalidDataException();
        return text;
    }

    internal static PortableConfig Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException();
        TomlTable table;
        try { table = TomlSerializer.Deserialize<TomlTable>(text) ?? throw new InvalidDataException(); }
        catch (Exception ex) { throw new InvalidDataException("Invalid TOML", ex); }
        if (table.Count == 0) throw new InvalidDataException();
        T Read<T>(string key, T fallback)
        {
            if (!table.TryGetValue(key, out var value)) return fallback;
            table.Remove(key);
            if (value is T typed) return typed;
            if (value is long n)
            {
                if (typeof(T) == typeof(int) && n is >= int.MinValue and <= int.MaxValue) return (T)(object)(int)n;
                if (typeof(T) == typeof(double)) return (T)(object)(double)n;
            }
            throw new InvalidDataException(key);
        }

        var d = Defaults.Voice;
        var id = Read("microphone_id", "");
        var name = Read("microphone_name", "");
        if ((id == "") != (name == "")) throw new InvalidDataException();
        var voice = d with
        {
            Origin = Read("origin", d.Origin), Key = Read("api_key", d.Key), Enabled = Read("enabled", d.Enabled),
            Bitrate = Read("bitrate", d.Bitrate), AutoCopy = Read("auto_copy", d.AutoCopy),
            ClickPaste = Read("click_paste", d.ClickPaste), PasteSeconds = Read("paste_seconds", d.PasteSeconds),
            ChatBase = Read("chat_base", d.ChatBase), ChatKey = Read("chat_key", d.ChatKey),
            Model = Read("model", d.Model), Clean = Read("clean", d.Clean), Brief = Read("brief", d.Brief),
            InputDevice = id == "" ? null : new Microphone(id, name)
        };
        var result = new PortableConfig(voice, Read("opacity", Defaults.Opacity), Read("pinned", Defaults.Pinned));
        if (table.Count != 0) throw new InvalidDataException();
        result.Validate();
        return result;
    }

    internal static PortableConfig Load() => Load(Folder);
    internal static PortableConfig Load(string folder)
    {
        string path = Path.Combine(folder, FileName);
        if (File.Exists(path))
        {
            if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException();
            return Parse(File.ReadAllText(path, new UTF8Encoding(false, true)));
        }

        // Read the old profile until the first explicit settings or window preference change.
        string voice = Path.Combine(folder, "voice.dat");
        string pin = Path.Combine(folder, "pinned.txt");
        string opacity = Path.Combine(folder, "opacity.txt");
        return new PortableConfig(
            File.Exists(voice) ? JsonSerializer.Deserialize<VoiceOptions>(ProtectedData.Unprotect(
                File.ReadAllBytes(voice), null, DataProtectionScope.CurrentUser)) ?? throw new InvalidDataException() : Defaults.Voice,
            File.Exists(opacity) && double.TryParse(File.ReadAllText(opacity), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? Math.Clamp(value, 20, 100) : Defaults.Opacity,
            File.Exists(pin) && bool.TryParse(File.ReadAllText(pin), out bool pinned) ? pinned : Defaults.Pinned);
    }

    internal void Save(string? folder = null)
    {
        folder ??= Folder;
        string path = Path.Combine(folder, FileName);
        string text = ToToml();
        if (text.Length > 0)
        {
            Directory.CreateDirectory(folder);
            string temp = path + ".tmp";
            try
            {
                File.WriteAllText(temp, text);
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }
        }
        // Retire legacy files so resetting the last option cannot resurrect an old key.
        foreach (string name in new[] { "voice.dat", "pinned.txt", "opacity.txt" })
        {
            string old = Path.Combine(folder, name);
            if (File.Exists(old)) File.Move(old, old + ".bak", true);
        }
        if (text.Length == 0 && File.Exists(path)) File.Delete(path);
    }
}
