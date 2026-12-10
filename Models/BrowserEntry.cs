using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VibeSee.Services;

namespace VibeSee.Models;

public enum BrowserEntryKind
{
    ParentDirectory,
    Directory,
    Drive,
    Image,
    File
}

public sealed class BrowserEntry : INotifyPropertyChanged
{
    private string _description;
    private string _descriptionEditText = string.Empty;
    private string _nameEditText = string.Empty;
    private bool _isEditingDescription;
    private bool _isEditingName;

    private BrowserEntry(
        BrowserEntryKind kind,
        string fullPath,
        string name,
        string extension,
        long? length,
        DateTime? lastWriteTimeUtc,
        ImageEntry? image,
        string? lengthDisplay,
        ImageSource? icon,
        bool isDriveReady = true,
        string description = "")
    {
        Kind = kind;
        FullPath = fullPath;
        Name = name;
        Extension = extension;
        Length = length;
        LastWriteTimeUtc = lastWriteTimeUtc;
        LengthDisplay = lengthDisplay ?? (length is null ? string.Empty : ImageEntry.FormatBytes(length.Value));
        ModifiedDisplay = lastWriteTimeUtc?.ToLocalTime().ToString("g") ?? string.Empty;
        Image = image;
        Icon = icon;
        IsDriveReady = isDriveReady;
        _description = description;
        if (image is not null)
        {
            image.PropertyChanged += Image_PropertyChanged;
        }
    }

    public BrowserEntryKind Kind { get; }
    public string FullPath { get; }
    public string Name { get; }
    public string Extension { get; }
    public long? Length { get; }
    public DateTime? LastWriteTimeUtc { get; }
    public string LengthDisplay { get; }
    public string ModifiedDisplay { get; }
    public ImageEntry? Image { get; }
    public string DriveLetter => IsDrive
        ? (Path.GetPathRoot(FullPath) ?? FullPath).TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
        : string.Empty;
    public ImageSource? Icon { get; }
    public bool IsDriveReady { get; }
    public string ImageProperties => Image?.ImageProperties ?? string.Empty;
    public BitmapSource? Thumbnail => Image?.Thumbnail;
    public bool IsParentDirectory => Kind == BrowserEntryKind.ParentDirectory;
    public bool IsDirectory => Kind is BrowserEntryKind.ParentDirectory or BrowserEntryKind.Directory;
    public bool IsDrive => Kind == BrowserEntryKind.Drive;
    public bool IsImage => Kind == BrowserEntryKind.Image && Image is not null;
    public string ImageDimensions => GetImageDimensions();
    public string ThumbnailToolTip => GetThumbnailToolTip();
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public string Description
    {
        get => _description;
        set
        {
            if (_description == value)
            {
                return;
            }

            _description = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasDescription));
            OnPropertyChanged(nameof(ThumbnailToolTip));
        }
    }

    public string DescriptionEditText
    {
        get => _descriptionEditText;
        set
        {
            if (_descriptionEditText == value)
            {
                return;
            }

            _descriptionEditText = value;
            OnPropertyChanged();
        }
    }

    public string NameEditText
    {
        get => _nameEditText;
        set
        {
            if (_nameEditText == value)
            {
                return;
            }

            _nameEditText = value;
            OnPropertyChanged();
        }
    }

    public bool IsEditingDescription
    {
        get => _isEditingDescription;
        set
        {
            if (_isEditingDescription == value)
            {
                return;
            }

            _isEditingDescription = value;
            OnPropertyChanged();
        }
    }

    public bool IsEditingName
    {
        get => _isEditingName;
        set
        {
            if (_isEditingName == value)
            {
                return;
            }

            _isEditingName = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static BrowserEntry ParentDirectory(string path) =>
        new(BrowserEntryKind.ParentDirectory, path, "..", "Folder", null, null, null,
            null, ShellIconService.GetParentDirectoryIcon());

    public static BrowserEntry Directory(
        string path,
        DateTime lastWriteTimeUtc,
        string description = "") =>
        new(BrowserEntryKind.Directory, Path.GetFullPath(path),
            Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            "Folder", null, lastWriteTimeUtc, null, null, ShellIconService.GetFolderIcon(),
            description: description);

    public static BrowserEntry ImageFile(ImageEntry image, string description = "") =>
        new(BrowserEntryKind.Image, image.FullPath, image.Name, image.Extension,
            image.Length, image.LastWriteTimeUtc, image, null,
            ShellIconService.GetFileIcon(Path.GetExtension(image.FullPath)),
            description: description);

    public static BrowserEntry File(
        string path,
        long length,
        DateTime lastWriteTimeUtc,
        string description = "") =>
        new(BrowserEntryKind.File, Path.GetFullPath(path), Path.GetFileName(path),
            Path.GetExtension(path).ToUpperInvariant(), length, lastWriteTimeUtc, null, null,
            ShellIconService.GetFileIcon(Path.GetExtension(path)),
            description: description);

    public static BrowserEntry Drive(
        string path,
        string name,
        DriveType driveType,
        bool isReady,
        long? totalSize,
        long? freeSpace) =>
        new(BrowserEntryKind.Drive, Path.GetPathRoot(path) ?? path, name, "Drive", totalSize, null, null,
            totalSize is null || freeSpace is null
                ? null
                : $"{ImageEntry.FormatBytes(freeSpace.Value)} free of {ImageEntry.FormatBytes(totalSize.Value)}",
            ShellIconService.GetDriveIcon(path, driveType), isReady);

    private void Image_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImageEntry.ImageProperties))
        {
            OnPropertyChanged(nameof(ImageProperties));
            OnPropertyChanged(nameof(ImageDimensions));
            OnPropertyChanged(nameof(ThumbnailToolTip));
        }
        else if (e.PropertyName == nameof(ImageEntry.Thumbnail))
        {
            OnPropertyChanged(nameof(Thumbnail));
        }
    }

    private string GetImageDimensions()
    {
        if (!IsImage || string.IsNullOrWhiteSpace(ImageProperties))
        {
            return string.Empty;
        }

        var dimensions = ImageProperties.Split(' ', 2)[0].Split('x', StringSplitOptions.RemoveEmptyEntries);
        return dimensions.Length >= 2 ? $"{dimensions[0]}×{dimensions[1]}" : string.Empty;
    }

    private string GetThumbnailToolTip()
    {
        if (IsParentDirectory)
        {
            return "Parent folder";
        }

        if (!IsImage)
        {
            return Name;
        }

        var details = string.IsNullOrEmpty(ImageDimensions)
            ? $"{LengthDisplay} • {ModifiedDisplay}"
            : $"{ImageDimensions} • {LengthDisplay} • {ModifiedDisplay}";
        return string.IsNullOrWhiteSpace(Description)
            ? $"{Name}{Environment.NewLine}{details}"
            : $"{Name}{Environment.NewLine}{details}{Environment.NewLine}{Description}";
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
