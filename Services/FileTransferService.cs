using System.IO;
using System.Security;

namespace VibeSee.Services;

public enum FileTransferMode
{
    Copy,
    Move
}

public enum FileConflictResolution
{
    AutoRename,
    Skip,
    Overwrite
}

public sealed record FileTransferResult
{
    public int TransferredCount { get; init; }
    public int SkippedCount { get; init; }
    public int FailedCount { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
    public IReadOnlyList<string> TransferredSourcePaths { get; init; } = [];
}

public sealed class FileTransferService
{
    private readonly ImageCacheService _imageCache;
    private readonly ImagePropertiesService _imageProperties;

    public FileTransferService(ImageCacheService imageCache, ImagePropertiesService imageProperties)
    {
        _imageCache = imageCache;
        _imageProperties = imageProperties;
    }

    public Task<FileTransferResult> TransferAsync(
        IReadOnlyList<string> sourcePaths,
        string destinationDirectory,
        FileTransferMode mode,
        FileConflictResolution conflictResolution,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () => Transfer(sourcePaths, destinationDirectory, mode, conflictResolution, cancellationToken),
            cancellationToken);

    private FileTransferResult Transfer(
        IReadOnlyList<string> sourcePaths,
        string destinationDirectory,
        FileTransferMode mode,
        FileConflictResolution conflictResolution,
        CancellationToken cancellationToken)
    {
        var transferred = 0;
        var skipped = 0;
        var failed = 0;
        var errors = new List<string>();
        var transferredSources = new List<string>();

        try
        {
            Directory.CreateDirectory(destinationDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or SecurityException)
        {
            return new FileTransferResult
            {
                FailedCount = 1,
                Errors = [$"Could not create destination folder: {exception.Message}"]
            };
        }

        foreach (var sourcePath in sourcePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var source = Path.GetFullPath(sourcePath);
                var sourceIsDirectory = Directory.Exists(source);
                if (!sourceIsDirectory && !File.Exists(source))
                {
                    throw new FileNotFoundException("The source item no longer exists.", source);
                }

                if (sourceIsDirectory && IsPathWithin(destinationDirectory, source))
                {
                    throw new IOException("A folder cannot be copied or moved into itself or one of its subfolders.");
                }

                var sourceParent = Path.GetDirectoryName(source.TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (mode == FileTransferMode.Move &&
                    sourceParent is not null &&
                    PathsEqual(sourceParent, destinationDirectory))
                {
                    skipped++;
                    continue;
                }

                var destination = ResolveDestination(
                    source, destinationDirectory, sourceIsDirectory, mode, conflictResolution);
                if (destination is null)
                {
                    skipped++;
                    continue;
                }

                if (sourceIsDirectory)
                {
                    TransferDirectory(source, destination, mode, conflictResolution, cancellationToken);
                }
                else
                {
                    TransferFile(source, destination, mode, conflictResolution, cancellationToken);
                }

                if (mode == FileTransferMode.Move)
                {
                    InvalidateMovedSource(source, sourceIsDirectory);
                    InvalidateDestination(destination, sourceIsDirectory);
                }
                else
                {
                    InvalidateDestination(destination, sourceIsDirectory);
                }

                transferred++;
                transferredSources.Add(source);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               ArgumentException or NotSupportedException or SecurityException)
            {
                failed++;
                errors.Add($"{Path.GetFileName(sourcePath)}: {exception.Message}");
            }
        }

        return new FileTransferResult
        {
            TransferredCount = transferred,
            SkippedCount = skipped,
            FailedCount = failed,
            Errors = errors,
            TransferredSourcePaths = transferredSources
        };
    }

    private static string? ResolveDestination(
        string source,
        string destinationDirectory,
        bool sourceIsDirectory,
        FileTransferMode mode,
        FileConflictResolution conflictResolution)
    {
        var name = Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var destination = Path.Combine(destinationDirectory, name);
        var exists = sourceIsDirectory ? Directory.Exists(destination) || File.Exists(destination)
            : File.Exists(destination) || Directory.Exists(destination);
        if (!exists)
        {
            return destination;
        }

        if (conflictResolution == FileConflictResolution.Skip)
        {
            return null;
        }

        if (conflictResolution == FileConflictResolution.Overwrite)
        {
            if (sourceIsDirectory && File.Exists(destination))
            {
                File.Delete(destination);
            }
            else if (!sourceIsDirectory && Directory.Exists(destination))
            {
                throw new IOException("A directory exists at the destination file path.");
            }

            return destination;
        }

        var sameParent = Path.GetDirectoryName(source);
        return GetUniquePath(
            source,
            destinationDirectory,
            mode == FileTransferMode.Copy && sameParent is not null &&
            PathsEqual(sameParent, destinationDirectory));
    }

    private static string GetUniquePath(string source, string destinationDirectory, bool sameParentCopy)
    {
        var sourceName = Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var name = Directory.Exists(source) ? sourceName : Path.GetFileNameWithoutExtension(sourceName);
        var extension = Directory.Exists(source) ? string.Empty : Path.GetExtension(sourceName);
        var firstSuffix = sameParentCopy ? " - Copy" : " (2)";
        var candidate = Path.Combine(destinationDirectory, $"{name}{firstSuffix}{extension}");
        var copyNumber = sameParentCopy ? 2 : 3;
        while (File.Exists(candidate) || Directory.Exists(candidate))
        {
            var suffix = sameParentCopy ? $" - Copy ({copyNumber})" : $" ({copyNumber})";
            candidate = Path.Combine(destinationDirectory, $"{name}{suffix}{extension}");
            copyNumber++;
        }

        return candidate;
    }

    private static void TransferFile(
        string source,
        string destination,
        FileTransferMode mode,
        FileConflictResolution conflictResolution,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var overwrite = conflictResolution == FileConflictResolution.Overwrite;
        if (mode == FileTransferMode.Copy || !SameVolume(source, destination))
        {
            File.Copy(source, destination, overwrite);
            if (mode == FileTransferMode.Move)
            {
                File.Delete(source);
            }

            return;
        }

        File.Move(source, destination, overwrite);
    }

    private static void TransferDirectory(
        string source,
        string destination,
        FileTransferMode mode,
        FileConflictResolution conflictResolution,
        CancellationToken cancellationToken)
    {
        if (mode == FileTransferMode.Move &&
            !Directory.Exists(destination) &&
            SameVolume(source, destination))
        {
            Directory.Move(source, destination);
            return;
        }

        CopyDirectoryRecursive(source, destination, conflictResolution, cancellationToken);
        if (mode == FileTransferMode.Move)
        {
            Directory.Delete(source, recursive: true);
        }
    }

    private static void CopyDirectoryRecursive(
        string source,
        string destination,
        FileConflictResolution conflictResolution,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("Copying linked folders is not supported.");
        }

        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var target = Path.Combine(destination, Path.GetFileName(file));
            if (File.Exists(target) || Directory.Exists(target))
            {
                if (conflictResolution == FileConflictResolution.Skip)
                {
                    continue;
                }

                if (conflictResolution == FileConflictResolution.AutoRename)
                {
                    target = GetUniquePath(file, destination, sameParentCopy: false);
                }
                else if (Directory.Exists(target))
                {
                    Directory.Delete(target, recursive: true);
                }
            }

            File.Copy(file, target, conflictResolution == FileConflictResolution.Overwrite);
        }

        foreach (var child in Directory.EnumerateDirectories(source))
        {
            var target = Path.Combine(destination, Path.GetFileName(child));
            if (File.Exists(target))
            {
                if (conflictResolution == FileConflictResolution.Skip)
                {
                    continue;
                }

                if (conflictResolution == FileConflictResolution.AutoRename)
                {
                    target = GetUniquePath(child, destination, sameParentCopy: false);
                }
                else
                {
                    File.Delete(target);
                }
            }

            CopyDirectoryRecursive(child, target, conflictResolution, cancellationToken);
        }
    }

    private void InvalidateMovedSource(string source, bool isDirectory)
    {
        if (isDirectory)
        {
            _imageCache.InvalidateDirectory(source);
            _imageProperties.InvalidateDirectory(source);
        }
        else
        {
            _imageCache.Invalidate(source);
            _imageProperties.Invalidate(source);
        }
    }

    private void InvalidateDestination(string destination, bool isDirectory)
    {
        if (isDirectory)
        {
            _imageCache.InvalidateDirectory(destination);
            _imageProperties.InvalidateDirectory(destination);
        }
        else
        {
            _imageCache.Invalidate(destination);
            _imageProperties.Invalidate(destination);
        }
    }

    private static bool SameVolume(string first, string second) =>
        string.Equals(
            Path.GetPathRoot(Path.GetFullPath(first)),
            Path.GetPathRoot(Path.GetFullPath(second)),
            StringComparison.OrdinalIgnoreCase);

    private static bool PathsEqual(string first, string second) =>
        string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

    private static bool IsPathWithin(string path, string directory)
    {
        var root = Path.GetFullPath(directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
