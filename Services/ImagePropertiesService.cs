using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Media.Imaging;

namespace VibeSee.Services;

public sealed class ImagePropertiesService
{
    private readonly object _cacheGate = new();
    private readonly Dictionary<CacheKey, string> _cache = new(CacheKeyComparer.Instance);
    private readonly Dictionary<string, long> _pathGenerations = new(StringComparer.OrdinalIgnoreCase);

    public string GetProperties(string path)
    {
        return GetProperties(path, 0, CancellationToken.None);
    }

    public string GetProperties(string path, int additionalRotationDegrees)
    {
        return GetProperties(path, additionalRotationDegrees, CancellationToken.None);
    }

    public string GetProperties(
        string path,
        int additionalRotationDegrees,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fullPath = Path.GetFullPath(path);
            var info = new FileInfo(fullPath);
            info.Refresh();
            if (!info.Exists)
            {
                return string.Empty;
            }

            CacheKey key;
            lock (_cacheGate)
            {
                _pathGenerations.TryGetValue(fullPath, out var generation);
                key = new CacheKey(fullPath, info.Length, info.LastWriteTimeUtc.Ticks, generation);
                if (_cache.TryGetValue(key, out var cached))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ApplyRotation(cached, additionalRotationDegrees);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            string properties;
            using (var stream = new FileStream(
                       fullPath,
                       FileMode.Open,
                       FileAccess.Read,
                       FileShare.ReadWrite | FileShare.Delete))
            {
                var decoder = BitmapDecoder.Create(
                    stream,
                    BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                    BitmapCacheOption.None);
                if (decoder.Frames.Count == 0)
                {
                    return string.Empty;
                }

                cancellationToken.ThrowIfCancellationRequested();
                var frame = decoder.Frames[0];
                var width = frame.PixelWidth;
                var height = frame.PixelHeight;
                if (width <= 0 || height <= 0)
                {
                    return string.Empty;
                }

                if (IsQuarterTurn(GetOrientation(frame.Metadata)))
                {
                    (width, height) = (height, width);
                }

                var extension = Path.GetExtension(fullPath).TrimStart('.').ToLowerInvariant();
                var bitsPerPixel = frame.Format.BitsPerPixel;
                properties = bitsPerPixel > 0
                    ? $"{width}x{height}x{bitsPerPixel} {extension}"
                    : $"{width}x{height} {extension}";
            }

            lock (_cacheGate)
            {
                _pathGenerations.TryGetValue(fullPath, out var generation);
                if (key.Generation == generation)
                {
                    _cache[key] = properties;
                }
            }

            return ApplyRotation(properties, additionalRotationDegrees);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or InvalidOperationException or
                                           FormatException or OverflowException or SecurityException or COMException)
        {
            return string.Empty;
        }
    }

    private static string ApplyRotation(string properties, int additionalRotationDegrees)
    {
        if (additionalRotationDegrees % 180 == 0)
        {
            return properties;
        }

        var firstSeparator = properties.IndexOf('x');
        var secondSeparator = firstSeparator < 0
            ? -1
            : properties.IndexOfAny(['x', ' '], firstSeparator + 1);
        if (firstSeparator <= 0 || secondSeparator <= firstSeparator + 1)
        {
            return properties;
        }

        return string.Concat(
            properties.AsSpan(firstSeparator + 1, secondSeparator - firstSeparator - 1),
            "x",
            properties.AsSpan(0, firstSeparator),
            properties.AsSpan(secondSeparator));
    }

    public void Invalidate(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        lock (_cacheGate)
        {
            _pathGenerations.TryGetValue(fullPath, out var generation);
            _pathGenerations[fullPath] = generation + 1;
            foreach (var key in _cache.Keys
                         .Where(key => key.Path.Equals(fullPath, StringComparison.OrdinalIgnoreCase))
                         .ToArray())
            {
                _cache.Remove(key);
            }
        }
    }

    public void InvalidateDirectory(string directoryPath)
    {
        var fullPath = Path.GetFullPath(directoryPath);
        var root = Path.GetPathRoot(fullPath);
        if (root is not null && fullPath.Length > root.Length)
        {
            fullPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        string[] affectedPaths;
        lock (_cacheGate)
        {
            var prefix = fullPath.EndsWith(Path.DirectorySeparatorChar) ||
                         fullPath.EndsWith(Path.AltDirectorySeparatorChar)
                ? fullPath
                : fullPath + Path.DirectorySeparatorChar;
            affectedPaths = _pathGenerations.Keys
                .Concat(_cache.Keys.Select(key => key.Path))
                .Where(candidate => candidate.Equals(fullPath, StringComparison.OrdinalIgnoreCase) ||
                                    candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Append(fullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        foreach (var affectedPath in affectedPaths)
        {
            Invalidate(affectedPath);
        }
    }

    private static bool IsQuarterTurn(ushort? orientation) => orientation is 5 or 6 or 7 or 8;

    private static ushort? GetOrientation(System.Windows.Media.ImageMetadata? metadata)
    {
        if (metadata is not BitmapMetadata bitmapMetadata)
        {
            return null;
        }

        foreach (var query in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}" })
        {
            try
            {
                var value = bitmapMetadata.GetQuery(query);
                var orientation = Convert.ToUInt16(value, CultureInfo.InvariantCulture);
                if (orientation is >= 1 and <= 8)
                {
                    return orientation;
                }
            }
            catch (Exception exception) when (exception is ArgumentException or FormatException or
                                               InvalidCastException or OverflowException or COMException)
            {
            }
        }

        return null;
    }

    private readonly record struct CacheKey(string Path, long Length, long LastWriteTicks, long Generation);

    private sealed class CacheKeyComparer : IEqualityComparer<CacheKey>
    {
        public static CacheKeyComparer Instance { get; } = new();

        public bool Equals(CacheKey left, CacheKey right) =>
            left.Length == right.Length &&
            left.LastWriteTicks == right.LastWriteTicks &&
            left.Generation == right.Generation &&
            StringComparer.OrdinalIgnoreCase.Equals(left.Path, right.Path);

        public int GetHashCode(CacheKey key) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(key.Path), key.Length, key.LastWriteTicks,
                key.Generation);
    }
}
