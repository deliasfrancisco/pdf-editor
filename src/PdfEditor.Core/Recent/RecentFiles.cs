using System.Text.Json;

namespace PdfEditor.Core.Recent;

/// <summary>Most-recently-used file list: newest first, no duplicates, capped.</summary>
public sealed class RecentFiles(IRecentFilesStore store, int capacity = RecentFiles.DefaultCapacity)
{
    public const int DefaultCapacity = 10;

    private readonly List<string> _items = [.. Normalize(store.Load()).Take(capacity)];

    public IReadOnlyList<string> Items => _items;

    public void Add(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        _items.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
        _items.Insert(0, full);
        if (_items.Count > capacity) _items.RemoveRange(capacity, _items.Count - capacity);
        store.Save(_items);
    }

    public bool Remove(string path)
    {
        var removed = _items.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0;
        if (removed) store.Save(_items);
        return removed;
    }

    public void Clear()
    {
        _items.Clear();
        store.Save(_items);
    }

    private static IEnumerable<string> Normalize(IEnumerable<string> paths) =>
        paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase);
}

public interface IRecentFilesStore
{
    IReadOnlyList<string> Load();

    void Save(IReadOnlyList<string> paths);
}

/// <summary>Stores the recent files list as a JSON array. A missing or unreadable file means an empty list.</summary>
public sealed class JsonRecentFilesStore(string filePath) : IRecentFilesStore
{
    public string FilePath { get; } = filePath;

    public IReadOnlyList<string> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    public void Save(IReadOnlyList<string> paths)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
        // Write to a temp file first so a crash never leaves a half-written list.
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(paths));
        File.Move(temp, FilePath, overwrite: true);
    }
}
