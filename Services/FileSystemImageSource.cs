using System.ComponentModel;
using System.IO;
using System.Security;
using VibeSee.Models;

namespace VibeSee.Services;

public sealed class FileSystemImageSource
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".ico", ".jfif"
    };

    public IReadOnlyList<string> GetRoots() => DriveInfo.GetDrives()
        .Select(drive => drive.Name)
        .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public Task<IReadOnlyList<string>> GetSubdirectoriesAsync(
        string path,
        bool showHiddenAndSystemFiles,
        CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var directories = new List<string>();
            foreach (var directory in Directory.EnumerateDirectories(
                         path, "*", CreateEnumerationOptions(showHiddenAndSystemFiles, skipReparsePoints: true)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                directories.Add(directory);
            }

            directories.Sort(StringComparer.OrdinalIgnoreCase);
            return directories;
        }, cancellationToken);

    public Task<IReadOnlyList<ImageEntry>> GetImagesAsync(
        string path,
        bool showHiddenAndSystemFiles,
        CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<ImageEntry>>(() =>
        {
            var images = new List<ImageEntry>();
            foreach (var file in Directory.EnumerateFiles(
                         path, "*", CreateEnumerationOptions(showHiddenAndSystemFiles)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!SupportedExtensions.Contains(Path.GetExtension(file)))
                {
                    continue;
                }

                var info = new FileInfo(file);
                images.Add(new ImageEntry(info.FullName, info.Length, info.LastWriteTimeUtc));
            }

            images.Sort((left, right) =>
                StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name));
            return images;
        }, cancellationToken);

    public Task<FolderContents> GetFolderContentsAsync(
        string path,
        bool showHiddenAndSystemFiles,
        IComparer<BrowserEntry>? comparer,
        string? parentPath,
        CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            _ = ShellIconService.GetFolderIcon();
            var entries = new List<BrowserEntry>();
            var errors = new List<string>();
            IReadOnlyDictionary<string, string> descriptions =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                descriptions = DescriptIonService.LoadDescriptions(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               System.Security.SecurityException or ArgumentException or
                                               NotSupportedException)
            {
                errors.Add($"{DescriptionFileName(path)}: {exception.Message}");
            }

            foreach (var directory in Directory.EnumerateDirectories(
                         path, "*", CreateEnumerationOptions(showHiddenAndSystemFiles, skipReparsePoints: true)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    entries.Add(BrowserEntry.Directory(
                        directory,
                        Directory.GetLastWriteTimeUtc(directory),
                        GetDescription(descriptions, directory)));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                   System.Security.SecurityException or Win32Exception)
                {
                    errors.Add($"{directory}: {exception.Message}");
                }
            }

            foreach (var file in Directory.EnumerateFiles(
                         path, "*", CreateEnumerationOptions(showHiddenAndSystemFiles)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var info = new FileInfo(file);
                    info.Refresh();
                    if (!info.Exists)
                    {
                        continue;
                    }

                    if (SupportedExtensions.Contains(info.Extension))
                    {
                        var image = new ImageEntry(info.FullName, info.Length, info.LastWriteTimeUtc);
                        entries.Add(BrowserEntry.ImageFile(
                            image,
                            GetDescription(descriptions, info.FullName)));
                    }
                    else
                    {
                        entries.Add(BrowserEntry.File(
                            info.FullName,
                            info.Length,
                            info.LastWriteTimeUtc,
                            GetDescription(descriptions, info.FullName)));
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                   System.Security.SecurityException or Win32Exception)
                {
                    errors.Add($"{file}: {exception.Message}");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (comparer is not null)
            {
                entries.Sort(comparer);
            }

            if (parentPath is not null)
            {
                entries.Insert(0, BrowserEntry.ParentDirectory(parentPath));
            }

            return new FolderContents(entries, errors);
        }, cancellationToken);

    public Task<IReadOnlyList<BrowserEntry>> GetComputerEntriesAsync(
        IComparer<BrowserEntry>? comparer,
        CancellationToken cancellationToken) =>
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

            if (comparer is not null)
            {
                entries.Sort(comparer);
            }

            return entries;
        }, cancellationToken);

    public bool IsSupportedImage(string path) => IsSupportedImageExtension(Path.GetExtension(path));

    public static bool IsSupportedImageExtension(string extension) =>
        SupportedExtensions.Contains(extension);

    private static string GetDescription(
        IReadOnlyDictionary<string, string> descriptions,
        string path)
    {
        var name = Path.GetFileName(path.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar));
        return descriptions.TryGetValue(name, out var description)
            ? description
            : string.Empty;
    }

    private static string DescriptionFileName(string folderPath) =>
        Path.Combine(folderPath, "descript.ion");

    private static EnumerationOptions CreateEnumerationOptions(
        bool showHiddenAndSystemFiles,
        bool skipReparsePoints = false)
    {
        var attributesToSkip = skipReparsePoints
            ? FileAttributes.ReparsePoint
            : 0;
        if (!showHiddenAndSystemFiles)
        {
            attributesToSkip |= FileAttributes.Hidden | FileAttributes.System;
        }

        return new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = attributesToSkip
        };
    }
}

public sealed record FolderContents(IReadOnlyList<BrowserEntry> Entries, IReadOnlyList<string> Errors);
