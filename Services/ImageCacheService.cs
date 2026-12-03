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
    private long _cachedBytes;

    public event EventHandler<ImageDecodeFailedEventArgs>? BackgroundDecodeFailed;

    public async Task<BitmapSource> GetImageAsync(ImageEntry entry, CancellationToken cancellationToken)
    {
        var key = CacheKey.Create(entry.FullPath);
        Task<BitmapSource> decodeTask;

        lock (_gate)
        {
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
            foreach (var pair in _entries.Where(pair =>
                         pair.Key.Path.Equals(fullPath, StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                _cachedBytes -= pair.Value.Value.Bytes;
                _lru.Remove(pair.Value);
                _entries.Remove(pair.Key);
            }
        }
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
                if (bytes <= MaximumBytes)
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

    private readonly record struct CacheKey(string Path, long Length, long LastWriteTicks)
    {
        public static CacheKey Create(string path)
        {
            var fullPath = System.IO.Path.GetFullPath(path);
            var info = new FileInfo(fullPath);
            if (!info.Exists)
            {
                throw new FileNotFoundException("The selected image no longer exists.", fullPath);
            }

            return new CacheKey(fullPath, info.Length, info.LastWriteTimeUtc.Ticks);
        }
    }
}

public sealed class ImageDecodeFailedEventArgs(ImageEntry entry, Exception exception) : EventArgs
{
    public ImageEntry Entry { get; } = entry;
    public Exception Exception { get; } = exception;
}
