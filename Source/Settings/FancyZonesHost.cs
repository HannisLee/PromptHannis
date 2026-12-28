using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace PromptHannis;

internal sealed class FancyZonesHost : IDisposable
{
    private const string ExitEvent = @"Local\PromptHannis-FZE-ExitEvent-ca8c73de-a52c-4274-b691-46e9592d3b43";
    private const string EditorEvent = @"Local\PromptHannis-ToggleEditorEvent-1e174338-06a3-472b-874d-073b21c62f14";
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static readonly string Home = Path.Combine(Local, "PromptHannis");
    internal static readonly string Original = Path.Combine(Local, "Microsoft", "PowerToys");
    private static readonly string Folder = Path.Combine(Home, "FancyZones");
    private static readonly string Source = Path.Combine(Original, "FancyZones");
    private static readonly string Flag = Path.Combine(Home, "zones.enabled");
    private static readonly string Settings = Path.Combine(Folder, "settings.json");
    private static readonly string[] Files =
    [
        "settings.json", "custom-layouts.json", "applied-layouts.json", "default-layouts.json",
        "layout-hotkeys.json", "layout-templates.json", "app-zone-history.json", "last-used-virtual-desktop.json"
    ];

    private Process? _process;
    private bool _disposed;
    internal bool Busy { get; private set; }
    internal bool Enabled => File.Exists(Flag);
    internal bool Running => _process is { HasExited: false };
    internal bool CanImport => Files.Any(name => File.Exists(Path.Combine(Source, name)));
    internal bool HasData => Files.Any(name => File.Exists(Path.Combine(Folder, name)));
    internal string? Error { get; private set; }

    // A blank layout silently disables every way of snapping, so the settings page reports it.
    internal bool BlankLayout
    {
        get
        {
            try
            {
                JsonNode? Load(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Folder, name)));
                var layouts = Load("applied-layouts.json")!["applied-layouts"]!.AsArray();
                string? desktop = Load("last-used-virtual-desktop.json")?["last-used-virtual-desktop"]?.GetValue<string>();
                return layouts.Any(item => item!["device"]!["virtual-desktop"]!.GetValue<string>() == desktop
                    && item["applied-layout"]!["type"]!.GetValue<string>() == "blank");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
                or InvalidOperationException or NullReferenceException) { return false; }
        }
    }

    internal event Action? Changed;

    internal async Task EnableAsync(bool enable)
    {
        if (Busy || _disposed) return;
        Busy = true;
        try
        {
            Error = null;
            if (!enable)
            {
                if (Enabled) File.Delete(Flag);
                if (Running)
                {
                    Signal(ExitEvent);
                    var stopped = _process!.WaitForExitAsync();
                    if (await Task.WhenAny(stopped, Task.Delay(4000)) != stopped)
                        throw new IOException("分区引擎退出超时，请重试。");
                }
                return;
            }
            if (Running || _disposed) return;
            if (Mutex.TryOpenExisting(@"Local\PowerToys_FancyZones_InstanceMutex", out var mutex))
            {
                mutex.Dispose();
                throw new IOException("已有 FancyZones 实例在运行。请先在 PowerToys 中关闭 FancyZones，再重试。");
            }

            Directory.CreateDirectory(Folder);
            string dir = Path.Combine(AppContext.BaseDirectory, "FancyZones");
            string exe = Path.Combine(dir, "PowerToys.FancyZones.exe");
            if (!File.Exists(exe) || !File.Exists(Path.Combine(dir, "PowerToys.FancyZonesEditor.exe")))
                throw new IOException("缺少 FancyZones 程序，请重新构建或安装。");
            File.WriteAllText(Flag, "1");
            _process?.Dispose();
            _process = null;
            var process = new Process
            {
                StartInfo = new ProcessStartInfo(exe, Environment.ProcessId.ToString())
                {
                    UseShellExecute = false, WorkingDirectory = dir
                },
                EnableRaisingEvents = true
            };
            var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            process.Exited += (_, _) => queue.TryEnqueue(() =>
            {
                if (_disposed || process != _process || !Enabled) return;
                Error = "分区引擎已退出，请检查是否有其他实例或系统策略限制。";
                Changed?.Invoke();
            });
            try { process.Start(); }
            catch { process.Dispose(); throw; }
            _process = process;
            for (int i = 0; i < 100 && !_disposed && !process.HasExited; i++)
            {
                if (EventWaitHandle.TryOpenExisting(EditorEvent, out var ready))
                {
                    ready.Dispose();
                    return;
                }
                await Task.Delay(50);
            }
            if (!_disposed) Error = "分区引擎未就绪，请检查系统策略或其他实例。";
        }
        catch (Exception ex) { Error = ex.Message; }
        finally
        {
            Busy = false;
            if (!_disposed) Changed?.Invoke();
        }
    }

    private static void Signal(string name)
    {
        using var signal = EventWaitHandle.OpenExisting(name);
        signal.Set();
    }

    internal void ToggleEditor()
    {
        if (!Running) throw new IOException("请先启用 FancyZones。");
        Signal(EditorEvent);
    }

    internal static JsonObject Read()
    {
        var root = File.Exists(Settings) ? JsonNode.Parse(File.ReadAllText(Settings)) as JsonObject
            : new JsonObject { ["name"] = "FancyZones", ["version"] = "1.0", ["properties"] = new JsonObject() };
        if (root?["properties"] is not JsonObject) throw new InvalidDataException("分区配置格式无效。");
        return root;
    }

    internal static void Save(JsonObject root)
    {
        Directory.CreateDirectory(Folder);
        string temp = Settings + ".tmp";
        File.WriteAllText(temp, root.ToJsonString());
        File.Move(temp, Settings, true);
        // Upstream FileWatcher observes LastWriteTime, not rename notifications.
        File.SetLastWriteTimeUtc(Settings, DateTime.UtcNow);
    }

    internal void Import()
    {
        if (Running || Busy || Enabled) throw new IOException("请先关闭分区引擎。");
        if (EventWaitHandle.TryOpenExisting(ExitEvent, out var other))
        {
            other.Dispose();
            throw new IOException("请先关闭另一个 PromptHannis 的分区引擎。");
        }
        Directory.CreateDirectory(Home);
        var staging = Path.Combine(Home, "zones-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        string backup = staging + ".backup";
        try
        {
            foreach (string name in Files)
            {
                string original = Path.Combine(Source, name);
                if (!File.Exists(original)) continue;
                string copy = Path.Combine(staging, name);
                File.Copy(original, copy);
                if (JsonNode.Parse(File.ReadAllText(copy)) is not JsonObject data ||
                    (name == "settings.json" && data["properties"] is not JsonObject))
                    throw new InvalidDataException("无法导入 " + name);
            }
            if (!Directory.EnumerateFiles(staging).Any()) throw new IOException("未找到可导入的配置。");
            if (Directory.Exists(Folder)) Directory.Move(Folder, backup);
            try { Directory.Move(staging, Folder); }
            catch
            {
                if (Directory.Exists(backup)) Directory.Move(backup, Folder);
                throw;
            }
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }

    public void Dispose()
    {
        _disposed = true;
        // The native ProcessWaiter also watches our PID in case of unexpected termination.
        try { if (Running) Signal(ExitEvent); }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException) { }
        _process?.Dispose();
    }
}
