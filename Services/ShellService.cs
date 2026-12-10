using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using VibeSee.Models;

namespace VibeSee.Services;

public enum ShellOperationStatus
{
    Started,
    EditorNotConfigured,
    EditorNotFound
}

public static class ShellService
{
    private const uint SeeMaskInvokeIdList = 0x0000000C;

    public static void ShowInFileExplorer(string path)
    {
        try
        {
            var fullPath = ValidateExistingPath(path, allowFile: true, allowDirectory: true);
            var startInfo = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                UseShellExecute = false
            };
            startInfo.ArgumentList.Add("/select,");
            startInfo.ArgumentList.Add(fullPath);
            Process.Start(startInfo);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or
                                           FileNotFoundException or IOException or ArgumentException or
                                           NotSupportedException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Could not open File Explorer for '{path}'.", exception);
        }
    }

    public static ShellOperationStatus OpenInExternalEditor(string filePath, AppSettings settings)
    {
        var configuredEditor = settings.ExternalEditorPath.Trim();
        if (string.IsNullOrEmpty(configuredEditor))
        {
            return ShellOperationStatus.EditorNotConfigured;
        }

        string editorPath;
        try
        {
            editorPath = ValidateExistingPath(
                configuredEditor,
                allowFile: true,
                allowDirectory: false);
        }
        catch (FileNotFoundException)
        {
            return ShellOperationStatus.EditorNotFound;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or
                                           PathTooLongException)
        {
            throw new InvalidOperationException("The configured external editor path is invalid.", exception);
        }

        if (!File.Exists(editorPath))
        {
            return ShellOperationStatus.EditorNotFound;
        }

        try
        {
            var fullPath = ValidateExistingPath(filePath, allowFile: true, allowDirectory: false);
            var startInfo = new ProcessStartInfo
            {
                FileName = editorPath,
                UseShellExecute = false
            };
            var insertedFile = false;
            foreach (var argument in ParseArguments(settings.ExternalEditorArguments))
            {
                if (argument.Contains("{file}", StringComparison.Ordinal))
                {
                    startInfo.ArgumentList.Add(argument.Replace("{file}", fullPath, StringComparison.Ordinal));
                    insertedFile = true;
                }
                else
                {
                    startInfo.ArgumentList.Add(argument);
                }
            }

            if (!insertedFile)
            {
                startInfo.ArgumentList.Add(fullPath);
            }

            Process.Start(startInfo);
            return ShellOperationStatus.Started;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or
                                           FileNotFoundException or IOException or ArgumentException or
                                           NotSupportedException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Could not open '{filePath}' in the external editor.", exception);
        }
    }

    public static void OpenWithDefaultApp(string path)
    {
        try
        {
            var fullPath = ValidateExistingPath(path, allowFile: true, allowDirectory: true);
            Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            throw;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or
                                           FileNotFoundException or IOException or ArgumentException or
                                           NotSupportedException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Could not open '{path}' with its default app.", exception);
        }
    }

    public static void ShowWindowsProperties(string path, IntPtr ownerHwnd)
    {
        var fullPath = ValidateExistingPath(path, allowFile: true, allowDirectory: true);
        var info = new ShellExecuteInfo
        {
            cbSize = Marshal.SizeOf<ShellExecuteInfo>(),
            fMask = SeeMaskInvokeIdList,
            hwnd = ownerHwnd,
            lpVerb = "properties",
            lpFile = fullPath,
            lpDirectory = Path.GetDirectoryName(fullPath),
            nShow = 5
        };
        if (!ShellExecuteEx(ref info))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                $"Could not open Windows Properties for '{fullPath}'.");
        }
    }

    private static string ValidateExistingPath(string path, bool allowFile, bool allowDirectory)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("The target path is empty.", nameof(path));
        }

        if (path.IndexOfAny(['\r', '\n', '\0']) >= 0 ||
            Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            throw new ArgumentException("The target must be a local file or folder path.", nameof(path));
        }

        var fullPath = Path.GetFullPath(path);
        var fileExists = allowFile && File.Exists(fullPath);
        var directoryExists = allowDirectory && Directory.Exists(fullPath);
        if (!fileExists && !directoryExists)
        {
            throw new FileNotFoundException("The target file or folder no longer exists.", fullPath);
        }

        return fullPath;
    }

    private static string[] ParseArguments(string commandLine)
    {
        var arguments = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var escaping = 0;

        foreach (var character in commandLine)
        {
            if (character == '\\')
            {
                escaping++;
                continue;
            }

            if (character == '"' && escaping % 2 == 0)
            {
                current.Append('\\', escaping / 2);
                escaping = 0;
                quoted = !quoted;
                continue;
            }

            current.Append('\\', escaping);
            escaping = 0;
            if (!quoted && char.IsWhiteSpace(character))
            {
                if (current.Length > 0)
                {
                    arguments.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(character);
            }
        }

        current.Append('\\', escaping);
        if (current.Length > 0)
        {
            arguments.Add(current.ToString());
        }

        if (quoted)
        {
            throw new ArgumentException("The external editor arguments contain an unterminated quote.");
        }

        return arguments.ToArray();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "ShellExecuteExW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellExecuteEx(ref ShellExecuteInfo executeInfo);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public string lpVerb;
        public string lpFile;
        public string? lpParameters;
        public string? lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIconOrMonitor;
        public IntPtr hProcess;
    }
}
