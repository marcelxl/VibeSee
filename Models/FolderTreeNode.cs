using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace VibeSee.Models;

public sealed class FolderTreeNode : INotifyPropertyChanged
{
    private ImageSource? _icon;
    private bool _isExpanded;
    private bool _isSelected;

    public FolderTreeNode(
        string displayName,
        string? path,
        ImageSource? icon,
        bool isComputer = false,
        bool isPlaceholder = false)
    {
        DisplayName = displayName;
        Path = path;
        _icon = icon;
        IsComputer = isComputer;
        IsPlaceholder = isPlaceholder;
    }

    public string DisplayName { get; }
    public string? Path { get; }
    public bool IsComputer { get; }
    public bool IsPlaceholder { get; }
    public ObservableCollection<FolderTreeNode> Children { get; } = [];
    public bool ChildrenLoaded { get; set; }
    public bool IsLoading { get; set; }
    public Task? ChildrenLoadTask { get; set; }

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (ReferenceEquals(_icon, value))
            {
                return;
            }

            _icon = value;
            OnPropertyChanged();
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
            {
                return;
            }

            _isExpanded = value;
            OnPropertyChanged();
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
