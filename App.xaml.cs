using System.Windows;

namespace VibeSee;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var fullscreen = e.Args.Any(argument =>
            argument.Equals("/fullscreen", StringComparison.OrdinalIgnoreCase) ||
            argument.Equals("-fullscreen", StringComparison.OrdinalIgnoreCase));
        var startPath = e.Args.FirstOrDefault(argument =>
            !argument.StartsWith("/", StringComparison.Ordinal) &&
            !argument.StartsWith("-", StringComparison.Ordinal));

        var window = new MainWindow(startPath, fullscreen);
        MainWindow = window;
        window.Show();
    }
}
