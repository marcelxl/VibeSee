using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using VibeSee.Services;

namespace VibeSee;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
    }

    private void ConfirmDialog_Loaded(object sender, RoutedEventArgs e)
    {
        YesButton.Focus();
        Keyboard.Focus(YesButton);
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
}
