using System.ComponentModel;
using System.IO;
using System.Security;
using VibeSee.Models;

namespace VibeSee.Services;

public sealed class FileSystemImageSource
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".ico"
    };

    public IReadOnlyList<string> GetRoots() => DriveInfo.GetDrives()
        .Select(drive => drive.Name)
        .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public Task<IReadOnlyList<string>> GetSubdirectoriesAsync(
        string path,
        bool showHiddenAndSystemFiles,
        CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(
            () => Directory.EnumerateDirectories(path)
                .Where(directory => ShouldInclude(directory, showHiddenAndSystemFiles))
                .OrderBy(directory => directory, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            cancellationToken);

    public Task<IReadOnlyList<ImageEntry>> GetImagesAsync(
        string path,
        bool showHiddenAndSystemFiles,
        CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<ImageEntry>>(
            () => Directory.EnumerateFiles(path)
                .Where(file => ShouldInclude(file, showHiddenAndSystemFiles))
                .Where(file => SupportedExtensions.Contains(Path.GetExtension(file)))
                .Select(file =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var info = new FileInfo(file);
                    return new ImageEntry(info.FullName, info.Length, info.LastWriteTimeUtc);
                })
                .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            cancellationToken);

    public Task<FolderContents> GetFolderContentsAsync(
        string path,
        bool showHiddenAndSystemFiles,
        CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            _ = ShellIconService.GetFolderIcon();
            var entries = new List<BrowserEntry>();
            var errors = new List<string>();
            foreach (var directory in Directory.EnumerateDirectories(path))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var attributes = File.GetAttributes(directory);
                    if ((attributes & FileAttributes.ReparsePoint) != 0 ||
                        !ShouldInclude(attributes, showHiddenAndSystemFiles))
                    {
                        continue;
                    }

                    entries.Add(BrowserEntry.Directory(directory, Directory.GetLastWriteTimeUtc(directory)));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                   System.Security.SecurityException or Win32Exception)
                {
                    errors.Add($"{directory}: {exception.Message}");
                }
            }

            foreach (var file in Directory.EnumerateFiles(path))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var info = new FileInfo(file);
                    info.Refresh();
                    if (!info.Exists || !ShouldInclude(info.Attributes, showHiddenAndSystemFiles))
                    {
                        continue;
                    }

                    if (SupportedExtensions.Contains(info.Extension))
                    {
                        var image = new ImageEntry(info.FullName, info.Length, info.LastWriteTimeUtc);
                        entries.Add(BrowserEntry.ImageFile(image));
                    }
                    else
                    {
                        entries.Add(BrowserEntry.File(info.FullName, info.Length, info.LastWriteTimeUtc));
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                   System.Security.SecurityException or Win32Exception)
                {
                    errors.Add($"{file}: {exception.Message}");
                }
            }

            return new FolderContents(entries, errors);
        }, cancellationToken);

    public Task<IReadOnlyList<BrowserEntry>> GetComputerEntriesAsync(CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<BrowserEntry>>(() =>
        {
            var entries = new List<BrowserEntry>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var driveType = drive.DriveType;
                var ready = false;
                long? totalSize = null;
                long? freeSpace = null;
                string? volumeLabel = null;
                try
                {
                    ready = drive.IsReady;
                    if (ready)
                    {
                        volumeLabel = drive.VolumeLabel;
                        totalSize = drive.TotalSize;
                        freeSpace = drive.AvailableFreeSpace;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                   SecurityException or Win32Exception)
                {
                    ready = false;
                }

                var driveLetter = Path.GetPathRoot(drive.Name)?.TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ?? drive.Name;
                var label = string.IsNullOrWhiteSpace(volumeLabel)
                    ? driveType switch
                    {
                        DriveType.Fixed => "Local Disk",
                        DriveType.Network => "Network Drive",
                        DriveType.CDRom => "CD/DVD Drive",
                        DriveType.Removable => "Removable Disk",
                        DriveType.Ram => "RAM Disk",
                        _ => "Drive"
                    }
                    : volumeLabel;
                entries.Add(BrowserEntry.Drive(
                    drive.Name, $"{label} ({driveLetter})", driveType, ready, totalSize, freeSpace));
            }

            return entries.OrderBy(entry => entry.FullPath, StringComparer.OrdinalIgnoreCase).ToArray();
        }, cancellationToken);

    public bool IsSupportedImage(string path) => SupportedExtensions.Contains(Path.GetExtension(path));

    private static bool ShouldInclude(string path, bool showHiddenAndSystemFiles) =>
        ShouldInclude(File.GetAttributes(path), showHiddenAndSystemFiles);

    private static bool ShouldInclude(FileAttributes attributes, bool showHiddenAndSystemFiles) =>
        showHiddenAndSystemFiles ||
        (attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0;
}

public sealed record FolderContents(IReadOnlyList<BrowserEntry> Entries, IReadOnlyList<string> Errors);
