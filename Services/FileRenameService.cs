using System.IO;
using System.Security;

namespace VibeSee.Services;

public static class FileRenameService
{
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string? ValidateName(string currentPath, string newName, bool isDirectory)
    {
        var formatError = ValidateNameFormat(newName);
        if (formatError is not null)
        {
            return formatError;
        }

        var fullCurrentPath = Path.GetFullPath(currentPath);
        var directory = Path.GetDirectoryName(fullCurrentPath);
        if (directory is null || (isDirectory ? !Directory.Exists(fullCurrentPath) : !File.Exists(fullCurrentPath)))
        {
            return "The selected item no longer exists.";
        }

        return ValidateAvailableName(directory, fullCurrentPath, newName);
    }

    public static string? ValidateNewName(string directory, string newName)
    {
        var formatError = ValidateNameFormat(newName);
        if (formatError is not null)
        {
            return formatError;
        }

        return ValidateAvailableName(Path.GetFullPath(directory), null, newName);
    }

    private static string? ValidateNameFormat(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            return "Enter a name that is not empty or whitespace.";
        }

        if (newName is "." or "..")
        {
            return "The name cannot be \".\" or \"..\".";
        }

        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            newName.IndexOf('/') >= 0 ||
            newName.IndexOf('\\') >= 0 ||
            newName.Any(char.IsControl) ||
            Path.IsPathRooted(newName) ||
            !newName.Equals(Path.GetFileName(newName), StringComparison.Ordinal))
        {
            return "The name contains a character that is not allowed in a file or folder name.";
        }

        if (newName.EndsWith('.') || newName.EndsWith(' '))
        {
            return "Names cannot end with a period or a space.";
        }

        var deviceName = newName.Split('.')[0].TrimEnd(' ', '.');
        if (ReservedDeviceNames.Contains(deviceName))
        {
            return "That name is reserved by Windows.";
        }

        return null;
    }

    private static string? ValidateAvailableName(
        string directory,
        string? fullCurrentPath,
        string newName)
    {
        try
        {
            foreach (var existingPath in Directory.EnumerateFileSystemEntries(directory))
            {
                if (fullCurrentPath is not null &&
                    existingPath.Equals(fullCurrentPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (Path.GetFileName(existingPath).Equals(newName, StringComparison.OrdinalIgnoreCase))
                {
                    return "An item with that name already exists in this folder.";
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or SecurityException)
        {
            return $"The name could not be checked in this folder: {exception.Message}";
        }

        return null;
    }

    public static string Rename(
        string oldPath,
        string newName,
        bool isDirectory,
        ImageCacheService imageCache,
        ImagePropertiesService imageProperties)
    {
        var fullOldPath = Path.GetFullPath(oldPath);
        var validationError = ValidateName(fullOldPath, newName, isDirectory);
        if (validationError is not null)
        {
            throw new FileRenameException(validationError);
        }

        var parent = Path.GetDirectoryName(fullOldPath)
            ?? throw new FileRenameException("The selected item has no parent folder.");
        var newPath = Path.GetFullPath(Path.Combine(parent, newName));
        var parentPrefix = Path.GetFullPath(parent)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
            Path.DirectorySeparatorChar;
        if (!newPath.StartsWith(parentPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new FileRenameException("The rename destination is outside the selected folder.");
        }

        if (newPath.Equals(fullOldPath, StringComparison.Ordinal))
        {
            return fullOldPath;
        }

        try
        {
            if (newPath.Equals(fullOldPath, StringComparison.OrdinalIgnoreCase))
            {
                RenameThroughTemporaryPath(fullOldPath, newPath, parent, isDirectory);
            }
            else if (isDirectory)
            {
                Directory.Move(fullOldPath, newPath);
            }
            else
            {
                File.Move(fullOldPath, newPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or SecurityException)
        {
            throw new FileRenameException($"Could not rename \"{Path.GetFileName(fullOldPath)}\": {exception.Message}",
                exception);
        }

        if (isDirectory)
        {
            imageCache.InvalidateDirectory(fullOldPath);
            imageCache.InvalidateDirectory(newPath);
            imageProperties.InvalidateDirectory(fullOldPath);
            imageProperties.InvalidateDirectory(newPath);
        }
        else
        {
            imageCache.Invalidate(fullOldPath);
            imageCache.Invalidate(newPath);
            imageProperties.Invalidate(fullOldPath);
            imageProperties.Invalidate(newPath);
        }

        return newPath;
    }

    private static void RenameThroughTemporaryPath(string oldPath, string newPath, string parent, bool isDirectory)
    {
        string temporaryPath;
        do
        {
            temporaryPath = Path.Combine(parent, $".{Guid.NewGuid():N}.vibesee-rename");
        } while (File.Exists(temporaryPath) || Directory.Exists(temporaryPath));

        Move(oldPath, temporaryPath, isDirectory);
        try
        {
            Move(temporaryPath, newPath, isDirectory);
        }
        catch (Exception renameException) when (renameException is IOException or UnauthorizedAccessException or
                                                ArgumentException or NotSupportedException or SecurityException)
        {
            try
            {
                Move(temporaryPath, oldPath, isDirectory);
            }
            catch (Exception restoreException) when (restoreException is IOException or UnauthorizedAccessException or
                                                     ArgumentException or NotSupportedException or SecurityException)
            {
                throw new IOException(
                    $"The rename failed and the original name could not be restored. The item remains at \"{temporaryPath}\". " +
                    $"Rename error: {renameException.Message} Restore error: {restoreException.Message}",
                    new AggregateException(renameException, restoreException));
            }

            throw;
        }
    }

    private static void Move(string oldPath, string newPath, bool isDirectory)
    {
        if (isDirectory)
        {
            Directory.Move(oldPath, newPath);
        }
        else
        {
            File.Move(oldPath, newPath);
        }
    }
}

public sealed class FileRenameException(string message, Exception? innerException = null)
    : IOException(message, innerException);
