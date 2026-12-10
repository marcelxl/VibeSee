using System.Windows;
using VibeSee.Services;

namespace VibeSee;

public partial class SaveRotationDialog : Window
{
    public SaveRotationDialog(string filename)
    {
        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        MessageText.Text = $"Save lossless rotation changes to \"{filename}\"?";
    }

    public MessageBoxResult Choice { get; private set; } = MessageBoxResult.Cancel;

    private void YesButton_Click(object sender, RoutedEventArgs e)
    {
        Choice = MessageBoxResult.Yes;
        DialogResult = true;
    }

    private void NoButton_Click(object sender, RoutedEventArgs e)
    {
        Choice = MessageBoxResult.No;
        DialogResult = false;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Choice = MessageBoxResult.Cancel;
        DialogResult = true;
    }

}
