using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Navigation;
using VibeSee.Services;

namespace VibeSee;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);

        var version = Assembly.GetExecutingAssembly().GetName().Version
            ?? throw new InvalidOperationException("The application assembly has no version.");
        var architecture = Environment.Is64BitProcess ? "x64" : "x86";
        VersionBadge.Text = $"v{version.ToString(3)} · {architecture}";
        VersionLabel.Text = $"{version.ToString(3)} ({architecture})";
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
