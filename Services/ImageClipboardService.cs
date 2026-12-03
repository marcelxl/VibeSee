using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VibeSee.Services;

public static class ImageClipboardService
{
    private const int ClipboardRetryCount = 5;
    private const int ClipboardRetryDelayMilliseconds = 25;

    public static void CopyImage(BitmapSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        converted.Freeze();

        var dibBitmap = CreateFlatBgr32Bitmap(converted);

        using var pngStream = new MemoryStream();
        var pngEncoder = new PngBitmapEncoder();
        pngEncoder.Frames.Add(BitmapFrame.Create(converted));
        pngEncoder.Save(pngStream);
        pngStream.Position = 0;

        var dataObject = new DataObject();
        dataObject.SetImage(dibBitmap);
        dataObject.SetData("PNG", pngStream);

        RetryClipboardOperation(() => Clipboard.SetDataObject(dataObject, true));
    }

    public static void CopyFiles(IReadOnlyList<string> files, DragDropEffects preferredDropEffect)
    {
        if (files.Count == 0)
        {
            return;
        }

        var dataObject = new DataObject();
        dataObject.SetData(DataFormats.FileDrop, files.ToArray());
        dataObject.SetData("Preferred DropEffect",
            new MemoryStream(BitConverter.GetBytes((int)preferredDropEffect)));
        RetryClipboardOperation(() => Clipboard.SetDataObject(dataObject, true));
    }

    private static WriteableBitmap CreateFlatBgr32Bitmap(BitmapSource source)
    {
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        var stride = checked(width * 4);
        var pixels = new byte[checked(stride * height)];
        source.CopyPixels(pixels, stride, 0);

        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            var alpha = pixels[offset + 3];
            if (alpha == 255)
            {
                continue;
            }

            if (alpha == 0)
            {
                pixels[offset] = 255;
                pixels[offset + 1] = 255;
                pixels[offset + 2] = 255;
                pixels[offset + 3] = 255;
                continue;
            }

            pixels[offset] = (byte)((pixels[offset] * alpha + 255 * (255 - alpha) + 127) / 255);
            pixels[offset + 1] = (byte)((pixels[offset + 1] * alpha + 255 * (255 - alpha) + 127) / 255);
            pixels[offset + 2] = (byte)((pixels[offset + 2] * alpha + 255 * (255 - alpha) + 127) / 255);
            pixels[offset + 3] = 255;
        }

        var flat = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        flat.WritePixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
        flat.Freeze();
        return flat;
    }

    private static void RetryClipboardOperation(Action operation)
    {
        COMException? lastException = null;
        for (var attempt = 0; attempt < ClipboardRetryCount; attempt++)
        {
            try
            {
                operation();
                return;
            }
            catch (COMException exception)
            {
                lastException = exception;
                if (attempt + 1 < ClipboardRetryCount)
                {
                    Thread.Sleep(ClipboardRetryDelayMilliseconds);
                }
            }
        }

        throw new InvalidOperationException(
            "The Windows clipboard is busy. Close applications that may be locking the clipboard and try again.",
            lastException);
    }
}
