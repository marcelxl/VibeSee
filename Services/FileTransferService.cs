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
        string destinationRoot;

        try
        {
            destinationRoot = ResolveDestinationRoot(destinationDirectory);
            Directory.CreateDirectory(destinationRoot);
            EnsureDestinationDirectoryIsSafe(destinationRoot, destinationRoot);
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

                ThrowIfReparsePoint(source, "The source item is a linked file or folder.");
                if (sourceIsDirectory && IsPathWithin(destinationRoot, source))
                {
                    throw new IOException("A folder cannot be copied or moved into itself or one of its subfolders.");
                }

                var sourceParent = Path.GetDirectoryName(source.TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (mode == FileTransferMode.Move &&
                    sourceParent is not null &&
                    PathsEqual(sourceParent, destinationRoot))
                {
                    skipped++;
                    continue;
                }

                var destination = ResolveDestination(
                    source, destinationRoot, sourceIsDirectory, mode, conflictResolution);
                if (destination is null)
                {
                    skipped++;
                    continue;
                }

                if (sourceIsDirectory)
                {
                    TransferDirectory(
                        source,
                        destination,
                        destinationRoot,
                        mode,
                        conflictResolution,
                        cancellationToken);
                }
                else
                {
                    TransferFile(
                        source,
                        destination,
                        destinationRoot,
                        mode,
                        conflictResolution,
                        cancellationToken);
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
        ValidateLeafName(name);
        var destination = ResolveContainedPath(destinationDirectory, name);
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
            ThrowIfReparsePointIfExists(destination, "The destination is a linked file or folder.");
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
        ValidateLeafName(sourceName);
        var firstSuffix = sameParentCopy ? " - Copy" : " (2)";
        var candidate = ResolveContainedPath(
            destinationDirectory,
            $"{name}{firstSuffix}{extension}");
        var copyNumber = sameParentCopy ? 2 : 3;
        while (File.Exists(candidate) || Directory.Exists(candidate))
        {
            var suffix = sameParentCopy ? $" - Copy ({copyNumber})" : $" ({copyNumber})";
            candidate = ResolveContainedPath(
                destinationDirectory,
                $"{name}{suffix}{extension}");
            copyNumber++;
        }

        return candidate;
    }

    private static void TransferFile(
        string source,
        string destination,
        string destinationRoot,
        FileTransferMode mode,
        FileConflictResolution conflictResolution,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureContainedDestination(destinationRoot, destination);
        ThrowIfReparsePoint(source, "The source item is a linked file.");
        ThrowIfReparsePointIfExists(destination, "The destination is a linked file or folder.");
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
        string destinationRoot,
        FileTransferMode mode,
        FileConflictResolution conflictResolution,
        CancellationToken cancellationToken)
    {
        EnsureContainedDestination(destinationRoot, destination);
        ThrowIfReparsePoint(source, "Copying linked folders is not supported.");
        if (mode == FileTransferMode.Move &&
            !Directory.Exists(destination) &&
            SameVolume(source, destination))
        {
            Directory.Move(source, destination);
            return;
        }

        CopyDirectoryRecursive(
            source,
            destination,
            destinationRoot,
            conflictResolution,
            cancellationToken);
        if (mode == FileTransferMode.Move)
        {
            Directory.Delete(source, recursive: true);
        }
    }

    private static void CopyDirectoryRecursive(
        string source,
        string destination,
        string destinationRoot,
        FileConflictResolution conflictResolution,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureContainedDestination(destinationRoot, destination);
        ThrowIfReparsePoint(source, "Copying linked folders is not supported.");
        EnsureDestinationDirectoryIsSafe(destination, destinationRoot);

        Directory.CreateDirectory(destination);
        EnsureDestinationDirectoryIsSafe(destination, destinationRoot);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfReparsePoint(file, "Copying linked files is not supported.");
            var target = ResolveContainedPath(destination, Path.GetFileName(file));
            EnsureContainedDestination(destinationRoot, target);
            ThrowIfReparsePointIfExists(target, "The destination is a linked file or folder.");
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
                    EnsureDirectoryTreeHasNoReparsePoints(target, destinationRoot);
                    Directory.Delete(target, recursive: true);
                }
            }

            EnsureContainedDestination(destinationRoot, target);
            File.Copy(file, target, conflictResolution == FileConflictResolution.Overwrite);
        }

        foreach (var child in Directory.EnumerateDirectories(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfReparsePoint(child, "Copying linked folders is not supported.");
            var target = ResolveContainedPath(destination, Path.GetFileName(child));
            EnsureContainedDestination(destinationRoot, target);
            ThrowIfReparsePointIfExists(target, "The destination is a linked file or folder.");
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

            CopyDirectoryRecursive(
                child,
                target,
                destinationRoot,
                conflictResolution,
                cancellationToken);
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

    private static string ResolveDestinationRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            throw new ArgumentException("The destination folder path is invalid.", nameof(path));
        }

        return Path.GetFullPath(path);
    }

    private static string ResolveContainedPath(string directory, string name)
    {
        ValidateLeafName(name);
        var fullDirectory = Path.GetFullPath(directory);
        var path = Path.GetFullPath(Path.Combine(fullDirectory, name));
        EnsureContainedDestination(fullDirectory, path);
        return path;
    }

    private static void EnsureContainedDestination(string root, string destination)
    {
        var normalizedRoot = NormalizeRoot(root);
        var fullDestination = Path.GetFullPath(destination);
        if (!fullDestination.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException($"The destination path is outside the selected folder: '{fullDestination}'.");
        }
    }

    private static string NormalizeRoot(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
               Path.DirectorySeparatorChar;
    }

    private static void ValidateLeafName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) ||
            name is "." or ".." ||
            name.IndexOf('/') >= 0 ||
            name.IndexOf('\\') >= 0 ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.Any(char.IsControl) ||
            Path.IsPathRooted(name) ||
            !string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal))
        {
            throw new ArgumentException("The destination name must be a valid leaf file name.", nameof(name));
        }
    }

    private static void ThrowIfReparsePoint(string path, string message)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException(message);
        }
    }

    private static void ThrowIfReparsePointIfExists(string path, string message)
    {
        if ((File.Exists(path) || Directory.Exists(path)) &&
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException(message);
        }
    }

    private static void EnsureDestinationDirectoryIsSafe(string destination, string root)
    {
        var current = Path.GetFullPath(destination);
        var rootPath = Path.GetFullPath(root);
        if (!current.Equals(rootPath, StringComparison.OrdinalIgnoreCase))
        {
            EnsureContainedDestination(rootPath, current);
        }

        if (Directory.Exists(current))
        {
            var volumeRoot = Path.GetPathRoot(rootPath);
            EnsureDirectoryTreeHasNoReparsePoints(
                current,
                volumeRoot ?? rootPath);
        }
    }

    private static void EnsureDirectoryTreeHasNoReparsePoints(string path, string root)
    {
        var normalizedRoot = Path.GetFullPath(root);
        var current = Path.GetFullPath(path);
        while (true)
        {
            if (Directory.Exists(current) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException($"The destination contains a linked folder: '{current}'.");
            }

            if (current.Equals(
                    normalizedRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var parent = Path.GetDirectoryName(current);
            if (parent is null || parent.Equals(current, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            current = parent;
        }
    }
}
