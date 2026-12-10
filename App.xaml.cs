using System.IO;
using System.Security;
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
        var startupTarget = ResolveStartupTarget(e.Args);

        var window = new MainWindow(
            startupTarget.DirectoryPath,
            fullscreen,
            startupTarget.SelectionPath,
            startupTarget.ViewerPath);
        MainWindow = window;
        window.Show();
    }

    private static StartupTarget ResolveStartupTarget(IEnumerable<string> arguments)
    {
        var pathArgument = arguments
            .Select(TrimArgument)
            .FirstOrDefault(argument =>
                !string.IsNullOrWhiteSpace(argument) &&
                !argument.StartsWith("/", StringComparison.Ordinal) &&
                !argument.StartsWith("-", StringComparison.Ordinal));
        if (pathArgument is null)
        {
            return default;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(pathArgument);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or
                                           PathTooLongException or SecurityException)
        {
            return default;
        }

        if (Directory.Exists(fullPath))
        {
            return new StartupTarget(fullPath, null, null);
        }

        if (!File.Exists(fullPath))
        {
            return default;
        }

        var directoryPath = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return default;
        }

        var viewerPath = FileSystemImageSource.IsSupportedImageExtension(Path.GetExtension(fullPath))
            ? fullPath
            : null;
        return new StartupTarget(directoryPath, fullPath, viewerPath);
    }

    private static string TrimArgument(string argument)
    {
        var trimmed = argument.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            trimmed = trimmed[1..^1].Trim();
        }

        return trimmed;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ThemeService.Instance.Shutdown();
        base.OnExit(e);
    }

    private readonly record struct StartupTarget(
        string? DirectoryPath,
        string? SelectionPath,
        string? ViewerPath);
}
