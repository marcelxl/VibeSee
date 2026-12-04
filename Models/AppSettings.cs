namespace VibeSee.Models;

public enum AppThemeMode
{
    System,
    Light,
    Dark,
    Warm,
    HighContrast,
    Nord,
    Midnight,
    Classic
}

public enum ViewerZoomMode
{
    FitToWindow,
    FitLargeOnly,
    FitWidth,
    FitHeight,
    ActualSize
}

public enum BrowserViewMode
{
    Details,
    Descriptions,
    Thumbnails
}

public enum OptionsTab
{
    General,
    Viewer,
    Slideshow,
    ExternalEditor
}

public sealed class WindowBoundsSettings
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool IsMaximized { get; set; }

    public WindowBoundsSettings Clone() => (WindowBoundsSettings)MemberwiseClone();
}

public sealed class AppSettings
{
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.System;
    public bool RememberWindowBounds { get; set; } = true;
    public WindowBoundsSettings? MainWindowBounds { get; set; }
    public WindowBoundsSettings? ViewerWindowBounds { get; set; }
    public BrowserViewMode BrowserViewMode { get; set; } = BrowserViewMode.Details;
    public bool StartInLastFolder { get; set; } = true;
    public bool ShowHiddenAndSystemFiles { get; set; }
    public string? LastVisitedFolder { get; set; }
    public string ViewerBackgroundColor { get; set; } = "#FF000000";
    public ViewerZoomMode DefaultViewerZoomMode { get; set; } = ViewerZoomMode.FitToWindow;
    public bool EnableImagePrefetching { get; set; } = true;
    public string ExternalEditorPath { get; set; } = string.Empty;
    public string ExternalEditorArguments { get; set; } = "{file}";

    public AppSettings Clone() =>
        new()
        {
            ThemeMode = ThemeMode,
            RememberWindowBounds = RememberWindowBounds,
            MainWindowBounds = MainWindowBounds?.Clone(),
            ViewerWindowBounds = ViewerWindowBounds?.Clone(),
            BrowserViewMode = BrowserViewMode,
            StartInLastFolder = StartInLastFolder,
            ShowHiddenAndSystemFiles = ShowHiddenAndSystemFiles,
            LastVisitedFolder = LastVisitedFolder,
            ViewerBackgroundColor = ViewerBackgroundColor,
            DefaultViewerZoomMode = DefaultViewerZoomMode,
            EnableImagePrefetching = EnableImagePrefetching,
            ExternalEditorPath = ExternalEditorPath,
            ExternalEditorArguments = ExternalEditorArguments
        };
}
