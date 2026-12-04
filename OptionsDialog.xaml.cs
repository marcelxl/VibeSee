using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using VibeSee.Models;
using VibeSee.Services;

namespace VibeSee;

public partial class OptionsDialog : Window
{
    private AppSettings _draft;
    private SlideshowOptions _slideshowDraft;
    private readonly AppThemeMode _initialThemeMode;
    private readonly bool _canStartSlideshow;
    private bool _isInitialized;

    public OptionsDialog(
        OptionsTab initialTab = OptionsTab.General,
        bool canStartSlideshow = false)
    {
        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        _initialThemeMode = AppSettingsService.Instance.Current.ThemeMode;
        _draft = AppSettingsService.Instance.Current.Clone();
        _slideshowDraft = SlideshowOptions.Current;
        _canStartSlideshow = canStartSlideshow;
        PopulateControls();
        OptionsTabs.SelectedItem = initialTab switch
        {
            OptionsTab.Viewer => ViewerTab,
            OptionsTab.Slideshow => SlideshowTab,
            OptionsTab.ExternalEditor => ExternalEditorTab,
            _ => GeneralTab
        };
        StartSlideshowButton.IsEnabled = _canStartSlideshow;
        _isInitialized = true;
        ValidateInputs();
        Closing += OptionsDialog_Closing;
        Loaded += (_, _) => ((TabItem)OptionsTabs.SelectedItem).Focus();
    }

    public bool StartSlideshowRequested { get; private set; }

    private void PopulateControls()
    {
        RememberBoundsCheckBox.IsChecked = _draft.RememberWindowBounds;
        StartInLastFolderCheckBox.IsChecked = _draft.StartInLastFolder;
        ShowHiddenAndSystemFilesCheckBox.IsChecked = _draft.ShowHiddenAndSystemFiles;
        SelectThemeMode(_draft.ThemeMode);
        CustomColorTextBox.Text = _draft.ViewerBackgroundColor;
        SelectColorPreset(_draft.ViewerBackgroundColor);
        SelectZoomMode(_draft.DefaultViewerZoomMode);
        EnableImagePrefetchingCheckBox.IsChecked = _draft.EnableImagePrefetching;
        ExternalEditorPathTextBox.Text = _draft.ExternalEditorPath;
        ExternalEditorArgumentsTextBox.Text = _draft.ExternalEditorArguments;
        SlideshowIntervalComboBox.SelectedItem = SlideshowIntervalComboBox.Items
            .Cast<ComboBoxItem>()
            .First(item =>
                int.Parse((string)item.Tag) == _slideshowDraft.IntervalSeconds);
        SlideshowLoopCheckBox.IsChecked = _slideshowDraft.Loop;
        SlideshowShuffleCheckBox.IsChecked = _slideshowDraft.Shuffle;
        SlideshowFullscreenCheckBox.IsChecked = _slideshowDraft.StartInFullscreen;
    }

    private void OptionChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitialized)
        {
            _draft.RememberWindowBounds = RememberBoundsCheckBox.IsChecked == true;
            _draft.StartInLastFolder = StartInLastFolderCheckBox.IsChecked == true;
            _draft.ShowHiddenAndSystemFiles = ShowHiddenAndSystemFilesCheckBox.IsChecked == true;
            _draft.EnableImagePrefetching = EnableImagePrefetchingCheckBox.IsChecked == true;
        }
    }

    private void ViewerColorPreset_Checked(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized || sender is not RadioButton { IsChecked: true, Tag: string color })
        {
            return;
        }

        CustomColorTextBox.Text = color;
    }

    private void CustomColorTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        _draft.ViewerBackgroundColor = CustomColorTextBox.Text.Trim();
        ValidateInputs();
        if (AppSettingsService.IsValidColor(_draft.ViewerBackgroundColor))
        {
            SelectColorPreset(_draft.ViewerBackgroundColor, updateCustomText: false);
        }
    }

    private void DefaultZoomComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitialized &&
            DefaultZoomComboBox.SelectedItem is ComboBoxItem { Tag: string tag } &&
            Enum.TryParse<ViewerZoomMode>(tag, out var mode))
        {
            _draft.DefaultViewerZoomMode = mode;
        }
    }

    private void ThemeModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitialized &&
            ThemeModeComboBox.SelectedItem is ComboBoxItem { Tag: string tag } &&
            Enum.TryParse<AppThemeMode>(tag, out var mode))
        {
            _draft.ThemeMode = mode;
            ThemeService.Instance.ApplyTheme(mode);
        }
    }

    private void ExternalEditorPathTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitialized)
        {
            _draft.ExternalEditorPath = ExternalEditorPathTextBox.Text.Trim();
            ValidateInputs();
        }
    }

    private void ExternalEditorArgumentsTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitialized)
        {
            _draft.ExternalEditorArguments = ExternalEditorArgumentsTextBox.Text;
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Executable files (*.exe)|*.exe|All files (*.*)|*.*",
            Title = "Select an External Editor",
            CheckFileExists = true
        };
        var currentPath = ExternalEditorPathTextBox.Text.Trim();
        if (File.Exists(currentPath))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(currentPath);
            dialog.FileName = currentPath;
        }

        if (dialog.ShowDialog(this) == true)
        {
            ExternalEditorPathTextBox.Text = dialog.FileName;
        }
    }

    private void ClearEditor_Click(object sender, RoutedEventArgs e)
    {
        ExternalEditorPathTextBox.Text = string.Empty;
        ExternalEditorArgumentsTextBox.Text = "{file}";
    }

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        _isInitialized = false;
        _draft = new AppSettings();
        _slideshowDraft = new SlideshowOptions();
        PopulateControls();
        _isInitialized = true;
        ValidateInputs();
        ThemeService.Instance.ApplyTheme(_draft.ThemeMode);
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        SaveAndClose();
    }

    private void StartSlideshowButton_Click(object sender, RoutedEventArgs e)
    {
        RequestStartSlideshow();
    }

    private void RequestStartSlideshow()
    {
        if (_canStartSlideshow)
        {
            SaveAndClose(startSlideshow: true);
        }
    }

    private void SaveAndClose(bool startSlideshow = false)
    {
        if (!ValidateInputs() ||
            SlideshowIntervalComboBox.SelectedItem is not ComboBoxItem { Tag: string interval })
        {
            return;
        }

        _slideshowDraft = new SlideshowOptions(
            int.Parse(interval),
            SlideshowLoopCheckBox.IsChecked == true,
            SlideshowShuffleCheckBox.IsChecked == true,
            SlideshowFullscreenCheckBox.IsChecked == true);
        try
        {
            _draft.ViewerBackgroundColor = _draft.ViewerBackgroundColor.ToUpperInvariant();
            AppSettingsService.Instance.Save(_draft);
            SlideshowOptions.Current = _slideshowDraft;
            StartSlideshowRequested = startSlideshow;
            DialogResult = true;
            Close();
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

    private void OptionsTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitialized && OptionsTabs.SelectedItem is TabItem tab)
        {
            Dispatcher.BeginInvoke(() => tab.Focus());
        }
    }

    private void OptionsDialog_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (DialogResult != true)
        {
            ThemeService.Instance.ApplyTheme(_initialThemeMode);
        }
    }

    private void OptionsDialog_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Pause &&
            Keyboard.Modifiers == ModifierKeys.None &&
            Keyboard.FocusedElement is not TextBoxBase)
        {
            RequestStartSlideshow();
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Tab || (Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            return;
        }

        var delta = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1;
        OptionsTabs.SelectedIndex =
            (OptionsTabs.SelectedIndex + delta + OptionsTabs.Items.Count) % OptionsTabs.Items.Count;
        e.Handled = true;
    }

    private bool ValidateInputs()
    {
        var colorValid = AppSettingsService.IsValidColor(_draft.ViewerBackgroundColor);
        ColorValidationText.Visibility = colorValid ? Visibility.Collapsed : Visibility.Visible;
        if (colorValid)
        {
            ColorPreview.Background =
                (SolidColorBrush)new BrushConverter().ConvertFromString(_draft.ViewerBackgroundColor)!;
        }

        var editorPath = ExternalEditorPathTextBox.Text.Trim();
        var editorValid = string.IsNullOrEmpty(editorPath) || File.Exists(editorPath);
        EditorPathValidationText.Visibility = editorValid ? Visibility.Collapsed : Visibility.Visible;
        OkButton.IsEnabled = colorValid && editorValid;
        return colorValid && editorValid;
    }

    private void SelectColorPreset(string color, bool updateCustomText = true)
    {
        foreach (var radio in new[]
                 {
                     BlackColorRadio, DarkGrayColorRadio, NeutralGrayColorRadio, WhiteColorRadio
                 })
        {
            radio.IsChecked = string.Equals(
                radio.Tag as string, color, StringComparison.OrdinalIgnoreCase);
        }

        if (updateCustomText)
        {
            CustomColorTextBox.Text = color;
        }
    }

    private void SelectZoomMode(ViewerZoomMode mode)
    {
        DefaultZoomComboBox.SelectedItem = DefaultZoomComboBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item =>
                string.Equals(item.Tag as string, mode.ToString(), StringComparison.Ordinal));
    }

    private void SelectThemeMode(AppThemeMode mode)
    {
        ThemeModeComboBox.SelectedItem = ThemeModeComboBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item =>
                string.Equals(item.Tag as string, mode.ToString(), StringComparison.Ordinal));
    }
}
