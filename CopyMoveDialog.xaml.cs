using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using VibeSee.Services;

namespace VibeSee;

public partial class CopyMoveDialog : Window
{
    private readonly FileTransferMode _mode;
    private readonly RecentFoldersService _recentFolders;
    private readonly ObservableCollection<string> _folders;
    private bool _isInitialized;
    private long _validationVersion;

    public CopyMoveDialog(
        FileTransferMode mode,
        string subtitle,
        RecentFoldersService recentFolders)
    {
        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        _mode = mode;
        _recentFolders = recentFolders;
        _folders = new ObservableCollection<string>(recentFolders.Folders);
        RecentFoldersList.ItemsSource = _folders;
        Title = mode == FileTransferMode.Copy ? "Copy to Folder" : "Move to Folder";
        DialogTitleText.Text = Title;
        ContextText.Text = subtitle;
        ConfirmButton.Content = mode == FileTransferMode.Copy ? "Copy" : "Move";
        if (_folders.Count > 0)
        {
            RecentFoldersList.SelectedIndex = 0;
            DestinationTextBox.Text = _folders[0];
        }

        UpdateRecentActions();
        _isInitialized = true;
        _ = ValidateDestinationAsync();
        Loaded += CopyMoveDialog_Loaded;
    }

    public string DestinationFolder => Path.GetFullPath(DestinationTextBox.Text.Trim());

    public FileConflictResolution ConflictResolution => ConflictComboBox.SelectedIndex switch
    {
        1 => FileConflictResolution.Skip,
        2 => FileConflictResolution.Overwrite,
        _ => FileConflictResolution.AutoRename
    };

    private void CopyMoveDialog_Loaded(object sender, RoutedEventArgs e)
    {
        if (_folders.Count > 0)
        {
            RecentFoldersList.Focus();
            Keyboard.Focus(RecentFoldersList);
        }
        else
        {
            DestinationTextBox.Focus();
            Keyboard.Focus(DestinationTextBox);
        }
    }

    private async void CopyMoveDialog_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        if (e.Key == Key.System && e.SystemKey == Key.B && Keyboard.Modifiers == ModifierKeys.Alt ||
            e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.Alt)
        {
            e.Handled = true;
            Browse();
            return;
        }

        if (e.Key == Key.Down && ReferenceEquals(Keyboard.FocusedElement, DestinationTextBox) &&
            _folders.Count > 0)
        {
            if (RecentFoldersList.SelectedIndex < 0)
            {
                RecentFoldersList.SelectedIndex = 0;
            }

            RecentFoldersList.Focus();
            Keyboard.Focus(RecentFoldersList);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete && RecentFoldersList.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            await RemoveSelectedRecentFolderAsync();
            return;
        }

        if (e.Key == Key.Enter && !ReferenceEquals(Keyboard.FocusedElement, BrowseButton) &&
            !ReferenceEquals(Keyboard.FocusedElement, RemoveRecentButton) &&
            !ReferenceEquals(Keyboard.FocusedElement, ClearRecentButton))
        {
            e.Handled = true;
            await ConfirmAsync();
        }
    }

    private async void DestinationTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        await ValidateDestinationAsync();
    }

    private void RecentFoldersList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        if (RecentFoldersList.SelectedItem is string folder)
        {
            DestinationTextBox.Text = folder;
            DestinationTextBox.CaretIndex = folder.Length;
        }

        UpdateRecentActions();
    }

    private async void RecentFoldersList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!_isInitialized || RecentFoldersList.SelectedItem is null)
        {
            return;
        }

        e.Handled = true;
        await ConfirmAsync();
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        Browse();
    }

    private void Browse()
    {
        var dialog = new OpenFolderDialog
        {
            Multiselect = false,
            Title = "Select Destination Folder"
        };
        var current = DestinationTextBox.Text.Trim();
        if (Path.IsPathFullyQualified(current))
        {
            dialog.FolderName = current;
        }

        if (dialog.ShowDialog(this) == true)
        {
            DestinationTextBox.Text = dialog.FolderName;
            DestinationTextBox.Focus();
            Keyboard.Focus(DestinationTextBox);
            DestinationTextBox.CaretIndex = DestinationTextBox.Text.Length;
        }
    }

    private async void RemoveRecentButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        await RemoveSelectedRecentFolderAsync();
    }

    private async Task RemoveSelectedRecentFolderAsync()
    {
        if (RecentFoldersList.SelectedItem is not string folder)
        {
            return;
        }

        var selectedIndex = RecentFoldersList.SelectedIndex;
        try
        {
            await _recentFolders.RemoveAsync(folder);
            _folders.Remove(folder);
            if (_folders.Count > 0)
            {
                RecentFoldersList.SelectedIndex = Math.Min(selectedIndex, _folders.Count - 1);
                RecentFoldersList.Focus();
            }
            else
            {
                DestinationTextBox.Focus();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ShowValidationError($"Could not update recent folders: {exception.Message}");
        }

        UpdateRecentActions();
    }

    private async void ClearRecentButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        try
        {
            await _recentFolders.ClearAsync();
            _folders.Clear();
            DestinationTextBox.Text = string.Empty;
            DestinationTextBox.Focus();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ShowValidationError($"Could not clear recent folders: {exception.Message}");
        }

        UpdateRecentActions();
    }

    private async void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        await ConfirmAsync();
    }

    private async Task ConfirmAsync()
    {
        if (await ValidateDestinationAsync() && ConfirmButton.IsEnabled)
        {
            DialogResult = true;
        }
    }

    private async Task<bool> ValidateDestinationAsync()
    {
        var version = Interlocked.Increment(ref _validationVersion);
        var text = DestinationTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowValidationError("Choose a destination folder.");
            return false;
        }

        string fullPath;
        try
        {
            if (!Path.IsPathFullyQualified(text))
            {
                ShowValidationError("Enter a complete destination folder path.");
                return false;
            }

            fullPath = Path.GetFullPath(text);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or
                                           PathTooLongException)
        {
            ShowValidationError($"Invalid destination folder: {exception.Message}");
            return false;
        }

        bool directoryExists;
        bool fileExists;
        try
        {
            (directoryExists, fileExists) = await Task.Run(
                () => (Directory.Exists(fullPath), File.Exists(fullPath)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException)
        {
            ShowValidationError($"Cannot access destination folder: {exception.Message}");
            return false;
        }

        if (version != Volatile.Read(ref _validationVersion))
        {
            return false;
        }

        if (fileExists)
        {
            ShowValidationError("The destination path points to a file. Choose a folder.");
            return false;
        }

        ValidationText.Visibility = Visibility.Collapsed;
        ValidationText.Text = string.Empty;
        ConfirmButton.IsEnabled = true;
        DestinationNote.Text = directoryExists
            ? $"Ready to {_mode.ToString().ToLowerInvariant()} to {fullPath}"
            : "This folder does not exist yet. It will be created when you confirm.";
        return true;
    }

    private void ShowValidationError(string message)
    {
        ConfirmButton.IsEnabled = false;
        ValidationText.Text = message;
        ValidationText.Visibility = Visibility.Visible;
        DestinationNote.Text = string.Empty;
    }

    private void UpdateRecentActions()
    {
        RemoveRecentButton.IsEnabled = RecentFoldersList.SelectedItem is not null;
        ClearRecentButton.IsEnabled = _folders.Count > 0;
    }
}
