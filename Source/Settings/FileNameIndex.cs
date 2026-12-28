using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace PromptHannis;

public sealed record FileHit(string Name, string Folder)
{
    public string FullPath => Path.Combine(Folder, Name);
}

internal sealed class FileNameIndex
{
    // Store the parent once per directory. Published batches are immutable.
    private readonly List<(string Folder, string Names)> _groups = new();
    public int Count { get; private set; }
    public const int Limit = 300;

    public void Build(IEnumerable<string> roots, CancellationToken token)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 };
        var pending = new Queue<string>(roots);
        var names = new List<string>();
        while (pending.TryDequeue(out var folder))
        {
            token.ThrowIfCancellationRequested();
            names.Clear();
            try
            {
                foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
                {
                    token.ThrowIfCancellationRequested();
                    names.Add(entry.Name);
                    if ((entry.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory)
                        pending.Enqueue(entry.FullName);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (names.Count == 0) continue;
            var packed = string.Join('\0', names);
            lock (_groups)
            {
                _groups.Add((folder, packed));
                Count += names.Count;
            }
        }
    }

    public List<FileHit> Find(string query, CancellationToken token)
    {
        var terms = query.Replace('/', '\\').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var hits = new List<FileHit>();
        if (terms.Length == 0) return hits;
        (string Folder, string Names)[] snapshot;
        lock (_groups) snapshot = _groups.ToArray();
        foreach (var (folder, names) in snapshot)
        {
            token.ThrowIfCancellationRequested();
            var span = names.AsSpan();
            var prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + "\\";
            foreach (var range in span.Split('\0'))
            {
                var name = span[range];
                bool match = true;
                foreach (var term in terms)
                {
                    const StringComparison mode = StringComparison.OrdinalIgnoreCase;
                    if (prefix.Contains(term, mode) || name.Contains(term, mode)) continue;
                    int split = term.LastIndexOf('\\') + 1;
                    if (split == 0 || !prefix.AsSpan().EndsWith(term.AsSpan(0, split), mode)
                        || !name.StartsWith(term.AsSpan(split), mode))
                    {
                        match = false;
                        break;
                    }
                }
                if (match) hits.Add(new(name.ToString(), folder));
                if (hits.Count == Limit) return hits;
            }
        }
        return hits;
    }

    public void Save(string path, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        using (var file = File.Create(temp))
        using (var zip = new GZipStream(file, CompressionLevel.Fastest))
        using (var writer = new BinaryWriter(zip))
        {
            writer.Write(Count);
            writer.Write(_groups.Count);
            foreach (var group in _groups)
            {
                token.ThrowIfCancellationRequested();
                writer.Write(group.Folder);
                writer.Write(group.Names);
            }
        }
        token.ThrowIfCancellationRequested();
        File.Move(temp, path, true);
    }

    public static FileNameIndex Load(string path, CancellationToken token)
    {
        using var file = File.OpenRead(path);
        using var zip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new BinaryReader(zip);
        var index = new FileNameIndex();
        int expected = reader.ReadInt32();
        int groups = reader.ReadInt32();
        for (int i = 0; i < groups; i++)
        {
            token.ThrowIfCancellationRequested();
            string folder = reader.ReadString();
            string names = reader.ReadString();
            index._groups.Add((folder, names));
            index.Count += names.AsSpan().Count('\0') + 1;
        }
        if (zip.ReadByte() != -1 || expected <= 0 || expected != index.Count)
            throw new InvalidDataException();
        return index;
    }
}
