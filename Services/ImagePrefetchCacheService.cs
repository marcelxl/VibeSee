using System.Collections.Concurrent;
using System.IO;
using System.Security;
using System.Windows.Media.Imaging;
using VibeSee.Models;

namespace VibeSee.Services;

public sealed class ImagePrefetchCacheService : IDisposable
{
    public const int MaximumImages = 5;
    public const long MaximumBytes = 256L * 1024 * 1024;

    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
    private readonly ConcurrentDictionary<string, Task<BitmapSource>> _inFlight =
        new(PathComparer);
    private readonly ConcurrentDictionary<string, long> _pathGenerations =
        new(PathComparer);
    private readonly SemaphoreSlim _prefetchConcurrency = new(2, 2);
    private CacheState _state = CacheState.Empty;
    private CancellationTokenSource? _prefetchCancellation;
    private Dictionary<string, int> _currentIndices = new(PathComparer);
    private int _currentIndex;
    private int _imageCount;
    private int _direction = 1;
    private long _cacheEpoch;
    private long _accessOrder;
    private int _enabled = 1;
    private int _disposed;

    public event EventHandler<ImageDecodeFailedEventArgs>? BackgroundDecodeFailed;

    public void SetEnabled(bool enabled)
    {
        Interlocked.Exchange(ref _enabled, enabled ? 1 : 0);
        if (!enabled)
        {
            Clear();
        }
    }

    public void SetCurrentWindow(
        IReadOnlyList<ImageEntry> images,
        int currentIndex,
        int direction)
    {
        if (images.Count == 0)
        {
            return;
        }

        var indices = new Dictionary<string, int>(PathComparer);
        for (var index = 0; index < images.Count; index++)
        {
            indices[NormalizePath(images[index].FullPath)] = index;
        }

        _currentIndex = currentIndex;
        _imageCount = images.Count;
        _direction = direction >= 0 ? 1 : -1;
        Volatile.Write(ref _currentIndices, indices);
        TrimToBounds();
    }

    public bool TryGetCachedImage(string path, out BitmapSource image)
    {
        image = null!;
        if (Volatile.Read(ref _enabled) == 0 || Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        var fullPath = NormalizePath(path);
        FileStamp stamp;
        try
        {
            stamp = GetFileStamp(fullPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or SecurityException)
        {
            return false;
        }

        var state = Volatile.Read(ref _state);
        if (!state.Entries.TryGetValue(fullPath, out var entry) || !entry.Stamp.Equals(stamp))
        {
            if (entry is not null)
            {
                Remove(fullPath);
            }

            return false;
        }

        Touch(fullPath, entry);
        image = entry.Image;
        return true;
    }

    public async Task<BitmapSource> GetImageAsync(
        ImageEntry entry,
        CancellationToken cancellationToken = default)
    {
        var fullPath = NormalizePath(entry.FullPath);
        if (Volatile.Read(ref _enabled) == 0 || Volatile.Read(ref _disposed) != 0)
        {
            var image = await Task.Run(
                () => DecodeFrozen(fullPath),
                cancellationToken).ConfigureAwait(false);
            return image;
        }

        if (TryGetCachedImage(fullPath, out var cached))
        {
            return cached;
        }

        while (true)
        {
            var completion = new TaskCompletionSource<BitmapSource>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var task = completion.Task;
            if (_inFlight.TryAdd(fullPath, task))
            {
                _ = task.ContinueWith(
                    static completed => _ = completed.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously |
                    TaskContinuationOptions.OnlyOnFaulted,
                    TaskScheduler.Default);
                _ = CompleteDecodeAsync(fullPath, completion);
                return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            if (_inFlight.TryGetValue(fullPath, out task))
            {
                return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task PrefetchAroundAsync(
        IReadOnlyList<ImageEntry> images,
        int currentIndex,
        int direction,
        bool wrap,
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _enabled) == 0 ||
            Volatile.Read(ref _disposed) != 0 ||
            images.Count < 2)
        {
            return;
        }

        var batchCancellation = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _prefetchCancellation, batchCancellation);
        previous?.Cancel();
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            batchCancellation.Token,
            cancellationToken);
        var token = linkedCancellation.Token;

        try
        {
            SetCurrentWindow(images, currentIndex, direction);
            var candidates = GetPrefetchCandidates(images.Count, currentIndex, direction, wrap);
            var tasks = candidates.Select(index => PrefetchOneAsync(images[index], token));
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            Interlocked.CompareExchange(ref _prefetchCancellation, null, batchCancellation);
            batchCancellation.Dispose();
        }
    }

    public void Invalidate(string path)
    {
        var fullPath = NormalizePath(path);
        _pathGenerations.AddOrUpdate(fullPath, 1, static (_, generation) => generation + 1);
        Interlocked.Increment(ref _cacheEpoch);
        Remove(fullPath);
    }

    public void Clear()
    {
        Interlocked.Increment(ref _cacheEpoch);
        Volatile.Write(ref _state, CacheState.Empty);
        var previous = Interlocked.Exchange(ref _prefetchCancellation, null);
        previous?.Cancel();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Interlocked.Exchange(ref _enabled, 0);
        Clear();
        BackgroundDecodeFailed = null;
    }

    private async Task PrefetchOneAsync(ImageEntry entry, CancellationToken cancellationToken)
    {
        var entered = false;
        try
        {
            await _prefetchConcurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
            entered = true;
            await GetImageAsync(entry, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!cancellationToken.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
            {
                BackgroundDecodeFailed?.Invoke(this, new ImageDecodeFailedEventArgs(entry, exception));
            }
        }
        finally
        {
            if (entered)
            {
                _prefetchConcurrency.Release();
            }
        }
    }

    private async Task CompleteDecodeAsync(
        string path,
        TaskCompletionSource<BitmapSource> completion)
    {
        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var generation = GetGeneration(path);
                var epoch = Volatile.Read(ref _cacheEpoch);
                var (image, stamp, stable) = await Task.Run(() => DecodeAttempt(path))
                    .ConfigureAwait(false);
                if (!stable ||
                    generation != GetGeneration(path) ||
                    epoch != Volatile.Read(ref _cacheEpoch))
                {
                    continue;
                }

                TryStore(path, image, stamp, generation, epoch);
                completion.TrySetResult(image);
                return;
            }

            throw new IOException($"The selected image changed while it was being decoded: '{path}'.");
        }
        catch (Exception exception)
        {
            completion.TrySetException(exception);
        }
        finally
        {
            _inFlight.TryRemove(path, out _);
        }
    }

    private static (BitmapSource Image, FileStamp Stamp, bool Stable) DecodeAttempt(string path)
    {
        var before = GetFileStamp(path);
        var image = DecodeFrozen(path);
        var after = GetFileStamp(path);
        return (image, after, before.Equals(after));
    }

    private static BitmapSource DecodeFrozen(string path)
    {
        var image = ImageDecodeService.Decode(path);
        image.Freeze();
        return image;
    }

    private void TryStore(
        string path,
        BitmapSource image,
        FileStamp stamp,
        long generation,
        long epoch)
    {
        if (Volatile.Read(ref _enabled) == 0 ||
            Volatile.Read(ref _disposed) != 0 ||
            generation != GetGeneration(path) ||
            epoch != Volatile.Read(ref _cacheEpoch))
        {
            return;
        }

        var bytes = checked((long)image.PixelWidth * image.PixelHeight * 4);
        if (bytes > MaximumBytes)
        {
            return;
        }

        while (true)
        {
            var original = Volatile.Read(ref _state);
            if (generation != GetGeneration(path) ||
                epoch != Volatile.Read(ref _cacheEpoch))
            {
                return;
            }

            var entries = new Dictionary<string, CacheEntry>(original.Entries, PathComparer)
            {
                [path] = new CacheEntry(image, stamp, bytes, IncrementAccess())
            };
            Trim(entries);
            var replacement = new CacheState(entries);
            if (ReferenceEquals(
                    Interlocked.CompareExchange(ref _state, replacement, original),
                    original))
            {
                return;
            }
        }
    }

    private void Touch(string path, CacheEntry entry)
    {
        while (true)
        {
            var original = Volatile.Read(ref _state);
            if (!original.Entries.TryGetValue(path, out var current) ||
                !ReferenceEquals(current.Image, entry.Image))
            {
                return;
            }

            var entries = new Dictionary<string, CacheEntry>(original.Entries, PathComparer)
            {
                [path] = entry with { LastAccess = IncrementAccess() }
            };
            var replacement = new CacheState(entries);
            if (ReferenceEquals(
                    Interlocked.CompareExchange(ref _state, replacement, original),
                    original))
            {
                return;
            }
        }
    }

    private void Remove(string path)
    {
        while (true)
        {
            var original = Volatile.Read(ref _state);
            if (!original.Entries.ContainsKey(path))
            {
                return;
            }

            var entries = new Dictionary<string, CacheEntry>(original.Entries, PathComparer);
            entries.Remove(path);
            if (ReferenceEquals(
                    Interlocked.CompareExchange(
                        ref _state,
                        new CacheState(entries),
                        original),
                    original))
            {
                return;
            }
        }
    }

    private void TrimToBounds()
    {
        while (true)
        {
            var original = Volatile.Read(ref _state);
            var entries = new Dictionary<string, CacheEntry>(original.Entries, PathComparer);
            Trim(entries);
            if (entries.Count == original.Entries.Count ||
                ReferenceEquals(
                    Interlocked.CompareExchange(
                        ref _state,
                        new CacheState(entries),
                        original),
                    original))
            {
                return;
            }
        }
    }

    private void Trim(Dictionary<string, CacheEntry> entries)
    {
        while (entries.Count > MaximumImages ||
               entries.Values.Sum(entry => entry.Bytes) > MaximumBytes)
        {
            var victim = entries
                .OrderByDescending(pair => GetEvictionPriority(pair.Key))
                .ThenBy(pair => pair.Value.LastAccess)
                .FirstOrDefault();
            if (victim.Key is null)
            {
                return;
            }

            entries.Remove(victim.Key);
        }
    }

    private int GetEvictionPriority(string path)
    {
        var indices = Volatile.Read(ref _currentIndices);
        if (!indices.TryGetValue(path, out var index) || _imageCount == 0)
        {
            return int.MaxValue;
        }

        var relative = index - _currentIndex;
        var circularForward = (index - _currentIndex + _imageCount) % _imageCount;
        var circularBackward = (_currentIndex - index + _imageCount) % _imageCount;
        var distance = Math.Min(circularForward, circularBackward);
        if (distance == 0)
        {
            return 0;
        }

        if (circularForward == 1 && _direction > 0 ||
            circularBackward == 1 && _direction < 0)
        {
            return 1;
        }

        if (circularBackward == 1 && _direction > 0 ||
            circularForward == 1 && _direction < 0)
        {
            return 2;
        }

        if (circularForward == 2 && _direction > 0 ||
            circularBackward == 2 && _direction < 0)
        {
            return 3;
        }

        return 3 + distance + Math.Sign(Math.Abs(relative));
    }

    private static int[] GetPrefetchCandidates(
        int imageCount,
        int currentIndex,
        int direction,
        bool wrap)
    {
        var offsets = new[] { direction, -direction, direction * 2 };
        return offsets
            .Select(offset => ResolveIndex(currentIndex + offset, imageCount, wrap))
            .Where(index => index >= 0 && index != currentIndex)
            .Distinct()
            .ToArray();
    }

    private static int ResolveIndex(int index, int imageCount, bool wrap)
    {
        if (index >= 0 && index < imageCount)
        {
            return index;
        }

        if (!wrap)
        {
            return -1;
        }

        return (index % imageCount + imageCount) % imageCount;
    }

    private long GetGeneration(string path) =>
        _pathGenerations.TryGetValue(path, out var generation) ? generation : 0;

    private static FileStamp GetFileStamp(string path)
    {
        var info = new FileInfo(path);
        info.Refresh();
        if (!info.Exists)
        {
            throw new FileNotFoundException("The selected image no longer exists.", path);
        }

        return new FileStamp(info.LastWriteTimeUtc.Ticks, info.Length);
    }

    private static string NormalizePath(string path) => Path.GetFullPath(path);

    private long IncrementAccess() => Interlocked.Increment(ref _accessOrder);

    private sealed record CacheState(Dictionary<string, CacheEntry> Entries)
    {
        public static CacheState Empty { get; } =
            new(new Dictionary<string, CacheEntry>(PathComparer));
    }

    private sealed record CacheEntry(
        BitmapSource Image,
        FileStamp Stamp,
        long Bytes,
        long LastAccess);

    private readonly record struct FileStamp(long LastWriteTimeUtcTicks, long Length);
}
