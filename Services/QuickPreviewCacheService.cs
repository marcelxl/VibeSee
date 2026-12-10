using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VibeSee.Services;

public sealed class QuickPreviewCacheService
{
    private const int MaximumEntries = 50;

    private readonly object _gate = new();
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _entries =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<CacheEntry> _lru = [];

    public bool TryGet(
        string path,
        DateTime lastWriteTimeUtc,
        long length,
        out QuickPreviewResult? preview)
    {
        var fullPath = Path.GetFullPath(path);
        lock (_gate)
        {
            if (_entries.TryGetValue(fullPath, out var node) &&
                node.Value.LastWriteTimeUtc == lastWriteTimeUtc &&
                node.Value.Length == length)
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                preview = node.Value.Preview;
                return true;
            }
        }

        preview = null;
        return false;
    }

    public void Add(
        string path,
        DateTime lastWriteTimeUtc,
        long length,
        QuickPreviewResult preview)
    {
        var fullPath = Path.GetFullPath(path);
        lock (_gate)
        {
            if (_entries.Remove(fullPath, out var existing))
            {
                _lru.Remove(existing);
            }

            var entry = new CacheEntry(fullPath, lastWriteTimeUtc, length, preview);
            _entries[fullPath] = _lru.AddFirst(entry);
            Trim();
        }
    }

    public void Invalidate(string path)
    {
        var fullPath = Path.GetFullPath(path);
        lock (_gate)
        {
            if (_entries.Remove(fullPath, out var node))
            {
                _lru.Remove(node);
            }
        }
    }

    public void InvalidateDirectory(string path)
    {
        var fullPath = NormalizeDirectoryPath(path);
        lock (_gate)
        {
            foreach (var entry in _lru
                         .Where(item => IsWithinDirectory(item.Path, fullPath))
                         .ToArray())
            {
                _entries.Remove(entry.Path);
                _lru.Remove(entry);
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            _lru.Clear();
        }
    }

    public static Task<QuickPreviewResult> DecodeAsync(
        string path,
        CancellationToken cancellationToken) =>
        Task.Run(() => Decode(path, cancellationToken), cancellationToken);

    private static QuickPreviewResult Decode(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length == 0)
        {
            throw new InvalidDataException($"The image '{path}' is empty.");
        }

        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.DelayCreation |
            BitmapCreateOptions.PreservePixelFormat |
            BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.None);
        cancellationToken.ThrowIfCancellationRequested();
        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException($"No image frames were found in '{path}'.");
        }

        var frame = decoder.Frames[0];
        ImageDecodeService.EnsureSafeDimensions(frame.PixelWidth, frame.PixelHeight, path);
        var orientation = ReadExifOrientation(frame);
        var swapsDimensions = orientation is 5 or 6 or 7 or 8;
        var originalWidth = swapsDimensions ? frame.PixelHeight : frame.PixelWidth;
        var originalHeight = swapsDimensions ? frame.PixelWidth : frame.PixelHeight;
        var bitsPerPixel = frame.Format.BitsPerPixel;
        var decodeByWidth = frame.PixelWidth >= frame.PixelHeight;

        stream.Position = 0;
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.CreateOptions = BitmapCreateOptions.PreservePixelFormat |
                               BitmapCreateOptions.IgnoreColorProfile;
        if (decodeByWidth)
        {
            bitmap.DecodePixelWidth = 512;
        }
        else
        {
            bitmap.DecodePixelHeight = 512;
        }

        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        cancellationToken.ThrowIfCancellationRequested();

        BitmapSource oriented = ApplyExifOrientation(bitmap, orientation);
        oriented.Freeze();
        cancellationToken.ThrowIfCancellationRequested();
        return new QuickPreviewResult(oriented, originalWidth, originalHeight, bitsPerPixel);
    }

    private static ushort ReadExifOrientation(BitmapFrame frame)
    {
        try
        {
            return frame.Metadata is BitmapMetadata metadata
                ? metadata.GetQuery("/app1/ifd/{ushort=274}") switch
                {
                    ushort orientation when orientation is >= 1 and <= 8 => orientation,
                    byte orientation when orientation is >= 1 and <= 8 => (ushort)orientation,
                    _ => (ushort)1
                }
                : (ushort)1;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or
                                           InvalidOperationException or COMException)
        {
            return 1;
        }
    }

    private static BitmapSource ApplyExifOrientation(BitmapSource source, ushort orientation)
    {
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        var matrix = orientation switch
        {
            2 => new Matrix(-1, 0, 0, 1, width, 0),
            3 => new Matrix(-1, 0, 0, -1, width, height),
            4 => new Matrix(1, 0, 0, -1, 0, height),
            5 => new Matrix(0, 1, 1, 0, 0, 0),
            6 => new Matrix(0, 1, -1, 0, height, 0),
            7 => new Matrix(0, -1, -1, 0, height, width),
            8 => new Matrix(0, -1, 1, 0, 0, width),
            _ => Matrix.Identity
        };

        if (matrix.IsIdentity)
        {
            return source;
        }

        var transformed = new TransformedBitmap(source, new MatrixTransform(matrix));
        transformed.Freeze();
        return transformed;
    }

    private void Trim()
    {
        while (_lru.Count > MaximumEntries)
        {
            var leastRecent = _lru.Last;
            if (leastRecent is null)
            {
                return;
            }

            _entries.Remove(leastRecent.Value.Path);
            _lru.RemoveLast();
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

    private sealed record CacheEntry(
        string Path,
        DateTime LastWriteTimeUtc,
        long Length,
        QuickPreviewResult Preview);
}

public sealed record QuickPreviewResult(
    BitmapSource Image,
    int OriginalWidth,
    int OriginalHeight,
    int BitsPerPixel);
