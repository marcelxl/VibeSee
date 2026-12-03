using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;

namespace VibeSee.Models;

public sealed class ImageEntry : INotifyPropertyChanged
{
    private BitmapSource? _thumbnail;
    private string _imageProperties = string.Empty;

    public ImageEntry(string fullPath, long length, DateTime lastWriteTimeUtc)
    {
        FullPath = Path.GetFullPath(fullPath);
        Name = Path.GetFileName(FullPath);
        Extension = Path.GetExtension(FullPath).ToUpperInvariant();
        Length = length;
        LastWriteTimeUtc = lastWriteTimeUtc;
    }

    public string FullPath { get; }
    public string Name { get; }
    public string Extension { get; }
    public long Length { get; }
    public DateTime LastWriteTimeUtc { get; }
    public string LengthDisplay => FormatBytes(Length);
    public string ModifiedDisplay => LastWriteTimeUtc.ToLocalTime().ToString("g");

    public string ImageProperties
    {
        get => _imageProperties;
        set
        {
            if (_imageProperties == value)
            {
                return;
            }

            _imageProperties = value;
            OnPropertyChanged();
        }
    }

    public BitmapSource? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (ReferenceEquals(_thumbnail, value))
            {
                return;
            }

            _thumbnail = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.#} {units[unit]}";
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
