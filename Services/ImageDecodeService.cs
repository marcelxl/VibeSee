using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VibeSee.Services;

public readonly record struct ImageMetadata(int Width, int Height, int BitsPerPixel);

public static class ImageDecodeService
{
    private const int MaximumDimension = 32768;
    private const long MaximumPixels = 100_000_000;

    public static BitmapSource Decode(string path, int? decodePixelWidth = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = OpenImageStream(path);
        var inspected = InspectFrame(stream, path, cancellationToken);
        stream.Position = 0;

        BitmapSource source;
        if (decodePixelWidth is > 0)
        {
            var thumbnail = new BitmapImage();
            thumbnail.BeginInit();
            thumbnail.CacheOption = BitmapCacheOption.OnLoad;
            thumbnail.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
            thumbnail.DecodePixelWidth = decodePixelWidth.Value;
            thumbnail.StreamSource = stream;
            thumbnail.EndInit();
            thumbnail.Freeze();
            source = thumbnail;
        }
        else
        {
            var decoder = BitmapDecoder.Create(
                stream,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
            {
                throw new InvalidDataException($"No image frames were found in '{path}'.");
            }

            var frame = decoder.Frames[0];
            EnsureSafeDimensions(frame.PixelWidth, frame.PixelHeight, path);
            frame.Freeze();
            source = frame;
        }

        var oriented = ApplyExifOrientation(source, inspected.Orientation);
        var normalized = inspected.RequiresDpiNormalization ? NormalizeDpi(oriented) : oriented;
        cancellationToken.ThrowIfCancellationRequested();
        return normalized;
    }

    public static ImageMetadata ReadMetadata(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = OpenImageStream(path);
        var decodedFrame = InspectFrame(stream, path, cancellationToken);
        var swapsDimensions = decodedFrame.Orientation is 5 or 6 or 7 or 8;
        return new ImageMetadata(
            swapsDimensions ? decodedFrame.Height : decodedFrame.Width,
            swapsDimensions ? decodedFrame.Width : decodedFrame.Height,
            decodedFrame.BitsPerPixel);
    }

    internal static void EnsureSafeDimensions(int width, int height, string path)
    {
        if (width <= 0 || height <= 0)
        {
            throw new InvalidDataException($"The image '{path}' has invalid pixel dimensions.");
        }

        if (width > MaximumDimension ||
            height > MaximumDimension ||
            (long)width * height > MaximumPixels)
        {
            throw new InvalidDataException(
                $"The image '{path}' exceeds the supported pixel dimensions " +
                $"({width} x {height}).");
        }
    }

    private static InspectedFrame InspectFrame(
        Stream stream,
        string path,
        CancellationToken cancellationToken)
    {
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
        EnsureSafeDimensions(frame.PixelWidth, frame.PixelHeight, path);
        var orientation = ReadExifOrientation(frame);
        var requiresDpiNormalization =
            !IsStandardDpi(frame.DpiX) || !IsStandardDpi(frame.DpiY);
        return new InspectedFrame(
            frame.PixelWidth,
            frame.PixelHeight,
            frame.Format.BitsPerPixel,
            orientation,
            requiresDpiNormalization);
    }

    private static FileStream OpenImageStream(string path)
    {
        var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length == 0)
        {
            stream.Dispose();
            throw new InvalidDataException($"The image '{path}' is empty.");
        }

        return stream;
    }

    private static ushort ReadExifOrientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is not BitmapMetadata metadata)
            {
                return 1;
            }

            return metadata.GetQuery("/app1/ifd/{ushort=274}") switch
            {
                ushort orientation when orientation is >= 1 and <= 8 => orientation,
                byte orientation when orientation is >= 1 and <= 8 => orientation,
                _ => 1
            };
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or
                                           InvalidOperationException or COMException)
        {
            return 1;
        }
    }

    private static bool IsStandardDpi(double dpi) =>
        double.IsFinite(dpi) && Math.Abs(dpi - 96) < 0.1;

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

    private static BitmapSource NormalizeDpi(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        converted.Freeze();

        var width = source.PixelWidth;
        var height = source.PixelHeight;
        var stride = checked(width * 4);
        var pixels = new byte[checked(stride * height)];
        converted.CopyPixels(pixels, stride, 0);

        var normalized = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        normalized.WritePixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
        normalized.Freeze();
        if (normalized.PixelWidth != width || normalized.PixelHeight != height)
        {
            throw new InvalidDataException("DPI normalization changed the image pixel dimensions.");
        }

        return normalized;
    }

    private sealed record InspectedFrame(
        int Width,
        int Height,
        int BitsPerPixel,
        ushort Orientation,
        bool RequiresDpiNormalization);
}
