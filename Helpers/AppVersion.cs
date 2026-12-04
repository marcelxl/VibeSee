using System.Reflection;

namespace VibeSee.Helpers;

public static class AppVersion
{
    public static string Current { get; } = GetCurrentVersion();

    private static string GetCurrentVersion()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            var metadataSeparator = informationalVersion.IndexOf('+');
            return metadataSeparator >= 0
                ? informationalVersion[..metadataSeparator]
                : informationalVersion;
        }

        var assemblyVersion = assembly.GetName().Version
            ?? throw new InvalidOperationException("The application assembly has no version.");
        return assemblyVersion.ToString(3);
    }
}
