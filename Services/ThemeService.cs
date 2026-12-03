using System.Runtime.InteropServices;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using VibeSee.Models;

namespace VibeSee.Services;

public sealed class ThemeService
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;
    private static readonly Lazy<ThemeService> LazyInstance = new(() => new());
    private readonly AppSettingsService _settingsService = AppSettingsService.Instance;
    private readonly HashSet<Window> _registeredWindows = [];
    private ResourceDictionary? _activeThemeDictionary;
    private bool _initialized;

    private ThemeService()
    {
    }

    public static ThemeService Instance => LazyInstance.Value;
    public bool IsDarkTheme { get; private set; }

    public void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        _settingsService.SettingsChanged += SettingsService_SettingsChanged;
        SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
        ApplyTheme(_settingsService.Current.ThemeMode);
    }

    public void Shutdown()
    {
        if (!_initialized)
        {
            return;
        }

        SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
        _settingsService.SettingsChanged -= SettingsService_SettingsChanged;
        foreach (var window in _registeredWindows.ToArray())
        {
            window.Closed -= RegisteredWindow_Closed;
            window.SourceInitialized -= Window_SourceInitialized;
        }

        _registeredWindows.Clear();
        _initialized = false;
    }

    public void RegisterWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!_initialized)
        {
            Initialize();
        }

        if (!_registeredWindows.Add(window))
        {
            return;
        }

        window.Closed += RegisteredWindow_Closed;
        if (PresentationSource.FromVisual(window) is not null)
        {
            ApplyWindowTitleBarTheme(window);
        }
        else
        {
            window.SourceInitialized += Window_SourceInitialized;
        }
    }

    public void SetTheme(AppThemeMode mode)
    {
        ApplyTheme(mode);
        foreach (var window in Application.Current.Windows.OfType<Window>().ToArray())
        {
            ApplyWindowTitleBarTheme(window);
        }
    }

    public static void ApplyWindowTitleBarTheme(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var useDarkMode = Instance.IsDarkTheme ? 1 : 0;
        try
        {
            if (DwmSetWindowAttribute(
                    handle,
                    DwmwaUseImmersiveDarkMode,
                    ref useDarkMode,
                    Marshal.SizeOf<int>()) != 0)
            {
                DwmSetWindowAttribute(
                    handle,
                    DwmwaUseImmersiveDarkModeLegacy,
                    ref useDarkMode,
                    Marshal.SizeOf<int>());
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or
                                         EntryPointNotFoundException)
        {
        }
    }

    public static bool IsWindowsDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value
                ? value == 0
                : IsLightThemeZero(key);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or
                                           System.Security.SecurityException or
                                           IOException)
        {
            return false;
        }
    }

    private void ApplyTheme(AppThemeMode mode)
    {
        var normalizedMode = Enum.IsDefined(mode) ? mode : AppThemeMode.System;
        IsDarkTheme = normalizedMode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.System => IsWindowsDarkTheme(),
            _ => false
        };

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        if (_activeThemeDictionary is not null)
        {
            dictionaries.Remove(_activeThemeDictionary);
        }
        foreach (var existingThemeDictionary in dictionaries
                     .Where(dictionary =>
                         dictionary.Source?.OriginalString.EndsWith(
                             "Themes/LightTheme.xaml", StringComparison.OrdinalIgnoreCase) == true ||
                         dictionary.Source?.OriginalString.EndsWith(
                             "Themes/DarkTheme.xaml", StringComparison.OrdinalIgnoreCase) == true)
                     .ToArray())
        {
            dictionaries.Remove(existingThemeDictionary);
        }

        _activeThemeDictionary = new ResourceDictionary
        {
            Source = new Uri(
                IsDarkTheme ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml",
                UriKind.Relative)
        };

        var controlStylesIndex = dictionaries
            .Select((dictionary, index) => (dictionary, index))
            .FirstOrDefault(entry =>
                entry.dictionary.Source?.OriginalString.EndsWith(
                    "Themes/ControlStyles.xaml", StringComparison.OrdinalIgnoreCase) == true)
            .index;
        if (dictionaries.Count > 0 &&
            controlStylesIndex > 0)
        {
            dictionaries.Insert(controlStylesIndex, _activeThemeDictionary);
        }
        else
        {
            dictionaries.Add(_activeThemeDictionary);
        }
    }

    private void SettingsService_SettingsChanged(object? sender, AppSettingsChangedEventArgs e)
    {
        if (Application.Current.Dispatcher.CheckAccess())
        {
            SetTheme(e.Settings.ThemeMode);
        }
        else
        {
            Application.Current.Dispatcher.InvokeAsync(
                () => SetTheme(e.Settings.ThemeMode),
                DispatcherPriority.Normal);
        }
    }

    private void SystemEvents_UserPreferenceChanged(
        object sender,
        UserPreferenceChangedEventArgs e)
    {
        var application = Application.Current;
        if (_settingsService.Current.ThemeMode != AppThemeMode.System ||
            application is null ||
            application.Dispatcher.HasShutdownStarted)
        {
            return;
        }

        application.Dispatcher.InvokeAsync(
            () => SetTheme(AppThemeMode.System),
            DispatcherPriority.Normal);
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            window.SourceInitialized -= Window_SourceInitialized;
            ApplyWindowTitleBarTheme(window);
        }
    }

    private void RegisteredWindow_Closed(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            window.Closed -= RegisteredWindow_Closed;
            window.SourceInitialized -= Window_SourceInitialized;
            _registeredWindows.Remove(window);
        }
    }

    private static bool IsLightThemeZero(RegistryKey? key)
    {
        var value = key?.GetValue("AppsUseLightTheme");
        return value is long longValue
            ? longValue == 0
            : false;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref int value,
        int valueSize);
}
