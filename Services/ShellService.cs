using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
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
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{Path.GetFullPath(path)}\"",
                UseShellExecute = true
            });
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or
                                           FileNotFoundException or ArgumentException)
        {
            throw new InvalidOperationException($"Could not open File Explorer for '{path}'.", exception);
        }
    }

    public static ShellOperationStatus OpenInExternalEditor(string filePath, AppSettings settings)
    {
        var editorPath = settings.ExternalEditorPath.Trim();
        if (string.IsNullOrEmpty(editorPath))
        {
            return ShellOperationStatus.EditorNotConfigured;
        }

        if (!File.Exists(editorPath))
        {
            return ShellOperationStatus.EditorNotFound;
        }

        try
        {
            var quotedFile = $"\"{Path.GetFullPath(filePath)}\"";
            var arguments = settings.ExternalEditorArguments.Contains("{file}", StringComparison.Ordinal)
                ? settings.ExternalEditorArguments.Replace("{file}", quotedFile, StringComparison.Ordinal)
                : $"{settings.ExternalEditorArguments} {quotedFile}".Trim();
            Process.Start(new ProcessStartInfo
            {
                FileName = editorPath,
                Arguments = arguments,
                UseShellExecute = false
            });
            return ShellOperationStatus.Started;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or
                                           FileNotFoundException or ArgumentException)
        {
            throw new InvalidOperationException($"Could not open '{filePath}' in the external editor.", exception);
        }
    }

    public static void OpenWithDefaultApp(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Path.GetFullPath(path)) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or
                                           FileNotFoundException or ArgumentException)
        {
            throw new InvalidOperationException($"Could not open '{path}' with its default app.", exception);
        }
    }

    public static void ShowWindowsProperties(string path, IntPtr ownerHwnd)
    {
        var fullPath = Path.GetFullPath(path);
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
