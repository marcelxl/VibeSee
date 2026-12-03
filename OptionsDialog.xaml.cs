using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using VibeSee.Models;
using VibeSee.Services;

namespace VibeSee;

public partial class OptionsDialog : Window
{
    private readonly AppSettingsService _settingsService = AppSettingsService.Instance;

    public OptionsDialog(OptionsTab initialTab = OptionsTab.General)
    {
        InitializeComponent();
        var settings = _settingsService.Current;
        RememberWindowBoundsCheckBox.IsChecked = settings.RememberWindowBounds;
        StartInLastFolderCheckBox.IsChecked = settings.StartInLastFolder;
        ExternalEditorPathBox.Text = settings.ExternalEditorPath;
        ExternalEditorArgumentsBox.Text = settings.ExternalEditorArguments;
        SelectTaggedItem(DefaultZoomComboBox, settings.DefaultViewerZoomMode.ToString());
        SelectTaggedItem(ViewerBackgroundComboBox, settings.ViewerBackgroundColor);
        OptionsTabs.SelectedItem = initialTab switch
        {
            OptionsTab.Viewer => ViewerTab,
            OptionsTab.ExternalEditor => ExternalEditorTab,
            _ => GeneralTab
        };
        Loaded += (_, _) =>
        {
            if (initialTab == OptionsTab.ExternalEditor)
            {
                ExternalEditorPathBox.Focus();
            }
            else if (initialTab == OptionsTab.Viewer)
            {
                DefaultZoomComboBox.Focus();
            }
            else
            {
                RememberWindowBoundsCheckBox.Focus();
            }
        };
    }

    private void BrowseEditor_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select External Editor",
            Filter = "Applications (*.exe)|*.exe|All files (*.*)|*.*",
            CheckFileExists = true,
            FileName = ExternalEditorPathBox.Text
        };
        if (dialog.ShowDialog(this) == true)
        {
            ExternalEditorPathBox.Text = dialog.FileName;
        }
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        if (DefaultZoomComboBox.SelectedItem is not ComboBoxItem { Tag: string zoomTag } ||
            !Enum.TryParse<ViewerZoomMode>(zoomTag, out var zoomMode) ||
            ViewerBackgroundComboBox.SelectedItem is not ComboBoxItem { Tag: string background })
        {
            MessageBox.Show(
                this,
                "Select a valid Viewer zoom mode and background color.",
                "Options",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var editorPath = ExternalEditorPathBox.Text.Trim();
        if (!string.IsNullOrEmpty(editorPath) && !File.Exists(editorPath))
        {
            MessageBox.Show(
                this,
                "The selected external editor does not exist.",
                "Options",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            ExternalEditorPathBox.Focus();
            return;
        }

        var settings = _settingsService.Current.Clone();
        settings.RememberWindowBounds = RememberWindowBoundsCheckBox.IsChecked == true;
        settings.StartInLastFolder = StartInLastFolderCheckBox.IsChecked == true;
        settings.DefaultViewerZoomMode = zoomMode;
        settings.ViewerBackgroundColor = background;
        settings.ExternalEditorPath = editorPath;
        settings.ExternalEditorArguments = ExternalEditorArgumentsBox.Text.Trim();
        try
        {
            _settingsService.Save(settings);
            DialogResult = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException or InvalidOperationException)
        {
            MessageBox.Show(
                this,
                $"Could not save settings: {exception.Message}",
                "Options",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void OptionsDialog_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Tab)
        {
            OptionsTabs.SelectedIndex = (OptionsTabs.SelectedIndex + 1) % OptionsTabs.Items.Count;
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Tab)
        {
            OptionsTabs.SelectedIndex =
                (OptionsTabs.SelectedIndex - 1 + OptionsTabs.Items.Count) % OptionsTabs.Items.Count;
            e.Handled = true;
        }
    }

    private static void SelectTaggedItem(ComboBox comboBox, string tag)
    {
        comboBox.SelectedItem = comboBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(
                item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase));
    }
}
