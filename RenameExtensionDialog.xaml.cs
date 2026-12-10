using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using VibeSee.Services;

namespace VibeSee;

public partial class RenameExtensionDialog : Window
{
    public RenameExtensionDialog(string oldExtension, string newExtension)
    {
        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        ExtensionChangeText.Text =
            $"{DisplayExtension(oldExtension)} -> {DisplayExtension(newExtension)}";
        Loaded += RenameExtensionDialog_Loaded;
    }

    private void RenameExtensionDialog_Loaded(object sender, RoutedEventArgs e)
    {
        NoButton.Focus();
        Keyboard.Focus(NoButton);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (DialogResult is null)
        {
            DialogResult = false;
        }

        base.OnClosing(e);
    }

    private void YesButton_Click(object sender, RoutedEventArgs e) =>
        DialogResult = true;

    private void NoButton_Click(object sender, RoutedEventArgs e) =>
        DialogResult = false;

    private static string DisplayExtension(string extension) =>
        string.IsNullOrEmpty(extension) ? "(none)" : extension;
}
