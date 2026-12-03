using System.IO;
using System.Windows;
using System.Windows.Input;
using VibeSee.Services;

namespace VibeSee;

public partial class RenameDialog : Window
{
    private readonly string _currentPath;
    private readonly bool _isDirectory;

    public RenameDialog(string currentPath, bool isDirectory)
    {
        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        _currentPath = Path.GetFullPath(currentPath);
        _isDirectory = isDirectory;
        var currentName = Path.GetFileName(_currentPath.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        Title = isDirectory ? "Rename Folder" : "Rename File";
        DialogTitleText.Text = Title;
        ContextText.Text = $"Current name: {currentName}";
        NameLabel.Text = isDirectory ? "Folder name" : "File name";
        NameTextBox.Text = currentName;
        ValidateName();
        Loaded += RenameDialog_Loaded;
    }

    public string NewName => NameTextBox.Text;

    private void RenameDialog_Loaded(object sender, RoutedEventArgs e)
    {
        NameTextBox.Focus();
        Keyboard.Focus(NameTextBox);
        var extension = _isDirectory ? string.Empty : Path.GetExtension(NameTextBox.Text);
        var extensionStart = extension.Length == 0 ? -1 : NameTextBox.Text.LastIndexOf('.');
        if (extensionStart > 0)
        {
            NameTextBox.Select(0, extensionStart);
        }
        else
        {
            NameTextBox.SelectAll();
        }
    }

    private void NameTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        ValidateName();

    private void ValidateName()
    {
        var error = FileRenameService.ValidateName(_currentPath, NameTextBox.Text, _isDirectory);
        RenameButton.IsEnabled = error is null;
        ValidationText.Text = error ?? string.Empty;
        ValidationText.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RenameButton_Click(object sender, RoutedEventArgs e)
    {
        ValidateName();
        if (RenameButton.IsEnabled)
        {
            DialogResult = true;
        }
    }
}
