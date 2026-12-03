namespace VibeSee.Models;

public enum ViewerZoomMode
{
    FitToWindow,
    FitLargeOnly,
    FitWidth,
    FitHeight,
    ActualSize
}

public enum OptionsTab
{
    General,
    Viewer,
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
    public bool RememberWindowBounds { get; set; } = true;
    public WindowBoundsSettings? MainWindowBounds { get; set; }
    public WindowBoundsSettings? ViewerWindowBounds { get; set; }
    public bool StartInLastFolder { get; set; } = true;
    public string? LastVisitedFolder { get; set; }
    public string ViewerBackgroundColor { get; set; } = "#FF000000";
    public ViewerZoomMode DefaultViewerZoomMode { get; set; } = ViewerZoomMode.FitToWindow;
    public string ExternalEditorPath { get; set; } = string.Empty;
    public string ExternalEditorArguments { get; set; } = "{file}";

    public AppSettings Clone() =>
        new()
        {
            RememberWindowBounds = RememberWindowBounds,
            MainWindowBounds = MainWindowBounds?.Clone(),
            ViewerWindowBounds = ViewerWindowBounds?.Clone(),
            StartInLastFolder = StartInLastFolder,
            LastVisitedFolder = LastVisitedFolder,
            ViewerBackgroundColor = ViewerBackgroundColor,
            DefaultViewerZoomMode = DefaultViewerZoomMode,
            ExternalEditorPath = ExternalEditorPath,
            ExternalEditorArguments = ExternalEditorArguments
        };
}
