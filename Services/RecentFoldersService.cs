using System.IO;
using System.Text.Json;

namespace VibeSee.Services;

public sealed class RecentFoldersService
{
    public const int MaximumFolders = 15;

    private static readonly string StoragePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VibeSee",
        "recent-folders.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private List<string> _folders = [];

    public IReadOnlyList<string> Folders => _folders;

    public async Task LoadAsync()
    {
        try
        {
            if (!File.Exists(StoragePath))
            {
                _folders = [];
                return;
            }

            await using var stream = new FileStream(
                StoragePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var folders = await JsonSerializer.DeserializeAsync<List<string>>(stream)
                .ConfigureAwait(false);
            _folders = NormalizeFolders(folders);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           JsonException or NotSupportedException)
        {
            _folders = [];
        }
    }

    public async Task AddAsync(string folder)
    {
        var fullPath = Path.GetFullPath(folder);
        _folders.RemoveAll(existing => existing.Equals(fullPath, StringComparison.OrdinalIgnoreCase));
        _folders.Insert(0, fullPath);
        if (_folders.Count > MaximumFolders)
        {
            _folders.RemoveRange(MaximumFolders, _folders.Count - MaximumFolders);
        }

        await SaveAsync().ConfigureAwait(false);
    }

    public async Task RemoveAsync(string folder)
    {
        _folders.RemoveAll(existing => existing.Equals(folder, StringComparison.OrdinalIgnoreCase));
        await SaveAsync().ConfigureAwait(false);
    }

    public async Task ClearAsync()
    {
        _folders.Clear();
        await SaveAsync().ConfigureAwait(false);
    }

    private async Task SaveAsync()
    {
        var directory = Path.GetDirectoryName(StoragePath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = StoragePath + ".tmp";
        await using (var stream = new FileStream(
                         temporaryPath,
                         FileMode.Create,
                         FileAccess.Write,
                         FileShare.None,
                         4096,
                         FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await JsonSerializer.SerializeAsync(stream, _folders, JsonOptions).ConfigureAwait(false);
        }

        File.Move(temporaryPath, StoragePath, overwrite: true);
    }

    private static List<string> NormalizeFolders(IEnumerable<string>? folders)
    {
        if (folders is null)
        {
            return [];
        }

        var result = new List<string>();
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                continue;
            }

            try
            {
                var fullPath = Path.GetFullPath(folder);
                if (!result.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
                {
                    result.Add(fullPath);
                }
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or
                                               PathTooLongException)
            {
            }

            if (result.Count == MaximumFolders)
            {
                break;
            }
        }

        return result;
    }
}
