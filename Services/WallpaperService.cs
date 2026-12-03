using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using VibeSee.Models;

namespace VibeSee.Services;

public enum WallpaperStyle
{
    Fill,
    Fit,
    Stretch,
    Tile,
    Center
}

public static class WallpaperService
{
    private const uint SpiSetDeskWallpaper = 0x0014;
    private const uint SpifUpdateIniFile = 0x0001;
    private const uint SpifSendWinIniChange = 0x0002;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(
        uint action,
        uint parameter,
        string parameterValue,
        uint flags);

    public static void SetWallpaper(BitmapSource image, WallpaperStyle style)
    {
        ArgumentNullException.ThrowIfNull(image);

        var frozen = image.IsFrozen
            ? image
            : FreezeCopy(image);

        var outputPath = GetWallpaperOutputPath();
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        var temporaryPath = outputPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(frozen));
                encoder.Save(stream);
            }

            File.Move(temporaryPath, outputPath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }

        using var desktop = Registry.CurrentUser.CreateSubKey(
            @"Control Panel\Desktop",
            writable: true);
        if (desktop is null)
        {
            throw new InvalidOperationException("Could not open the Windows desktop wallpaper registry settings.");
        }

        var (wallpaperStyle, tileWallpaper) = style switch
        {
            WallpaperStyle.Fill => ("10", "0"),
            WallpaperStyle.Fit => ("6", "0"),
            WallpaperStyle.Stretch => ("2", "0"),
            WallpaperStyle.Tile => ("0", "1"),
            WallpaperStyle.Center => ("0", "0"),
            _ => throw new ArgumentOutOfRangeException(nameof(style), style, "Unknown wallpaper style.")
        };

        desktop.SetValue("WallpaperStyle", wallpaperStyle, RegistryValueKind.String);
        desktop.SetValue("TileWallpaper", tileWallpaper, RegistryValueKind.String);

        if (!SystemParametersInfoW(
                SpiSetDeskWallpaper,
                0,
                outputPath,
                SpifUpdateIniFile | SpifSendWinIniChange))
        {
            var error = Marshal.GetLastPInvokeError();
            throw new InvalidOperationException(
                $"Windows could not apply the desktop wallpaper (Win32 error {error}).",
                new Win32Exception(error));
        }
    }

    public static void SetWallpaper(string path, WallpaperStyle style)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var image = ImageDecodeService.Decode(Path.GetFullPath(path));
        SetWallpaper(image, style);
    }

    public static void ClearWallpaper()
    {
        using var desktop = Registry.CurrentUser.CreateSubKey(
            @"Control Panel\Desktop",
            writable: true);
        if (desktop is null)
        {
            throw new InvalidOperationException("Could not open the Windows desktop wallpaper registry settings.");
        }

        desktop.SetValue("WallPaper", string.Empty, RegistryValueKind.String);

        if (!SystemParametersInfoW(
                SpiSetDeskWallpaper,
                0,
                string.Empty,
                SpifUpdateIniFile | SpifSendWinIniChange))
        {
            var error = Marshal.GetLastPInvokeError();
            throw new InvalidOperationException(
                $"Windows could not clear the desktop wallpaper (Win32 error {error}).",
                new Win32Exception(error));
        }

        try
        {
            var wallpaperPath = GetWallpaperOutputPath();
            if (File.Exists(wallpaperPath))
            {
                File.Delete(wallpaperPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static async Task SetWallpaperAsync(
        string path,
        WallpaperStyle style,
        ImageCacheService cache,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(cache);

        var fullPath = Path.GetFullPath(path);
        var file = new FileInfo(fullPath);
        if (!file.Exists)
        {
            throw new FileNotFoundException("The selected image no longer exists.", fullPath);
        }

        var entry = new ImageEntry(fullPath, file.Length, file.LastWriteTimeUtc);
        var image = await cache.GetImageAsync(entry, cancellationToken).ConfigureAwait(false);
        await Task.Run(() => SetWallpaper(image, style), cancellationToken).ConfigureAwait(false);
    }

    private static BitmapSource FreezeCopy(BitmapSource source)
    {
        var copy = source.Format == System.Windows.Media.PixelFormats.Bgra32
            ? new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0)
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        copy.Freeze();
        return copy;
    }

    private static string GetWallpaperOutputPath()
    {
        var localAppData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            throw new InvalidOperationException("The Local AppData folder could not be resolved.");
        }

        return Path.Combine(localAppData, "VibeSee", "wallpaper.png");
    }
}
