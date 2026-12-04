using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VibeSee.Services;

public static class ShellIconService
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiSmallIcon = 0x000000001;
    private const uint ShgfiOpenIcon = 0x000000002;
    private const uint ShgfiUseFileAttributes = 0x000000010;
    private const uint ShgsiIcon = 0x000000100;
    private const uint ShgsiSmallIcon = 0x000000001;
    private const uint FileAttributeDirectory = 0x00000010;
    private const uint FileAttributeNormal = 0x00000080;
    private const int SiidDesktopPc = 16;
    private const int SiidDriveRemove = 7;
    private const int SiidDriveFixed = 8;
    private const int SiidDriveNet = 9;
    private const int SiidDriveCd = 11;
    private const int SiidServerShare = 51;

    private static readonly Lazy<ImageSource?> FolderIcon = new(() =>
        LoadIcon("folder", FileAttributeDirectory, ShgfiUseFileAttributes));
    private static readonly Lazy<ImageSource?> OpenFolderIcon = new(() =>
        LoadIcon("folder", FileAttributeDirectory, ShgfiUseFileAttributes | ShgfiOpenIcon));
    private static readonly Lazy<ImageSource?> ComputerIcon = new(() => LoadStockIcon(SiidDesktopPc));
    private static readonly Lazy<ImageSource?> NetworkShareIcon = new(() => LoadStockIcon(SiidServerShare));
    private static readonly Lazy<ImageSource?> SupportedImageIcon = new(LoadSupportedImageIcon);
    private static readonly ConcurrentDictionary<string, Lazy<ImageSource?>> FileIcons =
        new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<ImageSource?>> DriveIcons =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<DriveType, Lazy<ImageSource?>> DriveFallbackIcons = new();
    private static readonly ConcurrentDictionary<string, Lazy<ImageSource?>> NetworkShareIcons =
        new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? GetFolderIcon(bool isOpen = false) =>
        isOpen ? OpenFolderIcon.Value : FolderIcon.Value;

    public static ImageSource? GetParentDirectoryIcon() => FolderIcon.Value;

    public static ImageSource? GetComputerIcon() => ComputerIcon.Value;

    public static ImageSource? GetNetworkShareIcon(string path) =>
        NetworkShareIcons.GetOrAdd(path, _ => new Lazy<ImageSource?>(() => NetworkShareIcon.Value)).Value;

    public static ImageSource? GetDriveFallbackIcon(DriveType driveType) =>
        DriveFallbackIcons.GetOrAdd(driveType, type => new Lazy<ImageSource?>(() =>
            LoadStockIcon(type switch
            {
                DriveType.Network => SiidDriveNet,
                DriveType.Removable => SiidDriveRemove,
                DriveType.CDRom => SiidDriveCd,
                _ => SiidDriveFixed
            }))).Value;

    public static ImageSource? GetFileIcon(string extension)
    {
        var key = extension.ToLowerInvariant();
        if (FileSystemImageSource.IsSupportedImageExtension(key))
        {
            return SupportedImageIcon.Value;
        }

        return FileIcons.GetOrAdd(key, value => new Lazy<ImageSource?>(() =>
            LoadIcon("file" + value, FileAttributeNormal, ShgfiUseFileAttributes))).Value;
    }

    public static ImageSource? GetDriveIcon(string root, DriveType driveType)
    {
        var driveRoot = Path.GetPathRoot(root) ?? root;
        var key = $"{driveType}|{driveRoot}";
        return DriveIcons.GetOrAdd(key, _ => new Lazy<ImageSource?>(() =>
        {
            if (IsUncPath(driveRoot))
            {
                return NetworkShareIcon.Value;
            }

            try
            {
                return LoadIcon(driveRoot, 0, 0) ?? GetDriveFallbackIcon(driveType);
            }
            catch (Exception exception) when (exception is Win32Exception or IOException or
                                               UnauthorizedAccessException or ArgumentException)
            {
                return GetDriveFallbackIcon(driveType);
            }
        })).Value;
    }

    private static ImageSource? LoadIcon(string path, uint attributes, uint flags)
    {
        ShellFileInfo fileInfo = default;
        try
        {
            var result = SHGetFileInfo(path, attributes, out fileInfo, (uint)Marshal.SizeOf<ShellFileInfo>(),
                ShgfiIcon | ShgfiSmallIcon | flags);
            if (result == IntPtr.Zero || fileInfo.Icon == IntPtr.Zero)
            {
                return null;
            }

            return CreateFrozenBitmap(fileInfo.Icon);
        }
        finally
        {
            if (fileInfo.Icon != IntPtr.Zero)
            {
                DestroyIcon(fileInfo.Icon);
            }
        }
    }

    private static ImageSource? LoadSupportedImageIcon()
    {
        var resource = Application.GetResourceStream(
            new Uri("pack://application:,,,/Assets/VibeSee.ico", UriKind.Absolute));
        if (resource is null)
        {
            return null;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.DecodePixelWidth = (int)(16 * Math.Max(96u, GetDpiForSystem()) / 96u);
            bitmap.StreamSource = resource.Stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or
                                           NotSupportedException or UriFormatException)
        {
            return null;
        }
        finally
        {
            resource.Stream.Dispose();
        }
    }

    private static ImageSource? LoadStockIcon(int iconId)
    {
        ShellStockIconInfo iconInfo = new()
        {
            Size = (uint)Marshal.SizeOf<ShellStockIconInfo>()
        };
        try
        {
            var result = SHGetStockIconInfo(iconId, ShgsiIcon | ShgsiSmallIcon, ref iconInfo);
            if (result < 0 || iconInfo.Icon == IntPtr.Zero)
            {
                return null;
            }

            return CreateFrozenBitmap(iconInfo.Icon);
        }
        finally
        {
            if (iconInfo.Icon != IntPtr.Zero)
            {
                DestroyIcon(iconInfo.Icon);
            }
        }
    }

    private static BitmapSource? CreateFrozenBitmap(IntPtr icon)
    {
        if (icon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(
                icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception exception) when (exception is ArgumentException or
                                           System.Runtime.InteropServices.ExternalException or
                                           InvalidOperationException)
        {
            return null;
        }
    }

    private static bool IsUncPath(string path) => path.StartsWith(@"\\", StringComparison.Ordinal);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string? DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string? TypeName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellStockIconInfo
    {
        public uint Size;
        public IntPtr Icon;
        public int SystemImageIndex;
        public int IconIndex;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string? Path;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SHGetFileInfo(
        string path,
        uint fileAttributes,
        out ShellFileInfo fileInfo,
        uint fileInfoSize,
        uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHGetStockIconInfo(
        int iconId,
        uint flags,
        ref ShellStockIconInfo iconInfo);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();
}
