using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using VibeSee.Models;

namespace VibeSee.Services;

public sealed class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new AppThemeModeJsonConverter(), new JsonStringEnumConverter() }
    };

    private static readonly Lazy<AppSettingsService> LazyInstance = new(() => new());
    private readonly object _saveLock = new();

    private AppSettingsService()
    {
        SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VibeSee",
            "settings.json");
        Current = Load();
    }

    public static AppSettingsService Instance => LazyInstance.Value;
    public AppSettings Current { get; private set; }
    public string SettingsPath { get; }
    public string? LoadError { get; private set; }
    public event EventHandler<AppSettingsChangedEventArgs>? SettingsChanged;

    public void Save(AppSettings settings)
    {
        var normalized = Normalize(settings);
        lock (_saveLock)
        {
            var directory = Path.GetDirectoryName(SettingsPath)
                ?? throw new InvalidOperationException("The VibeSee settings directory is unavailable.");
            Directory.CreateDirectory(directory);
            var temporaryPath = SettingsPath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(normalized, JsonOptions));
            File.Move(temporaryPath, SettingsPath, overwrite: true);
        }

        Current = normalized;
        SettingsChanged?.Invoke(this, new AppSettingsChangedEventArgs(normalized.Clone()));
    }

    public static WindowBoundsSettings CaptureWindowBounds(Window window)
    {
        var bounds = window.WindowState == WindowState.Normal &&
                     window.ActualWidth > 0 &&
                     window.ActualHeight > 0
            ? new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight)
            : window.RestoreBounds;
        return new WindowBoundsSettings
        {
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height,
            IsMaximized = window.WindowState == WindowState.Maximized
        };
    }

    public static bool TryApplyWindowBounds(Window window, WindowBoundsSettings? saved)
    {
        if (saved is null ||
            !IsFinitePositive(saved.Width) ||
            !IsFinitePositive(saved.Height) ||
            !double.IsFinite(saved.Left) ||
            !double.IsFinite(saved.Top))
        {
            return false;
        }

        var virtualLeft = SystemParameters.VirtualScreenLeft;
        var virtualTop = SystemParameters.VirtualScreenTop;
        var virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
        var virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;
        const double visibleWidth = 48;
        const double visibleHeight = 32;
        if (saved.Left + saved.Width <= virtualLeft + visibleWidth ||
            saved.Left >= virtualRight - visibleWidth ||
            saved.Top + saved.Height <= virtualTop + visibleHeight ||
            saved.Top >= virtualBottom - visibleHeight)
        {
            return false;
        }

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = saved.Left;
        window.Top = saved.Top;
        window.Width = Math.Min(saved.Width, SystemParameters.VirtualScreenWidth);
        window.Height = Math.Min(saved.Height, SystemParameters.VirtualScreenHeight);
        if (saved.IsMaximized)
        {
            window.WindowState = WindowState.Maximized;
        }

        return true;
    }

    public static bool IsValidColor(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length is 7 or 9 &&
        value[0] == '#' &&
        value[1..].All(Uri.IsHexDigit);

    private AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new AppSettings();
            }

            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions);
            return loaded is null ? new AppSettings() : Normalize(loaded);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           JsonException or NotSupportedException)
        {
            LoadError = exception.Message;
            return new AppSettings();
        }
    }

    private static AppSettings Normalize(AppSettings settings)
    {
        var normalized = settings.Clone();
        normalized.ThemeMode = Enum.IsDefined(normalized.ThemeMode)
            ? normalized.ThemeMode
            : AppThemeMode.WindowsAuto;
        normalized.ViewerBackgroundColor = IsValidColor(normalized.ViewerBackgroundColor)
            ? normalized.ViewerBackgroundColor
            : "#FF000000";
        normalized.DefaultViewerZoomMode = Enum.IsDefined(normalized.DefaultViewerZoomMode)
            ? normalized.DefaultViewerZoomMode
            : ViewerZoomMode.FitToWindow;
        normalized.BrowserViewMode = Enum.IsDefined(normalized.BrowserViewMode)
            ? normalized.BrowserViewMode
            : BrowserViewMode.Details;
        normalized.ExternalEditorPath = normalized.ExternalEditorPath?.Trim() ?? string.Empty;
        normalized.ExternalEditorArguments = string.IsNullOrWhiteSpace(normalized.ExternalEditorArguments)
            ? "{file}"
            : normalized.ExternalEditorArguments.Trim();
        normalized.LastVisitedFolder = string.IsNullOrWhiteSpace(normalized.LastVisitedFolder)
            ? null
            : normalized.LastVisitedFolder.Trim();
        return normalized;
    }

    private static bool IsFinitePositive(double value) =>
        double.IsFinite(value) && value > 0;

    private sealed class AppThemeModeJsonConverter : JsonConverter<AppThemeMode>
    {
        public override AppThemeMode Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number &&
                reader.TryGetInt32(out var numericValue))
            {
                return numericValue == 0
                    ? AppThemeMode.WindowsAuto
                    : Enum.IsDefined(typeof(AppThemeMode), numericValue)
                        ? (AppThemeMode)numericValue
                        : AppThemeMode.WindowsAuto;
            }

            if (reader.TokenType == JsonTokenType.String)
            {
                var text = reader.GetString()?.Trim();
                if (string.Equals(text, "System", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(text, "System (match Windows)", StringComparison.OrdinalIgnoreCase))
                {
                    return AppThemeMode.WindowsAuto;
                }

                return !string.IsNullOrWhiteSpace(text) &&
                       Enum.TryParse<AppThemeMode>(text, ignoreCase: true, out var mode)
                    ? mode
                    : AppThemeMode.WindowsAuto;
            }

            return AppThemeMode.WindowsAuto;
        }

        public override void Write(
            Utf8JsonWriter writer,
            AppThemeMode value,
            JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}

public sealed class AppSettingsChangedEventArgs(AppSettings settings) : EventArgs
{
    public AppSettings Settings { get; } = settings;
}
