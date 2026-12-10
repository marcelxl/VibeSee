using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Security;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.VisualBasic.FileIO;
using VisualBasicFileSystem = Microsoft.VisualBasic.FileIO.FileSystem;
using VibeSee.Helpers;
using VibeSee.Models;
using VibeSee.Services;

namespace VibeSee;

public partial class ViewerWindow : Window
{
    private readonly List<ImageEntry> _images;
    private readonly AppSettingsService _settingsService = AppSettingsService.Instance;
    private readonly ImageCacheService _cache;
    private readonly ImagePrefetchCacheService _prefetchCache = new();
    private readonly ImagePropertiesService _imageProperties;
    private readonly Func<string, Task>? _imageDeletedCallback;
    private readonly DispatcherTimer _slideshowTimer;
    private readonly DispatcherTimer _cursorTimer;
    private readonly DispatcherTimer _overlayTimer;
    private readonly DispatcherTimer _statusResetTimer;
    private readonly bool _startSlideshow;
    private readonly List<int> _slideshowOrder = [];
    private CancellationTokenSource? _loadCancellation;
    private int _index;
    private long _loadGeneration;
    private long _navigationRequest;
    private int _navigationDirection = 1;
    private double _scale = 1;
    private double _fitScale = 1;
    private ViewerZoomMode _zoomMode = ViewerZoomMode.FitToWindow;
    private int _rotation;
    private bool _fitMode = true;
    private bool _isFullscreen;
    private bool _isDragging;
    private Point _dragStart;
    private double _translationStartX;
    private double _translationStartY;
    private string? _currentPath;
    private ViewerZoomMode? _configuredZoomMode;
    private bool _navigationPending;
    private bool _navigationInProgress;
    private bool _closePromptActive;
    private bool _closeFollowUpPending;
    private bool _allowClose;
    private bool _isClosing;
    private bool _isClosed;
    private bool _settingsPersisted;
    private bool _isSavingRotation;
    private bool _slideshowActive;
    private bool _slideshowPaused;
    private bool _slideshowEnteredFullscreen;
    private bool _cursorHidden;
    private bool _slideshowAdvancePending;
    private int _slideshowOrderPosition;
    private Cursor? _cursorBeforeSlideshow;
    private readonly string _windowTitle;
    private WindowStyle _windowStyleBeforeFullscreen;
    private WindowState _windowStateBeforeFullscreen;
    private bool _topmostBeforeFullscreen;
    private string _statusBeforeTransient = "—";

    public ViewerWindow(
        IReadOnlyList<ImageEntry> images,
        int index,
        ImageCacheService cache,
        ImagePropertiesService imageProperties,
        bool fullscreen,
        bool startSlideshow = false,
        Func<string, Task>? imageDeletedCallback = null)
    {
        InitializeComponent();
        _windowTitle = $"VibeSee Viewer {AppVersion.Current}";
        Title = _windowTitle;
        ThemeService.Instance.RegisterWindow(this);
        _images = images.ToList();
        _index = index;
        _cache = cache;
        _imageProperties = imageProperties;
        _imageDeletedCallback = imageDeletedCallback;
        _startSlideshow = startSlideshow;
        ApplyViewerSettings(_settingsService.Current);
        if (_settingsService.Current.RememberWindowBounds)
        {
            AppSettingsService.TryApplyWindowBounds(this, _settingsService.Current.ViewerWindowBounds);
        }

        _settingsService.SettingsChanged += SettingsService_SettingsChanged;
        _slideshowTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(SlideshowOptions.Current.IntervalSeconds) };
        _slideshowTimer.Tick += SlideshowTimer_Tick;
        _cursorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _cursorTimer.Tick += CursorTimer_Tick;
        _overlayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1250) };
        _overlayTimer.Tick += OverlayTimer_Tick;
        _statusResetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
        _statusResetTimer.Tick += StatusResetTimer_Tick;
        _prefetchCache.BackgroundDecodeFailed += Cache_BackgroundDecodeFailed;

        Loaded += ViewerWindow_Loaded;
        StateChanged += ViewerWindow_StateChanged;
        UpdateRotationCommands(CurrentPath);
        UpdateSlideshowCommands();
        if (fullscreen)
        {
            Loaded += (_, _) => SetFullscreen(true);
        }
        UpdateThemeMenuChecks();
    }

    public string CurrentPath => _images.Count == 0 ? string.Empty : _images[_index].FullPath;

    private async void ViewerWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await LoadCurrentImageAsync();
        if (_startSlideshow)
        {
            StartSlideshow();
        }
    }

    private async Task LoadCurrentImageAsync()
    {
        _statusResetTimer.Stop();
        if (_images.Count == 0)
        {
            ClearImageStatus();
            ViewerMessage.Text = "No images to display";
            return;
        }

        var entry = _images[_index];
        if (_currentPath is null || !_currentPath.Equals(entry.FullPath, StringComparison.OrdinalIgnoreCase))
        {
            _currentPath = entry.FullPath;
            _rotation = 0;
            ImageRotation.Angle = 0;
            ImageTranslation.X = 0;
            ImageTranslation.Y = 0;
        }

        UpdateRotationCommands(entry.FullPath);
        var generation = ++_loadGeneration;
        var previousCancellation = _loadCancellation;
        var loadCancellation = new CancellationTokenSource();
        _loadCancellation = loadCancellation;
        previousCancellation?.Cancel();
        var token = loadCancellation.Token;
        var rotation = _rotation;
        ViewerFileName.Text = entry.Name;
        ViewerFileIcon.Source = ShellIconService.GetFileIcon(Path.GetExtension(entry.FullPath));
        ViewerFileSegment.ToolTip = entry.FullPath;
        ViewerPosition.Text = $"{_index + 1} / {_images.Count}";
        ViewerFileSize.Text = GetFileSizeDisplay(entry.FullPath);
        ViewerProperties.Text = "Loading...";
        ViewerLoadTime.Text = "Loading...";
        ViewerMessage.Text = "Loading image...";
        Title = $"{entry.Name} - {_windowTitle}";
        var propertiesTask = Task.Run(() => _imageProperties.GetProperties(entry.FullPath, rotation));
        _prefetchCache.SetCurrentWindow(_images, _index, _navigationDirection);

        try
        {
            var stopwatch = Stopwatch.StartNew();
            var cacheHit = _prefetchCache.TryGetCachedImage(entry.FullPath, out var image);
            if (!cacheHit)
            {
                image = await _prefetchCache.GetImageAsync(entry, token);
            }

            if (generation != _loadGeneration || token.IsCancellationRequested)
            {
                return;
            }

            ViewerImage.Source = image;
            stopwatch.Stop();
            ViewerLoadTime.Text = FormatLoadTime(stopwatch.Elapsed);
            ViewerImage.Width = image.PixelWidth;
            ViewerImage.Height = image.PixelHeight;
            ViewerMessage.Text = string.Empty;
            ImageTranslation.X = 0;
            ImageTranslation.Y = 0;
            ApplyViewerZoomMode(_zoomMode);
            UpdateSlideshowCommands();
            PrefetchNeighbors();
            var properties = await propertiesTask;
            if (generation == _loadGeneration && _rotation == rotation)
            {
                ViewerProperties.Text = string.IsNullOrEmpty(properties) ? "Unavailable" : properties;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (generation == _loadGeneration)
            {
                ViewerImage.Source = null;
                ViewerMessage.Text = $"Cannot decode {entry.Name}: {exception.Message}";
                ViewerProperties.Text = "Unavailable";
                ViewerLoadTime.Text = "Unavailable";
                UpdateSlideshowCommands();
            }
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, loadCancellation))
            {
                _loadCancellation = null;
            }

            loadCancellation.Dispose();
        }
    }

    private void ImageViewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ViewerImage.Source is null)
        {
            return;
        }

        if (_fitMode)
        {
            ApplyFit();
        }
        else
        {
            ApplyTransform();
        }
    }

    private void ViewerWindow_StateChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(UpdateImageViewportLayout));

    private void UpdateImageViewportLayout()
    {
        if (ViewerImage.Source is null)
        {
            return;
        }

        if (_fitMode)
        {
            ApplyFit();
        }
        else
        {
            ApplyTransform();
        }
    }

    public void FitToWindow()
    {
        _zoomMode = ViewerZoomMode.FitToWindow;
        _fitMode = true;
        if (ViewerImage.Source is not null)
        {
            ApplyFit();
        }
    }

    public void ActualSize()
    {
        _zoomMode = ViewerZoomMode.ActualSize;
        _fitMode = false;
        _scale = 1;
        ImageTranslation.X = 0;
        ImageTranslation.Y = 0;
        ApplyTransform();
    }

    public void ZoomIn() => SetZoom(_scale * 1.25);
    public void ZoomOut() => SetZoom(_scale / 1.25);

    public void Rotate(int degrees)
    {
        if (!IsJpegPath(CurrentPath) || _isSavingRotation)
        {
            return;
        }

        _rotation = (_rotation + degrees + 360) % 360;
        ImageRotation.Angle = _rotation;
        if (_fitMode)
        {
            ApplyFit();
        }
        else
        {
            ApplyTransform();
        }

        _ = UpdateImagePropertiesAsync(_images[_index], _loadGeneration, _rotation);
    }

    private void SetZoom(double scale)
    {
        _fitMode = false;
        _scale = Math.Clamp(scale, 0.1, 16);
        ApplyTransform();
    }

    private void ApplyFit()
    {
        if (ViewerImage.Source is not BitmapSource image ||
            ImageViewport.ActualWidth <= 0 ||
            ImageViewport.ActualHeight <= 0)
        {
            return;
        }

        var rotatedBounds = GetRotatedImageBounds(image);
        var widthScale = ImageViewport.ActualWidth / rotatedBounds.Width;
        var heightScale = ImageViewport.ActualHeight / rotatedBounds.Height;
        _fitScale = _zoomMode switch
        {
            ViewerZoomMode.FitWidth => Math.Min(1.0, widthScale),
            ViewerZoomMode.FitHeight => Math.Min(1.0, heightScale),
            _ => Math.Min(1.0, Math.Min(widthScale, heightScale))
        };
        _scale = _fitScale;
        ImageTranslation.X = 0;
        ImageTranslation.Y = 0;
        ApplyTransform();
    }

    private void ApplyViewerZoomMode(ViewerZoomMode mode)
    {
        _zoomMode = mode;
        _fitMode = mode != ViewerZoomMode.ActualSize;
        if (ViewerImage.Source is null)
        {
            return;
        }

        if (_fitMode)
        {
            ApplyFit();
        }
        else
        {
            _scale = 1;
            ImageTranslation.X = 0;
            ImageTranslation.Y = 0;
            ApplyTransform();
        }
    }

    private void ApplyTransform()
    {
        if (ViewerImage.Source is BitmapSource image)
        {
            ViewerImage.Width = image.PixelWidth;
            ViewerImage.Height = image.PixelHeight;
            ImageScale.ScaleX = _scale;
            ImageScale.ScaleY = _scale;
            Canvas.SetLeft(ViewerImage, (ImageViewport.ActualWidth - image.PixelWidth) / 2);
            Canvas.SetTop(ViewerImage, (ImageViewport.ActualHeight - image.PixelHeight) / 2);
        }

        ImageRotation.Angle = _rotation;
        ClampPan();
        UpdateZoomStatus();
    }

    private void UpdateZoomStatus()
    {
        var percentage = Math.Round(_scale * 100, MidpointRounding.AwayFromZero);
        ViewerZoom.Text = $"{percentage.ToString(CultureInfo.InvariantCulture)}%";
    }

    private async Task UpdateImagePropertiesAsync(ImageEntry entry, long generation, int rotation)
    {
        var properties = await Task.Run(() => _imageProperties.GetProperties(entry.FullPath, rotation));
        if (generation == _loadGeneration && rotation == _rotation &&
            entry.FullPath.Equals(CurrentPath, StringComparison.OrdinalIgnoreCase))
        {
            ViewerProperties.Text = string.IsNullOrEmpty(properties) ? "Unavailable" : properties;
        }
    }

    private static string GetFileSizeDisplay(string path)
    {
        try
        {
            var info = new FileInfo(path);
            info.Refresh();
            return info.Exists ? FormatFileSize(info.Length) : "Unavailable";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or SecurityException or
                                           System.ComponentModel.Win32Exception)
        {
            return "Unavailable";
        }
    }

    private static string FormatFileSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value.ToString("0.#", CultureInfo.InvariantCulture)} {units[unit]}";
    }

    private static string FormatLoadTime(TimeSpan elapsed)
    {
        if (elapsed.TotalMilliseconds < 1)
        {
            return "Loaded in < 1 ms";
        }

        return elapsed.TotalMilliseconds >= 1000
            ? $"Loaded in {elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture)} s"
            : $"Loaded in {Math.Round(elapsed.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)} ms";
    }

    private void ClearImageStatus()
    {
        ViewerFileName.Text = string.Empty;
        ViewerFileIcon.Source = null;
        ViewerFileSegment.ToolTip = null;
        ViewerPosition.Text = "0 / 0";
        ViewerFileSize.Text = "—";
        ViewerProperties.Text = "—";
        ViewerZoom.Text = "—";
        ViewerLoadTime.Text = "—";
        DeleteImageMenuItem.IsEnabled = false;
        UpdateSlideshowCommands();
    }

    private Size GetRotatedImageBounds(BitmapSource image) =>
        _rotation % 180 != 0
            ? new Size(image.PixelHeight, image.PixelWidth)
            : new Size(image.PixelWidth, image.PixelHeight);

    private void ImageViewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            SetZoom(_scale * (e.Delta > 0 ? 1.15 : 1 / 1.15));
        }
        else if (e.Delta < 0)
        {
            Navigate(1);
        }
        else
        {
            Navigate(-1);
        }

        e.Handled = true;
    }

    private void ImageViewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            SetFullscreen(!_isFullscreen);
            e.Handled = true;
            return;
        }

        if (_scale <= _fitScale)
        {
            return;
        }

        _isDragging = true;
        _dragStart = e.GetPosition(ImageViewport);
        _translationStartX = ImageTranslation.X;
        _translationStartY = ImageTranslation.Y;
        ImageViewport.CaptureMouse();
        e.Handled = true;
    }

    private void ImageViewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        ImageViewport.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void ImageViewport_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        var point = e.GetPosition(ImageViewport);
        ImageTranslation.X = _translationStartX + point.X - _dragStart.X;
        ImageTranslation.Y = _translationStartY + point.Y - _dragStart.Y;
        ClampPan();
    }

    private void ClampPan()
    {
        if (ViewerImage.Source is not BitmapSource image)
        {
            return;
        }

        var viewportWidth = ImageViewport.ActualWidth;
        var viewportHeight = ImageViewport.ActualHeight;
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            return;
        }

        var rotatedBounds = GetRotatedImageBounds(image);
        var imageWidth = rotatedBounds.Width * _scale;
        var imageHeight = rotatedBounds.Height * _scale;
        var maximumX = Math.Max(0, (imageWidth - viewportWidth) / 2);
        var maximumY = Math.Max(0, (imageHeight - viewportHeight) / 2);
        ImageTranslation.X = Math.Clamp(ImageTranslation.X, -maximumX, maximumX);
        ImageTranslation.Y = Math.Clamp(ImageTranslation.Y, -maximumY, maximumY);
    }

    private void UpdateRotationCommands(string path)
    {
        var enabled = IsJpegPath(path);
        var canRotate = enabled && !_isSavingRotation;
        RotateLeftButton.IsEnabled = canRotate;
        RotateRightButton.IsEnabled = canRotate;
        RotateLeftMenuItem.IsEnabled = canRotate;
        RotateRightMenuItem.IsEnabled = canRotate;
        RotateLeftContextMenuItem.IsEnabled = canRotate;
        RotateRightContextMenuItem.IsEnabled = canRotate;
    }

    private static bool IsJpegPath(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
    }

    private void ImageViewport_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            Close();
            e.Handled = true;
        }
    }

    private void ImageViewport_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_slideshowActive)
        {
            e.Handled = true;
            return;
        }

        UpdateRotationCommands(CurrentPath);
        UpdateSlideshowCommands();
    }

    private async void ViewerWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var effectiveKey = e.Key == Key.System ? e.SystemKey : e.Key;

        if (Keyboard.Modifiers == ModifierKeys.None &&
            e.Key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Enter or Key.Escape &&
            Keyboard.FocusedElement is MenuItem or MenuBase)
        {
            return;
        }

        if (e.Key == Key.Enter &&
            Keyboard.Modifiers == ModifierKeys.None &&
            (OwnedWindows.Cast<Window>().Any(window => window.IsVisible) ||
             KeyboardFocusGuard.IsMenuOrInteractiveControlFocused(
                 this,
                 e.OriginalSource as DependencyObject)))
        {
            return;
        }

        if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            ShowKeyboardShortcuts();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Pause &&
            Keyboard.Modifiers == ModifierKeys.None &&
            Keyboard.FocusedElement is not TextBoxBase &&
            Keyboard.FocusedElement is not MenuBase &&
            Keyboard.FocusedElement is not MenuItem &&
            !ViewerMenu.Items.OfType<MenuItem>().Any(menuItem => menuItem.IsSubmenuOpen) &&
            !(ImageViewport.ContextMenu?.IsOpen ?? false))
        {
            if (_slideshowActive)
            {
                ToggleSlideshowPause();
            }
            else
            {
                StartSlideshow();
            }

            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Alt &&
            effectiveKey is Key.C or Key.M)
        {
            if (Keyboard.FocusedElement is TextBox { IsReadOnly: false })
            {
                return;
            }

            e.Handled = true;
            if (!_slideshowActive)
            {
                await TransferCurrentImageAsync(
                    effectiveKey == Key.C ? FileTransferMode.Copy : FileTransferMode.Move);
            }

            return;
        }

        if (Keyboard.FocusedElement is TextBox { IsReadOnly: false })
        {
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O)
        {
            if (!_slideshowActive)
            {
                ShowOptions();
            }

            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.L)
        {
            if (!_slideshowActive)
            {
                ShowOptions(OptionsTab.Slideshow);
            }

            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.E)
        {
            if (!_slideshowActive)
            {
                ShowInExplorer();
            }
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.E)
        {
            if (!_slideshowActive)
            {
                OpenInExternalEditor();
            }

            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) &&
                e.Key == Key.C)
            {
                CopyFile_Click(sender, e);
                e.Handled = true;
                return;
            }

            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C)
            {
                CopyImage_Click(sender, e);
                e.Handled = true;
                return;
            }

            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.T)
            {
                ChangeTimestamp_Click(sender, e);
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.F2 && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!_slideshowActive)
            {
                await RenameCurrentImageAsync();
            }

            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) ==
            (ModifierKeys.Control | ModifierKeys.Shift) &&
            e.Key is Key.Left or Key.Right)
        {
            if (IsJpegPath(CurrentPath))
            {
                Rotate(e.Key == Key.Left ? -90 : 90);
            }

            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Alt &&
            (e.Key == Key.Enter || e.Key == Key.System && effectiveKey is Key.Enter or Key.Return))
        {
            Properties_Click(sender, e);
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            SetFullscreen(!_isFullscreen);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            SetFullscreen(!_isFullscreen);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            if (CanStartSlideshow())
            {
                StartSlideshow();
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None ||
            e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (_slideshowActive)
            {
                StopSlideshow();
            }
            else
            {
                StartSlideshow();
            }

            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                if (_slideshowActive)
                {
                    StopSlideshow();
                }
                else if (_isFullscreen)
                {
                    SetFullscreen(false);
                }
                else
                {
                    Close();
                }
                break;
            case Key.Space:
                if (_slideshowActive)
                {
                    ToggleSlideshowPause();
                    break;
                }

                Navigate(1);
                break;
            case Key.Right:
            case Key.PageDown:
                if (_slideshowActive && e.Key == Key.Right)
                {
                    await StepSlideshowAsync(1);
                }
                else
                {
                    Navigate(1);
                }
                break;
            case Key.Back:
            case Key.Left:
            case Key.PageUp:
                if (_slideshowActive && e.Key == Key.Left)
                {
                    await StepSlideshowAsync(-1);
                }
                else
                {
                    Navigate(-1);
                }
                break;
            case Key.Home:
                await NavigateToAsync(0, -1);
                break;
            case Key.End:
                await NavigateToAsync(_images.Count - 1, 1);
                break;
            case Key.Delete:
                if (Keyboard.Modifiers == ModifierKeys.Shift)
                {
                    if (!_slideshowActive)
                    {
                        await DeleteCurrentImageAsync(permanently: true);
                    }
                }
                else
                {
                    await DeleteCurrentImageAsync();
                }

                break;
            case Key.Add:
            case Key.OemPlus:
                ZoomIn();
                break;
            case Key.Subtract:
            case Key.OemMinus:
                ZoomOut();
                break;
            case Key.Multiply:
                FitToWindow();
                break;
            case Key.Divide:
            case Key.Oem2:
            case Key.OemBackslash:
                ActualSize();
                break;
            case Key.F11:
                SetFullscreen(!_isFullscreen);
                break;
        }

        if (e.Key is Key.Escape or Key.Space or Key.Right or Key.PageDown or Key.Back or Key.Left or
            Key.PageUp or Key.Home or Key.End or Key.Delete or Key.Add or Key.OemPlus or Key.Subtract or Key.OemMinus or
            Key.Multiply or Key.Divide or Key.Oem2 or Key.OemBackslash or Key.F5 or Key.F11 or Key.S)
        {
            e.Handled = true;
        }
    }

    private void Navigate(int delta)
    {
        if (_images.Count == 0)
        {
            return;
        }

        var next = (_index + delta + _images.Count) % _images.Count;
        _ = NavigateToAsync(next, Math.Sign(delta));
    }

    private async Task NavigateToAsync(int index, int direction)
    {
        if (_images.Count == 0 || _navigationPending && !_navigationInProgress)
        {
            return;
        }

        var targetIndex = Math.Clamp(index, 0, _images.Count - 1);
        if (targetIndex == _index)
        {
            return;
        }

        var request = ++_navigationRequest;
        _navigationDirection = direction >= 0 ? 1 : -1;
        _navigationPending = true;
        _navigationInProgress = true;
        try
        {
            if (!await ResolvePendingRotationAsync())
            {
                return;
            }

            _index = targetIndex;
            if (_slideshowActive && SlideshowOptions.Current.Shuffle)
            {
                var orderPosition = _slideshowOrder.IndexOf(targetIndex);
                if (orderPosition >= 0)
                {
                    _slideshowOrderPosition = orderPosition;
                }
            }

            await LoadCurrentImageAsync();
        }
        finally
        {
            if (request == _navigationRequest)
            {
                _navigationPending = false;
                _navigationInProgress = false;
                UpdateSlideshowCommands();
            }
        }
    }

    private void PrefetchNeighbors()
    {
        if (!_settingsService.Current.EnableImagePrefetching ||
            _images.Count < 2)
        {
            return;
        }

        var wrap = !_slideshowActive || SlideshowOptions.Current.Loop;
        _ = _prefetchCache.PrefetchAroundAsync(
            _images,
            _index,
            _navigationDirection,
            wrap);
    }

    private async Task DeleteCurrentImageAsync(bool permanently = false)
    {
        if (_slideshowActive || _images.Count == 0 || _navigationPending || _isSavingRotation ||
            permanently && _slideshowActive)
        {
            return;
        }

        var path = CurrentPath;
        if (permanently)
        {
            var dialog = new ConfirmPermanentDeleteDialog([Path.GetFileName(path)]) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                return;
            }
        }
        else
        {
            var dialog = new ConfirmDialog(
                "Delete Image",
                $"Move {Path.GetFileName(path)} to the Recycle Bin?")
            {
                Owner = this
            };
            if (dialog.ShowDialog() != true)
            {
                return;
            }
        }

        _navigationPending = true;
        try
        {
            if (!await ResolvePendingRotationAsync())
            {
                return;
            }

            var deletedIndex = _index;
            path = CurrentPath;
            if (permanently)
            {
                PermanentDeleteService.DeleteFile(path);
            }
            else
            {
                VisualBasicFileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }

            Exception? descriptionException = null;
            try
            {
                DescriptIonService.RemoveEntry(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               ArgumentException or NotSupportedException or SecurityException)
            {
                descriptionException = exception;
            }

            _cache.Invalidate(path);
            _prefetchCache.Invalidate(path);
            _imageProperties.Invalidate(path);
            _images.RemoveAt(deletedIndex);
            if (_imageDeletedCallback is not null)
            {
                await _imageDeletedCallback(path);
            }

            if (descriptionException is not null)
            {
                ConfirmDialog.ShowError(
                    this,
                    "Description could not be removed",
                    descriptionException.Message);
            }

            if (_images.Count < 2 && _slideshowActive)
            {
                StopSlideshow();
            }

            if (_images.Count == 0)
            {
                _index = 0;
                _currentPath = null;
                ViewerImage.Source = null;
                ViewerMessage.Text = "No images to display";
                ClearImageStatus();
                UpdateRotationCommands(string.Empty);
                Title = _windowTitle;
                return;
            }

            _index = Math.Min(deletedIndex, _images.Count - 1);
            _currentPath = null;
            if (_slideshowActive && SlideshowOptions.Current.Shuffle)
            {
                BuildShuffledOrder();
            }

            await LoadCurrentImageAsync();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or SecurityException)
        {
            ConfirmDialog.ShowError(
                this,
                permanently ? "Delete Permanently" : "Delete Image",
                $"Could not {(permanently ? "permanently delete" : "delete")} \"{Path.GetFileName(path)}\". " +
                "The item may be in use or you may not have permission.");
        }
        finally
        {
            _navigationPending = false;
        }
    }

    private async Task RenameCurrentImageAsync()
    {
        if (_images.Count == 0 || _slideshowActive || _navigationPending || _isSavingRotation)
        {
            return;
        }

        _navigationPending = true;
        UpdateSlideshowCommands();
        try
        {
            if (!await ResolvePendingRotationAsync())
            {
                return;
            }

            var oldPath = CurrentPath;
            var dialog = new RenameDialog(oldPath, isDirectory: false) { Owner = this };
            if (dialog.ShowDialog() != true ||
                dialog.NewName.Equals(Path.GetFileName(oldPath), StringComparison.Ordinal))
            {
                return;
            }

            var newPath = FileRenameService.Rename(
                oldPath, dialog.NewName, isDirectory: false, _cache, _imageProperties);
            Exception? descriptionException = null;
            try
            {
                DescriptIonService.RenameEntry(oldPath, newPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               ArgumentException or NotSupportedException or SecurityException)
            {
                descriptionException = exception;
            }

            _prefetchCache.Invalidate(oldPath);
            _prefetchCache.Invalidate(newPath);
            var oldEntry = _images[_index];
            _loadGeneration++;
            _loadCancellation?.Cancel();
            if (descriptionException is not null)
            {
                ConfirmDialog.ShowError(
                    this,
                    "Description could not be renamed",
                    descriptionException.Message);
            }

            if (!new FileSystemImageSource().IsSupportedImage(newPath))
            {
                _images.RemoveAt(_index);
                ConfirmDialog.ShowInfo(
                    this,
                    "Rename Image",
                    $"\"{Path.GetFileName(newPath)}\" is no longer a supported image format and will be removed from the viewer.");
                if (_images.Count == 0)
                {
                    _index = 0;
                    _currentPath = null;
                    ViewerImage.Source = null;
                    ViewerMessage.Text = "No images to display";
                    ClearImageStatus();
                    UpdateRotationCommands(string.Empty);
                    Title = _windowTitle;
                    return;
                }

                _index = Math.Min(_index, _images.Count - 1);
                _currentPath = null;
                await LoadCurrentImageAsync();
                return;
            }

            var renamedEntry = new ImageEntry(newPath, oldEntry.Length, oldEntry.LastWriteTimeUtc);
            _images[_index] = renamedEntry;
            _currentPath = newPath;

            ViewerFileName.Text = renamedEntry.Name;
            ViewerFileIcon.Source = ShellIconService.GetFileIcon(Path.GetExtension(newPath));
            ViewerFileSegment.ToolTip = newPath;
            ViewerFileSize.Text = GetFileSizeDisplay(newPath);
            ViewerPosition.Text = $"{_index + 1} / {_images.Count}";
            var displayedProperties = ViewerProperties.Text;
            var propertySeparator = displayedProperties.LastIndexOf(' ');
            var newFormat = Path.GetExtension(newPath).TrimStart('.').ToLowerInvariant();
            ViewerProperties.Text = propertySeparator > 0 &&
                                    displayedProperties is not ("Loading..." or "Unavailable" or "—")
                ? $"{displayedProperties[..propertySeparator]} {newFormat}"
                : "Loading...";
            Title = $"{renamedEntry.Name} - {_windowTitle}";
            UpdateRotationCommands(newPath);
            if (ViewerImage.Source is null)
            {
                await LoadCurrentImageAsync();
                return;
            }

            _ = UpdateImagePropertiesAsync(renamedEntry, _loadGeneration, _rotation);
            _prefetchCache.SetCurrentWindow(_images, _index, _navigationDirection);
            PrefetchNeighbors();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or SecurityException)
        {
            ConfirmDialog.ShowError(
                this,
                "Rename Image",
                $"Could not rename the image: {exception.Message}");
        }
        finally
        {
            _navigationPending = false;
            UpdateSlideshowCommands();
        }
    }

    private async Task<bool> ResolvePendingRotationAsync()
    {
        if (_rotation == 0 || !IsJpegPath(CurrentPath))
        {
            return true;
        }

        var result = ShowRotationSavePrompt();
        if (result == MessageBoxResult.Cancel)
        {
            return false;
        }

        if (result == MessageBoxResult.No)
        {
            ResetRotation();
            return true;
        }

        _isSavingRotation = true;
        UpdateRotationCommands(CurrentPath);
        try
        {
            var path = CurrentPath;
            var degrees = _rotation;
            await Task.Run(() => LosslessJpegOrientationService.SaveRotation(path, degrees));
            _cache.Invalidate(path);
            _prefetchCache.Invalidate(path);
            _imageProperties.Invalidate(path);
            ResetRotation();
            await LoadCurrentImageAsync();
            return true;
        }
        catch (Exception exception)
        {
            ConfirmDialog.ShowError(
                this,
                "Save Rotation",
                $"Could not save rotation changes: {exception.Message}");
            return false;
        }
        finally
        {
            _isSavingRotation = false;
            UpdateRotationCommands(CurrentPath);
        }
    }

    private void ResetRotation()
    {
        _rotation = 0;
        ImageRotation.Angle = 0;
        if (_fitMode)
        {
            ApplyFit();
        }
        else
        {
            ApplyTransform();
        }

        if (_images.Count > 0)
        {
            _ = UpdateImagePropertiesAsync(_images[_index], _loadGeneration, _rotation);
        }
    }

    private MessageBoxResult ShowRotationSavePrompt()
    {
        var dialog = new SaveRotationDialog(Path.GetFileName(CurrentPath)) { Owner = this };
        dialog.ShowDialog();
        return dialog.Choice;
    }

    private async void ViewerWindow_Closing(object? sender, CancelEventArgs e)
    {
        StopSlideshow();
        if (_allowClose)
        {
            PersistSettings();
            _isClosing = true;
            return;
        }

        if (_navigationPending || _isSavingRotation)
        {
            e.Cancel = true;
            return;
        }

        if (_rotation == 0 || !IsJpegPath(CurrentPath))
        {
            PersistSettings();
            _isClosing = true;
            return;
        }

        e.Cancel = true;
        if (_closePromptActive)
        {
            return;
        }

        _closePromptActive = true;
        try
        {
            if (await ResolvePendingRotationAsync())
            {
                _allowClose = true;
                PersistSettings();
                QueueConfirmedClose();
            }
        }
        finally
        {
            _closePromptActive = false;
        }
    }

    private void QueueConfirmedClose()
    {
        if (_closeFollowUpPending || _isClosing || _isClosed || Dispatcher.HasShutdownStarted)
        {
            return;
        }

        _closeFollowUpPending = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _closeFollowUpPending = false;
            if (_isClosing || _isClosed || !_allowClose || Dispatcher.HasShutdownStarted)
            {
                return;
            }

            try
            {
                Close();
            }
            catch (InvalidOperationException) when (_isClosing || _isClosed || Dispatcher.HasShutdownStarted)
            {
            }
        }), DispatcherPriority.Normal);
    }

    private void SetFullscreen(bool fullscreen)
    {
        if (_isFullscreen == fullscreen)
        {
            return;
        }

        if (fullscreen)
        {
            _windowStyleBeforeFullscreen = WindowStyle;
            _windowStateBeforeFullscreen = WindowState;
            _topmostBeforeFullscreen = Topmost;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            Topmost = true;
            ViewerMenu.Visibility = Visibility.Collapsed;
            ViewerToolbar.Visibility = Visibility.Collapsed;
            ViewerStatusBar.Visibility = Visibility.Collapsed;
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = _windowStyleBeforeFullscreen;
            WindowState = _windowStateBeforeFullscreen;
            Topmost = _topmostBeforeFullscreen;
            ViewerMenu.Visibility = Visibility.Visible;
            ViewerToolbar.Visibility = Visibility.Visible;
            ViewerStatusBar.Visibility = Visibility.Visible;
        }

        _isFullscreen = fullscreen;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            UpdateImageViewportLayout();
        }));
    }

    private void StartSlideshow()
    {
        if (!CanStartSlideshow())
        {
            return;
        }

        _slideshowActive = true;
        _slideshowPaused = false;
        UpdateSlideshowCommands();
        _slideshowEnteredFullscreen = SlideshowOptions.Current.StartInFullscreen && !_isFullscreen;
        if (_slideshowEnteredFullscreen)
        {
            SetFullscreen(true);
        }

        if (SlideshowOptions.Current.Shuffle)
        {
            BuildShuffledOrder();
        }

        _slideshowTimer.Interval = TimeSpan.FromSeconds(SlideshowOptions.Current.IntervalSeconds);
        _slideshowTimer.Start();
        _cursorBeforeSlideshow = Cursor;
        _cursorTimer.Start();
        ShowSlideshowStatus($"Slideshow started ({SlideshowOptions.Current.IntervalSeconds}s)");
    }

    private bool CanStartSlideshow()
    {
        return !_slideshowActive &&
               _images.Count > 0 &&
               !_navigationPending &&
               !string.IsNullOrEmpty(CurrentPath) &&
               ViewerImage.Source is not null;
    }

    private void StopSlideshow()
    {
        if (!_slideshowActive)
        {
            return;
        }

        _slideshowActive = false;
        _slideshowPaused = false;
        UpdateSlideshowCommands();
        _slideshowTimer.Stop();
        _cursorTimer.Stop();
        RestoreCursor();
        if (_slideshowEnteredFullscreen)
        {
            _slideshowEnteredFullscreen = false;
            SetFullscreen(false);
        }
    }

    private void ToggleSlideshowPause()
    {
        if (!_slideshowActive)
        {
            return;
        }

        _slideshowPaused = !_slideshowPaused;
        if (_slideshowPaused)
        {
            _slideshowTimer.Stop();
            ShowSlideshowStatus("Paused");
        }
        else
        {
            _slideshowTimer.Start();
            ShowSlideshowStatus("Resumed");
        }
    }

    private async void SlideshowTimer_Tick(object? sender, EventArgs e)
    {
        if (!_slideshowActive || _slideshowPaused || _slideshowAdvancePending)
        {
            return;
        }

        var nextIndex = GetNextSlideshowIndex();
        if (nextIndex is null)
        {
            StopSlideshow();
            return;
        }

        _slideshowAdvancePending = true;
        try
        {
            await NavigateToAsync(nextIndex.Value, 1);
        }
        finally
        {
            _slideshowAdvancePending = false;
        }
    }

    private int? GetNextSlideshowIndex()
    {
        if (SlideshowOptions.Current.Shuffle)
        {
            if (_slideshowOrderPosition < _slideshowOrder.Count - 1)
            {
                return _slideshowOrder[_slideshowOrderPosition + 1];
            }

            if (!SlideshowOptions.Current.Loop)
            {
                return null;
            }

            BuildShuffledOrder();
            return _slideshowOrder.Count > 1 ? _slideshowOrder[1] : _slideshowOrder[0];
        }

        if (_index < _images.Count - 1)
        {
            return _index + 1;
        }

        return SlideshowOptions.Current.Loop ? 0 : null;
    }

    private void BuildShuffledOrder()
    {
        var remaining = Enumerable.Range(0, _images.Count).Where(index => index != _index).ToArray();
        for (var index = remaining.Length - 1; index > 0; index--)
        {
            var other = Random.Shared.Next(index + 1);
            (remaining[index], remaining[other]) = (remaining[other], remaining[index]);
        }

        _slideshowOrder.Clear();
        _slideshowOrder.Add(_index);
        _slideshowOrder.AddRange(remaining);
        _slideshowOrderPosition = 0;
    }

    private async Task StepSlideshowAsync(int direction)
    {
        if (_images.Count < 2)
        {
            return;
        }

        ResetSlideshowInterval();
        var nextIndex = (_index + direction + _images.Count) % _images.Count;
        await NavigateToAsync(nextIndex, direction);
    }

    private void ResetSlideshowInterval()
    {
        if (!_slideshowActive || _slideshowPaused)
        {
            return;
        }

        _slideshowTimer.Stop();
        _slideshowTimer.Start();
    }

    private void ViewerWindow_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_slideshowActive)
        {
            return;
        }

        if (_cursorHidden)
        {
            RestoreCursor();
        }

        _cursorTimer.Stop();
        _cursorTimer.Start();
    }

    private void CursorTimer_Tick(object? sender, EventArgs e)
    {
        _cursorTimer.Stop();
        if (_slideshowActive)
        {
            Cursor = Cursors.None;
            _cursorHidden = true;
        }
    }

    private void RestoreCursor()
    {
        if (!_cursorHidden && !_slideshowActive)
        {
            Cursor = _cursorBeforeSlideshow;
            return;
        }

        Cursor = _cursorBeforeSlideshow;
        _cursorHidden = false;
    }

    private void ShowSlideshowStatus(string message)
    {
        _overlayTimer.Stop();
        SlideshowStatusOverlay.BeginAnimation(UIElement.OpacityProperty, null);
        SlideshowStatusText.Text = message;
        SlideshowStatusOverlay.Opacity = 1;
        SlideshowStatusOverlay.Visibility = Visibility.Visible;
        _overlayTimer.Start();
    }

    private void OverlayTimer_Tick(object? sender, EventArgs e)
    {
        _overlayTimer.Stop();
        var animation = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
        animation.Completed += (_, _) => SlideshowStatusOverlay.Visibility = Visibility.Collapsed;
        SlideshowStatusOverlay.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    private void ShowTransientStatus(string message)
    {
        if (!_statusResetTimer.IsEnabled)
        {
            _statusBeforeTransient = ViewerLoadTime.Text;
        }

        _statusResetTimer.Stop();
        ViewerLoadTime.Text = message;
        _statusResetTimer.Start();
    }

    private void StatusResetTimer_Tick(object? sender, EventArgs e)
    {
        _statusResetTimer.Stop();
        ViewerLoadTime.Text = _statusBeforeTransient;
    }

    private void UpdateSlideshowCommands()
    {
        var enabled = _images.Count > 0;
        SlideshowButton.IsEnabled = enabled;
        SlideshowMenuItem.IsEnabled = enabled;
        var canCopyImage = _images.Count > 0 &&
                           !_slideshowActive &&
                           !_navigationPending &&
                           !_isSavingRotation &&
                           !string.IsNullOrEmpty(CurrentPath);
        CopyImageButton.IsEnabled = canCopyImage;
        CopyImageMenuItem.IsEnabled = canCopyImage;
        CopyImageContextMenuItem.IsEnabled = canCopyImage;
        CopyFileMenuItem.IsEnabled = _images.Count > 0 &&
                                     !_slideshowActive &&
                                     !string.IsNullOrEmpty(CurrentPath) &&
                                     !_navigationPending &&
                                     !_isSavingRotation;
        CopyToMenuItem.IsEnabled = canCopyImage;
        MoveToMenuItem.IsEnabled = canCopyImage;
        DeleteImageMenuItem.IsEnabled = _images.Count > 0 && !_slideshowActive &&
                                        !_navigationPending && !_isSavingRotation;
        DeleteImagePermanentlyMenuItem.IsEnabled = _images.Count > 0 && !_slideshowActive &&
                                                   !_navigationPending && !_isSavingRotation;
        RenameImageMenuItem.IsEnabled = _images.Count > 0 && !_slideshowActive &&
                                        !_navigationPending && !_isSavingRotation;
        UpdateWallpaperCommands();
        var canUseProperties = _images.Count > 0 &&
                                             !_slideshowActive &&
                                             !_navigationPending &&
                                             !_isSavingRotation &&
                                             !string.IsNullOrEmpty(CurrentPath);
        ChangeTimestampMenuItem.IsEnabled = canUseProperties;
        PropertiesMenuItem.IsEnabled = canUseProperties;
        OptionsMenuItem.IsEnabled = !_slideshowActive;
        WindowsAutoThemeMenuItem.IsEnabled = !_slideshowActive;
        LightThemeMenuItem.IsEnabled = !_slideshowActive;
        DarkThemeMenuItem.IsEnabled = !_slideshowActive;
        WarmThemeMenuItem.IsEnabled = !_slideshowActive;
        HighContrastThemeMenuItem.IsEnabled = !_slideshowActive;
        NordThemeMenuItem.IsEnabled = !_slideshowActive;
        MidnightThemeMenuItem.IsEnabled = !_slideshowActive;
        ClassicThemeMenuItem.IsEnabled = !_slideshowActive;
        UpdateContextMenuCommands();
    }

    private void UpdateContextMenuCommands()
    {
        var hasLoadedImage = _images.Count > 0 &&
                             !_navigationPending &&
                             !_isSavingRotation &&
                             ViewerImage.Source is not null &&
                             !string.IsNullOrEmpty(CurrentPath);
        var canUseFile = hasLoadedImage && !_slideshowActive;

        CopyImageContextMenuItem.IsEnabled = canUseFile;
        CopyFileContextMenuItem.IsEnabled = canUseFile;
        CopyToContextMenuItem.IsEnabled = canUseFile;
        MoveToContextMenuItem.IsEnabled = canUseFile;
        ZoomInContextMenuItem.IsEnabled = hasLoadedImage;
        ZoomOutContextMenuItem.IsEnabled = hasLoadedImage;
        FitContextMenuItem.IsEnabled = hasLoadedImage;
        ActualSizeContextMenuItem.IsEnabled = hasLoadedImage;
        SlideshowContextMenuItem.IsEnabled = _images.Count > 0;
        RenameContextMenuItem.IsEnabled = canUseFile;
        DeleteContextMenuItem.IsEnabled = canUseFile;
        DeletePermanentlyContextMenuItem.IsEnabled = canUseFile;
        WallpaperFillContextMenuItem.IsEnabled = canUseFile;
        WallpaperFitContextMenuItem.IsEnabled = canUseFile;
        WallpaperStretchContextMenuItem.IsEnabled = canUseFile;
        WallpaperTileContextMenuItem.IsEnabled = canUseFile;
        WallpaperCenterContextMenuItem.IsEnabled = canUseFile;
        ClearWallpaperContextMenuItem.IsEnabled = true;
        ChangeTimestampContextMenuItem.IsEnabled = canUseFile;
        PropertiesContextMenuItem.IsEnabled = canUseFile;
        ShellMenuItem.IsEnabled = canUseFile;
        ShellContextMenuItem.IsEnabled = canUseFile;
        ShowInExplorerMenuItem.IsEnabled = canUseFile;
        ShowInExplorerContextMenuItem.IsEnabled = canUseFile;
        ExternalEditorMenuItem.IsEnabled = canUseFile;
        ExternalEditorContextMenuItem.IsEnabled = canUseFile;
        OpenWithDefaultMenuItem.IsEnabled = canUseFile;
        OpenWithDefaultContextMenuItem.IsEnabled = canUseFile;
        WindowsPropertiesMenuItem.IsEnabled = canUseFile;
        WindowsPropertiesContextMenuItem.IsEnabled = canUseFile;
    }

    private void UpdateWallpaperCommands()
    {
        var enabled = _images.Count > 0 &&
                      !_slideshowActive &&
                      !_navigationPending &&
                      !_isSavingRotation &&
                      !string.IsNullOrEmpty(CurrentPath);
        SetWallpaperMenuItem.IsEnabled = true;
        SetWallpaperSubmenu.IsEnabled = true;
        WallpaperFillMenuItem.IsEnabled = enabled;
        WallpaperFitMenuItem.IsEnabled = enabled;
        WallpaperStretchMenuItem.IsEnabled = enabled;
        WallpaperTileMenuItem.IsEnabled = enabled;
        WallpaperCenterMenuItem.IsEnabled = enabled;
        ClearWallpaperMenuItem.IsEnabled = !_slideshowActive;
    }

    private async void RenameImage_Click(object sender, RoutedEventArgs e) =>
        await RenameCurrentImageAsync();

    private async void CopyImage_Click(object sender, RoutedEventArgs e)
    {
        if (_slideshowActive || _images.Count == 0 ||
            _navigationPending || _isSavingRotation ||
            string.IsNullOrEmpty(CurrentPath))
        {
            return;
        }

        try
        {
            var entry = _images[_index];
            var image = await _prefetchCache.GetImageAsync(entry, CancellationToken.None);
            if (!entry.FullPath.Equals(CurrentPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (_rotation != 0)
            {
                var transformed = new TransformedBitmap(image, new RotateTransform(_rotation));
                transformed.Freeze();
                image = transformed;
            }

            ImageClipboardService.CopyImage(image);
            ShowTransientStatus("Image copied to clipboard");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or InvalidOperationException or
                                           COMException or NotSupportedException)
        {
            ShowTransientStatus($"Could not copy image: {exception.Message}");
        }
    }

    private async void SetWallpaperFill_Click(object sender, RoutedEventArgs e) =>
        await SetWallpaperAsync(WallpaperStyle.Fill);

    private async void SetWallpaperFit_Click(object sender, RoutedEventArgs e) =>
        await SetWallpaperAsync(WallpaperStyle.Fit);

    private async void SetWallpaperStretch_Click(object sender, RoutedEventArgs e) =>
        await SetWallpaperAsync(WallpaperStyle.Stretch);

    private async void SetWallpaperTile_Click(object sender, RoutedEventArgs e) =>
        await SetWallpaperAsync(WallpaperStyle.Tile);

    private async void SetWallpaperCenter_Click(object sender, RoutedEventArgs e) =>
        await SetWallpaperAsync(WallpaperStyle.Center);

    private async void ChangeTimestamp_Click(object sender, RoutedEventArgs e)
    {
        if (_slideshowActive ||
            _images.Count == 0 ||
            _navigationPending ||
            _isSavingRotation ||
            string.IsNullOrEmpty(CurrentPath))
        {
            return;
        }

        try
        {
            var dialog = new PropertiesDialog(
                [CurrentPath],
                PropertiesTab.Timestamps,
                result =>
                {
                    ShowViewerTimestampResult(result);
                    return Task.CompletedTask;
                })
            {
                Owner = this
            };
            dialog.ShowDialog();
        }
        catch (Exception exception)
        {
            ShowTransientStatus($"Could not open properties dialog: {exception.Message}");
        }
    }

    private void ShowViewerTimestampResult(TimestampApplyResult result)
    {
        if (result.UpdatedCount > 0 && !string.IsNullOrEmpty(CurrentPath))
        {
            _prefetchCache.Invalidate(CurrentPath);
            _imageProperties.Invalidate(CurrentPath);
            PrefetchNeighbors();
        }

        if (result.FailedCount > 0)
        {
            ShowTransientStatus(
                $"Timestamp update failed for {result.FailedCount} item(s)");
        }
        else if (result.SkippedNoExifCount > 0)
        {
            ShowTransientStatus(
                $"Updated {result.UpdatedCount} item(s) ({result.SkippedNoExifCount} skipped without EXIF Date Taken)");
        }
        else
        {
            ShowTransientStatus("Timestamp updated");
        }
    }

    private void Properties_Click(object sender, RoutedEventArgs e)
    {
        if (_slideshowActive ||
            _images.Count == 0 ||
            _navigationPending ||
            _isSavingRotation ||
            string.IsNullOrEmpty(CurrentPath))
        {
            return;
        }

        try
        {
            var dialog = new PropertiesDialog(
                [CurrentPath],
                PropertiesTab.General,
                result =>
                {
                    ShowViewerTimestampResult(result);
                    return Task.CompletedTask;
                })
            {
                Owner = this
            };
            dialog.ShowDialog();
        }
        catch (Exception exception)
        {
            ShowTransientStatus($"Could not open properties dialog: {exception.Message}");
        }
    }

    private void ClearWallpaper_Click(object sender, RoutedEventArgs e)
    {
        if (_slideshowActive)
        {
            return;
        }

        try
        {
            WallpaperService.ClearWallpaper();
            ShowTransientStatus("Desktop wallpaper cleared");
        }
        catch (Exception exception)
        {
            ShowTransientStatus($"Could not clear wallpaper: {exception.Message}");
        }
    }

    private async Task SetWallpaperAsync(WallpaperStyle style)
    {
        if (_slideshowActive ||
            _images.Count == 0 ||
            _navigationPending ||
            _isSavingRotation ||
            string.IsNullOrEmpty(CurrentPath))
        {
            return;
        }

        try
        {
            var entry = _images[_index];
            var image = await _prefetchCache.GetImageAsync(entry, CancellationToken.None);
            if (!entry.FullPath.Equals(CurrentPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (_rotation != 0)
            {
                var rotated = new TransformedBitmap(image, new RotateTransform(_rotation));
                rotated.Freeze();
                image = rotated;
            }

            await Task.Run(() => WallpaperService.SetWallpaper(image, style));
            ShowTransientStatus($"Desktop wallpaper set ({style})");
        }
        catch (Exception exception)
        {
            ShowTransientStatus($"Could not set wallpaper: {exception.Message}");
        }
    }

    private void CopyFile_Click(object sender, RoutedEventArgs e)
    {
        if (_slideshowActive || _images.Count == 0 || _navigationPending || _isSavingRotation ||
            string.IsNullOrEmpty(CurrentPath))
        {
            return;
        }

        try
        {
            ImageClipboardService.CopyFiles([CurrentPath], DragDropEffects.Copy);
            ShowTransientStatus("File copied to clipboard");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or InvalidOperationException or
                                           COMException or NotSupportedException)
        {
            ShowTransientStatus($"Could not copy file: {exception.Message}");
        }
    }

    private async void CopyTo_Click(object sender, RoutedEventArgs e) =>
        await TransferCurrentImageAsync(FileTransferMode.Copy);

    private async void MoveTo_Click(object sender, RoutedEventArgs e) =>
        await TransferCurrentImageAsync(FileTransferMode.Move);

    private void Options_Click(object sender, RoutedEventArgs e)
    {
        if (!_slideshowActive)
        {
            ShowOptions();
        }
    }

    private void ShowOptions(OptionsTab initialTab = OptionsTab.General)
    {
        var dialog = new OptionsDialog(initialTab, CanStartSlideshow()) { Owner = this };
        dialog.ShowDialog();
        if (dialog.StartSlideshowRequested)
        {
            StartSlideshow();
        }
    }

    private void ShowInExplorer_Click(object sender, RoutedEventArgs e) => ShowInExplorer();

    private void ShowInExplorer()
    {
        if (GetShellTarget() is { } path)
        {
            RunShellAction(() => ShellService.ShowInFileExplorer(path));
        }
    }

    private void OpenInExternalEditor_Click(object sender, RoutedEventArgs e) =>
        OpenInExternalEditor();

    private void OpenInExternalEditor()
    {
        if (GetShellTarget() is not { } path)
        {
            return;
        }

        RunShellAction(() =>
        {
            var status = ShellService.OpenInExternalEditor(path, _settingsService.Current);
            if (status == ShellOperationStatus.Started)
            {
                _prefetchCache.Invalidate(path);
                return;
            }

            var message = status == ShellOperationStatus.EditorNotConfigured
                ? "No external editor is configured. Open Options to choose one?"
                : "The configured external editor no longer exists. Open Options to choose another?";
            if (ConfirmDialog.ShowConfirm(
                    this,
                    "External Editor",
                    message,
                    ConfirmDialogSeverity.Info))
            {
                ShowOptions(OptionsTab.ExternalEditor);
            }
        });
    }

    private void OpenWithDefaultApp_Click(object sender, RoutedEventArgs e)
    {
        if (GetShellTarget() is { } path)
        {
            RunShellAction(() => ShellService.OpenWithDefaultApp(path));
        }
    }

    private void WindowsProperties_Click(object sender, RoutedEventArgs e)
    {
        if (GetShellTarget() is { } path)
        {
            RunShellAction(() =>
                ShellService.ShowWindowsProperties(path, new WindowInteropHelper(this).Handle));
        }
    }

    private string? GetShellTarget()
    {
        return !_slideshowActive &&
               _images.Count > 0 &&
               !_navigationPending &&
               !_isSavingRotation &&
               !string.IsNullOrEmpty(CurrentPath)
            ? CurrentPath
            : null;
    }

    private void RunShellAction(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is InvalidOperationException or
                                           System.ComponentModel.Win32Exception)
        {
            ShowTransientStatus(exception.Message);
        }
    }

    private async Task TransferCurrentImageAsync(FileTransferMode mode)
    {
        if (_slideshowActive || _images.Count == 0 ||
            _navigationPending || _isSavingRotation ||
            string.IsNullOrEmpty(CurrentPath))
        {
            return;
        }

        if (mode == FileTransferMode.Move && !await ResolvePendingRotationAsync())
        {
            return;
        }

        var sourcePath = CurrentPath;
        var recentFolders = new RecentFoldersService();
        await recentFolders.LoadAsync();
        var dialog = new CopyMoveDialog(mode, Path.GetFileName(sourcePath), recentFolders) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        _navigationPending = true;
        UpdateSlideshowCommands();
        try
        {
            var destination = dialog.DestinationFolder;
            var transferService = new FileTransferService(_cache, _imageProperties);
            var result = await transferService.TransferAsync(
                [sourcePath],
                destination,
                mode,
                dialog.ConflictResolution);
            var errors = result.Errors.ToList();
            if (result.TransferredCount > 0)
            {
                try
                {
                    await recentFolders.AddAsync(destination);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                   ArgumentException or NotSupportedException)
                {
                    errors.Add($"The transfer completed, but recent folders could not be saved: {exception.Message}");
                }
            }

            if (mode == FileTransferMode.Move &&
                result.TransferredSourcePaths.Contains(sourcePath, StringComparer.OrdinalIgnoreCase))
            {
                var movedIndex = _index;
                _loadGeneration++;
                _loadCancellation?.Cancel();
                _prefetchCache.Invalidate(sourcePath);
                _images.RemoveAt(movedIndex);
                if (_imageDeletedCallback is not null)
                {
                    await _imageDeletedCallback(sourcePath);
                }

                if (_images.Count == 0)
                {
                    _index = 0;
                    _currentPath = null;
                    ViewerImage.Source = null;
                    ViewerMessage.Text = "No images to display";
                    ClearImageStatus();
                    UpdateRotationCommands(string.Empty);
                    Title = _windowTitle;
                }
                else
                {
                    _index = Math.Min(movedIndex, _images.Count - 1);
                    _currentPath = null;
                    await LoadCurrentImageAsync();
                }
            }

            if (result.TransferredCount > 0)
            {
                var action = mode == FileTransferMode.Copy ? "Copied" : "Moved";
                ShowTransientStatus($"{action} {Path.GetFileName(sourcePath)} to {destination}");
            }
            else if (result.SkippedCount > 0)
            {
                ShowTransientStatus(mode == FileTransferMode.Move
                    ? "No item moved; it is already in the destination or was skipped."
                    : "No item copied; an existing destination item was skipped.");
            }
            else if (result.FailedCount > 0)
            {
                ShowTransientStatus("The transfer could not be completed.");
            }

            if (errors.Count > 0)
            {
                ConfirmDialog.ShowError(this, "The item could not be transferred",
                    string.Join(Environment.NewLine, errors));
            }
        }
        finally
        {
            _navigationPending = false;
            UpdateSlideshowCommands();
        }
    }

    private void Slideshow_Click(object sender, RoutedEventArgs e)
    {
        if (_slideshowActive)
        {
            StopSlideshow();
        }
        else
        {
            StartSlideshow();
        }
    }

    private async void DeleteImage_Click(object sender, RoutedEventArgs e)
    {
        await DeleteCurrentImageAsync();
    }

    private async void DeleteImagePermanently_Click(object sender, RoutedEventArgs e)
    {
        await DeleteCurrentImageAsync(permanently: true);
    }

    private void SlideshowSettings_Click(object sender, RoutedEventArgs e)
    {
        ShowOptions(OptionsTab.Slideshow);
        if (_slideshowActive)
        {
            _slideshowTimer.Interval = TimeSpan.FromSeconds(SlideshowOptions.Current.IntervalSeconds);
            if (SlideshowOptions.Current.Shuffle)
            {
                BuildShuffledOrder();
            }

            ResetSlideshowInterval();
        }
    }

    private void ThemeMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_slideshowActive ||
            sender is not MenuItem { Tag: string tag } ||
            !Enum.TryParse<AppThemeMode>(tag, out var mode))
        {
            return;
        }

        try
        {
            var settings = _settingsService.Current.Clone();
            settings.ThemeMode = mode;
            _settingsService.Save(settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           SecurityException or InvalidOperationException)
        {
            ConfirmDialog.ShowError(
                this,
                "Options",
                $"Could not save the theme: {exception.Message}");
        }

        UpdateThemeMenuChecks();
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => Navigate(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => Navigate(1);
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomIn();
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomOut();
    private void Fit_Click(object sender, RoutedEventArgs e) => FitToWindow();
    private void ActualSize_Click(object sender, RoutedEventArgs e) => ActualSize();
    private void RotateLeft_Click(object sender, RoutedEventArgs e) => Rotate(-90);
    private void RotateRight_Click(object sender, RoutedEventArgs e) => Rotate(90);
    private void Fullscreen_Click(object sender, RoutedEventArgs e) => SetFullscreen(!_isFullscreen);
    private void KeyboardShortcuts_Click(object sender, RoutedEventArgs e) => ShowKeyboardShortcuts();

    private void ShowKeyboardShortcuts()
    {
        var dialog = new KeyboardShortcutsDialog(KeyboardShortcutContext.Viewer) { Owner = this };
        dialog.ShowDialog();
    }

    private void Cache_BackgroundDecodeFailed(object? sender, ImageDecodeFailedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_isFullscreen)
            {
                ShowSlideshowStatus($"Prefetch failed: {e.Entry.Name}");
            }
        }));
    }

    private void ViewerWindow_Closed(object? sender, EventArgs e)
    {
        _isClosing = true;
        _isClosed = true;
        _slideshowTimer.Stop();
        _cursorTimer.Stop();
        _overlayTimer.Stop();
        _statusResetTimer.Stop();
        RestoreCursor();
        _loadGeneration++;
        _loadCancellation?.Cancel();
        _prefetchCache.BackgroundDecodeFailed -= Cache_BackgroundDecodeFailed;
        _prefetchCache.Dispose();
        ViewerImage.Source = null;
        _settingsService.SettingsChanged -= SettingsService_SettingsChanged;
    }

    private void SettingsService_SettingsChanged(object? sender, AppSettingsChangedEventArgs e)
    {
        ApplyViewerSettings(e.Settings);
        UpdateSlideshowCommands();
        UpdateThemeMenuChecks(e.Settings.ThemeMode);
    }

    private void UpdateThemeMenuChecks(AppThemeMode? mode = null)
    {
        var selectedMode = mode ?? _settingsService.Current.ThemeMode;
        WindowsAutoThemeMenuItem.IsChecked = selectedMode == AppThemeMode.WindowsAuto;
        LightThemeMenuItem.IsChecked = selectedMode == AppThemeMode.Light;
        DarkThemeMenuItem.IsChecked = selectedMode == AppThemeMode.Dark;
        WarmThemeMenuItem.IsChecked = selectedMode == AppThemeMode.Warm;
        HighContrastThemeMenuItem.IsChecked = selectedMode == AppThemeMode.HighContrast;
        NordThemeMenuItem.IsChecked = selectedMode == AppThemeMode.Nord;
        MidnightThemeMenuItem.IsChecked = selectedMode == AppThemeMode.Midnight;
        ClassicThemeMenuItem.IsChecked = selectedMode == AppThemeMode.Classic;
    }

    private void ApplyViewerSettings(AppSettings settings)
    {
        _prefetchCache.SetEnabled(settings.EnableImagePrefetching);
        if (settings.EnableImagePrefetching &&
            _images.Count > 0 &&
            ViewerImage.Source is not null)
        {
            _prefetchCache.SetCurrentWindow(_images, _index, _navigationDirection);
            PrefetchNeighbors();
        }

        if (AppSettingsService.IsValidColor(settings.ViewerBackgroundColor))
        {
            var background = (Brush)new BrushConverter().ConvertFromString(settings.ViewerBackgroundColor)!;
            background.Freeze();
            ImageViewport.Background = background;
        }

        if (_configuredZoomMode != settings.DefaultViewerZoomMode)
        {
            _configuredZoomMode = settings.DefaultViewerZoomMode;
            _zoomMode = settings.DefaultViewerZoomMode;
            _fitMode = _zoomMode != ViewerZoomMode.ActualSize;
            if (ViewerImage.Source is not null)
            {
                if (_fitMode)
                {
                    ApplyFit();
                }
                else
                {
                    ActualSize();
                }
            }
        }
    }

    private void PersistSettings()
    {
        if (_settingsPersisted)
        {
            return;
        }

        var settings = _settingsService.Current.Clone();
        if (settings.RememberWindowBounds)
        {
            var bounds = AppSettingsService.CaptureWindowBounds(this);
            if (_isFullscreen)
            {
                bounds.IsMaximized = _windowStateBeforeFullscreen == WindowState.Maximized;
            }

            settings.ViewerWindowBounds = bounds;
        }

        try
        {
            _settingsService.Save(settings);
            _settingsPersisted = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException or InvalidOperationException)
        {
            ConfirmDialog.ShowError(
                this,
                "Options",
                $"Could not save settings: {exception.Message}");
        }
    }
}
