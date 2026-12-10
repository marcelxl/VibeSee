using System.Globalization;
using System.IO;
using System.Security;
using System.Text;

namespace VibeSee.Services;

public enum BatchRenameStatus
{
    Ready,
    Unchanged,
    InvalidFilename,
    DuplicateTarget,
    AlreadyExists
}

public enum BatchRenameCaseMode
{
    NoChange,
    Lowercase,
    Uppercase,
    TitleCase
}

public enum BatchRenameExtensionMode
{
    KeepOriginal,
    Lowercase,
    Uppercase
}

public sealed record BatchRenameOptions(
    string Find,
    string Replace,
    bool MatchCase,
    string Template,
    long StartAt,
    long Increment,
    int Digits,
    BatchRenameCaseMode CaseMode,
    BatchRenameExtensionMode ExtensionMode,
    bool AutoResolveConflicts);

public sealed record BatchRenamePreviewItem(
    string SourcePath,
    string CurrentName,
    string NewName,
    BatchRenameStatus Status,
    string? Detail = null)
{
    public bool CanRename => Status == BatchRenameStatus.Ready;
}

public sealed record BatchRenamePreview(
    IReadOnlyList<BatchRenamePreviewItem> Items,
    string? FolderError = null);

public sealed record BatchRenameFailure(string SourcePath, string Reason);

public sealed record BatchRenameSuccess(string OldPath, string NewPath);

public sealed record BatchRenameExecutionResult(
    IReadOnlyList<BatchRenameSuccess> Renamed,
    IReadOnlyList<BatchRenameFailure> Skipped,
    string? DescriptionError);

public static class BatchRenameService
{
    private const int MaximumPathLength = 260;
    private const int MaximumFileNameLength = 255;
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static async Task<IReadOnlyDictionary<string, DateTime>> ReadTransformationDatesAsync(
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        return await Task.Run(() =>
        {
            var metadata = new ExifMetadataService();
            var dates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fallback = File.GetLastWriteTime(path);
                var taken = metadata.Read(path, cancellationToken)
                    .Groups
                    .FirstOrDefault(group => group.Category.Equals("Dates", StringComparison.Ordinal))
                    ?.Entries
                    .FirstOrDefault(entry => entry.Property.Equals("Date Taken", StringComparison.Ordinal))
                    ?.Value;
                dates[path] = taken is not null &&
                              DateTime.TryParseExact(
                                  taken,
                                  "yyyy-MM-dd HH:mm:ss",
                                  CultureInfo.InvariantCulture,
                                  DateTimeStyles.None,
                                  out var parsed)
                    ? parsed
                    : fallback;
            }

            return dates;
        }, cancellationToken).ConfigureAwait(false);
    }

    public static BatchRenamePreview BuildPreview(
        string directory,
        IReadOnlyList<string> sourcePaths,
        BatchRenameOptions options,
        IReadOnlyDictionary<string, DateTime> transformationDates)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(sourcePaths);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(transformationDates);

        var fullDirectory = Path.GetFullPath(directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var sourceSet = sourcePaths
            .Select(Path.GetFullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        string? folderError = null;
        HashSet<string> existingNames;
        try
        {
            existingNames = Directory
                .EnumerateFileSystemEntries(fullDirectory)
                .Select(Path.GetFullPath)
                .Where(path => !sourceSet.Contains(path))
                .Select(Path.GetFileName)
                .Where(name => name is not null)
                .ToHashSet(StringComparer.OrdinalIgnoreCase)!;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or SecurityException)
        {
            folderError = $"The folder could not be checked for conflicts: {exception.Message}";
            existingNames = [];
        }

        var candidates = new List<PreviewCandidate>(sourcePaths.Count);
        for (var index = 0; index < sourcePaths.Count; index++)
        {
            var sourcePath = Path.GetFullPath(sourcePaths[index]);
            var validationError = ValidateContainedSource(fullDirectory, sourcePath);
            var oldName = Path.GetFileName(sourcePath);
            var newName = TransformName(
                oldName,
                index,
                options,
                transformationDates.TryGetValue(sourcePath, out var transformationDate)
                    ? transformationDate
                    : File.GetLastWriteTime(sourcePath));
            if (validationError is not null)
            {
                newName = oldName;
            }

            var formatError = validationError ?? ValidateNewName(fullDirectory, newName);
            candidates.Add(new PreviewCandidate(sourcePath, oldName, newName, formatError));
        }

        var finalNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            if (candidate.FormatError is not null)
            {
                continue;
            }

            if (options.AutoResolveConflicts &&
                (finalNames.Contains(candidate.NewName) || existingNames.Contains(candidate.NewName)))
            {
                candidate.NewName = ResolveConflict(candidate.NewName, finalNames, existingNames);
                candidate.FormatError = ValidateNewName(fullDirectory, candidate.NewName);
            }

            if (candidate.FormatError is null)
            {
                finalNames.Add(candidate.NewName);
            }
        }

        var nameCounts = candidates
            .Where(candidate => candidate.FormatError is null)
            .GroupBy(candidate => candidate.NewName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        var items = candidates.Select(candidate =>
        {
            BatchRenameStatus status;
            string? detail = candidate.FormatError;
            if (candidate.FormatError is not null)
            {
                status = BatchRenameStatus.InvalidFilename;
            }
            else if (!options.AutoResolveConflicts &&
                     nameCounts.TryGetValue(candidate.NewName, out var count) &&
                     count > 1)
            {
                status = BatchRenameStatus.DuplicateTarget;
                detail = "Another selected file resolves to the same target name.";
            }
            else if (!options.AutoResolveConflicts && existingNames.Contains(candidate.NewName))
            {
                status = BatchRenameStatus.AlreadyExists;
                detail = "A file or folder with that name already exists in this folder.";
            }
            else if (candidate.NewName.Equals(candidate.CurrentName, StringComparison.Ordinal))
            {
                status = BatchRenameStatus.Unchanged;
            }
            else
            {
                status = BatchRenameStatus.Ready;
            }

            return new BatchRenamePreviewItem(
                candidate.SourcePath,
                candidate.CurrentName,
                candidate.NewName,
                status,
                detail);
        }).ToArray();

        return new BatchRenamePreview(items, folderError);
    }

    public static BatchRenameExecutionResult Execute(
        string directory,
        IReadOnlyList<BatchRenamePreviewItem> readyItems,
        bool updateDescriptions)
    {
        var fullDirectory = Path.GetFullPath(directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var skipped = new List<BatchRenameFailure>();
        var moved = new List<TemporaryMove>();
        try
        {
            foreach (var item in readyItems.Where(item => item.Status == BatchRenameStatus.Ready))
            {
                var oldPath = Path.GetFullPath(item.SourcePath);
                var temporaryPath = CreateTemporaryPath(fullDirectory, Path.GetFileName(oldPath));
                var containmentError = ValidateContainedSource(fullDirectory, oldPath);
                if (containmentError is not null)
                {
                    skipped.Add(new BatchRenameFailure(oldPath, containmentError));
                    continue;
                }

                try
                {
                    File.Move(oldPath, temporaryPath);
                    moved.Add(new TemporaryMove(oldPath, temporaryPath, item.NewName));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                   NotSupportedException or SecurityException)
                {
                    skipped.Add(new BatchRenameFailure(oldPath, exception.Message));
                }
            }
        }
        catch
        {
            RollBackTemporaryMoves(moved, skipped);
            throw;
        }

        var renamed = new List<BatchRenameSuccess>();
        foreach (var move in moved)
        {
            var finalPath = Path.GetFullPath(Path.Combine(fullDirectory, move.NewName));
            if (!IsContained(fullDirectory, finalPath))
            {
                skipped.Add(new BatchRenameFailure(move.OldPath, "The destination is outside the selected folder."));
                RestoreTemporaryMove(move, skipped);
                continue;
            }

            try
            {
                File.Move(move.TemporaryPath, finalPath);
                renamed.Add(new BatchRenameSuccess(move.OldPath, finalPath));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               ArgumentException or NotSupportedException or SecurityException)
            {
                skipped.Add(new BatchRenameFailure(move.OldPath, exception.Message));
                RestoreTemporaryMove(move, skipped);
            }
        }

        string? descriptionError = null;
        if (updateDescriptions && renamed.Count > 0)
        {
            try
            {
                DescriptIonService.RenameEntries(
                    renamed.Select(item => (item.OldPath, item.NewPath)).ToArray());
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               ArgumentException or NotSupportedException or SecurityException)
            {
                descriptionError = exception.Message;
            }
        }

        return new BatchRenameExecutionResult(renamed, skipped, descriptionError);
    }

    public static bool RequiresDateTokens(string template) =>
        template.Contains("[date]", StringComparison.OrdinalIgnoreCase) ||
        template.Contains("[time]", StringComparison.OrdinalIgnoreCase);

    private static string TransformName(
        string oldName,
        int index,
        BatchRenameOptions options,
        DateTime transformationDate)
    {
        var originalBase = Path.GetFileNameWithoutExtension(oldName);
        var baseName = originalBase;
        if (!string.IsNullOrEmpty(options.Find))
        {
            baseName = baseName.Replace(
                options.Find,
                options.Replace,
                options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
        }

        var template = string.IsNullOrEmpty(options.Template) ? "*" : options.Template;
        var expanded = new StringBuilder(template.Length + baseName.Length);
        for (var position = 0; position < template.Length;)
        {
            if (template[position] == '*')
            {
                expanded.Append(baseName);
                position++;
                continue;
            }

            if (template[position] == '#')
            {
                var end = position;
                while (end < template.Length && template[end] == '#')
                {
                    end++;
                }

                var number = checked(options.StartAt + ((long)index * options.Increment));
                expanded.Append(number.ToString($"D{options.Digits}", CultureInfo.InvariantCulture));
                position = end;
                continue;
            }

            if (template.AsSpan(position).StartsWith("[date]", StringComparison.OrdinalIgnoreCase))
            {
                expanded.Append(transformationDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
                position += 6;
                continue;
            }

            if (template.AsSpan(position).StartsWith("[time]", StringComparison.OrdinalIgnoreCase))
            {
                expanded.Append(transformationDate.ToString("HHmmss", CultureInfo.InvariantCulture));
                position += 6;
                continue;
            }

            expanded.Append(template[position]);
            position++;
        }

        var transformedBase = options.CaseMode switch
        {
            BatchRenameCaseMode.Lowercase => expanded.ToString().ToLowerInvariant(),
            BatchRenameCaseMode.Uppercase => expanded.ToString().ToUpperInvariant(),
            BatchRenameCaseMode.TitleCase => CultureInfo.InvariantCulture.TextInfo
                .ToTitleCase(expanded.ToString().ToLowerInvariant()),
            _ => expanded.ToString()
        };
        var extension = Path.GetExtension(oldName);
        extension = options.ExtensionMode switch
        {
            BatchRenameExtensionMode.Lowercase => extension.ToLowerInvariant(),
            BatchRenameExtensionMode.Uppercase => extension.ToUpperInvariant(),
            _ => extension
        };
        return transformedBase + extension;
    }

    private static string ResolveConflict(
        string candidate,
        HashSet<string> batchNames,
        HashSet<string> existingNames)
    {
        var extension = Path.GetExtension(candidate);
        var baseName = Path.GetFileNameWithoutExtension(candidate);
        for (var suffix = 2; ; suffix++)
        {
            var resolved = $"{baseName}_{suffix}{extension}";
            if (!batchNames.Contains(resolved) && !existingNames.Contains(resolved))
            {
                return resolved;
            }
        }
    }

    private static string? ValidateNewName(string directory, string newName)
    {
        var baseName = Path.GetFileNameWithoutExtension(newName);
        if (string.IsNullOrEmpty(baseName))
        {
            return "The target base filename cannot be empty.";
        }

        if (baseName.EndsWith('.') || baseName.EndsWith(' '))
        {
            return "The target base filename cannot end with a period or a space.";
        }

        if (newName is "." or ".." || newName.Contains("..", StringComparison.Ordinal))
        {
            return "The target name cannot contain \"..\".";
        }

        if (newName.Length > MaximumFileNameLength)
        {
            return $"The target filename exceeds the {MaximumFileNameLength}-character limit.";
        }

        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            newName.IndexOf('/') >= 0 ||
            newName.IndexOf('\\') >= 0 ||
            Path.IsPathRooted(newName) ||
            !newName.Equals(Path.GetFileName(newName), StringComparison.Ordinal))
        {
            return "The target name contains a character that is not allowed in a Windows filename.";
        }

        if (newName.EndsWith('.') || newName.EndsWith(' '))
        {
            return "The target name cannot end with a period or a space.";
        }

        var deviceName = baseName.Split('.')[0].TrimEnd(' ', '.');
        if (ReservedDeviceNames.Contains(deviceName))
        {
            return "The target name is reserved by Windows.";
        }

        var fullPath = Path.GetFullPath(Path.Combine(directory, newName));
        if (!IsContained(directory, fullPath) || fullPath.Length > MaximumPathLength)
        {
            return $"The target path exceeds the {MaximumPathLength}-character Windows path limit or is outside the folder.";
        }

        return null;
    }

    private static string? ValidateContainedSource(string directory, string sourcePath)
    {
        var fullSource = Path.GetFullPath(sourcePath);
        if (!IsContained(directory, fullSource) || !File.Exists(fullSource))
        {
            return "The selected file is missing or outside the selected folder.";
        }

        return null;
    }

    private static bool IsContained(string directory, string path)
    {
        var directoryPrefix = directory + Path.DirectorySeparatorChar;
        return path.StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string CreateTemporaryPath(string directory, string oldName)
    {
        string name;
        do
        {
            var prefix = $".vibesee_tmp_{Guid.NewGuid():N}_";
            var available = MaximumFileNameLength - prefix.Length;
            var retainedName = oldName.Length <= available
                ? oldName
                : oldName[^available..];
            name = prefix + retainedName;
        } while (File.Exists(Path.Combine(directory, name)) || Directory.Exists(Path.Combine(directory, name)));

        return Path.Combine(directory, name);
    }

    private static void RestoreTemporaryMove(
        TemporaryMove move,
        List<BatchRenameFailure> skipped)
    {
        try
        {
            if (File.Exists(move.TemporaryPath))
            {
                File.Move(move.TemporaryPath, move.OldPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or SecurityException)
        {
            skipped.Add(new BatchRenameFailure(
                move.OldPath,
                $"Could not restore \"{move.TemporaryPath}\": {exception.Message}"));
        }
    }

    private static void RollBackTemporaryMoves(
        IEnumerable<TemporaryMove> moved,
        List<BatchRenameFailure> skipped)
    {
        foreach (var move in moved.Reverse())
        {
            RestoreTemporaryMove(move, skipped);
        }
    }

    private sealed class PreviewCandidate(
        string sourcePath,
        string currentName,
        string newName,
        string? formatError)
    {
        public string SourcePath { get; } = sourcePath;
        public string CurrentName { get; } = currentName;
        public string NewName { get; set; } = newName;
        public string? FormatError { get; set; } = formatError;
    }

    private sealed record TemporaryMove(string OldPath, string TemporaryPath, string NewName);
}
