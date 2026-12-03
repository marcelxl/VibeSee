using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.ComponentModel;
using System.Windows.Media.Imaging;

namespace VibeSee.Services;

public enum TimestampMode
{
    Specific,
    Shift,
    Exif
}

public sealed record TimestampApplyOptions(
    TimestampMode Mode,
    DateTime? SpecificDateTime,
    TimeSpan? Shift,
    bool ChangeModified,
    bool ChangeCreated,
    bool ChangeAccessed);

public sealed record TimestampApplyResult(
    int TotalCount,
    int UpdatedCount,
    int SkippedNoExifCount,
    int FailedCount,
    IReadOnlyList<TimestampItemError> Errors);

public sealed record TimestampItemError(string Path, string Message);

public static class TimestampService
{
    public static bool TryReadExifDateTaken(string filePath, out DateTime dateTaken)
    {
        dateTaken = default;

        try
        {
            var fullPath = Path.GetFullPath(filePath);
            using var stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            var decoder = BitmapDecoder.Create(
                stream,
                BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None);
            if (decoder.Frames.Count == 0)
            {
                return false;
            }

            if (decoder.Frames[0].Metadata is not BitmapMetadata metadata)
            {
                return false;
            }

            foreach (var query in new[]
                     {
                         "/app1/ifd/exif:{ushort=36867}",
                         "/ifd/exif:{ushort=36867}",
                         "/app1/ifd/exif:{ushort=36868}",
                         "/ifd/exif:{ushort=36868}",
                         "/app1/ifd/{ushort=306}",
                         "/ifd/{ushort=306}"
                     })
            {
                try
                {
                    var value = metadata.GetQuery(query);
                    if (value is string raw &&
                        TryParseExifDate(raw, out dateTaken))
                    {
                        return true;
                    }
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or
                                                   NotSupportedException or COMException or
                                                   FormatException or OverflowException)
                {
                }
            }

            try
            {
                var dateTakenValue = metadata.DateTaken;
                if (TryParseExifDate(dateTakenValue, out dateTaken))
                {
                    return true;
                }
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or
                                               NotSupportedException or COMException or
                                               FormatException or OverflowException)
            {
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or
                                           InvalidOperationException or COMException or SecurityException or
                                           FormatException or OverflowException)
        {
        }

        return false;
    }

    public static TimestampApplyResult ApplyTimestamps(
        IReadOnlyList<string> paths,
        TimestampApplyOptions options)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(options);

        var updatedCount = 0;
        var skippedNoExifCount = 0;
        var failedCount = 0;
        var errors = new List<TimestampItemError>();

        foreach (var path in paths)
        {
            try
            {
                var fullPath = Path.GetFullPath(path);
                var isDirectory = Directory.Exists(fullPath);
                var isFile = File.Exists(fullPath);
                if (!isDirectory && !isFile)
                {
                    failedCount++;
                    errors.Add(new TimestampItemError(fullPath, "The item no longer exists."));
                    continue;
                }

                DateTime? exifDateTaken = null;
                if (options.Mode == TimestampMode.Exif)
                {
                    if (isDirectory)
                    {
                        skippedNoExifCount++;
                        continue;
                    }

                    if (!TryReadExifDateTaken(fullPath, out var dateTaken))
                    {
                        skippedNoExifCount++;
                        continue;
                    }

                    exifDateTaken = dateTaken;
                }

                if (isDirectory)
                {
                    ApplyDirectoryTimestamps(fullPath, options, exifDateTaken);
                }
                else
                {
                    ApplyFileTimestamps(fullPath, options, exifDateTaken);
                }

                updatedCount++;
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or
                                               ArgumentException or NotSupportedException or
                                               SecurityException or ArgumentOutOfRangeException or
                                               OverflowException or FormatException or Win32Exception)
            {
                failedCount++;
                var message = exception is UnauthorizedAccessException
                    ? "Access denied."
                    : exception is IOException
                        ? "The item is locked or cannot be changed."
                        : "The timestamp value is invalid.";
                string errorPath;
                try
                {
                    errorPath = Path.GetFullPath(path);
                }
                catch (Exception)
                {
                    errorPath = path;
                }

                errors.Add(new TimestampItemError(
                    errorPath,
                    message));
            }
        }

        return new TimestampApplyResult(
            paths.Count,
            updatedCount,
            skippedNoExifCount,
            failedCount,
            errors);
    }

    private static void ApplyFileTimestamps(
        string path,
        TimestampApplyOptions options,
        DateTime? exifDateTaken)
    {
        if (options.ChangeCreated)
        {
            var creationTime = ResolveTimestamp(
                File.GetCreationTime(path),
                options,
                exifDateTaken);
            File.SetCreationTime(path, creationTime);
        }

        if (options.ChangeModified)
        {
            var lastWriteTime = ResolveTimestamp(
                File.GetLastWriteTime(path),
                options,
                exifDateTaken);
            File.SetLastWriteTime(path, lastWriteTime);
        }

        if (options.ChangeAccessed)
        {
            var lastAccessTime = ResolveTimestamp(
                File.GetLastAccessTime(path),
                options,
                exifDateTaken);
            File.SetLastAccessTime(path, lastAccessTime);
        }
    }

    private static void ApplyDirectoryTimestamps(
        string path,
        TimestampApplyOptions options,
        DateTime? exifDateTaken)
    {
        if (options.ChangeCreated)
        {
            var creationTime = ResolveTimestamp(
                Directory.GetCreationTime(path),
                options,
                exifDateTaken);
            Directory.SetCreationTime(path, creationTime);
        }

        if (options.ChangeModified)
        {
            var lastWriteTime = ResolveTimestamp(
                Directory.GetLastWriteTime(path),
                options,
                exifDateTaken);
            Directory.SetLastWriteTime(path, lastWriteTime);
        }

        if (options.ChangeAccessed)
        {
            var lastAccessTime = ResolveTimestamp(
                Directory.GetLastAccessTime(path),
                options,
                exifDateTaken);
            Directory.SetLastAccessTime(path, lastAccessTime);
        }
    }

    private static DateTime ResolveTimestamp(
        DateTime existing,
        TimestampApplyOptions options,
        DateTime? exifDateTaken)
    {
        var resolved = options.Mode switch
        {
            TimestampMode.Specific => options.SpecificDateTime
                ?? throw new ArgumentException("A specific date and time is required.", nameof(options)),
            TimestampMode.Shift => existing.Add(
                options.Shift ?? throw new ArgumentException("A timestamp shift is required.", nameof(options))),
            TimestampMode.Exif => exifDateTaken
                ?? throw new InvalidOperationException("EXIF Date Taken is unavailable."),
            _ => throw new ArgumentOutOfRangeException(nameof(options.Mode), options.Mode, "Unknown timestamp mode.")
        };

        if (resolved.Year is < 1601 or > 9999)
        {
            throw new ArgumentOutOfRangeException(
                nameof(resolved),
                "The resulting timestamp is outside the supported NTFS file time range.");
        }

        return DateTime.SpecifyKind(resolved, DateTimeKind.Local);
    }

    private static bool TryParseExifDate(string? value, out DateTime dateTaken)
    {
        dateTaken = default;
        if (string.IsNullOrWhiteSpace(value) ||
            value.Trim().TrimEnd('\0').StartsWith("0000:", StringComparison.Ordinal))
        {
            return false;
        }

        var normalized = value.Trim().TrimEnd('\0').Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        if (!DateTime.TryParseExact(
                normalized,
                "yyyy:MM:dd HH:mm:ss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out dateTaken) &&
            !DateTime.TryParse(
                normalized,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out dateTaken) &&
            !DateTime.TryParse(
                normalized,
                CultureInfo.CurrentCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out dateTaken))
        {
            return false;
        }

        dateTaken = DateTime.SpecifyKind(dateTaken, DateTimeKind.Local);
        return true;
    }
}
