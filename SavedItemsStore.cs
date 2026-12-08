using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Screenshot;

internal enum SavedItemKind
{
    Screenshot,
    Video,
    Audio
}

internal sealed class SavedItem
{
    public string FilePath { get; set; } = string.Empty;
    public SavedItemKind Kind { get; set; }
    public DateTime SavedAt { get; set; }
    public string Detail { get; set; } = string.Empty;

    public string FileName => Path.GetFileName(FilePath);
    public string FolderPath => Path.GetDirectoryName(FilePath) ?? string.Empty;
    public bool Exists => !string.IsNullOrWhiteSpace(FilePath) && File.Exists(FilePath);
}

/// <summary>
/// Persists a list of recently saved screenshots, videos, and audio recordings
/// in %LocalAppData%\CaptureEverything\saved-items.json so users can open files or their folder directly.
/// </summary>
internal sealed class SavedItemsStore
{
    private const int MaxItems = 50;

    private static readonly string DefaultStoragePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CaptureEverything",
        "saved-items.json");

    private readonly string _storagePath;
    private readonly List<SavedItem> _items = [];

    public SavedItemsStore(string? storagePath = null)
    {
        _storagePath = storagePath ?? DefaultStoragePath;
        Load();
    }

    public IReadOnlyList<SavedItem> Items => _items;

    public SavedItem Add(string filePath, SavedItemKind kind, string detail = "")
    {
        string fullPath = Path.GetFullPath(filePath);
        _items.RemoveAll(x => string.Equals(x.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));

        var item = new SavedItem
        {
            FilePath = fullPath,
            Kind = kind,
            SavedAt = DateTime.Now,
            Detail = detail
        };
        _items.Insert(0, item);

        if (_items.Count > MaxItems)
            _items.RemoveRange(MaxItems, _items.Count - MaxItems);

        Save();
        return item;
    }

    public bool Remove(string filePath)
    {
        int removed = _items.RemoveAll(x => string.Equals(x.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        if (removed > 0) Save();
        return removed > 0;
    }

    public void Clear()
    {
        if (_items.Count == 0) return;
        _items.Clear();
        Save();
    }

    /// <summary>Opens the folder containing <paramref name="filePath"/> with the file selected if it exists.</summary>
    public static bool OpenContainingFolder(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true });
                return true;
            }

            string? folder = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
                return true;
            }
        }
        catch { /* best effort */ }
        return false;
    }

    /// <summary>Opens <paramref name="filePath"/> with the user's default viewer/player.</summary>
    public static bool OpenFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return false;
            Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
            return true;
        }
        catch { /* best effort */ }
        return false;
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_storagePath)) return;
            var loaded = JsonSerializer.Deserialize<List<SavedItem>>(File.ReadAllText(_storagePath));
            if (loaded is null) return;
            _items.Clear();
            foreach (var item in loaded.Where(x => !string.IsNullOrWhiteSpace(x.FilePath)).Take(MaxItems))
                _items.Add(item);
        }
        catch { /* ignore corrupt history */ }
    }

    private void Save()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_storagePath, JsonSerializer.Serialize(_items));
        }
        catch { /* best effort */ }
    }
}
