using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PromptHannis;

// Mutations run on the owning UI context. Requests work on immutable snapshots.
// Cache and outbox are committed together before a request can leave the device.
internal sealed class PromptSync
{
    private sealed record State(Dictionary<string, CloudPrompt> Items, HashSet<string> Pending,
        HashSet<string> Deleted, string? ServerTime, bool Migrated);
    private sealed record Snapshot(CloudPrompt[] Prompts, string ServerTime, bool? Ok, int? Total);
    private sealed record Change(string Id, string Kind, CloudPrompt? Prompt);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(25) };
    private readonly string _file;
    private readonly CancellationToken _token;
    private State _state = new(new(), new(), new(), null, false);
    private bool _running, _again, _loaded;
    private readonly Func<VoiceOptions> _options;
    private readonly HttpClient _http;

    public event Action? Changed;
    public string Status { get; private set; } = "准备同步";
    internal bool Running => _running;
    public int PendingCount => _state.Pending.Count + _state.Deleted.Count;
    public IEnumerable<CloudPrompt> Items => _state.Items.Values.Where(p => p.IsProjectPrompt)
        .OrderByDescending(p => p.UpdatedAt);
    public CloudPrompt? Find(string id) => _state.Items.GetValueOrDefault(id);

    public PromptSync(string folder, CancellationToken token, Func<VoiceOptions>? options = null, HttpClient? http = null)
    {
        _token = token;
        _options = options ?? VoiceOptions.Load;
        _http = http ?? Http;
        _file = Path.Combine(folder, "prompts.json");
        try
        {
            if (File.Exists(_file))
                _state = JsonSerializer.Deserialize<State>(File.ReadAllText(_file), Json) ?? throw new InvalidDataException();
            // Drop unrelated cached rows without issuing cloud deletes or losing queued edits.
            var unrelated = _state.Items.Values.Where(p => !p.IsProjectPrompt && !_state.Pending.Contains(p.Id)).ToArray();
            foreach (var item in unrelated) _state.Items.Remove(item.Id);
            if (!_state.Migrated)
            {
                foreach (var item in CloudPrompt.Legacy())
                    if (_state.Items.TryAdd(item.Id, item)) _state.Pending.Add(item.Id);
            }
            if (!_state.Migrated || unrelated.Length > 0) Persist();
            _loaded = true;
        }
        catch { Status = "历史缓存读取失败，已暂停同步"; }
    }

    private void Persist()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(_state, Json));
        File.Move(_file + ".tmp", _file, true);
    }

    public void Record(CloudPrompt item)
    {
        var previous = Find(item.Id);
        if (previous != null)
        {
            if (previous.Content.ReplaceLineEndings() == item.Content.ReplaceLineEndings()) return;
            item = item with { Favorite = previous.Favorite, GroupId = previous.GroupId, CreatedAt = previous.CreatedAt };
        }
        Enqueue(new(item.Id, previous == null ? "create" : "edit", item));
    }

    public void Edit(CloudPrompt item, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text == item.Content) return;
        Enqueue(new(item.Id, "edit", item with { Content = text, UpdatedAt = DateTimeOffset.UtcNow }));
    }

    public void Delete(CloudPrompt item) => Enqueue(new(item.Id, "delete", null));

    private void Enqueue(Change change)
    {
        if (!_loaded) throw new InvalidDataException();
        bool direct = !_running && _state.Migrated && PendingCount == 0;
        if (change.Prompt is { } prompt)
        {
            _state.Items[change.Id] = prompt;
            _state.Pending.Add(change.Id);
            _state.Deleted.Remove(change.Id);
        }
        else
        {
            _state.Items.Remove(change.Id);
            _state.Pending.Remove(change.Id);
            _state.Deleted.Add(change.Id);
        }
        Persist();
        Run(direct ? change : null);
        Changed?.Invoke();
    }

    public void Refresh() => Run(null);

    private async void Run(Change? direct)
    {
        if (!_loaded || _token.IsCancellationRequested) return;
        if (_running) { _again = true; return; }
        _running = true;
        try
        {
            do
            {
                _again = false;
                var items = _state.Pending.Select(id => _state.Items[id]).ToArray();
                var deleted = _state.Deleted.ToArray();
                bool batch = !_state.Migrated || items.Length + deleted.Length > 0;
                var snapshot = await Task.Run(() => Exchange(direct, batch, items, deleted), _token);
                if (_token.IsCancellationRequested) return;
                var remote = snapshot.Prompts.Where(p => p.IsProjectPrompt).ToDictionary(p => p.Id);
                var received = snapshot.Prompts.Select(p => p.Id).ToHashSet();
                foreach (var item in items)
                {
                    if (Find(item.Id) == item && received.Contains(item.Id)) _state.Pending.Remove(item.Id);
                }
                foreach (string id in deleted)
                    if (!received.Contains(id)) _state.Deleted.Remove(id);
                foreach (string id in _state.Pending) remote[id] = _state.Items[id];
                foreach (string id in _state.Deleted) remote.Remove(id);
                _state = _state with { Items = remote, ServerTime = snapshot.ServerTime, Migrated = true };
                Persist();
                Status = PendingCount == 0 ? $"已同步  {DateTime.Now:HH:mm:ss}" : "有记录待重试";
                direct = null;
                Changed?.Invoke();
            } while (_again && !_token.IsCancellationRequested);
        }
        catch (HttpRequestException e)
        {
            Status = e.StatusCode switch
            {
                HttpStatusCode.ServiceUnavailable => "中转未启用或服务不可用",
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "请检查中转密钥",
                null => "离线，稍后自动重试",
                _ => $"同步失败 HTTP {(int)e.StatusCode}"
            };
        }
        catch (OperationCanceledException) { Status = "同步超时，稍后自动重试"; }
        catch { Status = "同步失败，本地记录已保留"; }
        finally
        {
            _running = false;
            if (!_token.IsCancellationRequested) Changed?.Invoke();
        }
    }

    private async Task<Snapshot> Exchange(Change? direct, bool batch, CloudPrompt[] items, string[] deleted)
    {
        var options = _options();
        if (string.IsNullOrWhiteSpace(options.Key)) throw new InvalidOperationException();
        string root = options.Origin + "/relay/prompts";
        async Task<JsonElement> Send(HttpMethod method, string suffix, object? body = null)
        {
            using var request = new HttpRequestMessage(method, root + suffix);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Key);
            if (body != null) request.Content = JsonContent.Create(body, options: Json);
            using var response = await _http.SendAsync(request, _token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>(_token).ConfigureAwait(false);
        }

        if (direct != null)
        {
            var p = direct.Prompt;
            string path = "/" + Uri.EscapeDataString(direct.Id);
            _ = direct.Kind switch
            {
                "create" => await Send(HttpMethod.Post, "", p),
                "delete" => await Send(HttpMethod.Delete, path),
                _ => await Send(HttpMethod.Put, path, new { p!.Content, p.RawContent, p.PolishedContent })
            };
        }
        bool sync = direct == null && batch;
        var data = sync ? await Send(HttpMethod.Post, "/sync", new { items, deleted_ids = deleted })
                        : await Send(HttpMethod.Get, "");
        var result = data.Deserialize<Snapshot>(Json);
        if (result?.Prompts == null || string.IsNullOrEmpty(result.ServerTime) ||
            (sync && result.Ok != true) || result.Total > result.Prompts.Length ||
            result.Prompts.Any(p => string.IsNullOrWhiteSpace(p.Id) || p.Content == null))
            throw new InvalidDataException();
        return result;
    }
}
