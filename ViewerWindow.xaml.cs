using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using VibeSee.Models;
using VibeSee.Services;

namespace VibeSee;

public partial class ViewerWindow : Window
{
    private readonly IReadOnlyList<ImageEntry> _images;
    private readonly ImageCacheService _cache;
    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _prefetchCancellation;
    private int _index;
    private long _loadGeneration;
    private double _scale = 1;
    private double _fitScale = 1;
    private int _rotation;
    private bool _fitMode = true;
    private bool _isFullscreen;
    private bool _isDragging;
    private Point _dragStart;
    private double _translationStartX;
    private double _translationStartY;
    private WindowStyle _windowStyleBeforeFullscreen;
    private WindowState _windowStateBeforeFullscreen;
    private bool _topmostBeforeFullscreen;

    public ViewerWindow(IReadOnlyList<ImageEntry> images, int index, ImageCacheService cache, bool fullscreen)
    {
        InitializeComponent();
        _images = images;
        _index = index;
        _cache = cache;
        _cache.BackgroundDecodeFailed += Cache_BackgroundDecodeFailed;
        Loaded += ViewerWindow_Loaded;
        ImageViewport.SizeChanged += ImageViewport_SizeChanged;
        StateChanged += ViewerWindow_StateChanged;
        if (fullscreen)
        {
            Loaded += (_, _) => SetFullscreen(true);
        }
    }

    public string CurrentPath => _images.Count == 0 ? string.Empty : _images[_index].FullPath;

    private async void ViewerWindow_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateImageViewportSize();
        await LoadCurrentImageAsync();
    }

    private async Task LoadCurrentImageAsync()
    {
        if (_images.Count == 0)
        {
            ViewerMessage.Text = "No images to display";
            return;
        }

        var entry = _images[_index];
        var generation = ++_loadGeneration;
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = new CancellationTokenSource();
        var token = _loadCancellation.Token;
        ViewerFileName.Text = entry.Name;
        ViewerPosition.Text = $"{_index + 1} / {_images.Count}";
        ViewerResolution.Text = "Loading...";
        ViewerDepth.Text = "Loading...";
        ViewerMessage.Text = "Loading image...";
        Title = $"{entry.Name} - VibeSee Viewer";

        try
        {
            var image = await _cache.GetImageAsync(entry, token);
            if (generation != _loadGeneration || token.IsCancellationRequested)
            {
                return;
            }

            ViewerImage.Source = image;
            ViewerImage.Width = image.PixelWidth;
            ViewerImage.Height = image.PixelHeight;
            ViewerResolution.Text = $"{image.PixelWidth}x{image.PixelHeight}";
            ViewerDepth.Text = $"{image.Format.BitsPerPixel}-bit";
            ViewerMessage.Text = string.Empty;
            ImageTranslation.X = 0;
            ImageTranslation.Y = 0;
            ImageScrollViewer.ScrollToHorizontalOffset(0);
            ImageScrollViewer.ScrollToVerticalOffset(0);
            UpdateImageViewportSize();
            if (_fitMode)
            {
                ApplyFit();
            }
            else
            {
                ApplyTransform();
            }

            _prefetchCancellation?.Cancel();
            _prefetchCancellation?.Dispose();
            _prefetchCancellation = new CancellationTokenSource();
            _ = _cache.PrefetchAroundAsync(_images, _index, _prefetchCancellation.Token);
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
                ViewerResolution.Text = "Unavailable";
                ViewerDepth.Text = "—";
            }
        }
    }

    private void ImageViewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_fitMode && ViewerImage.Source is not null)
        {
            ApplyFit();
        }
    }

    private void ImageScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateImageViewportSize();

    private void ViewerWindow_StateChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(UpdateImageViewportSize));

    private void UpdateImageViewportSize()
    {
        var width = ImageScrollViewer.ViewportWidth > 0
            ? ImageScrollViewer.ViewportWidth
            : ImageScrollViewer.ActualWidth;
        var height = ImageScrollViewer.ViewportHeight > 0
            ? ImageScrollViewer.ViewportHeight
            : ImageScrollViewer.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        ImageViewport.Width = width;
        ImageViewport.Height = height;
    }

    public void FitToWindow()
    {
        _fitMode = true;
        if (ViewerImage.Source is not null)
        {
            ApplyFit();
        }
    }

    public void ActualSize()
    {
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
        _rotation = (_rotation + degrees + 360) % 360;
        ImageRotation.Angle = _rotation;
        if (_fitMode)
        {
            ApplyFit();
        }
    }

    private void SetZoom(double scale)
    {
        _fitMode = false;
        _scale = Math.Clamp(scale, 0.1, 16);
        ApplyTransform();
        ViewerZoom.Text = $"{_scale:P0}";
    }

    private void ApplyFit()
    {
        if (ViewerImage.Source is not BitmapSource image ||
            ImageViewport.ActualWidth <= 0 ||
            ImageViewport.ActualHeight <= 0)
        {
            return;
        }

        var quarterTurn = _rotation % 180 != 0;
        var width = quarterTurn ? image.PixelHeight : image.PixelWidth;
        var height = quarterTurn ? image.PixelWidth : image.PixelHeight;
        _fitScale = Math.Min(1.0, Math.Min(ImageViewport.ActualWidth / width, ImageViewport.ActualHeight / height));
        _scale = _fitScale;
        ImageTranslation.X = 0;
        ImageTranslation.Y = 0;
        ApplyTransform();
        ViewerZoom.Text = "Fit";
    }

    private void ApplyTransform()
    {
        if (ViewerImage.Source is BitmapSource image)
        {
            ViewerImage.Width = image.PixelWidth * _scale;
            ViewerImage.Height = image.PixelHeight * _scale;
        }

        ImageRotation.Angle = _rotation;
        ViewerZoom.Text = $"{_scale:P0}";
    }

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
    }

    private void ImageViewport_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            Close();
            e.Handled = true;
        }
    }

    private async void ViewerWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey == Key.Enter && Keyboard.Modifiers == ModifierKeys.Alt)
        {
            SetFullscreen(!_isFullscreen);
            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.F)
        {
            SetFullscreen(!_isFullscreen);
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                Close();
                break;
            case Key.Space:
            case Key.Right:
            case Key.PageDown:
                Navigate(1);
                break;
            case Key.Back:
            case Key.Left:
            case Key.PageUp:
                Navigate(-1);
                break;
            case Key.Home:
                await NavigateToAsync(0);
                break;
            case Key.End:
                await NavigateToAsync(_images.Count - 1);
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
            case Key.F5:
                _cache.Invalidate(CurrentPath);
                await LoadCurrentImageAsync();
                break;
            case Key.F11:
                SetFullscreen(!_isFullscreen);
                break;
        }

        if (e.Key is Key.Escape or Key.Space or Key.Right or Key.PageDown or Key.Back or Key.Left or
            Key.PageUp or Key.Home or Key.End or Key.Add or Key.OemPlus or Key.Subtract or Key.OemMinus or
            Key.Multiply or Key.Divide or Key.Oem2 or Key.OemBackslash or Key.F5 or Key.F11)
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
        _ = NavigateToAsync(next);
    }

    private async Task NavigateToAsync(int index)
    {
        if (_images.Count == 0)
        {
            return;
        }

        _index = Math.Clamp(index, 0, _images.Count - 1);
        await LoadCurrentImageAsync();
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
            ViewerToolbar.Visibility = Visibility.Collapsed;
            ViewerStatusBar.Visibility = Visibility.Collapsed;
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = _windowStyleBeforeFullscreen;
            WindowState = _windowStateBeforeFullscreen;
            Topmost = _topmostBeforeFullscreen;
            ViewerToolbar.Visibility = Visibility.Visible;
            ViewerStatusBar.Visibility = Visibility.Visible;
        }

        _isFullscreen = fullscreen;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            UpdateImageViewportSize();
            if (_fitMode)
            {
                ApplyFit();
            }
        }));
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

    private void Cache_BackgroundDecodeFailed(object? sender, ImageDecodeFailedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_isFullscreen)
            {
                ViewerZoom.Text = $"Prefetch failed: {e.Entry.Name}";
            }
        }));
    }

    private void ViewerWindow_Closed(object? sender, EventArgs e)
    {
        _loadGeneration++;
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _prefetchCancellation?.Cancel();
        _prefetchCancellation?.Dispose();
        _cache.BackgroundDecodeFailed -= Cache_BackgroundDecodeFailed;
    }
}
