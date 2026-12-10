using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using VibeSee.Models;

namespace VibeSee.Services;

public sealed class ThemeService
{
    private const int WmSettingChange = 0x001A;
    private const int WmDwmColorizationColorChanged = 0x0320;
    private static readonly Lazy<ThemeService> LazyInstance = new(() => new());
    private readonly AppSettingsService _settingsService = AppSettingsService.Instance;
    private readonly HashSet<Window> _registeredWindows = [];
    private readonly Dictionary<Window, HwndSource> _windowSources = [];
    private ResourceDictionary? _activeThemeDictionary;
    private DispatcherTimer? _windowsThemeRefreshTimer;
    private AppThemeMode _activeMode = AppThemeMode.WindowsAuto;
    private Color _accentColor = SystemParameters.WindowGlassColor;
    private Color _accentForegroundColor = Colors.White;
    private Color _captionColor = Color.FromRgb(0xF3, 0xF3, 0xF3);
    private Color _captionForegroundColor = Color.FromRgb(0x1A, 0x1A, 0x1A);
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
        _windowsThemeRefreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(125)
        };
        _windowsThemeRefreshTimer.Tick += WindowsThemeRefreshTimer_Tick;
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

        if (_windowsThemeRefreshTimer is not null)
        {
            _windowsThemeRefreshTimer.Stop();
            _windowsThemeRefreshTimer.Tick -= WindowsThemeRefreshTimer_Tick;
            _windowsThemeRefreshTimer = null;
        }

        SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
        _settingsService.SettingsChanged -= SettingsService_SettingsChanged;
        foreach (var window in _registeredWindows.ToArray())
        {
            UnregisterWindowHooks(window);
        }

        _registeredWindows.Clear();
        _windowSources.Clear();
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
        window.Loaded += RegisteredWindow_Loaded;
        if (PresentationSource.FromVisual(window) is HwndSource)
        {
            AttachWindowHooks(window);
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
    }

    public static void ApplyWindowTitleBarTheme(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var instance = Instance;
        DwmTitleBarHelper.Apply(
            window,
            instance._activeMode == AppThemeMode.WindowsAuto,
            instance.IsDarkTheme,
            IsColorPrevalenceEnabled(),
            instance._accentColor,
            instance._accentForegroundColor,
            instance._captionColor,
            instance._captionForegroundColor);
    }

    public static bool IsWindowsDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") switch
            {
                int value => value == 0,
                long value => value == 0,
                _ => false
            };
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or
                                           System.Security.SecurityException or
                                           IOException)
        {
            return false;
        }
    }

    public void ApplyTheme(AppThemeMode mode)
    {
        _activeMode = Enum.IsDefined(mode) ? mode : AppThemeMode.WindowsAuto;
        var resolvedMode = _activeMode == AppThemeMode.WindowsAuto
            ? IsWindowsDarkTheme() ? AppThemeMode.Dark : AppThemeMode.Light
            : _activeMode;
        IsDarkTheme = resolvedMode is
            AppThemeMode.Dark or
            AppThemeMode.HighContrast or
            AppThemeMode.Nord or
            AppThemeMode.Midnight;

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        RemoveActiveThemeDictionary(dictionaries);
        if (_activeMode == AppThemeMode.WindowsAuto)
        {
            _accentColor = ReadWindowsAccentColor();
            _accentForegroundColor = SelectHighContrastForeground(_accentColor);
            _activeThemeDictionary = CreateWindowsAutoResources(IsDarkTheme, _accentColor);
            _captionColor = GetBrushColor(_activeThemeDictionary, "ChromeSurfaceBrush", _accentColor);
            _captionForegroundColor = GetBrushColor(
                _activeThemeDictionary,
                "PrimaryForegroundBrush",
                IsDarkTheme ? Colors.White : Color.FromRgb(0x1A, 0x1A, 0x1A));
        }
        else
        {
            _activeThemeDictionary = new ResourceDictionary
            {
                Source = new Uri(
                    resolvedMode switch
                    {
                        AppThemeMode.Dark => "Themes/DarkTheme.xaml",
                        AppThemeMode.Warm => "Themes/WarmTheme.xaml",
                        AppThemeMode.HighContrast => "Themes/HighContrastTheme.xaml",
                        AppThemeMode.Nord => "Themes/NordTheme.xaml",
                        AppThemeMode.Midnight => "Themes/MidnightTheme.xaml",
                        AppThemeMode.Classic => "Themes/ClassicTheme.xaml",
                        _ => "Themes/LightTheme.xaml"
                    },
                    UriKind.Relative)
            };
            AddDerivedThemeResources(_activeThemeDictionary);
            _captionColor = GetBrushColor(
                _activeThemeDictionary,
                "ChromeSurfaceBrush",
                GetBrushColor(_activeThemeDictionary, "WindowBackgroundBrush", Colors.White));
            var preferredCaptionForeground = GetBrushColor(
                _activeThemeDictionary,
                "PrimaryForegroundBrush",
                Colors.Black);
            _captionForegroundColor = EnsureContrast(preferredCaptionForeground, _captionColor);
        }

        InsertThemeDictionary(dictionaries, _activeThemeDictionary);
        foreach (var window in _registeredWindows.ToArray())
        {
            ApplyWindowTitleBarTheme(window);
        }
    }

    private void RemoveActiveThemeDictionary(ICollection<ResourceDictionary> dictionaries)
    {
        if (_activeThemeDictionary is not null)
        {
            dictionaries.Remove(_activeThemeDictionary);
        }

        foreach (var existingThemeDictionary in dictionaries
                     .Where(dictionary =>
                         dictionary.Source?.OriginalString.EndsWith(
                             "Themes/LightTheme.xaml", StringComparison.OrdinalIgnoreCase) == true ||
                         dictionary.Source?.OriginalString.EndsWith(
                             "Themes/DarkTheme.xaml", StringComparison.OrdinalIgnoreCase) == true ||
                         dictionary.Source?.OriginalString.EndsWith(
                             "Themes/WarmTheme.xaml", StringComparison.OrdinalIgnoreCase) == true ||
                         dictionary.Source?.OriginalString.EndsWith(
                             "Themes/HighContrastTheme.xaml", StringComparison.OrdinalIgnoreCase) == true ||
                         dictionary.Source?.OriginalString.EndsWith(
                             "Themes/NordTheme.xaml", StringComparison.OrdinalIgnoreCase) == true ||
                         dictionary.Source?.OriginalString.EndsWith(
                             "Themes/MidnightTheme.xaml", StringComparison.OrdinalIgnoreCase) == true ||
                         dictionary.Source?.OriginalString.EndsWith(
                             "Themes/ClassicTheme.xaml", StringComparison.OrdinalIgnoreCase) == true)
                     .ToArray())
        {
            dictionaries.Remove(existingThemeDictionary);
        }
    }

    private static void InsertThemeDictionary(
        IList<ResourceDictionary> dictionaries,
        ResourceDictionary themeDictionary)
    {
        var controlStylesIndex = dictionaries
            .Select((dictionary, index) => (dictionary, index))
            .FirstOrDefault(entry =>
                entry.dictionary.Source?.OriginalString.EndsWith(
                    "Themes/ControlStyles.xaml", StringComparison.OrdinalIgnoreCase) == true)
            .index;
        if (dictionaries.Count > 0 && controlStylesIndex > 0)
        {
            dictionaries.Insert(controlStylesIndex, themeDictionary);
        }
        else
        {
            dictionaries.Add(themeDictionary);
        }
    }

    private static ResourceDictionary CreateWindowsAutoResources(
        bool isDark,
        Color accent)
    {
        var resources = new ResourceDictionary();
        var surface = isDark ? Color.FromRgb(0x27, 0x27, 0x27) : Color.FromRgb(0xF9, 0xF9, 0xF9);
        var secondarySurface = isDark ? Color.FromRgb(0x2D, 0x2D, 0x2D) : Color.FromRgb(0xF3, 0xF3, 0xF3);
        var chrome = isDark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);
        var border = isDark ? Color.FromRgb(0x3A, 0x3A, 0x3A) : Color.FromRgb(0xE5, 0xE5, 0xE5);
        var primaryText = isDark ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x1A, 0x1A, 0x1A);
        var secondaryText = isDark ? Color.FromRgb(0xB3, 0xB3, 0xB3) : Color.FromRgb(0x61, 0x61, 0x61);
        var hover = isDark ? Color.FromRgb(0x34, 0x34, 0x34) : Color.FromRgb(0xED, 0xED, 0xED);
        var foreground = SelectHighContrastForeground(accent);
        var selectionForeground = SelectSelectionForeground(accent);
        var accentHover = Blend(accent, isDark ? Colors.White : Colors.Black, 0.12);
        var accentPressed = Blend(accent, Colors.Black, 0.12);
        var accentSecondary = Blend(accent, isDark ? secondarySurface : surface, isDark ? 0.72 : 0.82);
        var disabledSurface = isDark ? Color.FromRgb(0x2A, 0x2A, 0x2A) : Color.FromRgb(0xEB, 0xEB, 0xEB);
        var disabledText = isDark ? Color.FromRgb(0x73, 0x73, 0x73) : Color.FromRgb(0x9A, 0x9A, 0x9A);

        AddBrush(resources, "ChromeSurfaceBrush", chrome);
        AddBrush(resources, "PrimarySurfaceBrush", surface);
        AddBrush(resources, "SecondarySurfaceBrush", secondarySurface);
        AddBrush(resources, "InputSurfaceBrush", isDark ? secondarySurface : Colors.White);
        AddBrush(resources, "SubtleBorderBrush", border);
        AddBrush(resources, "PrimaryTextBrush", primaryText);
        AddBrush(resources, "PrimaryForegroundBrush", primaryText);
        AddBrush(resources, "SecondaryTextBrush", secondaryText);
        AddBrush(resources, "HoverBrush", hover);
        AddBrush(resources, "SelectionBackgroundBrush", accent);
        AddBrush(resources, "SelectionForegroundBrush", selectionForeground);
        AddBrush(resources, "AccentBrush", accent);
        AddBrush(resources, "AccentTextBrush", Blend(accent, isDark ? Colors.White : Colors.Black, 0.18));
        AddBrush(resources, "PrimaryButtonBrush", accent);
        AddBrush(resources, "PrimaryButtonHoverBrush", accentHover);
        AddBrush(resources, "PrimaryButtonPressedBrush", accentPressed);
        AddBrush(resources, "PrimaryButtonDisabledBrush", disabledSurface);
        AddBrush(resources, "PrimaryButtonForegroundBrush", foreground);
        AddBrush(resources, "PrimaryButtonDisabledForegroundBrush", disabledText);
        AddBrush(resources, "SecondaryButtonBrush", isDark ? secondarySurface : Colors.White);
        AddBrush(resources, "SecondaryButtonHoverBrush", hover);
        AddBrush(resources, "SecondaryButtonPressedBrush", accentSecondary);
        AddBrush(resources, "SecondaryButtonDisabledBrush", disabledSurface);
        AddBrush(resources, "SecondaryButtonBorderBrush", border);
        AddBrush(resources, "SecondaryButtonTextBrush", primaryText);
        AddBrush(resources, "SecondaryButtonDisabledForegroundBrush", disabledText);
        AddBrush(resources, "ControlBackgroundBrush", isDark
            ? Color.FromRgb(0x2D, 0x2D, 0x2D)
            : Color.FromRgb(0xFB, 0xFB, 0xFB));
        AddBrush(resources, "ControlHoverBrush", isDark
            ? Color.FromRgb(0x37, 0x37, 0x37)
            : Color.FromRgb(0xF5, 0xF5, 0xF5));
        AddBrush(resources, "ControlPressedBrush", isDark
            ? Color.FromRgb(0x26, 0x26, 0x26)
            : Color.FromRgb(0xEA, 0xEA, 0xEA));
        AddBrush(resources, "ControlBorderBrush", isDark
            ? Color.FromRgb(0x42, 0x42, 0x42)
            : Color.FromRgb(0xD6, 0xD6, 0xD6));
        AddBrush(resources, "DisabledSurfaceBrush", disabledSurface);
        AddBrush(resources, "DisabledTextBrush", disabledText);
        AddBrush(resources, "MenuPopupBrush", surface);
        AddBrush(resources, "ColumnHeaderBackgroundBrush", secondarySurface);
        AddBrush(resources, "ColumnHeaderHoverBrush", hover);
        AddBrush(resources, "ColumnHeaderPressedBrush", isDark
            ? Color.FromRgb(0x26, 0x26, 0x26)
            : Color.FromRgb(0xEA, 0xEA, 0xEA));
        AddBrush(resources, "ColumnHeaderBorderBrush", border);
        AddBrush(resources, "TabSelectedBackgroundBrush", isDark ? secondarySurface : Colors.White);
        AddBrush(resources, "TabSelectedForegroundBrush", primaryText);
        resources["DialogHeaderBackgroundBrush"] = CreateGradient(
            Color.FromRgb(0x0D, 0x16, 0x28),
            Color.FromRgb(0x16, 0x26, 0x42));
        AddBrush(resources, "DialogHeaderForegroundBrush", Colors.White);
        AddBrush(resources, "DialogHeaderSubtleTextBrush", Color.FromRgb(0xCB, 0xD5, 0xE1));
        AddBrush(resources, "BadgeBackgroundBrush", accentSecondary);
        AddBrush(resources, "BadgeForegroundBrush", foreground);
        AddBrush(resources, "ValidationTextBrush", isDark ? Color.FromRgb(0xFF, 0x99, 0x99) : Color.FromRgb(0xC4, 0x2B, 0x1C));
        AddBrush(resources, "InfoAccentBrush", accent);
        AddBrush(resources, "WarningAccentBrush", isDark ? Color.FromRgb(0xFC, 0xEA, 0x8B) : Color.FromRgb(0x8A, 0x4B, 0x08));
        AddBrush(resources, "ErrorAccentBrush", isDark ? Color.FromRgb(0xFF, 0x99, 0x99) : Color.FromRgb(0xC4, 0x2B, 0x1C));
        AddBrush(resources, "SuccessTextBrush", isDark ? Color.FromRgb(0x6C, 0xCB, 0x7F) : Color.FromRgb(0x0F, 0x7B, 0x0F));
        AddBrush(resources, "PreviewMatteBrush", isDark ? Color.FromRgb(0x18, 0x18, 0x18) : Color.FromRgb(0xE7, 0xE7, 0xE7));
        AddBrush(resources, "ScrollBarThumbBrush", isDark ? Color.FromRgb(0x5C, 0x5C, 0x5C) : Color.FromRgb(0xA5, 0xA5, 0xA5));
        AddBrush(resources, "ScrollBarThumbHoverBrush", isDark ? Color.FromRgb(0x73, 0x73, 0x73) : Color.FromRgb(0x7A, 0x7A, 0x7A));
        AddBrush(resources, "ScrollBarTrackBrush", chrome);
        resources["BrandHeaderBrush"] = CreateGradient(chrome, secondarySurface);
        resources["BrandAccentBrush"] = CreateGradient(
            Blend(accent, isDark ? Colors.White : Colors.Black, 0.16),
            accent,
            Blend(accent, Colors.Black, 0.16));
        return resources;
    }

    private static void AddDerivedThemeResources(ResourceDictionary resources)
    {
        var primaryText = GetBrushColor(resources, "PrimaryTextBrush", Colors.Black);
        var secondaryButton = GetBrushColor(resources, "SecondaryButtonBrush", Colors.White);
        var secondaryButtonHover = GetBrushColor(resources, "SecondaryButtonHoverBrush", secondaryButton);
        var secondaryButtonPressed = GetBrushColor(resources, "SecondaryButtonPressedBrush", secondaryButton);
        var secondaryButtonBorder = GetBrushColor(resources, "SecondaryButtonBorderBrush", secondaryButton);
        var selectionBackground = GetBrushColor(resources, "SelectionBackgroundBrush", Colors.White);

        AddBrush(resources, "PrimaryForegroundBrush", primaryText);
        AddBrush(resources, "ControlBackgroundBrush", secondaryButton);
        AddBrush(resources, "ControlHoverBrush", secondaryButtonHover);
        AddBrush(resources, "ControlPressedBrush", secondaryButtonPressed);
        AddBrush(resources, "ControlBorderBrush", secondaryButtonBorder);
        AddBrush(resources, "SelectionForegroundBrush", SelectSelectionForeground(selectionBackground));
    }

    private static Color GetBrushColor(
        ResourceDictionary resources,
        string key,
        Color fallback) =>
        (resources.Contains(key) ? resources[key] : null) switch
        {
            SolidColorBrush solidColorBrush => solidColorBrush.Color,
            LinearGradientBrush linearGradientBrush => linearGradientBrush.GradientStops.FirstOrDefault()?.Color ?? fallback,
            _ => fallback
        };

    private static Color EnsureContrast(Color preferred, Color background) =>
        ContrastRatio(preferred, background) >= 4.5
            ? preferred
            : SelectHighContrastForeground(background);

    private static double ContrastRatio(Color first, Color second)
    {
        var firstLuminance = RelativeLuminance(first);
        var secondLuminance = RelativeLuminance(second);
        var lighter = Math.Max(firstLuminance, secondLuminance);
        var darker = Math.Min(firstLuminance, secondLuminance);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static void AddBrush(ResourceDictionary resources, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        resources[key] = brush;
    }

    private static LinearGradientBrush CreateGradient(
        Color start,
        Color end,
        Color? middle = null)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0)
        };
        brush.GradientStops.Add(new GradientStop(start, 0));
        if (middle.HasValue)
        {
            brush.GradientStops.Add(new GradientStop(end, 0.5));
            brush.GradientStops.Add(new GradientStop(middle.Value, 1));
        }
        else
        {
            brush.GradientStops.Add(new GradientStop(end, 1));
        }

        brush.Freeze();
        return brush;
    }

    private static Color SelectHighContrastForeground(Color background)
    {
        const double darkLuminance = 0.0103;
        var backgroundLuminance = RelativeLuminance(background);
        var whiteContrast = 1.05 / (backgroundLuminance + 0.05);
        var darkContrast = (backgroundLuminance + 0.05) / (darkLuminance + 0.05);
        return whiteContrast >= darkContrast ? Colors.White : Color.FromRgb(0x1A, 0x1A, 0x1A);
    }

    private static Color SelectSelectionForeground(Color background)
    {
        var backgroundLuminance = RelativeLuminance(background);
        return backgroundLuminance < 0.5 ? Colors.White : Color.FromRgb(0x1A, 0x1A, 0x1A);
    }

    private static double RelativeLuminance(Color color)
    {
        static double ToLinear(byte value)
        {
            var channel = value / 255.0;
            return channel <= 0.04045
                ? channel / 12.92
                : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * ToLinear(color.R) +
               0.7152 * ToLinear(color.G) +
               0.0722 * ToLinear(color.B);
    }

    private static Color Blend(Color first, Color second, double amount) =>
        Color.FromRgb(
            (byte)Math.Round(first.R + ((second.R - first.R) * amount)),
            (byte)Math.Round(first.G + ((second.G - first.G) * amount)),
            (byte)Math.Round(first.B + ((second.B - first.B) * amount)));

    private static Color ReadWindowsAccentColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\DWM");
            var accentValue = key?.GetValue("AccentColor");
            if (accentValue is null)
            {
                return SystemParameters.WindowGlassColor;
            }

            var rawColor = accentValue switch
            {
                int value => unchecked((uint)value),
                long value => unchecked((uint)value),
                uint value => value,
                _ => throw new InvalidCastException("The Windows AccentColor registry value is invalid.")
            };
            return Color.FromRgb(
                (byte)(rawColor & 0xFF),
                (byte)((rawColor >> 8) & 0xFF),
                (byte)((rawColor >> 16) & 0xFF));
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or
                                           System.Security.SecurityException or
                                           IOException or
                                           InvalidCastException)
        {
            return SystemParameters.WindowGlassColor;
        }
    }

    private static bool IsColorPrevalenceEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\DWM");
            return key?.GetValue("ColorPrevalence") switch
            {
                int value => value == 1,
                long value => value == 1,
                _ => false
            };
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or
                                           System.Security.SecurityException or
                                           IOException)
        {
            return false;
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
            Application.Current.Dispatcher.BeginInvoke(
                () => SetTheme(e.Settings.ThemeMode),
                DispatcherPriority.Normal);
        }
    }

    private void SystemEvents_UserPreferenceChanged(
        object sender,
        UserPreferenceChangedEventArgs e)
    {
        ScheduleWindowsThemeRefresh();
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        if (sender is not Window window)
        {
            return;
        }

        window.SourceInitialized -= Window_SourceInitialized;
        AttachWindowHooks(window);
        ApplyWindowTitleBarTheme(window);
    }

    private void RegisteredWindow_Loaded(object? sender, RoutedEventArgs e)
    {
        if (sender is Window window)
        {
            ApplyWindowTitleBarTheme(window);
        }
    }

    private void RegisteredWindow_Closed(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            UnregisterWindowHooks(window);
            _registeredWindows.Remove(window);
        }
    }

    private void AttachWindowHooks(Window window)
    {
        if (_windowSources.ContainsKey(window) ||
            PresentationSource.FromVisual(window) is not HwndSource source)
        {
            return;
        }

        source.AddHook(WindowMessageHook);
        _windowSources[window] = source;
    }

    private void UnregisterWindowHooks(Window window)
    {
        window.Closed -= RegisteredWindow_Closed;
        window.Loaded -= RegisteredWindow_Loaded;
        window.SourceInitialized -= Window_SourceInitialized;
        if (_windowSources.Remove(window, out var source))
        {
            source.RemoveHook(WindowMessageHook);
        }
    }

    private IntPtr WindowMessageHook(
        IntPtr hwnd,
        int message,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        var shouldRefresh = message == WmDwmColorizationColorChanged;
        if (message == WmSettingChange &&
            lParam != IntPtr.Zero &&
            string.Equals(
                Marshal.PtrToStringUni(lParam),
                "ImmersiveColorSet",
                StringComparison.OrdinalIgnoreCase))
        {
            shouldRefresh = true;
        }

        if (shouldRefresh)
        {
            ScheduleWindowsThemeRefresh();
        }

        return IntPtr.Zero;
    }

    private void ScheduleWindowsThemeRefresh()
    {
        var application = Application.Current;
        if (_activeMode != AppThemeMode.WindowsAuto ||
            application is null ||
            application.Dispatcher.HasShutdownStarted)
        {
            return;
        }

        application.Dispatcher.BeginInvoke(
            () =>
            {
                if (_windowsThemeRefreshTimer is null)
                {
                    return;
                }

                _windowsThemeRefreshTimer.Stop();
                _windowsThemeRefreshTimer.Start();
            },
            DispatcherPriority.Normal);
    }

    private void WindowsThemeRefreshTimer_Tick(object? sender, EventArgs e)
    {
        _windowsThemeRefreshTimer?.Stop();
        ApplyTheme(_activeMode);
    }
}
