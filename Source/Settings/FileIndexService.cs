using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PromptHannis;

// All state transitions run on the UI thread. Only scanning and cache I/O run on workers.
internal sealed class FileIndexService
{
    public static FileIndexService Shared { get; } = new();
    private readonly string _path = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "PromptHannis", "Cache", "files-v1.gz");
    private readonly CancellationTokenSource _stop = new();
    private Action? _changed;
    public FileNameIndex Index { get; private set; } = new();
    public string Status { get; private set; } = "";
    public bool Busy { get; private set; }

    public void Attach(Action changed)
    {
        _changed = changed;
        Check();
        changed();
    }

    public void Detach(Action changed)
    {
        _changed -= changed;
        if (!Busy && _changed == null) Index = new();
    }

    public void Stop() => _stop.Cancel();

    public async void Check(bool force = false)
    {
        var token = _stop.Token;
        if (Busy || token.IsCancellationRequested) return;
        Busy = true;
        try
        {
            var updated = File.GetLastWriteTimeUtc(_path);
            bool stale = force || DateTime.UtcNow - updated >= TimeSpan.FromDays(1);
            if (!stale && _changed == null) return;
            if (Index.Count == 0 && File.Exists(_path))
            {
                Status = "正在读取索引缓存";
                _changed?.Invoke();
                try { Index = await Task.Run(() => FileNameIndex.Load(_path, token), token); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException)
                {
                    stale = true;
                }
            }
            if (stale)
            {
                var next = new FileNameIndex();
                if (Index.Count == 0) Index = next;
                Status = Index == next ? "正在建立索引" : "后台更新中，仍可搜索原索引";
                _changed?.Invoke();
                var scan = Task.Run(() => next.Build(DriveInfo.GetDrives()
                    .Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name), token), token);
                while (await Task.WhenAny(scan, Task.Delay(2500, token)) != scan && !token.IsCancellationRequested)
                    if (Index == next) _changed?.Invoke();
                await scan;
                if (next.Count == 0) throw new IOException("未找到可索引的文件");
                Status = "正在保存索引";
                _changed?.Invoke();
                await Task.Run(() => next.Save(_path, token), token);
                Index = next;
                updated = File.GetLastWriteTimeUtc(_path);
            }
            Status = $"更新于 {updated.ToLocalTime():MM-dd HH:mm} · 每天自动更新";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Status = "索引更新失败 · " + ex.Message; }
        finally
        {
            Busy = false;
            if (_changed == null) Index = new();
            else if (!token.IsCancellationRequested) _changed();
        }
    }
}
