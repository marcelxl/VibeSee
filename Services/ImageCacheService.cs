using System.IO;
using System.Windows.Media.Imaging;
using VibeSee.Models;

namespace VibeSee.Services;

public sealed class ImageCacheService
{
    private const int MaximumImages = 5;
    private const long MaximumBytes = 512L * 1024 * 1024;

    private readonly object _gate = new();
    private readonly Dictionary<CacheKey, LinkedListNode<CacheEntry>> _entries = [];
    private readonly Dictionary<CacheKey, Task<BitmapSource>> _pending = [];
    private readonly LinkedList<CacheEntry> _lru = [];
    private readonly Dictionary<string, long> _pathGenerations = new(StringComparer.OrdinalIgnoreCase);
    private long _cachedBytes;

    public event EventHandler<ImageDecodeFailedEventArgs>? BackgroundDecodeFailed;
    public event EventHandler<ImageInvalidatedEventArgs>? ImageInvalidated;

    public async Task<BitmapSource> GetImageAsync(ImageEntry entry, CancellationToken cancellationToken)
    {
        CacheKey key;
        Task<BitmapSource> decodeTask;

        lock (_gate)
        {
            var fullPath = Path.GetFullPath(entry.FullPath);
            _pathGenerations.TryGetValue(fullPath, out var generation);
            key = CacheKey.Create(fullPath, generation);
            if (_entries.TryGetValue(key, out var cached))
            {
                _lru.Remove(cached);
                _lru.AddFirst(cached);
                return cached.Value.Image;
            }

            if (!_pending.TryGetValue(key, out decodeTask!))
            {
                decodeTask = DecodeAndCacheAsync(key);
                _pending.Add(key, decodeTask);
            }
        }

        return await decodeTask.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task PrefetchAroundAsync(IReadOnlyList<ImageEntry> images, int currentIndex, CancellationToken cancellationToken)
    {
        var candidates = Enumerable.Range(Math.Max(0, currentIndex - 2),
                Math.Min(images.Count - 1, currentIndex + 2) - Math.Max(0, currentIndex - 2) + 1)
            .Where(index => index != currentIndex)
            .OrderBy(index => Math.Abs(index - currentIndex))
            .ToArray();
        using var concurrency = new SemaphoreSlim(2, 2);

        var tasks = candidates.Select(async index =>
        {
            try
            {
                await concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await GetImageAsync(images[index], cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                BackgroundDecodeFailed?.Invoke(this, new ImageDecodeFailedEventArgs(images[index], exception));
            }
            finally
            {
                concurrency.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public void Invalidate(string path)
    {
        var fullPath = Path.GetFullPath(path);
        lock (_gate)
        {
            _pathGenerations.TryGetValue(fullPath, out var generation);
            _pathGenerations[fullPath] = generation + 1;
            foreach (var pair in _entries.Where(pair =>
                         pair.Key.Path.Equals(fullPath, StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                _cachedBytes -= pair.Value.Value.Bytes;
                _lru.Remove(pair.Value);
                _entries.Remove(pair.Key);
            }
        }

        ImageInvalidated?.Invoke(this, new ImageInvalidatedEventArgs(fullPath));
    }

    public void InvalidateDirectory(string path)
    {
        var fullPath = NormalizeDirectoryPath(path);
        string[] affectedPaths;
        lock (_gate)
        {
            affectedPaths = _pathGenerations.Keys
                .Concat(_entries.Keys.Select(key => key.Path))
                .Concat(_pending.Keys.Select(key => key.Path))
                .Where(candidate => IsWithinDirectory(candidate, fullPath))
                .Append(fullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        foreach (var affectedPath in affectedPaths)
        {
            Invalidate(affectedPath);
        }
    }

    private static string NormalizeDirectoryPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var root = Path.GetPathRoot(fullPath);
        return root is not null && fullPath.Length > root.Length
            ? fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : fullPath;
    }

    private static bool IsWithinDirectory(string candidate, string directory)
    {
        if (candidate.Equals(directory, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = directory.EndsWith(Path.DirectorySeparatorChar) ||
                     directory.EndsWith(Path.AltDirectorySeparatorChar)
            ? directory
            : directory + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<BitmapSource> DecodeAndCacheAsync(CacheKey key)
    {
        try
        {
            var image = await Task.Run(() => ImageDecodeService.Decode(key.Path)).ConfigureAwait(false);
            var bytes = (long)image.PixelWidth * image.PixelHeight * Math.Max(4, image.Format.BitsPerPixel / 8);

            lock (_gate)
            {
                _pending.Remove(key);
                _pathGenerations.TryGetValue(key.Path, out var generation);
                if (generation == key.Generation && bytes <= MaximumBytes)
                {
                    var entry = new CacheEntry(key, image, bytes);
                    var node = _lru.AddFirst(entry);
                    _entries[key] = node;
                    _cachedBytes += bytes;
                    TrimCache();
                }
            }

            return image;
        }
        catch
        {
            lock (_gate)
            {
                _pending.Remove(key);
            }

            throw;
        }
    }

    private void TrimCache()
    {
        while (_lru.Count > MaximumImages || _cachedBytes > MaximumBytes)
        {
            var last = _lru.Last;
            if (last is null)
            {
                return;
            }

            _cachedBytes -= last.Value.Bytes;
            _entries.Remove(last.Value.Key);
            _lru.RemoveLast();
        }
    }

    private sealed record CacheEntry(CacheKey Key, BitmapSource Image, long Bytes);

    private readonly record struct CacheKey(string Path, long Length, long LastWriteTicks, long Generation)
    {
        public static CacheKey Create(string path, long generation)
        {
            var fullPath = System.IO.Path.GetFullPath(path);
            var info = new FileInfo(fullPath);
            if (!info.Exists)
            {
                throw new FileNotFoundException("The selected image no longer exists.", fullPath);
            }

            return new CacheKey(fullPath, info.Length, info.LastWriteTimeUtc.Ticks, generation);
        }
    }
}

public sealed class ImageDecodeFailedEventArgs(ImageEntry entry, Exception exception) : EventArgs
{
    public ImageEntry Entry { get; } = entry;
    public Exception Exception { get; } = exception;
}

public sealed class ImageInvalidatedEventArgs(string path) : EventArgs
{
    public string Path { get; } = path;
}
