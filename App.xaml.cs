using System.Windows;
using VibeSee.Services;

namespace VibeSee;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ThemeService.Instance.Initialize();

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

    protected override void OnExit(ExitEventArgs e)
    {
        ThemeService.Instance.Shutdown();
        base.OnExit(e);
    }
}
