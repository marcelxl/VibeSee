using System.Windows;
using System.Windows.Controls;
using VibeSee.Models;
using VibeSee.Services;

namespace VibeSee;

public partial class SlideshowSettingsDialog : Window
{
    public SlideshowSettingsDialog(SlideshowOptions options)
    {
        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        IntervalComboBox.SelectedItem = IntervalComboBox.Items
            .Cast<ComboBoxItem>()
            .First(item => int.Parse((string)item.Tag) == options.IntervalSeconds);
        LoopCheckBox.IsChecked = options.Loop;
        ShuffleCheckBox.IsChecked = options.Shuffle;
        FullscreenCheckBox.IsChecked = options.StartInFullscreen;
    }

    public SlideshowOptions Options { get; private set; } = new();

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        if (IntervalComboBox.SelectedItem is not ComboBoxItem { Tag: string interval })
        {
            throw new InvalidOperationException("Select a slideshow interval.");
        }

        Options = new SlideshowOptions(
            int.Parse(interval),
            LoopCheckBox.IsChecked == true,
            ShuffleCheckBox.IsChecked == true,
            FullscreenCheckBox.IsChecked == true);
        DialogResult = true;
    }
}
