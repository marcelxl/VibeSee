using System.IO;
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

    public Task<IReadOnlyList<string>> GetSubdirectoriesAsync(string path, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(
            () => Directory.EnumerateDirectories(path)
                .OrderBy(directory => directory, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            cancellationToken);

    public Task<IReadOnlyList<ImageEntry>> GetImagesAsync(string path, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<ImageEntry>>(
            () => Directory.EnumerateFiles(path)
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

    public bool IsSupportedImage(string path) => SupportedExtensions.Contains(Path.GetExtension(path));
}
