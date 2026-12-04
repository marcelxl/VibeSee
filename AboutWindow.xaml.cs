using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using VibeSee.Helpers;
using VibeSee.Services;

namespace VibeSee;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);

        var architecture = Environment.Is64BitProcess ? "x64" : "x86";
        VersionBadge.Text = $"v{AppVersion.Current} · {architecture}";
        VersionLabel.Text = $"{AppVersion.Current} ({architecture})";
        RuntimeLabel.Text = $".NET {Environment.Version.Major}.{Environment.Version.Minor} (WPF)";
    }

    private void RepositoryLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
