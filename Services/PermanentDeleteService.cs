using System.IO;

namespace VibeSee.Services;

public static class PermanentDeleteService
{
    public static void DeleteFile(string path)
    {
        var fullPath = Path.GetFullPath(path);
        ClearReadOnlyAttribute(fullPath);
        File.Delete(fullPath);
    }

    public static void DeleteDirectory(string path)
    {
        var fullPath = Path.GetFullPath(path);
        ClearReadOnlyAttributesRecursively(fullPath);
        Directory.Delete(fullPath, recursive: true);
    }

    private static void ClearReadOnlyAttributesRecursively(string directoryPath)
    {
        var attributes = File.GetAttributes(directoryPath);
        ClearReadOnlyAttribute(directoryPath, attributes);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            return;
        }

        foreach (var filePath in Directory.EnumerateFiles(directoryPath))
        {
            ClearReadOnlyAttribute(filePath);
        }

        foreach (var childDirectoryPath in Directory.EnumerateDirectories(directoryPath))
        {
            ClearReadOnlyAttributesRecursively(childDirectoryPath);
        }
    }

    private static void ClearReadOnlyAttribute(string path) =>
        ClearReadOnlyAttribute(path, File.GetAttributes(path));

    private static void ClearReadOnlyAttribute(string path, FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReadOnly) != 0)
        {
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }
    }
}
