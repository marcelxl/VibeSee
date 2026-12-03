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
    private const uint ShgfiUseFileAttributes = 0x000000010;
    private const uint FileAttributeDirectory = 0x00000010;
    private const uint FileAttributeNormal = 0x00000080;

    private static readonly Lazy<ImageSource> FolderIcon = new(() =>
        LoadIcon("folder", FileAttributeDirectory, ShgfiUseFileAttributes));
    private static readonly ConcurrentDictionary<string, Lazy<ImageSource>> FileIcons =
        new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<ImageSource>> DriveIcons =
        new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource GetFolderIcon() => FolderIcon.Value;

    public static ImageSource GetParentDirectoryIcon() => FolderIcon.Value;

    public static ImageSource GetFileIcon(string extension)
    {
        var key = extension.ToLowerInvariant();
        return FileIcons.GetOrAdd(key, value => new Lazy<ImageSource>(() =>
            LoadIcon("file" + value, FileAttributeNormal, ShgfiUseFileAttributes))).Value;
    }

    public static ImageSource GetDriveIcon(string root, DriveType driveType)
    {
        var driveRoot = Path.GetPathRoot(root) ?? root;
        var key = $"{driveType}|{driveRoot}";
        return DriveIcons.GetOrAdd(key, _ => new Lazy<ImageSource>(() =>
            LoadIcon(driveRoot, 0, 0))).Value;
    }

    private static ImageSource LoadIcon(string path, uint attributes, uint flags)
    {
        var result = SHGetFileInfo(path, attributes, out var fileInfo, (uint)Marshal.SizeOf<ShellFileInfo>(),
            ShgfiIcon | ShgfiSmallIcon | flags);
        try
        {
            if (result == IntPtr.Zero || fileInfo.Icon == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    $"Could not retrieve the shell icon for {path}.");
            }

            BitmapSource bitmap = Imaging.CreateBitmapSourceFromHIcon(
                fileInfo.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        finally
        {
            if (fileInfo.Icon != IntPtr.Zero)
            {
                DestroyIcon(fileInfo.Icon);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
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

    [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SHGetFileInfo(
        string path,
        uint fileAttributes,
        out ShellFileInfo fileInfo,
        uint fileInfoSize,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
}
