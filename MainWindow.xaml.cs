using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using VibeSee.Models;
using VibeSee.Services;
using VisualBasicFileSystem = Microsoft.VisualBasic.FileIO.FileSystem;
using VisualBasicRecycleOption = Microsoft.VisualBasic.FileIO.RecycleOption;
using VisualBasicUIOption = Microsoft.VisualBasic.FileIO.UIOption;

namespace VibeSee;

public partial class MainWindow : Window
{
    private readonly FileSystemImageSource _imageSource = new();
    private readonly ImageCacheService _imageCache = new();
    private readonly ImagePropertiesService _imageProperties = new();
    private readonly ObservableCollection<ImageEntry> _images = [];
    private readonly HashSet<TreeViewItem> _loadedFolders = [];
    private readonly DispatcherTimer _folderRefreshDebounceTimer;
    private readonly string? _startPath;
    private readonly bool _startFullscreen;
    private FileSystemWatcher? _folderWatcher;
    private CancellationTokenSource? _thumbnailCancellation;
    private CancellationTokenSource? _previewCancellation;
    private CancellationTokenSource? _imagePropertiesCancellation;
    private string? _currentDirectory;
    private long _previewGeneration;
    private bool _syncingSelection;
    private bool _syncingTree;
    private bool _thumbnailMode;
    private bool _openingViewer;

    public MainWindow(string? startPath = null, bool startFullscreen = false)
    {
        InitializeComponent();
        var version = Assembly.GetExecutingAssembly().GetName().Version
            ?? throw new InvalidOperationException("The application assembly has no version.");
        Title = $"VibeSee {version.ToString(3)}";
        _startPath = startPath;
        _startFullscreen = startFullscreen;
        _folderRefreshDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _folderRefreshDebounceTimer.Tick += FolderRefreshDebounceTimer_Tick;
        DetailsList.ItemsSource = _images;
        ThumbnailList.ItemsSource = _images;
        _imageCache.ImageInvalidated += ImageCache_ImageInvalidated;
        Closed += MainWindow_Closed;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        PopulateDriveTree();
        var initialPath = _startPath;
        if (string.IsNullOrWhiteSpace(initialPath))
        {
            initialPath = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (!Directory.Exists(initialPath))
            {
                initialPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }
        }

        await NavigateToPathAsync(initialPath);
        if (_startFullscreen && _images.Count > 0)
        {
            OpenViewer(_startPath is not null && File.Exists(_startPath) ? _startPath : null, fullscreen: true);
        }
        else if (_startPath is not null && File.Exists(_startPath) && _imageSource.IsSupportedImage(_startPath))
        {
            OpenViewer(_startPath);
        }
    }

    private void PopulateDriveTree()
    {
        FolderTree.Items.Clear();
        var computer = new TreeViewItem { Header = "Computer", Tag = "computer-root", IsExpanded = true };
        FolderTree.Items.Add(computer);
        try
        {
            foreach (var drive in _imageSource.GetRoots())
            {
                computer.Items.Add(CreateFolderItem(drive));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatusMessage($"Could not enumerate drives: {exception.Message}");
        }
    }

    private TreeViewItem CreateFolderItem(string path)
    {
        var item = new TreeViewItem
        {
            Header = Path.GetPathRoot(path) == path
                ? path
                : Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)),
            Tag = path
        };
        item.Items.Add(new TreeViewItem { Header = "Loading...", Tag = "load-placeholder" });
        item.Expanded += FolderTreeItem_Expanded;
        return item;
    }

    private async void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_syncingTree || e.NewValue is not TreeViewItem { Tag: string path } ||
            path is "computer-root" or "load-placeholder")
        {
            return;
        }

        await NavigateToFolderAsync(path, synchronizeTree: false);
    }

    private async void FolderTreeItem_Expanded(object sender, RoutedEventArgs e)
    {
        if (sender is TreeViewItem item)
        {
            await LoadFolderChildrenAsync(item);
        }
    }

    private async Task LoadFolderChildrenAsync(TreeViewItem item)
    {
        if (item.Tag is not string path || path is "computer-root" or "load-placeholder" ||
            _loadedFolders.Contains(item))
        {
            return;
        }

        try
        {
            var directories = await _imageSource.GetSubdirectoriesAsync(path, CancellationToken.None);
            item.Items.Clear();
            foreach (var directory in directories)
            {
                item.Items.Add(CreateFolderItem(directory));
            }

            _loadedFolders.Add(item);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or
                                           System.Security.SecurityException)
        {
            item.Items.Clear();
            SetStatusMessage($"Cannot read folders in {path}: {exception.Message}");
        }
    }

    private async Task NavigateToPathAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            if (File.Exists(fullPath))
            {
                if (!_imageSource.IsSupportedImage(fullPath))
                {
                    SetStatusMessage($"Unsupported image format: {Path.GetExtension(fullPath)}");
                    return;
                }

                await NavigateToFolderAsync(Path.GetDirectoryName(fullPath)!, synchronizeTree: true);
                var matching = _images.FirstOrDefault(image =>
                    image.FullPath.Equals(fullPath, StringComparison.OrdinalIgnoreCase));
                if (matching is not null)
                {
                    SelectImage(matching);
                }

                return;
            }

            if (!Directory.Exists(fullPath))
            {
                throw new DirectoryNotFoundException($"The path does not exist: {fullPath}");
            }

            await NavigateToFolderAsync(fullPath, synchronizeTree: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or
                                           System.Security.SecurityException)
        {
            SetStatusMessage($"Cannot open path: {exception.Message}");
        }
    }

    private async Task NavigateToFolderAsync(string path, bool synchronizeTree)
    {
        CancelImagePropertiesScan();
        var fullPath = Path.GetFullPath(path);
        if (!string.Equals(_currentDirectory, fullPath, StringComparison.OrdinalIgnoreCase))
        {
            SetFolderWatcher(fullPath);
        }

        _currentDirectory = fullPath;
        PathBox.Text = fullPath;
        SetStatusMessage($"Loading {fullPath}...");

        _thumbnailCancellation?.Cancel();
        _thumbnailCancellation?.Dispose();
        _thumbnailCancellation = new CancellationTokenSource();
        _previewCancellation?.Cancel();
        _previewGeneration++;
        PreviewImage.Source = null;
        PreviewMessage.Text = "Select an image to preview";
        _images.Clear();
        UpdateSlideshowCommands();

        try
        {
            var images = await _imageSource.GetImagesAsync(fullPath, CancellationToken.None);
            foreach (var image in images)
            {
                _images.Add(image);
            }

            UpdateSlideshowCommands();
            StatusPosition.Text = $"0 / {_images.Count}";
            if (_images.Count == 0)
            {
                ClearSelectionStatus();
                PreviewImage.Source = null;
                PreviewMessage.Text = "No supported images in this folder";
            }
            else
            {
                PreviewMessage.Text = string.Empty;
                _ = LoadThumbnailsAsync(_thumbnailCancellation.Token);
                StartImagePropertiesScan();
                SetStatusMessage($"{_images.Count} image(s)");
                if (synchronizeTree)
                {
                    await SynchronizeTreeSelectionAsync(fullPath);
                }
            }
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or
                                           System.Security.SecurityException)
        {
            _images.Clear();
            UpdateSlideshowCommands();
            ClearSelectionStatus();
            PreviewImage.Source = null;
            PreviewMessage.Text = "Folder could not be read";
            SetStatusMessage($"Cannot read {fullPath}: {exception.Message}");
        }
    }

    private async Task SynchronizeTreeSelectionAsync(string path)
    {
        var rootPath = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(rootPath) || FolderTree.Items.Count == 0 ||
            FolderTree.Items[0] is not TreeViewItem computer)
        {
            return;
        }

        var current = computer.Items.Cast<TreeViewItem>().FirstOrDefault(item =>
            item.Tag is string itemPath && itemPath.Equals(rootPath, StringComparison.OrdinalIgnoreCase));
        if (current is null)
        {
            return;
        }

        _syncingTree = true;
        try
        {
            var relative = path[rootPath.Length..];
            var parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                await LoadFolderChildrenAsync(current);
                var next = current.Items.Cast<TreeViewItem>().FirstOrDefault(item =>
                    item.Tag is string itemPath &&
                    Path.GetFileName(itemPath.TrimEnd(Path.DirectorySeparatorChar))
                        .Equals(part, StringComparison.OrdinalIgnoreCase));
                if (next is null)
                {
                    break;
                }

                current.IsExpanded = true;
                current = next;
            }

            current.IsSelected = true;
            current.BringIntoView();
        }
        finally
        {
            _syncingTree = false;
        }
    }

    private async Task LoadThumbnailsAsync(CancellationToken cancellationToken)
    {
        using var concurrency = new SemaphoreSlim(4, 4);
        var tasks = _images.Select(async entry =>
        {
            await concurrency.WaitAsync(cancellationToken);
            try
            {
                var thumbnail = await Task.Run(
                    () => ImageDecodeService.Decode(entry.FullPath, 120, cancellationToken),
                    cancellationToken);
                if (!cancellationToken.IsCancellationRequested)
                {
                    await Dispatcher.InvokeAsync(() => entry.Thumbnail = thumbnail);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                await Dispatcher.InvokeAsync(() =>
                    SetStatusMessage($"Thumbnail failed for {entry.Name}: {exception.Message}"));
            }
            finally
            {
                concurrency.Release();
            }
        });

        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void ImageList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection || sender is not ListBox source)
        {
            return;
        }

        _syncingSelection = true;
        try
        {
            ListBox target = ReferenceEquals(source, DetailsList) ? ThumbnailList : DetailsList;
            target.SelectedItems.Clear();
            foreach (var item in source.SelectedItems)
            {
                target.SelectedItems.Add(item);
            }
        }
        finally
        {
            _syncingSelection = false;
        }

        var selected = GetSelectedImages();
        UpdateRotationCommands(selected.FirstOrDefault());
        if (selected.Count == 0)
        {
            ClearSelectionStatus();
            PreviewImage.Source = null;
            PreviewMessage.Text = string.Empty;
            return;
        }

        UpdateFileStatus(selected[0]);
        _ = LoadPreviewAsync(selected[0]);
    }

    private async Task LoadPreviewAsync(ImageEntry entry)
    {
        _previewCancellation?.Cancel();
        _previewCancellation?.Dispose();
        _previewCancellation = new CancellationTokenSource();
        var token = _previewCancellation.Token;
        var generation = ++_previewGeneration;
        PreviewMessage.Text = "Loading preview...";

        try
        {
            var metadataTask = Task.Run(() => ImageDecodeService.ReadMetadata(entry.FullPath, token), token);
            var previewTask = Task.Run(() => ImageDecodeService.Decode(entry.FullPath, 320, token), token);
            await Task.WhenAll(metadataTask, previewTask);
            if (generation != _previewGeneration || token.IsCancellationRequested)
            {
                return;
            }

            PreviewImage.Source = previewTask.Result;
            PreviewMessage.Text = string.Empty;
            StatusResolution.Text = $"{metadataTask.Result.Width}x{metadataTask.Result.Height}";
            StatusDepth.Text = $"{metadataTask.Result.BitsPerPixel}-bit";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (generation == _previewGeneration)
            {
                PreviewImage.Source = null;
                if (!File.Exists(entry.FullPath))
                {
                    PreviewMessage.Text = string.Empty;
                    StatusResolution.Text = "—";
                    StatusDepth.Text = "—";
                }
                else
                {
                    PreviewMessage.Text = $"Preview unavailable: {exception.Message}";
                    SetStatusMessage($"Could not decode {entry.Name}: {exception.Message}");
                }
            }
        }
    }

    private void UpdateFileStatus(ImageEntry entry)
    {
        var index = _images.IndexOf(entry);
        StatusName.Text = entry.Name;
        StatusPosition.Text = $"{index + 1} / {_images.Count}";
        StatusSize.Text = entry.LengthDisplay;
        StatusResolution.Text = "Loading...";
        StatusDepth.Text = "Loading...";
    }

    private void ClearSelectionStatus()
    {
        StatusName.Text = "No image selected";
        StatusPosition.Text = $"0 / {_images.Count}";
        StatusResolution.Text = "—";
        StatusDepth.Text = "—";
        StatusSize.Text = "—";
    }

    private void SelectImage(ImageEntry entry)
    {
        var list = _thumbnailMode ? ThumbnailList : DetailsList;
        list.SelectedItems.Clear();
        list.SelectedItem = entry;
        list.ScrollIntoView(entry);
        list.Focus();
    }

    private List<ImageEntry> GetSelectedImages() =>
        (_thumbnailMode ? ThumbnailList.SelectedItems : DetailsList.SelectedItems)
        .Cast<ImageEntry>()
        .ToList();

    private void ImageList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GetSelectedImages().FirstOrDefault() is { } entry)
        {
            OpenViewer(entry.FullPath, fullscreen: false);
        }
    }

    private void OpenViewer(string? preferredPath = null, bool fullscreen = false, bool startSlideshow = false)
    {
        if (_openingViewer || _images.Count == 0)
        {
            return;
        }

        var selected = preferredPath is null
            ? GetSelectedImages().FirstOrDefault()
            : _images.FirstOrDefault(image =>
                image.FullPath.Equals(preferredPath, StringComparison.OrdinalIgnoreCase));
        var index = selected is null ? 0 : _images.IndexOf(selected);
        if (index < 0)
        {
            return;
        }

        _openingViewer = true;
        var viewer = new ViewerWindow(_images.ToArray(), index, _imageCache, fullscreen, startSlideshow);
        viewer.Closed += (_, _) =>
        {
            Show();
            Activate();
            _openingViewer = false;
            var current = _images.FirstOrDefault(image =>
                image.FullPath.Equals(viewer.CurrentPath, StringComparison.OrdinalIgnoreCase));
            if (current is not null)
            {
                SelectImage(current);
            }
        };
        Hide();
        viewer.Show();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey == Key.Enter && Keyboard.Modifiers == ModifierKeys.Alt)
        {
            FullscreenViewer_Click(sender, e);
            e.Handled = true;
            return;
        }

        if (Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 &&
                e.Key is Key.Left or Key.Right &&
                CanRotateSelectedImage())
            {
                if (e.Key == Key.Left)
                {
                    RotateLeft_Click(sender, e);
                }
                else
                {
                    RotateRight_Click(sender, e);
                }

                e.Handled = true;
                return;
            }

            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && e.Key == Key.V)
            {
                OpenViewer();
                e.Handled = true;
                return;
            }

            switch (e.Key)
            {
                case Key.A:
                    SelectAll_Click(sender, e);
                    e.Handled = true;
                    return;
                case Key.C:
                    Copy_Click(sender, e);
                    e.Handled = true;
                    return;
                case Key.X:
                    Cut_Click(sender, e);
                    e.Handled = true;
                    return;
                case Key.V:
                    Paste_Click(sender, e);
                    e.Handled = true;
                    return;
                case Key.F:
                    FullscreenViewer_Click(sender, e);
                    e.Handled = true;
                    return;
            }
        }

        if (e.Key == Key.F5 || (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.None))
        {
            if (_images.Count >= 2)
            {
                StartSlideshow();
            }

            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                OpenViewer();
                e.Handled = true;
                break;
            case Key.Back:
                UpOneLevel_Click(sender, e);
                e.Handled = true;
                break;
            case Key.F2:
                Rename_Click(sender, e);
                e.Handled = true;
                break;
            case Key.Delete:
                Delete_Click(sender, e);
                e.Handled = true;
                break;
        }
    }

    private async void PathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await NavigateToPathAsync(PathBox.Text);
        }
    }

    private async void GoToPath_Click(object sender, RoutedEventArgs e) =>
        await NavigateToPathAsync(PathBox.Text);

    private async void UpOneLevel_Click(object sender, RoutedEventArgs e)
    {
        if (_currentDirectory is null)
        {
            return;
        }

        var parent = Directory.GetParent(_currentDirectory)?.FullName;
        if (parent is not null)
        {
            await NavigateToFolderAsync(parent, synchronizeTree: true);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshFolderAsync();

    private async Task RefreshFolderAsync(bool selectNextIfMissing = true)
    {
        if (_currentDirectory is null)
        {
            return;
        }

        var selected = GetSelectedImages().FirstOrDefault();
        var selectedIndex = selected is null ? -1 : _images.IndexOf(selected);
        var selectedPath = selected?.FullPath;
        await NavigateToFolderAsync(_currentDirectory, synchronizeTree: false);

        if (selectedPath is null)
        {
            return;
        }

        var refreshedSelection = _images.FirstOrDefault(image =>
            image.FullPath.Equals(selectedPath, StringComparison.OrdinalIgnoreCase));
        if (selectNextIfMissing && refreshedSelection is null && _images.Count > 0)
        {
            refreshedSelection = _images[Math.Clamp(selectedIndex, 0, _images.Count - 1)];
        }

        if (refreshedSelection is not null)
        {
            SelectImage(refreshedSelection);
        }
    }

    private void SetFolderWatcher(string path)
    {
        DisposeFolderWatcher();

        try
        {
            var watcher = new FileSystemWatcher(path)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            watcher.Created += FolderWatcher_Changed;
            watcher.Changed += FolderWatcher_Changed;
            watcher.Deleted += FolderWatcher_Changed;
            watcher.Renamed += FolderWatcher_Renamed;
            watcher.Error += FolderWatcher_Error;
            _folderWatcher = watcher;
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or System.Security.SecurityException)
        {
            DisposeFolderWatcher();
            SetStatusMessage($"Could not watch folder changes: {exception.Message}");
        }
    }

    private void DisposeFolderWatcher()
    {
        _folderRefreshDebounceTimer.Stop();
        if (_folderWatcher is not { } watcher)
        {
            return;
        }

        _folderWatcher = null;
        watcher.Created -= FolderWatcher_Changed;
        watcher.Changed -= FolderWatcher_Changed;
        watcher.Deleted -= FolderWatcher_Changed;
        watcher.Renamed -= FolderWatcher_Renamed;
        watcher.Error -= FolderWatcher_Error;
        watcher.Dispose();
    }

    private void FolderWatcher_Changed(object sender, FileSystemEventArgs e)
    {
        _imageProperties.Invalidate(e.FullPath);
        QueueFolderRefresh(sender);
    }

    private void FolderWatcher_Renamed(object sender, RenamedEventArgs e)
    {
        _imageProperties.Invalidate(e.OldFullPath);
        _imageProperties.Invalidate(e.FullPath);
        QueueFolderRefresh(sender);
    }

    private void FolderWatcher_Error(object sender, ErrorEventArgs e)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(sender, _folderWatcher))
            {
                return;
            }

            SetStatusMessage($"Folder watcher error: {e.GetException().Message}");
            QueueFolderRefresh(sender);
        });
    }

    private void QueueFolderRefresh(object sender)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(sender, _folderWatcher))
            {
                return;
            }

            _folderRefreshDebounceTimer.Stop();
            _folderRefreshDebounceTimer.Start();
        });
    }

    private async void FolderRefreshDebounceTimer_Tick(object? sender, EventArgs e)
    {
        _folderRefreshDebounceTimer.Stop();
        await RefreshFolderAsync(selectNextIfMissing: false);
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_thumbnailMode)
        {
            ThumbnailList.SelectAll();
        }
        else
        {
            DetailsList.SelectAll();
        }
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedImages().FirstOrDefault();
        if (selected is null)
        {
            return;
        }

        var newName = ShowRenameDialog(selected.Name);
        if (string.IsNullOrWhiteSpace(newName) || newName.Equals(selected.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            var target = Path.Combine(_currentDirectory!, newName);
            File.Move(selected.FullPath, target);
            await RefreshFolderAsync();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or System.Security.SecurityException)
        {
            ShowError($"Could not rename {selected.Name}", exception);
        }
    }

    private string? ShowRenameDialog(string currentName)
    {
        var dialog = new Window
        {
            Title = "Rename",
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            MinWidth = 340
        };
        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = "New file name:" });
        var input = new TextBox { Text = currentName, Margin = new Thickness(0, 6, 0, 12), MinWidth = 300 };
        panel.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "Rename", IsDefault = true, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 4, 12, 4) };
        ok.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedImages();
        if (selected.Count == 0)
        {
            return;
        }

        var result = MessageBox.Show(this, $"Move {selected.Count} selected image(s) to the Recycle Bin?",
            "Delete images", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        var errors = new List<string>();
        foreach (var image in selected)
        {
            try
            {
                VisualBasicFileSystem.DeleteFile(image.FullPath, VisualBasicUIOption.OnlyErrorDialogs,
                    VisualBasicRecycleOption.SendToRecycleBin);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               System.Security.SecurityException)
            {
                errors.Add($"{image.Name}: {exception.Message}");
            }
        }

        await RefreshFolderAsync();
        if (errors.Count > 0)
        {
            MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Some files could not be deleted",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e) =>
        PutSelectedFilesOnClipboard(DragDropEffects.Copy);

    private void Cut_Click(object sender, RoutedEventArgs e) =>
        PutSelectedFilesOnClipboard(DragDropEffects.Move);

    private void PutSelectedFilesOnClipboard(DragDropEffects preferredDropEffect)
    {
        var selected = GetSelectedImages();
        if (selected.Count == 0)
        {
            return;
        }

        var files = selected.Select(entry => entry.FullPath).ToArray();
        var dataObject = new DataObject();
        dataObject.SetData(DataFormats.FileDrop, files);
        dataObject.SetData("Preferred DropEffect",
            new MemoryStream(BitConverter.GetBytes((int)preferredDropEffect)));
        Clipboard.SetDataObject(dataObject, true);
        var cut = preferredDropEffect == DragDropEffects.Move;
        SetStatusMessage(cut ? $"{selected.Count} file(s) cut" : $"{selected.Count} file(s) copied");
    }

    private async void Paste_Click(object sender, RoutedEventArgs e)
    {
        var destinationDirectory = _currentDirectory;
        var dataObject = Clipboard.GetDataObject();
        if (destinationDirectory is null ||
            dataObject?.GetData(DataFormats.FileDrop) is not string[] files)
        {
            return;
        }

        var effectData = dataObject.GetData("Preferred DropEffect");
        var isCut = effectData is MemoryStream effectStream &&
                    effectStream.Length >= sizeof(int) &&
                    (DragDropEffects)BitConverter.ToInt32(effectStream.ToArray(), 0) == DragDropEffects.Move;
        var errors = new List<string>();
        var movedAny = false;
        foreach (string? source in files)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                errors.Add("The clipboard contains an empty file path.");
                continue;
            }

            try
            {
                var destination = Path.Combine(destinationDirectory, Path.GetFileName(source));
                if (isCut)
                {
                    if (PathsEqual(source, destination))
                    {
                        continue;
                    }

                    File.Move(source, destination);
                    movedAny = true;
                }
                else
                {
                    if (PathsEqual(source, destination))
                    {
                        destination = GetNonCollidingCopyPath(source, destinationDirectory);
                    }

                    File.Copy(source, destination);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               ArgumentException or System.Security.SecurityException)
            {
                errors.Add($"{Path.GetFileName(source)}: {exception.Message}");
            }
        }

        if (isCut && movedAny)
        {
            Clipboard.Clear();
        }

        await RefreshFolderAsync();
        if (errors.Count > 0)
        {
            MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Some files could not be pasted",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static bool PathsEqual(string first, string second) =>
        string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

    private static string GetNonCollidingCopyPath(string source, string destinationDirectory)
    {
        var name = Path.GetFileNameWithoutExtension(source);
        var extension = Path.GetExtension(source);
        var candidate = Path.Combine(destinationDirectory, $"{name} - Copy{extension}");
        for (var copyNumber = 2; File.Exists(candidate); copyNumber++)
        {
            candidate = Path.Combine(destinationDirectory, $"{name} - Copy ({copyNumber}){extension}");
        }

        return candidate;
    }

    private void DetailsView_Click(object sender, RoutedEventArgs e) => SetThumbnailMode(false);
    private void ThumbnailsView_Click(object sender, RoutedEventArgs e) => SetThumbnailMode(true);

    private void SetThumbnailMode(bool enabled)
    {
        var selected = GetSelectedImages();
        _thumbnailMode = enabled;
        DetailsList.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ThumbnailList.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        var target = enabled ? ThumbnailList : DetailsList;
        _syncingSelection = true;
        try
        {
            target.SelectedItems.Clear();
            foreach (var image in selected)
            {
                target.SelectedItems.Add(image);
            }
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private async void OpenImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open image",
            Filter = "Supported images|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.ico|All files|*.*"
        };
        if (dialog.ShowDialog(this) == true)
        {
            await NavigateToPathAsync(dialog.FileName);
            OpenViewer(dialog.FileName);
        }
    }

    private void FullscreenViewer_Click(object sender, RoutedEventArgs e) => OpenViewer(fullscreen: true);
    private void Slideshow_Click(object sender, RoutedEventArgs e) => StartSlideshow();

    private void StartSlideshow()
    {
        if (_images.Count >= 2)
        {
            OpenViewer(startSlideshow: true);
        }
    }

    private void SlideshowSettings_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SlideshowSettingsDialog(SlideshowOptions.Current) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            SlideshowOptions.Current = dialog.Options;
        }
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => OpenViewerFromSelection(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => OpenViewerFromSelection(1);
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => OpenViewerAndApply(viewer => viewer.ZoomIn());
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => OpenViewerAndApply(viewer => viewer.ZoomOut());
    private void Fit_Click(object sender, RoutedEventArgs e) => OpenViewerAndApply(viewer => viewer.FitToWindow());
    private void ActualSize_Click(object sender, RoutedEventArgs e) => OpenViewerAndApply(viewer => viewer.ActualSize());
    private void RotateLeft_Click(object sender, RoutedEventArgs e)
    {
        if (CanRotateSelectedImage())
        {
            OpenViewerAndApply(viewer => viewer.Rotate(-90));
        }
    }

    private void RotateRight_Click(object sender, RoutedEventArgs e)
    {
        if (CanRotateSelectedImage())
        {
            OpenViewerAndApply(viewer => viewer.Rotate(90));
        }
    }

    private void OpenViewerFromSelection(int direction)
    {
        var selected = GetSelectedImages().FirstOrDefault();
        var index = selected is null ? 0 : _images.IndexOf(selected);
        if (_images.Count > 0)
        {
            OpenViewer(_images[(index + direction + _images.Count) % _images.Count].FullPath);
        }
    }

    private void OpenViewerAndApply(Action<ViewerWindow> action)
    {
        var selected = GetSelectedImages().FirstOrDefault();
        if (_images.Count == 0)
        {
            return;
        }

        var index = selected is null ? 0 : _images.IndexOf(selected);
        _openingViewer = true;
        var viewer = new ViewerWindow(_images.ToArray(), index, _imageCache, fullscreen: false);
        viewer.Closed += (_, _) =>
        {
            Show();
            Activate();
            _openingViewer = false;
        };
        Hide();
        viewer.Show();
        action(viewer);
    }

    private bool CanRotateSelectedImage() =>
        GetSelectedImages().FirstOrDefault() is { } selected &&
        (Path.GetExtension(selected.FullPath).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
         Path.GetExtension(selected.FullPath).Equals(".jpeg", StringComparison.OrdinalIgnoreCase));

    private void UpdateRotationCommands(ImageEntry? selected)
    {
        var enabled = selected is not null &&
                      (Path.GetExtension(selected.FullPath).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                       Path.GetExtension(selected.FullPath).Equals(".jpeg", StringComparison.OrdinalIgnoreCase));
        RotateLeftButton.IsEnabled = enabled;
        RotateRightButton.IsEnabled = enabled;
        RotateLeftMenuItem.IsEnabled = enabled;
        RotateRightMenuItem.IsEnabled = enabled;
    }

    private void UpdateSlideshowCommands()
    {
        var enabled = _images.Count >= 2;
        SlideshowButton.IsEnabled = enabled;
        SlideshowMenuItem.IsEnabled = enabled;
    }

    private async void RefreshSavedImage(string path)
    {
        var entry = _images.FirstOrDefault(image =>
            image.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            return;
        }

        try
        {
            var thumbnail = await Task.Run(() => ImageDecodeService.Decode(entry.FullPath, 120));
            if (_images.Contains(entry))
            {
                entry.Thumbnail = thumbnail;
            }

            var selected = GetSelectedImages().FirstOrDefault();
            if (selected is not null &&
                selected.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase))
            {
                await LoadPreviewAsync(entry);
            }
        }
        catch (Exception exception)
        {
            SetStatusMessage($"Could not refresh {entry.Name}: {exception.Message}");
        }
    }

    private void StartImagePropertiesScan()
    {
        CancelImagePropertiesScan();
        if (_images.Count == 0 || Dispatcher.HasShutdownStarted)
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        _imagePropertiesCancellation = cancellation;
        _ = LoadImagePropertiesAsync(_images.ToArray(), cancellation);
    }

    private async Task LoadImagePropertiesAsync(ImageEntry[] entries, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        try
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background, token);
            var nextIndex = -1;
            var workers = Enumerable.Range(0, Math.Min(4, entries.Length))
                .Select(_ => Task.Run(async () =>
                {
                    while (true)
                    {
                        token.ThrowIfCancellationRequested();
                        var index = Interlocked.Increment(ref nextIndex);
                        if (index >= entries.Length)
                        {
                            return;
                        }

                        var entry = entries[index];
                        var properties = _imageProperties.GetProperties(entry.FullPath);
                        await Dispatcher.InvokeAsync(() =>
                        {
                            if (!token.IsCancellationRequested &&
                                ReferenceEquals(_imagePropertiesCancellation, cancellation) &&
                                _images.Contains(entry))
                            {
                                entry.ImageProperties = properties;
                            }
                        }, DispatcherPriority.Background, token).Task.ConfigureAwait(false);
                    }
                }, token))
                .ToArray();

            await Task.WhenAll(workers);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!Dispatcher.HasShutdownStarted && !token.IsCancellationRequested)
            {
                await Dispatcher.InvokeAsync(
                    () => SetStatusMessage($"Could not load image properties: {exception.Message}"),
                    DispatcherPriority.Background);
            }
        }
    }

    private void CancelImagePropertiesScan()
    {
        _imagePropertiesCancellation?.Cancel();
        _imagePropertiesCancellation?.Dispose();
        _imagePropertiesCancellation = null;
    }

    private void ImageCache_ImageInvalidated(object? sender, ImageInvalidatedEventArgs e)
    {
        _imageProperties.Invalidate(e.Path);
        var entry = _images.FirstOrDefault(image =>
            image.FullPath.Equals(e.Path, StringComparison.OrdinalIgnoreCase));
        if (entry is not null)
        {
            entry.ImageProperties = string.Empty;
            StartImagePropertiesScan();
        }

        RefreshSavedImage(e.Path);
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AboutWindow { Owner = this };
        dialog.ShowDialog();
    }

    private void SetStatusMessage(string message) => StatusMessage.Text = message;

    private void ShowError(string title, Exception exception) =>
        MessageBox.Show(this, exception.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        DisposeFolderWatcher();
        _thumbnailCancellation?.Cancel();
        _thumbnailCancellation?.Dispose();
        _previewCancellation?.Cancel();
        _previewCancellation?.Dispose();
        CancelImagePropertiesScan();
    }
}
