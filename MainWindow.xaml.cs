using System.Collections.ObjectModel;
using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using VibeSee.Helpers;
using VibeSee.Models;
using VibeSee.Services;
using VisualBasicFileSystem = Microsoft.VisualBasic.FileIO.FileSystem;
using VisualBasicRecycleOption = Microsoft.VisualBasic.FileIO.RecycleOption;
using VisualBasicUIOption = Microsoft.VisualBasic.FileIO.UIOption;

namespace VibeSee;

public partial class MainWindow : Window
{
    private const string ComputerPath = "Computer";
    private readonly FileSystemImageSource _imageSource = new();
    private readonly AppSettingsService _settingsService = AppSettingsService.Instance;
    private readonly ImageCacheService _imageCache = new();
    private readonly ImagePropertiesService _imageProperties = new();
    private readonly QuickPreviewCacheService _quickPreviewCache = new();
    private readonly RecentFoldersService _recentFolders = new();
    private List<ImageEntry> _images = [];
    private ObservableCollection<BrowserEntry> _browserEntries = [];
    private readonly ObservableCollection<FolderTreeNode> _folderTreeNodes = [];
    private ListCollectionView _browserView;
    private readonly DispatcherTimer _folderRefreshDebounceTimer;
    private readonly DispatcherTimer _typeAheadResetTimer;
    private readonly DispatcherTimer _statusResetTimer;
    private readonly Stack<string> _folderHistory = new();
    private readonly string? _startPath;
    private readonly string? _startSelectionPath;
    private readonly string? _startViewerPath;
    private readonly bool _startFullscreen;
    private FileSystemWatcher? _folderWatcher;
    private CancellationTokenSource? _thumbnailCancellation;
    private CancellationTokenSource? _folderLoadCancellation;
    private CancellationTokenSource? _quickPreviewCancellation;
    private CancellationTokenSource? _imagePropertiesCancellation;
    private string? _currentDirectory;
    private string _typeAheadBuffer = string.Empty;
    private long _navigationVersion;
    private long _folderTreeVersion;
    private long _folderTreeSyncVersion;
    private long _quickPreviewRequestId;
    private long _sortVersion;
    private long _lastViewModeWheelCycleTimestamp;
    private bool _syncingSelection;
    private bool _syncingTree;
    private bool _isSyncingFolderTree;
    private bool _thumbnailMode;
    private BrowserViewMode _browserViewMode = BrowserViewMode.Details;
    private bool _openingViewer;
    private bool _isComputerView;
    private bool _isDeletingPermanently;
    private bool _isClosing;
    private bool _settingsSaved;
    private bool _startupViewerPending;
    private bool _showHiddenAndSystemFiles;
    private string _sortProperty = nameof(BrowserEntry.Name);
    private ListSortDirection _sortDirection = ListSortDirection.Ascending;
    private string _statusBeforeTransient = "Ready";
    private BrowserEntry? _lastNameCellClickEntry;
    private long _lastNameCellClickTimestamp;
    private BrowserEntry? _inlineNameCommitEntry;
    private string? _suppressInitialExtensionWarningPath;

    public MainWindow(
        string? startPath = null,
        bool startFullscreen = false,
        string? startSelectionPath = null,
        string? startViewerPath = null)
    {
        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        Title = $"VibeSee {AppVersion.Current}";
        _startPath = startPath;
        _startSelectionPath = startSelectionPath;
        _startViewerPath = startViewerPath;
        _startFullscreen = startFullscreen;
        _startupViewerPending = !string.IsNullOrWhiteSpace(_startViewerPath);
        if (_startupViewerPending)
        {
            Opacity = 0;
            ShowInTaskbar = false;
        }
        _browserView = new ListCollectionView(_browserEntries);
        _folderRefreshDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _folderRefreshDebounceTimer.Tick += FolderRefreshDebounceTimer_Tick;
        _typeAheadResetTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(800)
        };
        _typeAheadResetTimer.Tick += (_, _) =>
        {
            _typeAheadResetTimer.Stop();
            _typeAheadBuffer = string.Empty;
        };
        _statusResetTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(2500)
        };
        _statusResetTimer.Tick += StatusResetTimer_Tick;
        DetailsList.ItemsSource = _browserView;
        ThumbnailList.ItemsSource = _browserView;
        FolderTree.ItemsSource = _folderTreeNodes;
        ApplyBrowserViewMode(_settingsService.Current.BrowserViewMode);
        _imageCache.ImageInvalidated += ImageCache_ImageInvalidated;
        _settingsService.SettingsChanged += SettingsService_SettingsChanged;
        _showHiddenAndSystemFiles = _settingsService.Current.ShowHiddenAndSystemFiles;
        ShowHiddenAndSystemFilesMenuItem.IsChecked = _showHiddenAndSystemFiles;
        if (_settingsService.Current.RememberWindowBounds)
        {
            AppSettingsService.TryApplyWindowBounds(this, _settingsService.Current.MainWindowBounds);
        }

        Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;
        UpdateThemeMenuChecks();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var startupNavigationVersion = Volatile.Read(ref _navigationVersion);
        try
        {
            await PopulateDriveTreeAsync();
            if (!IsCurrentNavigation(startupNavigationVersion))
            {
                return;
            }

            var initialPath = _startPath;
            if (string.IsNullOrWhiteSpace(initialPath))
            {
                initialPath = await ResolveStartupPathAsync();
                if (string.IsNullOrWhiteSpace(initialPath))
                {
                    initialPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                }
            }

            if (!await NavigateToPathAsync(initialPath, _startSelectionPath))
            {
                RestoreMainWindowAfterStartup();
                return;
            }

            var explicitStartFile = _startPath is not null &&
                                    File.Exists(_startPath) &&
                                    _imageSource.IsSupportedImage(_startPath)
                ? _startPath
                : _startViewerPath is not null &&
                  File.Exists(_startViewerPath) &&
                  _imageSource.IsSupportedImage(_startViewerPath)
                    ? _startViewerPath
                : null;
            if (_startFullscreen && (explicitStartFile is not null || _images.Count > 0))
            {
                OpenViewer(explicitStartFile, fullscreen: true);
            }
            else if (explicitStartFile is not null)
            {
                OpenViewer(explicitStartFile);
            }

            if (_startupViewerPending && IsVisible)
            {
                RestoreMainWindowAfterStartup();
            }

            if (!string.IsNullOrWhiteSpace(_settingsService.LoadError) && !_isClosing)
            {
                ShowTransientStatus($"Could not load saved settings: {_settingsService.LoadError}");
            }
        }

        catch (OperationCanceledException) when (_isClosing)
        {
        }
        catch (ObjectDisposedException) when (_isClosing)
        {
        }
    }

    private async Task<string?> ResolveStartupPathAsync()
    {
        var settings = _settingsService.Current;
        if (settings.StartInLastFolder &&
            !string.IsNullOrWhiteSpace(settings.LastVisitedFolder))
        {
            try
            {
                var availability = Task.Run(() =>
                    Directory.Exists(settings.LastVisitedFolder) ? settings.LastVisitedFolder : null);
                var savedFolder = await availability.WaitAsync(TimeSpan.FromSeconds(1.5));
                if (!string.IsNullOrWhiteSpace(savedFolder))
                {
                    return savedFolder;
                }
            }
            catch (TimeoutException)
            {
                SetStatusMessage("The last visited folder is taking too long to respond; using the Pictures folder.");
            }
        }

        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        return await Task.Run(() => Directory.Exists(pictures)
            ? pictures
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    private async Task PopulateDriveTreeAsync()
    {
        var treeVersion = Interlocked.Increment(ref _folderTreeVersion);
        _folderTreeNodes.Clear();
        var computer = new FolderTreeNode(
            "Computer", null, ShellIconService.GetComputerIcon(), isComputer: true)
        {
            IsExpanded = true,
            ChildrenLoaded = true
        };
        _folderTreeNodes.Add(computer);
        try
        {
            var roots = await Task.Run(() =>
            {
                var specialFolders = GetOneDriveTreeRoots();
                var drives = _imageSource.GetRoots()
                    .Select(path =>
                    {
                        var driveType = new DriveInfo(path).DriveType;
                        return (Path: path, DriveType: driveType,
                            Icon: ShellIconService.GetDriveFallbackIcon(driveType));
                    })
                    .ToArray();
                return (SpecialFolders: specialFolders, Drives: drives);
            });
            if (_isClosing || treeVersion != Volatile.Read(ref _folderTreeVersion))
            {
                return;
            }

            foreach (var specialFolder in roots.SpecialFolders)
            {
                computer.Children.Add(CreateFolderItem(specialFolder));
            }

            foreach (var drive in roots.Drives)
            {
                var item = CreateFolderItem(drive.Path, drive.Icon);
                computer.Children.Add(item);
                _ = UpdateDriveTreeIconAsync(item, drive.Path, drive.DriveType, treeVersion);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException or
                                           System.ComponentModel.Win32Exception)
        {
            if (!_isClosing && treeVersion == Volatile.Read(ref _folderTreeVersion))
            {
                SetStatusMessage($"Could not enumerate drives: {exception.Message}");
            }
        }
        catch (ObjectDisposedException) when (_isClosing || treeVersion != Volatile.Read(ref _folderTreeVersion))
        {
        }
    }

    private static IReadOnlyList<string> GetOneDriveTreeRoots()
    {
        var roots = new List<string>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var variable in new[] { "OneDrive", "OneDriveCommercial", "OneDriveConsumer" })
        {
            var candidate = Environment.GetEnvironmentVariable(variable);
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            try
            {
                var path = NormalizeFolderTreePath(candidate);
                var comparisonPath = ResolveFolderTreePath(path);
                if (Directory.Exists(path) && seenPaths.Add(comparisonPath))
                {
                    roots.Add(path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               ArgumentException or NotSupportedException or
                                               System.Security.SecurityException)
            {
            }
        }

        roots.Sort(StringComparer.OrdinalIgnoreCase);
        return roots;
    }

    private FolderTreeNode CreateFolderItem(string path, ImageSource? icon = null)
    {
        var displayName = IsPathRoot(path)
            ? path
            : Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        icon ??= IsUncShareRoot(path)
            ? ShellIconService.GetNetworkShareIcon(path)
            : ShellIconService.GetFolderIcon();
        var item = new FolderTreeNode(displayName, path, icon);
        item.Children.Add(CreateFolderPlaceholder());
        return item;
    }

    private async Task UpdateDriveTreeIconAsync(
        FolderTreeNode item,
        string path,
        DriveType driveType,
        long treeVersion)
    {
        try
        {
            var icon = await Task.Run(() => ShellIconService.GetDriveIcon(path, driveType));
            if (!_isClosing && treeVersion == Volatile.Read(ref _folderTreeVersion) &&
                _folderTreeNodes.ToList().FirstOrDefault(node => node.IsComputer) is { } computer &&
                computer.Children.ToList().Contains(item))
            {
                item.Icon = icon;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException or
                                           System.ComponentModel.Win32Exception or ArgumentException)
        {
            if (!_isClosing && treeVersion == Volatile.Read(ref _folderTreeVersion))
            {
                SetStatusMessage($"Could not load the shell icon for {path}: {exception.Message}");
            }
        }
        catch (ObjectDisposedException) when (_isClosing || treeVersion != Volatile.Read(ref _folderTreeVersion))
        {
        }
    }

    private async void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        try
        {
            if (_syncingTree || _isSyncingFolderTree ||
                e.NewValue is not FolderTreeNode item || item.IsPlaceholder)
            {
                return;
            }

            if (item.IsComputer)
            {
                await NavigateToComputerAsync();
                return;
            }

            if (item.Path is { } path)
            {
                await NavigateToFolderAsync(path);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException) when (_isClosing)
        {
        }
    }

    private async void FolderTreeItem_Expanded(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is TreeViewItem treeItem &&
                ReferenceEquals(e.OriginalSource, treeItem) &&
                treeItem.DataContext is FolderTreeNode item)
            {
                await LoadFolderChildrenAsync(item);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException) when (_isClosing)
        {
        }
    }

    private async Task LoadFolderChildrenAsync(FolderTreeNode item)
    {
        if (item.Path is not { } path || item.IsComputer || item.IsPlaceholder ||
            item.ChildrenLoaded)
        {
            return;
        }

        if (item.ChildrenLoadTask is { } existingLoad)
        {
            await existingLoad;
            return;
        }

        var treeVersion = Volatile.Read(ref _folderTreeVersion);
        var loadTask = LoadFolderChildrenCoreAsync(item, path, treeVersion);
        item.ChildrenLoadTask = loadTask;
        try
        {
            await loadTask;
        }
        finally
        {
            if (ReferenceEquals(item.ChildrenLoadTask, loadTask))
            {
                item.ChildrenLoadTask = null;
            }
        }
    }

    private async Task LoadFolderChildrenCoreAsync(FolderTreeNode item, string path, long treeVersion)
    {
        item.IsLoading = true;
        try
        {
            var directories = await _imageSource.GetSubdirectoriesAsync(
                path, _settingsService.Current.ShowHiddenAndSystemFiles, CancellationToken.None);
            if (_isClosing || treeVersion != Volatile.Read(ref _folderTreeVersion) ||
                !ContainsFolderTreeNode(item))
            {
                return;
            }

            item.Children.Clear();
            foreach (var directory in directories)
            {
                item.Children.Add(CreateFolderItem(directory));
            }

            item.ChildrenLoaded = true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or
                                           System.Security.SecurityException or
                                           System.ComponentModel.Win32Exception)
        {
            if (!_isClosing && treeVersion == Volatile.Read(ref _folderTreeVersion) &&
                ContainsFolderTreeNode(item))
            {
                item.Children.Clear();
                item.Children.Add(CreateFolderPlaceholder());
                SetStatusMessage($"Cannot read folders in {path}: {exception.Message}");
            }
        }
        catch (ObjectDisposedException) when (_isClosing || treeVersion != Volatile.Read(ref _folderTreeVersion))
        {
        }
        finally
        {
            item.IsLoading = false;
        }
    }

    private FolderTreeNode CreateFolderPlaceholder() =>
        new("Loading...", null, ShellIconService.GetFolderIcon(), isPlaceholder: true);

    private async Task<bool> NavigateToPathAsync(string? path, string? selectPathAfterNavigation = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (path.Equals(ComputerPath, StringComparison.OrdinalIgnoreCase))
        {
            CancelActiveNavigation();
            await NavigateToComputerAsync();
            return !_isClosing && _isComputerView;
        }

        var pathNavigationVersion = CancelActiveNavigation();
        try
        {
            var target = await Task.Run(() =>
            {
                var fullPath = Path.GetFullPath(path);
                if (File.Exists(fullPath))
                {
                    return (FullPath: fullPath, IsFile: true);
                }

                return Directory.Exists(fullPath)
                    ? (FullPath: fullPath, IsFile: false)
                    : throw new DirectoryNotFoundException($"The path does not exist: {fullPath}");
            });
            if (!IsCurrentNavigation(pathNavigationVersion))
            {
                return false;
            }

            var fullPath = target.FullPath;
            if (target.IsFile)
            {
                var navigation = NavigateToFolderAsync(
                    Path.GetDirectoryName(fullPath)!, fullPath);
                var navigationVersion = Volatile.Read(ref _navigationVersion);
                await navigation;
                return IsCurrentNavigation(navigationVersion);
            }

            await NavigateToFolderAsync(fullPath, selectPathAfterNavigation);
            return !_isClosing &&
                   string.Equals(_currentDirectory, fullPath, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or
                                           System.Security.SecurityException)
        {
            if (IsCurrentNavigation(pathNavigationVersion))
            {
                SetStatusMessage($"Cannot open path: {exception.Message}");
            }

            return false;
        }
    }

    private async Task NavigateToFolderAsync(
        string path,
        string? selectPathAfterNavigation = null,
        bool recordHistory = true)
    {
        var navigationVersion = Interlocked.Increment(ref _navigationVersion);
        Interlocked.Increment(ref _sortVersion);
        CancelImagePropertiesScan();
        CancelThumbnailLoad();
        CancelQuickPreviewLoad();
        var fullPath = Path.GetFullPath(path);
        if (recordHistory)
        {
            RecordFolderHistory(fullPath);
        }

        var folderLoadCancellation = ReplaceCancellationSource(ref _folderLoadCancellation);
        var folderLoadToken = folderLoadCancellation.Token;

        try
        {
            if (!string.Equals(_currentDirectory, fullPath, StringComparison.OrdinalIgnoreCase))
            {
                SetFolderWatcher(fullPath);
            }

            _currentDirectory = fullPath;
            _isComputerView = false;
            _settingsService.Current.LastVisitedFolder = fullPath;
            PathBox.Text = fullPath;
            SetStatusMessage($"Loading {fullPath}...");

            PreviewImage.Source = null;
            PreviewMessage.Text = "Select an image to preview";
            QuickPreviewCaption.Text = string.Empty;
            ReplaceBrowserEntries([], navigationVersion);
            UpdateBrowserCommands();
            UpdateImageCommands(null);
            UpdateSlideshowCommands();

            var parentPath = IsPathRoot(fullPath)
                ? ComputerPath
                : Directory.GetParent(fullPath)?.FullName;
            var contents = await _imageSource.GetFolderContentsAsync(
                fullPath,
                _settingsService.Current.ShowHiddenAndSystemFiles,
                new BrowserEntryComparer(_sortProperty, _sortDirection),
                parentPath,
                folderLoadToken);
            if (!IsCurrentFolderNavigation(fullPath, folderLoadToken, navigationVersion))
            {
                return;
            }

            ReplaceBrowserEntries(contents.Entries, navigationVersion);
            UpdateSlideshowCommands();
            StatusPosition.Text = $"0 / {GetNavigableEntryCount()}";
            if (_images.Count == 0)
            {
                ClearSelectionStatus();
                PreviewImage.Source = null;
                PreviewMessage.Text = "No supported images in this folder";
            }
            else
            {
                PreviewMessage.Text = string.Empty;
                if (_thumbnailMode)
                {
                    StartThumbnailLoad(_images.ToArray(), navigationVersion);
                }

                StartImagePropertiesScan(navigationVersion);
            }

            await SyncFolderTreeToPath(fullPath);

            if (!IsCurrentFolderNavigation(fullPath, folderLoadToken, navigationVersion))
            {
                return;
            }

            var selectedEntry = selectPathAfterNavigation is null
                ? null
                : _browserEntries.FirstOrDefault(entry =>
                    entry.FullPath.Equals(selectPathAfterNavigation, StringComparison.OrdinalIgnoreCase));
            selectedEntry ??= _browserView.Cast<BrowserEntry>().FirstOrDefault();
            SelectBrowserEntry(selectedEntry, navigationVersion);
            UpdateBrowserCommands();
            SetStatusMessage(contents.Errors.Count == 0
                ? $"{GetNavigableEntryCount()} item(s)"
                : $"Loaded {GetNavigableEntryCount()} item(s); skipped {contents.Errors.Count} inaccessible item(s)");
            await AddRecentFolderAsync(fullPath);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or
                                           System.Security.SecurityException or
                                           System.ComponentModel.Win32Exception)
        {
            if (folderLoadToken.IsCancellationRequested || !IsCurrentNavigation(navigationVersion))
            {
                return;
            }

            ReplaceBrowserEntries([], navigationVersion);
            UpdateBrowserCommands();
            UpdateSlideshowCommands();
            UpdateImageCommands(null);
            ClearSelectionStatus();
            PreviewImage.Source = null;
            PreviewMessage.Text = "Folder could not be read";
            SetStatusMessage($"Cannot read {fullPath}: {exception.Message}");
        }
        catch (OperationCanceledException) when (folderLoadToken.IsCancellationRequested ||
                                                 !IsCurrentNavigation(navigationVersion))
        {
        }
        catch (ObjectDisposedException) when (_isClosing || !IsCurrentNavigation(navigationVersion))
        {
        }
        finally
        {
            CompleteCancellationSource(ref _folderLoadCancellation, folderLoadCancellation);
        }
    }

    private async Task NavigateToComputerAsync(string? selectDrivePath = null, bool recordHistory = true)
    {
        var navigationVersion = Interlocked.Increment(ref _navigationVersion);
        Interlocked.Increment(ref _sortVersion);
        CancelImagePropertiesScan();
        CancelThumbnailLoad();
        CancelQuickPreviewLoad();
        DisposeFolderWatcher();
        if (recordHistory)
        {
            RecordFolderHistory(ComputerPath);
        }

        var folderLoadCancellation = ReplaceCancellationSource(ref _folderLoadCancellation);
        var folderLoadToken = folderLoadCancellation.Token;
        try
        {
            _isComputerView = true;
            _currentDirectory = null;
            PathBox.Text = ComputerPath;
            SetStatusMessage("Loading drives...");

            PreviewImage.Source = null;
            PreviewMessage.Text = string.Empty;
            ReplaceBrowserEntries([], navigationVersion);
            UpdateBrowserCommands();
            UpdateImageCommands(null);
            UpdateSlideshowCommands();

            var drives = await _imageSource.GetComputerEntriesAsync(
                new BrowserEntryComparer(_sortProperty, _sortDirection), folderLoadToken);
            if (folderLoadToken.IsCancellationRequested || !IsCurrentNavigation(navigationVersion) ||
                !_isComputerView)
            {
                return;
            }

            ReplaceBrowserEntries(drives, navigationVersion);
            StatusPosition.Text = $"0 / {drives.Count}";
            ClearSelectionStatus();
            PreviewImage.Source = null;
            PreviewMessage.Text = string.Empty;
            SelectComputerTreeRoot();
            var selected = selectDrivePath is null
                ? null
                : _browserEntries.FirstOrDefault(entry =>
                    entry.IsDrive && entry.FullPath.Equals(selectDrivePath, StringComparison.OrdinalIgnoreCase));
            SelectBrowserEntry(
                selected ?? _browserView.Cast<BrowserEntry>().FirstOrDefault(), navigationVersion);
            UpdateBrowserCommands();
            SetStatusMessage($"{drives.Count} drive{(drives.Count == 1 ? string.Empty : "s")}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException or
                                           System.ComponentModel.Win32Exception)
        {
            if (folderLoadToken.IsCancellationRequested || !IsCurrentNavigation(navigationVersion))
            {
                return;
            }

            ReplaceBrowserEntries([], navigationVersion);
            ClearSelectionStatus();
            UpdateBrowserCommands();
            SetStatusMessage($"Could not enumerate drives: {exception.Message}");
        }
        catch (OperationCanceledException) when (folderLoadToken.IsCancellationRequested ||
                                                 !IsCurrentNavigation(navigationVersion))
        {
        }
        catch (ObjectDisposedException) when (_isClosing || !IsCurrentNavigation(navigationVersion))
        {
        }
        finally
        {
            CompleteCancellationSource(ref _folderLoadCancellation, folderLoadCancellation);
        }
    }

    private void SelectComputerTreeRoot()
    {
        if (_syncingTree)
        {
            return;
        }

        var computer = _folderTreeNodes.ToList().FirstOrDefault(item => item.IsComputer);
        if (computer is null)
        {
            return;
        }

        _syncingTree = true;
        try
        {
            computer.IsSelected = true;
        }
        finally
        {
            _syncingTree = false;
        }
    }

    private async Task SyncFolderTreeToPath(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        var syncVersion = Interlocked.Increment(ref _folderTreeSyncVersion);
        _isSyncingFolderTree = true;
        try
        {
            var path = NormalizeFolderTreePath(folderPath);
            var rootPath = Path.GetPathRoot(path);
            var computer = GetFolderTreeComputerNode();
            if (string.IsNullOrEmpty(rootPath))
            {
                return;
            }

            if (computer is null || !computer.ChildrenLoaded)
            {
                await PopulateDriveTreeAsync();
                if (!IsCurrentFolderTreeSync(path, syncVersion))
                {
                    return;
                }

                computer = GetFolderTreeComputerNode();
                if (computer is null)
                {
                    return;
                }
            }

            computer.IsExpanded = true;
            var computerContainer = await GenerateFolderTreeItemContainerAsync(
                FolderTree, computer, path, syncVersion);
            if (computerContainer is null ||
                !IsCurrentFolderTreeSync(path, syncVersion))
            {
                return;
            }

            var rootMatch = FindFolderTreeRoot(computer.Children, path);
            if (rootMatch is null && IsUncShareRoot(rootPath))
            {
                var uncRoot = CreateFolderItem(rootPath);
                var relativePath = GetRelativeFolderPath(rootPath, path);
                if (relativePath is not null)
                {
                    computer.Children.Add(uncRoot);
                    rootMatch = (uncRoot, rootPath, relativePath);
                }
            }

            if (rootMatch is null)
            {
                return;
            }

            var current = rootMatch.Value.Node;
            var currentContainer = await ExpandFolderTreeNodeAsync(
                computerContainer, current, path, syncVersion);
            if (currentContainer is null)
            {
                return;
            }

            var relative = rootMatch.Value.RelativePath;
            var parts = relative.Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);
            var expectedPath = rootMatch.Value.RootPath;
            foreach (var part in parts)
            {
                expectedPath = Path.Combine(expectedPath, part);
                var next = current.Children.ToList().FirstOrDefault(item =>
                    MatchesFolderTreeNode(item, expectedPath, part));
                if (next is null && Directory.Exists(expectedPath))
                {
                    next = CreateFolderItem(expectedPath);
                    current.Children.Add(next);
                }

                if (next is null)
                {
                    return;
                }

                var nextContainer = await ExpandFolderTreeNodeAsync(
                    currentContainer, next, path, syncVersion);
                if (nextContainer is null)
                {
                    return;
                }

                current = next;
                currentContainer = nextContainer;
            }

            if (!IsCurrentFolderTreeSync(path, syncVersion))
            {
                return;
            }

            _syncingTree = true;
            try
            {
                current.IsSelected = true;
            }
            finally
            {
                _syncingTree = false;
            }

            FolderTree.UpdateLayout();
            ScrollFolderTreeItemIntoViewWhenReady(current, path, syncVersion);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or
                                           System.Security.SecurityException or
                                           System.ComponentModel.Win32Exception)
        {
            if (!_isClosing && syncVersion == Volatile.Read(ref _folderTreeSyncVersion))
            {
                SetStatusMessage($"Could not synchronize the folder tree: {exception.Message}");
            }
        }
        finally
        {
            if (syncVersion == Volatile.Read(ref _folderTreeSyncVersion))
            {
                _isSyncingFolderTree = false;
            }
        }
    }

    private FolderTreeNode? GetFolderTreeComputerNode() =>
        _folderTreeNodes.ToList().FirstOrDefault(item => item.IsComputer);

    private static (FolderTreeNode Node, string RootPath, string RelativePath)? FindFolderTreeRoot(
        IEnumerable<FolderTreeNode> children,
        string targetPath)
    {
        var candidates = children
            .Where(item => !item.IsPlaceholder && item.Path is not null)
            .ToList();
        var specialMatch = FindBestFolderTreeRoot(
            candidates.Where(item => item.Path is { } path && !IsPathRoot(path)), targetPath);
        if (specialMatch is not null)
        {
            return specialMatch;
        }

        return FindBestFolderTreeRoot(
            candidates.Where(item => item.Path is { } path && IsPathRoot(path)), targetPath);
    }

    private static (FolderTreeNode Node, string RootPath, string RelativePath)? FindBestFolderTreeRoot(
        IEnumerable<FolderTreeNode> candidates,
        string targetPath)
    {
        foreach (var item in candidates
                     .OrderByDescending(item => item.Path!.Length))
        {
            var rootPath = NormalizeFolderTreePath(item.Path!);
            var relativePath = GetRelativeFolderPath(rootPath, targetPath);
            if (relativePath is not null)
            {
                return (item, rootPath, relativePath);
            }
        }

        return null;
    }

    private static string? GetRelativeFolderPath(string rootPath, string targetPath)
    {
        if (TryGetRelativeFolderPath(rootPath, targetPath, out var relativePath))
        {
            return relativePath;
        }

        var resolvedRoot = ResolveFolderTreePath(rootPath);
        var resolvedTarget = ResolveFolderTreePath(targetPath);
        return TryGetRelativeFolderPath(resolvedRoot, resolvedTarget, out relativePath)
            ? relativePath
            : null;
    }

    private static bool TryGetRelativeFolderPath(
        string rootPath,
        string targetPath,
        out string relativePath)
    {
        var normalizedRoot = NormalizeFolderTreePath(rootPath);
        var normalizedTarget = NormalizeFolderTreePath(targetPath);
        if (AreTreePathsEqual(normalizedRoot, normalizedTarget))
        {
            relativePath = string.Empty;
            return true;
        }

        var rootPrefix = normalizedRoot.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!normalizedTarget.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            relativePath = string.Empty;
            return false;
        }

        relativePath = normalizedTarget[rootPrefix.Length..];
        return true;
    }

    private async Task<TreeViewItem?> ExpandFolderTreeNodeAsync(
        ItemsControl parent,
        FolderTreeNode item,
        string path,
        long syncVersion)
    {
        item.IsExpanded = true;
        await LoadFolderChildrenAsync(item);
        if (!IsCurrentFolderTreeSync(path, syncVersion))
        {
            return null;
        }

        return await GenerateFolderTreeItemContainerAsync(
            parent, item, path, syncVersion);
    }

    private async Task<TreeViewItem?> GenerateFolderTreeItemContainerAsync(
        ItemsControl parent,
        FolderTreeNode item,
        string path,
        long syncVersion)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            ForceFolderTreeContainerGeneration(parent);
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            if (!IsCurrentFolderTreeSync(path, syncVersion))
            {
                return null;
            }

            ForceFolderTreeContainerGeneration(parent);
            if (parent.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem container)
            {
                container.UpdateLayout();
                return container;
            }
        }

        return null;
    }

    private static void ForceFolderTreeContainerGeneration(ItemsControl parent)
    {
        parent.ApplyTemplate();
        parent.UpdateLayout();
        var itemsPresenter = FindVisualChild<ItemsPresenter>(parent);
        if (itemsPresenter is not null)
        {
            itemsPresenter.ApplyTemplate();
            itemsPresenter.UpdateLayout();
        }

        parent.UpdateLayout();
    }

    private static bool MatchesFolderTreeNode(
        FolderTreeNode item,
        string expectedPath,
        string folderName)
    {
        if (item.IsPlaceholder)
        {
            return false;
        }

        if (item.Path is { } itemPath)
        {
            if (AreTreePathsEqual(itemPath, expectedPath))
            {
                return true;
            }

            var itemName = Path.GetFileName(itemPath.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar));
            if (itemName.Equals(folderName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return item.DisplayName.Equals(folderName, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsCurrentFolderTreeSync(string path, long syncVersion) =>
        !_isClosing &&
        syncVersion == Volatile.Read(ref _folderTreeSyncVersion) &&
        !_isComputerView &&
        _currentDirectory is { } currentDirectory &&
        AreTreePathsEqual(currentDirectory, path);

    private void ScrollFolderTreeItemIntoViewWhenReady(
        FolderTreeNode targetNode,
        string path,
        long syncVersion,
        int attempt = 0)
    {
        if (_isClosing || Dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (attempt >= 3)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!IsCurrentFolderTreeSync(path, syncVersion))
            {
                return;
            }

            if (!targetNode.IsSelected)
            {
                return;
            }

            FolderTree.UpdateLayout();
            var targetContainer = FindFolderTreeContainer(FolderTree, targetNode);
            if (targetContainer is not { IsLoaded: true } ||
                PresentationSource.FromVisual(targetContainer) is null)
            {
                ScrollFolderTreeItemIntoViewWhenReady(targetNode, path, syncVersion, attempt + 1);
                return;
            }

            targetContainer.UpdateLayout();
            var header = GetFolderTreeItemHeader(targetContainer);
            var headerHeight = header is { ActualHeight: > 0 }
                ? header.ActualHeight
                : Math.Max(1, targetContainer.MinHeight);
            if (header is not null)
            {
                header.BringIntoView(new Rect(0, 0, Math.Max(1, header.ActualWidth), headerHeight));
            }
            else
            {
                targetContainer.BringIntoView(new Rect(0, 0, 1, headerHeight));
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (!IsCurrentFolderTreeSync(path, syncVersion))
                {
                    return;
                }

                if (!targetNode.IsSelected)
                {
                    return;
                }

                FolderTree.UpdateLayout();
                var currentContainer = FindFolderTreeContainer(FolderTree, targetNode);
                var currentScrollViewer = FindVisualChild<ScrollViewer>(FolderTree);
                if (currentContainer is not { IsLoaded: true } ||
                    PresentationSource.FromVisual(currentContainer) is null ||
                    currentScrollViewer?.Content is not UIElement content)
                {
                    return;
                }

                var currentHeader = GetFolderTreeItemHeader(currentContainer) ?? currentContainer;
                currentHeader.UpdateLayout();
                currentScrollViewer.UpdateLayout();
                var nodeLeft = currentHeader
                    .TranslatePoint(new Point(0, 0), content)
                    .X;
                var horizontalOffset = IsPathRoot(path)
                    ? 0
                    : Math.Max(0, nodeLeft - 16);
                currentScrollViewer.ScrollToHorizontalOffset(horizontalOffset);
            }));
        }));
    }

    private static FrameworkElement? GetFolderTreeItemHeader(TreeViewItem container) =>
        container.Template?.FindName("PART_Header", container) as FrameworkElement
        ?? container.Template?.FindName("ItemBorder", container) as FrameworkElement;

    private static string NormalizeFolderTreePath(string folderPath)
    {
        var fullPath = Path.GetFullPath(folderPath);
        var rootPath = Path.GetPathRoot(fullPath);
        var trimmedPath = fullPath.TrimEnd('\\');
        return rootPath is not null &&
               trimmedPath.Equals(rootPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            ? rootPath
            : trimmedPath;
    }

    private static string ResolveFolderTreePath(string folderPath)
    {
        var normalizedPath = NormalizeFolderTreePath(folderPath);
        var rootPath = Path.GetPathRoot(normalizedPath);
        if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(normalizedPath))
        {
            return normalizedPath;
        }

        var currentPath = rootPath;
        var relativePath = normalizedPath[rootPath.Length..];
        foreach (var part in relativePath.Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            currentPath = Path.Combine(currentPath, part);
            var directory = new DirectoryInfo(currentPath);
            if (!directory.Exists ||
                !directory.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                directory.ResolveLinkTarget(true) is not { } linkTarget)
            {
                continue;
            }

            currentPath = NormalizeFolderTreePath(linkTarget.FullName);
        }

        return NormalizeFolderTreePath(currentPath);
    }

    private static TreeViewItem? FindFolderTreeContainer(
        DependencyObject parent,
        FolderTreeNode target)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is TreeViewItem { DataContext: FolderTreeNode item } container)
            {
                if (ReferenceEquals(item, target))
                {
                    return container;
                }

                if (FindFolderTreeContainer(container, target) is { } descendant)
                {
                    return descendant;
                }
            }
            else if (FindFolderTreeContainer(child, target) is { } descendant)
            {
                return descendant;
            }
        }

        return null;
    }

    private bool IsCurrentNavigation(long navigationVersion) =>
        !_isClosing && navigationVersion == Volatile.Read(ref _navigationVersion);

    private bool IsCurrentFolderNavigation(
        string path,
        CancellationToken cancellationToken,
        long navigationVersion) =>
        IsCurrentNavigation(navigationVersion) &&
        !cancellationToken.IsCancellationRequested &&
        !_isComputerView &&
        string.Equals(_currentDirectory, path, StringComparison.OrdinalIgnoreCase);

    private long CancelActiveNavigation()
    {
        var navigationVersion = Interlocked.Increment(ref _navigationVersion);
        Interlocked.Increment(ref _sortVersion);
        CancelImagePropertiesScan();
        CancelThumbnailLoad();
        CancelQuickPreviewLoad();
        var folderLoadCancellation = _folderLoadCancellation;
        _folderLoadCancellation = null;
        CancelWithoutDisposing(folderLoadCancellation);
        return navigationVersion;
    }

    private void ReplaceBrowserEntries(
        IReadOnlyList<BrowserEntry> entries,
        long navigationVersion)
    {
        if (!IsCurrentNavigation(navigationVersion))
        {
            return;
        }

        _browserEntries = new ObservableCollection<BrowserEntry>(entries);
        _images = _browserEntries
            .Select(entry => entry.Image)
            .OfType<ImageEntry>()
            .ToList();
        _browserView = new ListCollectionView(_browserEntries);
        DetailsList.ItemsSource = _browserView;
        ThumbnailList.ItemsSource = _browserView;
    }

    private static CancellationTokenSource ReplaceCancellationSource(
        ref CancellationTokenSource? current)
    {
        var replacement = new CancellationTokenSource();
        var previous = current;
        current = replacement;
        CancelWithoutDisposing(previous);
        return replacement;
    }

    private static void CompleteCancellationSource(
        ref CancellationTokenSource? current,
        CancellationTokenSource completed)
    {
        if (ReferenceEquals(current, completed))
        {
            current = null;
        }

        completed.Dispose();
    }

    private static void CancelWithoutDisposing(CancellationTokenSource? cancellation)
    {
        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void CancelThumbnailLoad()
    {
        var cancellation = _thumbnailCancellation;
        _thumbnailCancellation = null;
        CancelWithoutDisposing(cancellation);
    }

    private void CancelQuickPreviewLoad()
    {
        var cancellation = _quickPreviewCancellation;
        _quickPreviewCancellation = null;
        CancelWithoutDisposing(cancellation);
        Interlocked.Increment(ref _quickPreviewRequestId);
    }

    private void StartThumbnailLoad(ImageEntry[] entries, long navigationVersion)
    {
        if (!IsCurrentNavigation(navigationVersion) || entries.Length == 0)
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        _thumbnailCancellation = cancellation;
        var token = cancellation.Token;
        _ = LoadThumbnailsAsync(entries, cancellation, token, navigationVersion);
    }

    private async Task LoadThumbnailsAsync(
        ImageEntry[] entries,
        CancellationTokenSource cancellation,
        CancellationToken cancellationToken,
        long navigationVersion)
    {
        var thumbnails = new ConcurrentQueue<(ImageEntry Entry, BitmapSource Thumbnail)>();
        var errors = new ConcurrentQueue<(string Name, string Message)>();
        try
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background, cancellationToken);
            var nextIndex = -1;
            var producer = Task.WhenAll(
                Enumerable.Range(0, Math.Min(4, entries.Length))
                .Select(_ => Task.Run(() =>
                {
                    while (true)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var index = Interlocked.Increment(ref nextIndex);
                        if (index >= entries.Length)
                        {
                            return;
                        }

                        var entry = entries[index];
                        try
                        {
                            var thumbnail = ImageDecodeService.Decode(
                                entry.FullPath, 120, cancellationToken);
                            thumbnails.Enqueue((entry, thumbnail));
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception exception)
                        {
                            errors.Enqueue((entry.Name, exception.Message));
                        }
                    }
                }, cancellationToken)));

            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(50, cancellationToken);
                if (!IsCurrentNavigation(navigationVersion) ||
                    !ReferenceEquals(_thumbnailCancellation, cancellation))
                {
                    return;
                }

                for (var count = 0; count < 32 &&
                     thumbnails.TryDequeue(out var update); count++)
                {
                    update.Entry.Thumbnail = update.Thumbnail;
                }

                if (errors.TryDequeue(out var error))
                {
                    SetStatusMessage($"Thumbnail failed for {error.Name}: {error.Message}");
                }

                if (producer.IsCompleted && thumbnails.IsEmpty)
                {
                    await producer;
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (_isClosing || !IsCurrentNavigation(navigationVersion))
        {
        }
        finally
        {
            CompleteCancellationSource(ref _thumbnailCancellation, cancellation);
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

        var selectedEntries = GetSelectedEntries()
            .Where(entry => !entry.IsParentDirectory)
            .ToList();
        var selected = selectedEntries.FirstOrDefault();
        UpdateBrowserCommands();
        UpdateImageCommands(selected?.Image);
        if (selectedEntries.Count == 0)
        {
            ClearSelectionStatus();
            ClearQuickPreview();
            return;
        }

        if (selectedEntries.Count > 1)
        {
            ClearQuickPreview();
            UpdateMultipleSelectionStatus(selectedEntries);
            return;
        }

        if (selected?.Image is not { } image)
        {
            ClearSelectionStatus();
            ClearQuickPreview();
            if (selected is not null)
            {
                ShowSelectionDetailFields();
                StatusName.Text = selected.Name;
                StatusPosition.Text = $"{GetNavigableEntryIndex(selected) + 1} / {GetNavigableEntryCount()}";
                StatusSize.Text = selected.LengthDisplay;
                UpdateDescriptionStatus(selected);
            }

            return;
        }

        UpdateFileStatus(image);
        LoadQuickPreview(image);
    }

    private void ClearQuickPreview()
    {
        CancelQuickPreviewLoad();
        PreviewImage.Source = null;
        PreviewMessage.Text = string.Empty;
        QuickPreviewCaption.Text = string.Empty;
    }

    private void LoadQuickPreview(ImageEntry entry)
    {
        CancelQuickPreviewLoad();
        var requestId = Volatile.Read(ref _quickPreviewRequestId);
        var navigationVersion = Volatile.Read(ref _navigationVersion);
        if (_quickPreviewCache.TryGet(
                entry.FullPath,
                entry.LastWriteTimeUtc,
                entry.Length,
                out var cachedPreview) &&
            cachedPreview is not null)
        {
            PublishQuickPreview(
                entry,
                cachedPreview,
                requestId,
                navigationVersion);
            return;
        }

        var cancellation = new CancellationTokenSource();
        _quickPreviewCancellation = cancellation;
        _ = LoadQuickPreviewAsync(entry, cancellation, cancellation.Token, requestId, navigationVersion);
    }

    private async Task LoadQuickPreviewAsync(
        ImageEntry entry,
        CancellationTokenSource cancellation,
        CancellationToken token,
        long requestId,
        long navigationVersion)
    {
        try
        {
            await Task.Delay(50, token);
            var preview = await QuickPreviewCacheService.DecodeAsync(entry.FullPath, token);
            if (!IsCurrentQuickPreviewRequest(entry, requestId, navigationVersion, token))
            {
                return;
            }

            _quickPreviewCache.Add(
                entry.FullPath,
                entry.LastWriteTimeUtc,
                entry.Length,
                preview);
            PublishQuickPreview(entry, preview, requestId, navigationVersion);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (_isClosing || !IsCurrentNavigation(navigationVersion))
        {
        }
        catch (Exception exception)
        {
            if (IsCurrentQuickPreviewRequest(entry, requestId, navigationVersion, token))
            {
                PreviewImage.Source = null;
                QuickPreviewCaption.Text = string.Empty;
                if (!File.Exists(entry.FullPath))
                {
                    PreviewMessage.Text = string.Empty;
                    StatusResolution.Text = "—";
                    StatusDepth.Text = "—";
                    QuickPreviewCaption.Text = string.Empty;
                }
                else
                {
                    PreviewMessage.Text = $"Preview unavailable: {exception.Message}";
                    SetStatusMessage($"Could not decode {entry.Name}: {exception.Message}");
                }
            }
        }
        finally
        {
            CompleteCancellationSource(ref _quickPreviewCancellation, cancellation);
        }
    }

    private void PublishQuickPreview(
        ImageEntry entry,
        QuickPreviewResult preview,
        long requestId,
        long navigationVersion)
    {
        if (!IsCurrentQuickPreviewRequest(entry, requestId, navigationVersion, CancellationToken.None))
        {
            return;
        }

        PreviewImage.Source = preview.Image;
        PreviewMessage.Text = string.Empty;
        StatusResolution.Text = $"{preview.OriginalWidth}×{preview.OriginalHeight}";
        StatusDepth.Text = $"{preview.BitsPerPixel}-bit";
        SetSingleImageSelectionSummary(
            entry,
            $"{preview.OriginalWidth}×{preview.OriginalHeight}");
        QuickPreviewCaption.Text =
            $"{preview.OriginalWidth} × {preview.OriginalHeight} · {entry.Extension.TrimStart('.').ToUpperInvariant()}";
    }

    private bool IsCurrentQuickPreviewRequest(
        ImageEntry entry,
        long requestId,
        long navigationVersion,
        CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested &&
        requestId == Volatile.Read(ref _quickPreviewRequestId) &&
        IsCurrentNavigation(navigationVersion) &&
        _images.Contains(entry);

    private void UpdateFileStatus(ImageEntry entry)
    {
        var browserEntry = _browserEntries.FirstOrDefault(item => ReferenceEquals(item.Image, entry));
        SetSingleImageSelectionSummary(
            entry,
            browserEntry?.ImageDimensions is { Length: > 0 } dimensions
                ? dimensions
                : "Loading...");
        UpdateDescriptionStatus(browserEntry);
    }

    private void ClearSelectionStatus()
    {
        var imageSize = _images.Sum(image => image.Length);
        var itemCount = GetNavigableEntryCount();
        StatusName.Text = _isComputerView
            ? $"{itemCount} drive{(itemCount == 1 ? string.Empty : "s")}"
            : $"{itemCount} item{(itemCount == 1 ? string.Empty : "s")} ({_images.Count} image{(_images.Count == 1 ? string.Empty : "s")} • {ImageEntry.FormatBytes(imageSize)})";
        ClearSelectionDetailFields();
        UpdateDescriptionStatus(null);
    }

    private void UpdateMultipleSelectionStatus(IReadOnlyCollection<BrowserEntry> selected)
    {
        var totalSize = selected.Where(entry => entry.Length.HasValue).Sum(entry => entry.Length!.Value);
        StatusName.Text = $"{selected.Count} selected ({ImageEntry.FormatBytes(totalSize)})";
        ClearSelectionDetailFields();
        UpdateDescriptionStatus(null);
    }

    private void SetSingleImageSelectionSummary(ImageEntry entry, string dimensions)
    {
        StatusName.Text = $"{_images.IndexOf(entry) + 1} / {_images.Count} • {dimensions} • {entry.LengthDisplay}";
        ClearSelectionDetailFields();
    }

    private void ClearSelectionDetailFields()
    {
        StatusPosition.Text = string.Empty;
        StatusResolution.Text = string.Empty;
        StatusDepth.Text = string.Empty;
        StatusSize.Text = string.Empty;
        StatusPositionSeparator.Visibility = Visibility.Collapsed;
        StatusPositionItem.Visibility = Visibility.Collapsed;
        StatusResolutionSeparator.Visibility = Visibility.Collapsed;
        StatusResolutionItem.Visibility = Visibility.Collapsed;
        StatusDepthSeparator.Visibility = Visibility.Collapsed;
        StatusDepthItem.Visibility = Visibility.Collapsed;
        StatusSizeSeparator.Visibility = Visibility.Collapsed;
        StatusSizeItem.Visibility = Visibility.Collapsed;
    }

    private void ShowSelectionDetailFields()
    {
        StatusPositionSeparator.Visibility = Visibility.Visible;
        StatusPositionItem.Visibility = Visibility.Visible;
        StatusResolutionSeparator.Visibility = Visibility.Visible;
        StatusResolutionItem.Visibility = Visibility.Visible;
        StatusDepthSeparator.Visibility = Visibility.Visible;
        StatusDepthItem.Visibility = Visibility.Visible;
        StatusSizeSeparator.Visibility = Visibility.Visible;
        StatusSizeItem.Visibility = Visibility.Visible;
    }

    private void UpdateDescriptionStatus(BrowserEntry? entry)
    {
        var description = entry?.Description ?? string.Empty;
        var visible = !string.IsNullOrWhiteSpace(description);
        StatusDescription.Text = visible ? description : string.Empty;
        StatusDescription.ToolTip = visible ? description : null;
        StatusName.ToolTip = visible ? description : null;
        StatusDescriptionItem.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        StatusDescriptionSeparator.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SelectImage(ImageEntry entry)
    {
        var list = _thumbnailMode ? ThumbnailList : DetailsList;
        var browserEntry = _browserEntries.FirstOrDefault(item => ReferenceEquals(item.Image, entry));
        if (browserEntry is not null && list.Items.Contains(browserEntry))
        {
            SelectSingleFileListItem(
                list, browserEntry, Volatile.Read(ref _navigationVersion));
        }
        else
        {
            FocusFileList();
        }
    }

    private List<ImageEntry> GetSelectedImages() =>
        GetSelectedEntries()
        .Select(entry => entry.Image)
        .OfType<ImageEntry>()
        .ToList();

    private List<BrowserEntry> GetSelectedEntries() =>
        (_thumbnailMode ? ThumbnailList.SelectedItems : DetailsList.SelectedItems)
        .Cast<BrowserEntry>()
        .ToList();

    private async void ImageList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        try
        {
            if (Keyboard.FocusedElement is TextBox ||
                e.OriginalSource is DependencyObject origin &&
                (FindVisualAncestor<TextBox>(origin) is not null ||
                 FindVisualAncestor<MenuItem>(origin) is not null))
            {
                return;
            }

            if (GetSelectedEntries().FirstOrDefault() is { } entry)
            {
                await OpenBrowserEntryAsync(entry);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException) when (_isClosing)
        {
        }
    }

    private async void OpenSelected_Click(object sender, RoutedEventArgs e)
    {
        if (GetSelectedEntries().FirstOrDefault() is not { } entry)
        {
            return;
        }

        try
        {
            await OpenBrowserEntryAsync(entry);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException) when (_isClosing)
        {
        }
    }

    private async Task OpenBrowserEntryAsync(BrowserEntry entry)
    {
        switch (entry.Kind)
        {
            case BrowserEntryKind.ParentDirectory:
                {
                    var previousDirectory = _currentDirectory;
                    if (entry.FullPath.Equals(ComputerPath, StringComparison.OrdinalIgnoreCase))
                    {
                        await NavigateToComputerAsync(previousDirectory);
                    }
                    else
                    {
                        await NavigateToFolderAsync(entry.FullPath, previousDirectory);
                    }

                    break;
                }
            case BrowserEntryKind.Directory:
                await NavigateToFolderAsync(entry.FullPath);
                break;
            case BrowserEntryKind.Drive:
                await OpenDriveAsync(entry);
                break;
            case BrowserEntryKind.Image:
                OpenViewer(entry.FullPath, fullscreen: false);
                break;
            case BrowserEntryKind.File:
                OpenFileInShell(entry);
                break;
        }
    }

    private void OpenFileInShell(BrowserEntry entry)
    {
        try
        {
            ShellService.OpenWithDefaultApp(entry.FullPath);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
        }
        catch (Win32Exception)
        {
            SetStatusMessage(
                $"Could not open {entry.Name}. Check that the file exists and a default application is installed.");
        }
        catch (Exception)
        {
            SetStatusMessage(
                $"Could not open {entry.Name}. Check that the file exists and a default application is installed.");
        }
    }

    private async Task OpenDriveAsync(BrowserEntry entry)
    {
        try
        {
            var drive = new DriveInfo(entry.FullPath);
            if (!drive.IsReady)
            {
                SetStatusMessage($"{entry.Name} is not ready.");
                return;
            }

            await NavigateToFolderAsync(entry.FullPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException)
        {
            SetStatusMessage($"Could not open {entry.Name}: {exception.Message}");
        }
    }

    private void SelectBrowserEntry(BrowserEntry? entry, long? navigationVersion = null)
    {
        var version = navigationVersion ?? Volatile.Read(ref _navigationVersion);
        var list = _thumbnailMode ? ThumbnailList : DetailsList;
        if (entry is not null && list.Items.Contains(entry))
        {
            SelectSingleFileListItem(list, entry, version);
            return;
        }

        list.SelectedItems.Clear();
        FocusFileList(version);
    }

    private void SelectSingleFileListItem(ListBox list, object item, long navigationVersion)
    {
        list.SelectedItems.Clear();
        list.SelectedItem = item;
        ScrollItemIntoViewWhenReady(list, item, navigationVersion);
        FocusFileList(navigationVersion, item);
    }

    private void ScrollItemIntoViewWhenReady(
        ListBox list,
        object item,
        long navigationVersion,
        int attempt = 0)
    {
        if (_isClosing || Dispatcher.HasShutdownStarted || attempt >= 3)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!IsCurrentNavigation(navigationVersion) ||
                !ReferenceEquals(list, _thumbnailMode ? ThumbnailList : DetailsList) ||
                !list.Items.Contains(item))
            {
                return;
            }

            list.UpdateLayout();
            if (!IsCurrentNavigation(navigationVersion) || list.Items.Count == 0)
            {
                return;
            }

            var index = list.Items.IndexOf(item);
            if (index < 0 || index >= list.Items.Count)
            {
                return;
            }

            try
            {
                list.ScrollIntoView(list.Items[index]);
                list.UpdateLayout();
                if (list.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement)
                {
                    ScrollItemIntoViewWhenReady(
                        list, item, navigationVersion, attempt + 1);
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                ScrollItemIntoViewWhenReady(
                    list, item, navigationVersion, attempt + 1);
            }
        }));
    }

    private void FocusFileList(long? navigationVersion = null, object? focusItem = null)
    {
        var version = navigationVersion ?? Volatile.Read(ref _navigationVersion);
        if (_isClosing || Dispatcher.HasShutdownStarted)
        {
            return;
        }

        var list = _thumbnailMode ? ThumbnailList : DetailsList;
        var selected = focusItem ?? list.SelectedItem;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!IsCurrentNavigation(version) ||
                !ReferenceEquals(list, _thumbnailMode ? ThumbnailList : DetailsList))
            {
                return;
            }

            list.Focus();
            Keyboard.Focus(list);
            if (selected is null ||
                !list.Items.Contains(selected) ||
                !list.SelectedItems.Contains(selected))
            {
                return;
            }

            ScrollItemIntoViewWhenReady(list, selected, version);
            list.UpdateLayout();
            if (list.ItemContainerGenerator.ContainerFromItem(selected) is Control container)
            {
                container.Focus();
                Keyboard.Focus(container);
                return;
            }

            EventHandler? statusChanged = null;
            var containerGenerationHandled = false;
            statusChanged = (_, _) =>
            {
                if (!IsCurrentNavigation(version) || !list.Items.Contains(selected))
                {
                    containerGenerationHandled = true;
                    list.ItemContainerGenerator.StatusChanged -= statusChanged;
                    return;
                }

                if (containerGenerationHandled ||
                    list.ItemContainerGenerator.Status != GeneratorStatus.ContainersGenerated)
                {
                    return;
                }

                containerGenerationHandled = true;
                list.ItemContainerGenerator.StatusChanged -= statusChanged;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    if (IsCurrentNavigation(version) &&
                        list.Items.Contains(selected) &&
                        list.SelectedItems.Contains(selected) &&
                        list.ItemContainerGenerator.ContainerFromItem(selected) is Control generatedContainer)
                    {
                        list.Focus();
                        generatedContainer.Focus();
                        Keyboard.Focus(generatedContainer);
                    }
                }));
            };
            list.ItemContainerGenerator.StatusChanged += statusChanged;
            list.UpdateLayout();
            if (list.ItemContainerGenerator.Status == GeneratorStatus.ContainersGenerated)
            {
                statusChanged(list, EventArgs.Empty);
            }
        }));
    }

    private int GetNavigableEntryCount() =>
        _browserView.Cast<BrowserEntry>().Count(entry => !entry.IsParentDirectory);

    private int GetNavigableEntryIndex(BrowserEntry entry) =>
        _browserView.Cast<BrowserEntry>().TakeWhile(item => !ReferenceEquals(item, entry))
            .Count(item => !item.IsParentDirectory);

    private async void DetailsList_ColumnHeader_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Role: not GridViewColumnHeaderRole.Padding } header ||
            header.Content is not string property)
        {
            return;
        }

        if (_sortProperty.Equals(property, StringComparison.Ordinal))
        {
            _sortDirection = _sortDirection == ListSortDirection.Ascending
                ? ListSortDirection.Descending
                : ListSortDirection.Ascending;
        }
        else
        {
            _sortProperty = property;
            _sortDirection = ListSortDirection.Ascending;
        }

        UpdateSortIndicators(header, _sortDirection);
        var navigationVersion = Volatile.Read(ref _navigationVersion);
        var sortVersion = Interlocked.Increment(ref _sortVersion);
        var entries = _browserEntries.ToArray();
        var comparer = new BrowserEntryComparer(_sortProperty, _sortDirection);
        var selectedPaths = GetSelectedEntries()
            .Select(entry => entry.FullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            var sortedEntries = await Task.Run(() =>
            {
                Array.Sort(entries, comparer);
                return entries;
            });
            if (!IsCurrentNavigation(navigationVersion) ||
                sortVersion != Volatile.Read(ref _sortVersion))
            {
                return;
            }

            ReplaceBrowserEntries(sortedEntries, navigationVersion);
            var list = _thumbnailMode ? ThumbnailList : DetailsList;
            _syncingSelection = true;
            try
            {
                list.SelectedItems.Clear();
                foreach (var entry in _browserEntries)
                {
                    if (selectedPaths.Contains(entry.FullPath))
                    {
                        list.SelectedItems.Add(entry);
                    }
                }
            }
            finally
            {
                _syncingSelection = false;
            }

            UpdateBrowserCommands();
            var selectedEntry = GetSelectedEntries().FirstOrDefault();
            UpdateImageCommands(selectedEntry?.Image);
            if (selectedEntry?.Image is { } selectedImage)
            {
                UpdateFileStatus(selectedImage);
                LoadQuickPreview(selectedImage);
            }
            else
            {
                ClearSelectionStatus();
                ClearQuickPreview();
                if (selectedEntry is not null)
                {
                    StatusName.Text = selectedEntry.Name;
                    StatusSize.Text = selectedEntry.LengthDisplay;
                    UpdateDescriptionStatus(selectedEntry);
                }
            }

            FocusFileList(navigationVersion, selectedEntry);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or
                                           OutOfMemoryException)
        {
            if (IsCurrentNavigation(navigationVersion) &&
                sortVersion == Volatile.Read(ref _sortVersion))
            {
                SetStatusMessage($"Could not sort the file list: {exception.Message}");
            }
        }
    }

    private void UpdateSortIndicators(GridViewColumnHeader activeHeader, ListSortDirection direction)
    {
        foreach (var header in new[]
                 {
                     NameColumnHeader, TypeColumnHeader, SizeColumnHeader,
                     ImagePropertiesColumnHeader, DescriptionColumnHeader, ModifiedColumnHeader
                 })
        {
            header.Tag = ReferenceEquals(header, activeHeader)
                ? direction.ToString()
                : null;
        }
    }

    private sealed class BrowserEntryComparer(string property, ListSortDirection direction) :
        IComparer, IComparer<BrowserEntry>
    {
        public int Compare(object? leftValue, object? rightValue)
        {
            return Compare(leftValue as BrowserEntry, rightValue as BrowserEntry);
        }

        public int Compare(BrowserEntry? left, BrowserEntry? right)
        {
            if (ReferenceEquals(left, right))
            {
                return 0;
            }

            if (left is null)
            {
                return -1;
            }

            if (right is null)
            {
                return 1;
            }

            if (left.IsParentDirectory || right.IsParentDirectory)
            {
                return left.IsParentDirectory ? -1 : 1;
            }

            if (left.IsDirectory != right.IsDirectory)
            {
                return left.IsDirectory ? -1 : 1;
            }

            var result = property == "Name" && left.IsDrive && right.IsDrive
                ? StringComparer.OrdinalIgnoreCase.Compare(left.DriveLetter, right.DriveLetter)
                : property switch
                {
                    "Type" => StringComparer.OrdinalIgnoreCase.Compare(left.Extension, right.Extension),
                    "Size" => Nullable.Compare(left.Length, right.Length),
                    "Image Properties" => StringComparer.OrdinalIgnoreCase.Compare(
                        left.ImageProperties, right.ImageProperties),
                    "Description" => StringComparer.OrdinalIgnoreCase.Compare(
                        left.Description, right.Description),
                    "Modified" => Nullable.Compare(left.LastWriteTimeUtc, right.LastWriteTimeUtc),
                    _ => StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name)
                };
            return direction == ListSortDirection.Ascending ? result : -result;
        }
    }

    private void OpenViewer(string? preferredPath = null, bool fullscreen = false, bool startSlideshow = false)
    {
        if (_openingViewer)
        {
            return;
        }

        if (preferredPath is null &&
            GetSelectedEntries().FirstOrDefault() is { Image: null })
        {
            return;
        }

        var viewerImages = _images.ToList();
        ImageEntry? selected;
        if (preferredPath is not null)
        {
            var fullPath = Path.GetFullPath(preferredPath);
            selected = viewerImages.FirstOrDefault(image =>
                image.FullPath.Equals(preferredPath, StringComparison.OrdinalIgnoreCase));
            if (selected is null && File.Exists(fullPath) && _imageSource.IsSupportedImage(fullPath))
            {
                var info = new FileInfo(fullPath);
                selected = new ImageEntry(info.FullName, info.Length, info.LastWriteTimeUtc);
                viewerImages.Add(selected);
                viewerImages.Sort((left, right) =>
                    string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
            }
        }
        else
        {
            selected = GetSelectedImages().FirstOrDefault();
        }

        if (viewerImages.Count == 0 || preferredPath is not null && selected is null)
        {
            return;
        }

        var index = selected is null ? 0 : viewerImages.IndexOf(selected);
        if (index < 0)
        {
            return;
        }

        _openingViewer = true;
        var viewer = new ViewerWindow(
            viewerImages.ToArray(), index, _imageCache, _imageProperties, fullscreen, startSlideshow,
            SyncAfterViewerImageDeletedAsync);
        viewer.Owner = this;
        viewer.Closed += (_, _) =>
        {
            RestoreMainWindowAfterStartup();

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

    private void RestoreMainWindowAfterStartup()
    {
        if (!_startupViewerPending)
        {
            return;
        }

        _startupViewerPending = false;
        Opacity = 1;
        ShowInTaskbar = true;
    }

    private async Task SyncAfterViewerImageDeletedAsync(string path)
    {
        if (_currentDirectory is null ||
            !string.Equals(Path.GetDirectoryName(path), _currentDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _folderRefreshDebounceTimer.Stop();
        await RefreshFolderAsync();
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var effectiveKey = e.Key == Key.System ? e.SystemKey : e.Key;

        try
        {
            await HandleWindow_PreviewKeyDownAsync(sender, e, effectiveKey);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException) when (_isClosing)
        {
        }
    }

    private async Task HandleWindow_PreviewKeyDownAsync(
        object sender,
        KeyEventArgs e,
        Key effectiveKey)
    {
        if (effectiveKey is Key.Home or Key.End && IsInlineNameRenameActive())
        {
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Alt &&
            (e.Key == Key.Enter || e.Key == Key.System && e.SystemKey is Key.Enter or Key.Return))
        {
            if (Keyboard.FocusedElement is not TextBox)
            {
                Properties_Click(sender, e);
            }
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control &&
            effectiveKey == Key.M &&
            !HasVisibleOwnedWindow() &&
            Keyboard.FocusedElement is not TextBoxBase)
        {
            e.Handled = true;
            await OpenBatchRenameAsync();
            return;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) &&
            effectiveKey == Key.M &&
            !HasVisibleOwnedWindow() &&
            Keyboard.FocusedElement is not TextBoxBase)
        {
            CycleViewMode();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F5 &&
            Keyboard.Modifiers == ModifierKeys.Shift &&
            Keyboard.FocusedElement is not TextBoxBase)
        {
            StartSlideshow();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Pause &&
            Keyboard.Modifiers == ModifierKeys.None &&
            Keyboard.FocusedElement is not TextBoxBase)
        {
            StartSlideshow(startFromSelection: false);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F5 &&
            Keyboard.Modifiers == ModifierKeys.None &&
            Keyboard.FocusedElement is not TextBoxBase)
        {
            e.Handled = true;
            await RefreshFolderAsync();
            return;
        }

        if (e.Key == Key.F11 && Keyboard.Modifiers == ModifierKeys.None)
        {
            ToggleWindowState();
            FocusFileList();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            ShowKeyboardShortcuts();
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

            if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) &&
                effectiveKey == Key.N)
            {
                e.Handled = true;
                await CreateNewItemAsync(isDirectory: true);
                return;
            }

            e.Handled = true;
            await TransferSelectedAsync(
                effectiveKey == Key.C ? FileTransferMode.Copy : FileTransferMode.Move);
            return;
        }

        if (Keyboard.FocusedElement is TextBox { IsReadOnly: false })
        {
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.H)
        {
            e.Handled = true;
            await ToggleHiddenAndSystemFilesAsync();
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O)
        {
            ShowOptions();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.L)
        {
            ShowOptions(OptionsTab.Slideshow);
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.E)
        {
            ShowInExplorer();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.E)
        {
            OpenSelectedInExternalEditor();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.T)
        {
            ChangeTimestamp_Click(sender, e);
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control &&
            e.Key == Key.D &&
            _browserViewMode == BrowserViewMode.Descriptions)
        {
            if (BeginDescriptionEdit())
            {
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Delete &&
            Keyboard.Modifiers == ModifierKeys.Shift &&
            IsFileListFocused())
        {
            e.Handled = true;
            await DeleteSelectedPermanentlyAsync();
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Alt && effectiveKey == Key.Left)
        {
            await NavigateBackAsync();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Alt && effectiveKey == Key.Up)
        {
            await NavigateUpAsync();
            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) &&
                e.Key == Key.C)
            {
                CopyImage_Click(sender, e);
                e.Handled = true;
                return;
            }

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
                case Key.A when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift):
                    SelectImagesOnly_Click(sender, e);
                    e.Handled = true;
                    return;
                case Key.I when Keyboard.Modifiers == ModifierKeys.Control:
                    InvertSelection_Click(sender, e);
                    e.Handled = true;
                    return;
                case Key.A when Keyboard.Modifiers == ModifierKeys.Control:
                    SelectAll_Click(sender, e);
                    e.Handled = true;
                    return;
                case Key.C when Keyboard.Modifiers == ModifierKeys.Control:
                    Copy_Click(sender, e);
                    e.Handled = true;
                    return;
                case Key.X when Keyboard.Modifiers == ModifierKeys.Control:
                    Cut_Click(sender, e);
                    e.Handled = true;
                    return;
                case Key.V when Keyboard.Modifiers == ModifierKeys.Control:
                    Paste_Click(sender, e);
                    e.Handled = true;
                    return;
                case Key.F when Keyboard.Modifiers == ModifierKeys.Control:
                    FullscreenViewer_Click(sender, e);
                    e.Handled = true;
                    return;
            }
        }

        switch (e.Key)
        {
            case Key.Enter when Keyboard.Modifiers == ModifierKeys.None:
                if (KeyboardFocusGuard.IsMenuOrInteractiveControlFocused(
                        this,
                        e.OriginalSource as DependencyObject) ||
                    !KeyboardFocusGuard.IsBrowserNavigationFocused(
                        e.OriginalSource as DependencyObject))
                {
                    break;
                }

                if (IsFileListFocused())
                {
                    if (GetSelectedEntries().FirstOrDefault() is { } entry)
                    {
                        await OpenBrowserEntryAsync(entry);
                    }
                }
                else if (FolderTree.SelectedItem is FolderTreeNode folder)
                {
                    if (folder.IsComputer)
                    {
                        await NavigateToComputerAsync();
                    }
                    else if (folder.Path is { } path)
                    {
                        await NavigateToFolderAsync(path);
                    }
                }

                e.Handled = true;
                break;
            case Key.Back when Keyboard.Modifiers == ModifierKeys.None:
                await NavigateUpAsync();
                e.Handled = true;
                break;
            case Key.F2 when Keyboard.Modifiers == ModifierKeys.None:
                if (IsFileListFocused())
                {
                    if (GetSelectedFilePathsInCurrentSortOrder().Count >= 2)
                    {
                        await OpenBatchRenameAsync();
                    }
                    else
                    {
                        BeginNameEdit();
                    }

                    e.Handled = true;
                }

                break;
            case Key.Delete when Keyboard.Modifiers == ModifierKeys.None:
                Delete_Click(sender, e);
                e.Handled = true;
                break;
        }
    }

    private bool IsFileListFocused() => DetailsList.IsKeyboardFocusWithin || ThumbnailList.IsKeyboardFocusWithin;

    private bool IsInlineNameRenameActive() =>
        _browserEntries.Any(entry => entry.IsEditingName);

    private async Task NavigateBackAsync()
    {
        if (!_folderHistory.TryPop(out var previousLocation))
        {
            return;
        }

        if (previousLocation.Equals(ComputerPath, StringComparison.OrdinalIgnoreCase))
        {
            await NavigateToComputerAsync(recordHistory: false);
        }
        else
        {
            await NavigateToFolderAsync(previousLocation, recordHistory: false);
        }
    }

    private async Task NavigateUpAsync()
    {
        if (_isComputerView || _currentDirectory is null)
        {
            return;
        }

        var currentDirectory = _currentDirectory;
        if (IsPathRoot(currentDirectory))
        {
            await NavigateToComputerAsync(currentDirectory);
        }
        else if (Directory.GetParent(currentDirectory) is { } parent)
        {
            await NavigateToFolderAsync(parent.FullName, currentDirectory);
        }
        else
        {
            await NavigateToComputerAsync(currentDirectory);
        }
    }

    private void FileList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Home or Key.End && IsInlineNameRenameActive())
        {
            return;
        }

        if (sender is not ListBox list || list.Items.Count == 0 ||
            e.KeyboardDevice.Modifiers != ModifierKeys.None)
        {
            return;
        }

        var index = list.SelectedIndex;
        var target = e.Key switch
        {
            Key.Home => 0,
            Key.End => list.Items.Count - 1,
            Key.PageUp => Math.Max(0, index - GetVisiblePageSize(list)),
            Key.PageDown => Math.Min(list.Items.Count - 1, Math.Max(0, index) + GetVisiblePageSize(list)),
            // Native arrow navigation keeps WPF's keyboard focus and range-selection anchor in sync.
            _ => -1
        };

        if (target < 0)
        {
            return;
        }

        SelectSingleFileListItem(
            list, list.Items[target], Volatile.Read(ref _navigationVersion));
        e.Handled = true;
    }

    private void FileList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || e.Delta == 0)
        {
            return;
        }

        e.Handled = true;
        var now = Stopwatch.GetTimestamp();
        if (_lastViewModeWheelCycleTimestamp != 0 &&
            Stopwatch.GetElapsedTime(_lastViewModeWheelCycleTimestamp, now) < TimeSpan.FromMilliseconds(150))
        {
            return;
        }

        _lastViewModeWheelCycleTimestamp = now;
        CycleViewMode(e.Delta > 0 ? 1 : -1);
    }

    private void FileList_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is not ListBox list || !IsFileListFocused() ||
            Keyboard.FocusedElement is TextBox ||
            (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
        {
            return;
        }

        var characters = new string(e.Text.Where(char.IsLetterOrDigit).ToArray());
        if (characters.Length == 0)
        {
            return;
        }

        var hadActiveBuffer = _typeAheadResetTimer.IsEnabled;
        var repeatedCharacter = hadActiveBuffer &&
                                _typeAheadBuffer.Length == 1 &&
                                characters.Length == 1 &&
                                char.ToUpperInvariant(_typeAheadBuffer[0]) == char.ToUpperInvariant(characters[0]);
        if (!hadActiveBuffer)
        {
            _typeAheadBuffer = string.Empty;
        }

        if (!repeatedCharacter)
        {
            _typeAheadBuffer += characters;
        }

        _typeAheadResetTimer.Stop();
        _typeAheadResetTimer.Start();

        var candidates = list.Items.Cast<BrowserEntry>()
            .Where(entry => !entry.IsParentDirectory)
            .ToArray();
        if (candidates.Length > 0)
        {
            var matchDriveLetter = _isComputerView &&
                                   _typeAheadBuffer.Length == 1 &&
                                   candidates.Any(entry => entry.IsDrive &&
                                       entry.DriveLetter.StartsWith(_typeAheadBuffer,
                                           StringComparison.OrdinalIgnoreCase));
            var selectedIndex = Array.IndexOf(candidates, list.SelectedItem);
            var startIndex = repeatedCharacter ? (selectedIndex + 1 + candidates.Length) % candidates.Length : 0;
            for (var offset = 0; offset < candidates.Length; offset++)
            {
                var candidate = candidates[(startIndex + offset) % candidates.Length];
                var matches = matchDriveLetter
                    ? candidate.IsDrive && candidate.DriveLetter.StartsWith(
                        _typeAheadBuffer, StringComparison.OrdinalIgnoreCase)
                    : candidate.Name.StartsWith(_typeAheadBuffer, StringComparison.OrdinalIgnoreCase);
                if (!matches)
                {
                    continue;
                }

                SelectSingleFileListItem(
                    list, candidate, Volatile.Read(ref _navigationVersion));
                break;
            }
        }

        e.Handled = true;
    }

    private int GetVisiblePageSize(ListBox list)
    {
        var scrollViewer = FindVisualChild<ScrollViewer>(list);
        var firstItem = list.SelectedIndex >= 0 && list.SelectedIndex < list.Items.Count
            ? list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) as FrameworkElement
            : null;
        var itemHeight = firstItem?.ActualHeight ?? 0;
        var itemWidth = firstItem?.ActualWidth ?? 0;
        if (itemHeight <= 0)
        {
            itemHeight = GetItemContainerDimension(list, FrameworkElement.HeightProperty) ?? 24;
        }

        if (itemWidth <= 0)
        {
            itemWidth = GetItemContainerDimension(list, FrameworkElement.WidthProperty) ?? list.ActualWidth;
        }

        var visibleRows = Math.Max(1, (int)((scrollViewer?.ViewportHeight ?? list.ActualHeight) / itemHeight));
        var visibleColumns = ReferenceEquals(list, ThumbnailList) && itemWidth > 0
            ? Math.Max(1, (int)(list.ActualWidth / itemWidth))
            : 1;
        return visibleRows * visibleColumns;
    }

    private static double? GetItemContainerDimension(ListBox list, DependencyProperty property) =>
        list.ItemContainerStyle?.Setters
            .OfType<Setter>()
            .FirstOrDefault(setter => setter.Property == property)?.Value as double?;

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                return match;
            }

            if (FindVisualChild<T>(child) is { } descendant)
            {
                return descendant;
            }
        }

        return null;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private static T? FindVisualAncestor<T>(DependencyObject child)
        where T : DependencyObject
    {
        var current = VisualTreeHelper.GetParent(child);
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private async void PathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            try
            {
                await NavigateToPathAsync(PathBox.Text);
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException) when (_isClosing)
            {
            }
        }
    }

    private async void Back_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await NavigateBackAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException) when (_isClosing)
        {
        }
    }

    private async void UpOneLevel_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await NavigateUpAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException) when (_isClosing)
        {
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await RefreshFolderAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException) when (_isClosing)
        {
        }
    }

    private async Task RefreshFolderAsync(bool selectNextIfMissing = true)
        => await RefreshFolderAsync(selectNextIfMissing, null);

    private async Task RefreshFolderAsync(bool selectNextIfMissing, string? selectPathAfterRefresh)
    {
        _quickPreviewCache.Clear();
        if (_isComputerView)
        {
            var selectedDrive = GetSelectedEntries().FirstOrDefault(entry => entry.IsDrive)?.FullPath;
            await NavigateToComputerAsync(selectedDrive);
            return;
        }

        if (_currentDirectory is null)
        {
            return;
        }

        var selected = GetSelectedEntries().FirstOrDefault();
        var selectedIndex = selected is null ? -1 : GetNavigableEntryIndex(selected);
        var selectedPath = selectPathAfterRefresh ?? selected?.FullPath;
        var navigation = NavigateToFolderAsync(_currentDirectory);
        var navigationVersion = Volatile.Read(ref _navigationVersion);
        await navigation;
        if (!IsCurrentNavigation(navigationVersion))
        {
            return;
        }

        if (selectedPath is null)
        {
            return;
        }

        var refreshedSelection = _browserEntries.FirstOrDefault(entry =>
            entry.FullPath.Equals(selectedPath, StringComparison.OrdinalIgnoreCase));
        if (selectNextIfMissing && refreshedSelection is null && GetNavigableEntryCount() > 0)
        {
            refreshedSelection = _browserView.Cast<BrowserEntry>().Where(entry => !entry.IsParentDirectory)
                .ElementAtOrDefault(Math.Clamp(selectedIndex, 0, GetNavigableEntryCount() - 1));
        }

        if (refreshedSelection is not null)
        {
            SelectBrowserEntry(refreshedSelection, navigationVersion);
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
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                               NotifyFilters.LastWrite | NotifyFilters.Size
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
        _quickPreviewCache.Invalidate(e.FullPath);
        if (e.ChangeType == WatcherChangeTypes.Deleted && _imageSource.IsSupportedImage(e.FullPath))
        {
            _imageCache.Invalidate(e.FullPath);
        }

        QueueFolderRefresh(sender);
    }

    private void FolderWatcher_Renamed(object sender, RenamedEventArgs e)
    {
        _imageProperties.Invalidate(e.OldFullPath);
        _imageProperties.Invalidate(e.FullPath);
        _quickPreviewCache.Invalidate(e.OldFullPath);
        _quickPreviewCache.Invalidate(e.FullPath);
        if (_imageSource.IsSupportedImage(e.OldFullPath))
        {
            _imageCache.Invalidate(e.OldFullPath);
        }

        QueueFolderRefresh(sender);
    }

    private void FolderWatcher_Error(object sender, ErrorEventArgs e)
    {
        var navigationVersion = Volatile.Read(ref _navigationVersion);
        if (Dispatcher.HasShutdownStarted)
        {
            return;
        }

        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!IsCurrentNavigation(navigationVersion) || !ReferenceEquals(sender, _folderWatcher))
            {
                return;
            }

            SetStatusMessage($"Folder watcher error: {e.GetException().Message}");
            QueueFolderRefresh(sender);
        });
    }

    private void QueueFolderRefresh(object sender)
    {
        var navigationVersion = Volatile.Read(ref _navigationVersion);
        if (Dispatcher.HasShutdownStarted)
        {
            return;
        }

        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!IsCurrentNavigation(navigationVersion) || _isDeletingPermanently ||
                !ReferenceEquals(sender, _folderWatcher))
            {
                return;
            }

            _folderRefreshDebounceTimer.Stop();
            _folderRefreshDebounceTimer.Start();
        });
    }

    private async void FolderRefreshDebounceTimer_Tick(object? sender, EventArgs e)
    {
        try
        {
            _folderRefreshDebounceTimer.Stop();
            await RefreshFolderAsync(selectNextIfMissing: false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException) when (_isClosing)
        {
        }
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

    private void SelectImagesOnly_Click(object sender, RoutedEventArgs e)
    {
        var list = _thumbnailMode ? (ListBox)ThumbnailList : DetailsList;
        list.SelectedItems.Clear();
        foreach (var entry in list.Items.Cast<BrowserEntry>().Where(entry => entry.IsImage))
        {
            list.SelectedItems.Add(entry);
        }

        FocusFileList();
    }

    private void InvertSelection_Click(object sender, RoutedEventArgs e)
    {
        var list = _thumbnailMode ? (ListBox)ThumbnailList : DetailsList;
        var selected = list.SelectedItems.Cast<BrowserEntry>().ToHashSet();
        list.SelectedItems.Clear();
        foreach (var entry in list.Items.Cast<BrowserEntry>()
                     .Where(entry => !entry.IsParentDirectory && !selected.Contains(entry)))
        {
            list.SelectedItems.Add(entry);
        }

        FocusFileList();
    }

    private async void RecentFoldersMenuItem_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        RecentFoldersMenuItem.Items.Clear();
        try
        {
            await _recentFolders.LoadAsync();
            var folders = _recentFolders.Folders.Take(10).ToList();
            if (folders.Count == 0)
            {
                RecentFoldersMenuItem.Items.Add(new MenuItem
                {
                    Header = "(No recent folders)",
                    IsEnabled = false
                });
            }
            else
            {
                foreach (var folder in folders)
                {
                    var menuItem = new MenuItem
                    {
                        Header = folder,
                        Tag = folder,
                        ToolTip = folder
                    };
                    menuItem.Click += RecentFolder_Click;
                    RecentFoldersMenuItem.Items.Add(menuItem);
                }
            }

            RecentFoldersMenuItem.Items.Add(new Separator());
            var clearItem = new MenuItem
            {
                Header = "Clear Recent Folders",
                IsEnabled = folders.Count > 0
            };
            clearItem.Click += ClearRecentFolders_Click;
            RecentFoldersMenuItem.Items.Add(clearItem);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException)
        {
            ShowTransientStatus($"Could not load recent folders: {exception.Message}");
            RecentFoldersMenuItem.Items.Add(new MenuItem
            {
                Header = "(No recent folders)",
                IsEnabled = false
            });
        }
    }

    private async void RecentFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string folder })
        {
            return;
        }

        try
        {
            if (!await Task.Run(() => Directory.Exists(folder)))
            {
                await _recentFolders.RemoveAsync(folder);
                ShowTransientStatus($"The recent folder no longer exists: {folder}");
                return;
            }

            await NavigateToPathAsync(folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException)
        {
            ShowTransientStatus($"Could not open recent folder: {exception.Message}");
        }
        finally
        {
            FocusFileList();
        }
    }

    private async void ClearRecentFolders_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _recentFolders.ClearAsync();
            RecentFoldersMenuItem.Items.Clear();
            RecentFoldersMenuItem.Items.Add(new MenuItem
            {
                Header = "(No recent folders)",
                IsEnabled = false
            });
            RecentFoldersMenuItem.Items.Add(new Separator());
            RecentFoldersMenuItem.Items.Add(new MenuItem
            {
                Header = "Clear Recent Folders",
                IsEnabled = false
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException)
        {
            ShowTransientStatus($"Could not clear recent folders: {exception.Message}");
        }
    }

    private async Task AddRecentFolderAsync(string folder)
    {
        try
        {
            await _recentFolders.LoadAsync();
            await _recentFolders.AddAsync(folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException)
        {
            ShowTransientStatus($"Could not save recent folder: {exception.Message}");
        }
    }

    private void EditDescription_Click(object sender, RoutedEventArgs e)
    {
        BeginDescriptionEdit();
    }

    private bool BeginDescriptionEdit()
    {
        if (_browserViewMode != BrowserViewMode.Descriptions ||
            _isComputerView ||
            GetSelectedEntries() is not { Count: 1 } selected ||
            selected[0].IsParentDirectory ||
            selected[0].IsDrive)
        {
            return false;
        }

        var entry = selected[0];
        CancelInlineEditors();
        entry.DescriptionEditText = entry.Description;
        entry.IsEditingDescription = true;
        return true;
    }

    private bool BeginNameEdit()
    {
        if (_isComputerView ||
            GetSelectedEntries() is not { Count: 1 } selected ||
            selected[0].IsParentDirectory ||
            selected[0].IsDrive)
        {
            return false;
        }

        var entry = selected[0];
        CancelInlineEditors();
        entry.NameEditText = entry.Name;
        entry.IsEditingName = true;
        return true;
    }

    private void CancelInlineEditors()
    {
        foreach (var entry in _browserEntries.ToList())
        {
            entry.IsEditingDescription = false;
            entry.IsEditingName = false;
        }

        _suppressInitialExtensionWarningPath = null;
    }

    private void DescriptionCell_MouseLeftButtonDown(
        object sender,
        MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left ||
            sender is not FrameworkElement { DataContext: BrowserEntry entry } ||
            entry.IsEditingDescription ||
            entry.IsParentDirectory ||
            entry.IsDrive ||
            _browserViewMode != BrowserViewMode.Descriptions)
        {
            return;
        }

        DetailsList.SelectedItems.Clear();
        DetailsList.SelectedItems.Add(entry);
        BeginDescriptionEdit();
        e.Handled = true;
    }

    private void NameCell_MouseLeftButtonDown(
        object sender,
        MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left ||
            _thumbnailMode ||
            sender is not FrameworkElement { DataContext: BrowserEntry entry } ||
            entry.IsEditingName ||
            entry.IsParentDirectory ||
            entry.IsDrive)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (ReferenceEquals(_lastNameCellClickEntry, entry) &&
            DetailsList.SelectedItems.Contains(entry))
        {
            var elapsed = Stopwatch.GetElapsedTime(_lastNameCellClickTimestamp, now);
            if (elapsed >= TimeSpan.FromMilliseconds(500) &&
                elapsed <= TimeSpan.FromMilliseconds(2500) &&
                BeginNameEdit())
            {
                e.Handled = true;
                return;
            }
        }

        _lastNameCellClickEntry = entry;
        _lastNameCellClickTimestamp = now;
    }

    private void InlineEditor_IsVisibleChanged(
        object sender,
        DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox editor || e.NewValue is not true)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!editor.IsVisible)
            {
                return;
            }

            editor.Focus();
            Keyboard.Focus(editor);
            SelectInlineEditorText(editor);
        }));
    }

    private static void SelectInlineEditorText(TextBox editor)
    {
        if (editor.DataContext is BrowserEntry entry && entry.IsEditingName)
        {
            var extensionStart = entry.IsDirectory
                ? -1
                : editor.Text.Length - Path.GetExtension(editor.Text).Length;
            if (extensionStart > 0)
            {
                editor.Select(0, extensionStart);
                return;
            }
        }

        editor.SelectAll();
    }

    private void InlineDescriptionEditor_PreviewKeyDown(
        object sender,
        KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: BrowserEntry entry })
        {
            return;
        }

        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            CommitDescriptionEdit(entry, restoreFocus: true);
        }
        else if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            entry.IsEditingDescription = false;
            FocusFileList();
        }
    }

    private void InlineDescriptionEditor_LostKeyboardFocus(
        object sender,
        KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: BrowserEntry entry })
        {
            CommitDescriptionEdit(entry, restoreFocus: false);
        }
    }

    private void CommitDescriptionEdit(BrowserEntry entry, bool restoreFocus)
    {
        if (!entry.IsEditingDescription)
        {
            return;
        }

        try
        {
            DescriptIonService.SetDescription(entry.FullPath, entry.DescriptionEditText);
            entry.Description = entry.DescriptionEditText
                .Replace("\r", " ", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal)
                .Replace("\x04", string.Empty, StringComparison.Ordinal)
                .Trim();
            entry.IsEditingDescription = false;
            UpdateDescriptionStatus(
                GetSelectedEntries().FirstOrDefault(item =>
                    ReferenceEquals(item, entry)));
            if (restoreFocus)
            {
                FocusFileList();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or
                                           System.Security.SecurityException)
        {
            ShowError("Could not save description", exception);
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                FocusInlineEditor(entry)));
        }
    }

    private void InlineNameEditor_PreviewKeyDown(
        object sender,
        KeyEventArgs e)
    {
        if (sender is not TextBox
            {
                DataContext: BrowserEntry entry
            } editor)
        {
            return;
        }

        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _ = CommitNameEditAsync(entry);
        }
        else if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            entry.IsEditingName = false;
            _suppressInitialExtensionWarningPath = null;
            FocusFileList();
        }
        else if (e.Key == Key.Home && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            editor.Select(0, 0);
            editor.CaretIndex = 0;
        }
        else if (e.Key == Key.End && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            editor.Select(editor.Text.Length, 0);
            editor.CaretIndex = editor.Text.Length;
        }
        else if (e.Key == Key.Home &&
                 Keyboard.Modifiers == ModifierKeys.Shift)
        {
            e.Handled = true;
            System.Windows.Documents.EditingCommands.SelectToLineStart.Execute(null, editor);
        }
        else if (e.Key == Key.End &&
                 Keyboard.Modifiers == ModifierKeys.Shift)
        {
            e.Handled = true;
            System.Windows.Documents.EditingCommands.SelectToLineEnd.Execute(null, editor);
        }
    }

    private async void InlineNameEditor_LostKeyboardFocus(
        object sender,
        KeyboardFocusChangedEventArgs e)
    {
        if (sender is not TextBox { DataContext: BrowserEntry entry } ||
            !entry.IsEditingName)
        {
            return;
        }

        await CommitNameEditAsync(entry);
    }

    private async Task CommitNameEditAsync(BrowserEntry entry)
    {
        if (!entry.IsEditingName ||
            ReferenceEquals(_inlineNameCommitEntry, entry))
        {
            return;
        }

        var newName = entry.NameEditText;
        _inlineNameCommitEntry = entry;
        try
        {
            var validationError = FileRenameService.ValidateName(
                entry.FullPath,
                newName,
                entry.IsDirectory);
            if (validationError is not null)
            {
                ConfirmDialog.ShowError(this, "Could not rename the selected item", validationError);
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                    FocusInlineEditor(entry)));
                return;
            }

            if (newName.Equals(entry.Name, StringComparison.Ordinal))
            {
                entry.IsEditingName = false;
                _suppressInitialExtensionWarningPath = null;
                FocusFileList();
                return;
            }

            var suppressExtensionWarning =
                _suppressInitialExtensionWarningPath is not null &&
                entry.FullPath.Equals(
                    _suppressInitialExtensionWarningPath,
                    StringComparison.OrdinalIgnoreCase);
            var oldExtension = entry.IsDirectory ? string.Empty : Path.GetExtension(entry.Name);
            var newExtension = entry.IsDirectory ? string.Empty : Path.GetExtension(newName);
            if (!entry.IsDirectory &&
                !suppressExtensionWarning &&
                !oldExtension.Equals(newExtension, StringComparison.OrdinalIgnoreCase))
            {
                var dialog = new RenameExtensionDialog(oldExtension, newExtension) { Owner = this };
                if (dialog.ShowDialog() != true)
                {
                    _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                        FocusInlineEditor(entry)));
                    return;
                }
            }

            entry.IsEditingName = false;
            await RenameEntryAndRefreshAsync(entry, newName);
            _suppressInitialExtensionWarningPath = null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or
                                           System.Security.SecurityException)
        {
            entry.IsEditingName = true;
            ConfirmDialog.ShowError(
                this,
                "Could not rename the selected item",
                exception.Message);
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                FocusInlineEditor(entry)));
        }
        finally
        {
            _inlineNameCommitEntry = null;
        }
    }

    private void FocusInlineEditor(BrowserEntry entry)
    {
        if (!entry.IsEditingName && !entry.IsEditingDescription)
        {
            return;
        }

        var list = _thumbnailMode ? ThumbnailList : DetailsList;
        if (list.ItemContainerGenerator.ContainerFromItem(entry) is DependencyObject container)
        {
            var editor = FindVisualChildren<TextBox>(container)
                .FirstOrDefault(textBox =>
                        textBox.IsVisible &&
                        ReferenceEquals(textBox.DataContext, entry) &&
                        (entry.IsEditingName || entry.IsEditingDescription));
            if (editor is not null)
            {
                editor.Focus();
                SelectInlineEditorText(editor);
            }
        }
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        BeginNameEdit();
    }

    private async void BatchRename_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await OpenBatchRenameAsync();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or
                                           System.Security.SecurityException)
        {
            ConfirmDialog.ShowError(this, "Batch rename failed", exception.Message);
            FocusFileList();
        }
    }

    private async Task OpenBatchRenameAsync()
    {
        var directory = _currentDirectory;
        var sourcePaths = GetSelectedFilePathsInCurrentSortOrder();
        if (_isComputerView || directory is null || sourcePaths.Count == 0)
        {
            return;
        }

        var dialog = new BatchRenameDialog(directory, sourcePaths) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            FocusFileList();
            return;
        }

        var result = dialog.ExecutionResult;
        if (result is null)
        {
            FocusFileList();
            return;
        }

        foreach (var renamed in result.Renamed)
        {
            _imageCache.Invalidate(renamed.OldPath);
            _imageCache.Invalidate(renamed.NewPath);
            _imageProperties.Invalidate(renamed.OldPath);
            _imageProperties.Invalidate(renamed.NewPath);
            _quickPreviewCache.Invalidate(renamed.OldPath);
            _quickPreviewCache.Invalidate(renamed.NewPath);
        }

        _folderRefreshDebounceTimer.Stop();
        await RefreshFolderAsync(selectNextIfMissing: false);
        var list = _thumbnailMode ? ThumbnailList : DetailsList;
        list.SelectedItems.Clear();
        var renamedPaths = result.Renamed
            .Select(item => item.NewPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _browserView.Cast<BrowserEntry>())
        {
            if (renamedPaths.Contains(entry.FullPath))
            {
                list.SelectedItems.Add(entry);
            }
        }

        UpdateBrowserCommands();
        FocusFileList();
        if (result.Skipped.Count > 0 || result.DescriptionError is not null)
        {
            var lines = result.Skipped
                .Select(failure =>
                    $"{Path.GetFileName(failure.SourcePath)}: {failure.Reason}")
                .ToList();
            if (result.DescriptionError is not null)
            {
                lines.Add($"descript.ion: {result.DescriptionError}");
            }

            ConfirmDialog.ShowWarning(
                this,
                "Batch rename completed with skipped items",
                string.Join(Environment.NewLine, lines));
        }
    }

    private List<string> GetSelectedFilePathsInCurrentSortOrder()
    {
        var selectedPaths = GetSelectedEntries()
            .Where(entry => !entry.IsParentDirectory &&
                            !entry.IsDirectory &&
                            !entry.IsDrive)
            .Select(entry => entry.FullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _browserView
            .Cast<BrowserEntry>()
            .Where(entry => selectedPaths.Contains(entry.FullPath))
            .Select(entry => entry.FullPath)
            .ToList();
    }

    private async void NewFolder_Click(object sender, RoutedEventArgs e)
    {
        await CreateNewItemAsync(isDirectory: true);
    }

    private async void NewFile_Click(object sender, RoutedEventArgs e)
    {
        await CreateNewItemAsync(isDirectory: false);
    }

    private async Task CreateNewItemAsync(bool isDirectory)
    {
        var directory = _currentDirectory;
        if (_isComputerView || directory is null || !Directory.Exists(directory))
        {
            return;
        }

        try
        {
            var nameBase = isDirectory ? "New Folder" : "New Text Document";
            var extension = isDirectory ? string.Empty : ".txt";
            var candidateName = nameBase + extension;
            var index = 2;
            while (File.Exists(Path.Combine(directory, candidateName)) ||
                   Directory.Exists(Path.Combine(directory, candidateName)))
            {
                candidateName = $"{nameBase} ({index++}){extension}";
            }

            var validationError = FileRenameService.ValidateNewName(directory, candidateName);
            if (validationError is not null)
            {
                throw new IOException(validationError);
            }

            var target = Path.GetFullPath(Path.Combine(directory, candidateName));
            if (isDirectory)
            {
                Directory.CreateDirectory(target);
                _quickPreviewCache.InvalidateDirectory(target);
                await RefreshExpandedTreeChildrenAsync(directory);
            }
            else
            {
                using var stream = new FileStream(
                    target,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    1,
                    FileOptions.WriteThrough);
                _suppressInitialExtensionWarningPath = target;
            }

            _folderRefreshDebounceTimer.Stop();
            await RefreshFolderAsync(selectNextIfMissing: false, target);
            if (GetSelectedEntries().FirstOrDefault() is { } selected &&
                selected.FullPath.Equals(target, StringComparison.OrdinalIgnoreCase))
            {
                BeginNameEdit();
                if (!isDirectory)
                {
                    _suppressInitialExtensionWarningPath = target;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or
                                           System.Security.SecurityException)
        {
            ConfirmDialog.ShowError(
                this,
                isDirectory ? "Could not create folder" : "Could not create file",
                exception.Message);
        }
    }

    private async Task RenameEntryAndRefreshAsync(BrowserEntry selected, string newName)
    {
        var oldPath = selected.FullPath;
        var target = FileRenameService.Rename(
            oldPath, newName, selected.IsDirectory, _imageCache, _imageProperties);
        Exception? descriptionException = null;
        try
        {
            DescriptIonService.RenameEntry(oldPath, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or
                                           System.Security.SecurityException)
        {
            descriptionException = exception;
        }

        if (selected.IsDirectory)
        {
            _quickPreviewCache.InvalidateDirectory(oldPath);
            _quickPreviewCache.InvalidateDirectory(target);
        }
        else
        {
            _quickPreviewCache.Invalidate(oldPath);
            _quickPreviewCache.Invalidate(target);
        }

        _folderRefreshDebounceTimer.Stop();
        await RefreshFolderAsync(selectNextIfMissing: false, target);
        if (selected.IsDirectory)
        {
            await RefreshExpandedTreeChildrenAsync(_currentDirectory);
        }

        if (descriptionException is not null)
        {
            ShowError(
                "Description could not be renamed",
                descriptionException);
        }
    }

    private async Task RefreshExpandedTreeChildrenAsync(string? parentPath)
    {
        var root = _folderTreeNodes.ToList().FirstOrDefault(item => item.IsComputer);
        if (parentPath is null || root is null)
        {
            return;
        }

        var parentItem = FindFolderTreeNode(root, parentPath);
        if (parentItem is null || !parentItem.IsExpanded)
        {
            return;
        }

        parentItem.ChildrenLoaded = false;
        parentItem.Children.Clear();
        await LoadFolderChildrenAsync(parentItem);
    }

    private static FolderTreeNode? FindFolderTreeNode(FolderTreeNode item, string path)
    {
        if (item.Path is { } itemPath && AreTreePathsEqual(itemPath, path))
        {
            return item;
        }

        foreach (var child in item.Children.ToList())
        {
            if (FindFolderTreeNode(child, path) is { } match)
            {
                return match;
            }
        }

        return null;
    }

    private bool ContainsFolderTreeNode(FolderTreeNode target)
    {
        var pending = new Stack<FolderTreeNode>(_folderTreeNodes.ToList());
        while (pending.TryPop(out var item))
        {
            if (ReferenceEquals(item, target))
            {
                return true;
            }

            foreach (var child in item.Children.ToList())
            {
                pending.Push(child);
            }
        }

        return false;
    }

    private static bool IsPathRoot(string path)
    {
        var root = Path.GetPathRoot(path);
        return root is not null && AreTreePathsEqual(path, root);
    }

    private static bool IsUncShareRoot(string path)
    {
        if (!path.StartsWith(@"\\", StringComparison.Ordinal) ||
            Path.GetPathRoot(path) is not { } root ||
            !AreTreePathsEqual(path, root))
        {
            return false;
        }

        return path.Trim('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries).Length >= 2;
    }

    private static bool AreTreePathsEqual(string left, string right) =>
        left.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Equals(right.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_isComputerView || _currentDirectory is null)
        {
            return;
        }

        var selected = GetSelectedEntries().Where(entry => !entry.IsParentDirectory).ToList();
        if (selected.Count == 0)
        {
            return;
        }

        var dialog = new ConfirmDialog(
            "Delete items",
            $"Move {selected.Count} selected item(s) to the Recycle Bin?")
        {
            Owner = this
        };
        if (dialog.ShowDialog() != true)
        {
            FocusFileList();
            return;
        }

        var errors = new List<string>();
        foreach (var entry in selected)
        {
            try
            {
                if (entry.Kind == BrowserEntryKind.Directory)
                {
                    var imagePaths = GetImagesUnderDirectory(entry.FullPath, errors);
                    VisualBasicFileSystem.DeleteDirectory(entry.FullPath, VisualBasicUIOption.OnlyErrorDialogs,
                        VisualBasicRecycleOption.SendToRecycleBin);
                    _quickPreviewCache.InvalidateDirectory(entry.FullPath);
                    foreach (var imagePath in imagePaths)
                    {
                        _imageCache.Invalidate(imagePath);
                        _imageProperties.Invalidate(imagePath);
                    }
                    RemoveDescriptionAfterDelete(entry.FullPath, entry.Name, errors);
                }
                else
                {
                    VisualBasicFileSystem.DeleteFile(entry.FullPath, VisualBasicUIOption.OnlyErrorDialogs,
                        VisualBasicRecycleOption.SendToRecycleBin);
                    _quickPreviewCache.Invalidate(entry.FullPath);
                    _imageCache.Invalidate(entry.FullPath);
                    _imageProperties.Invalidate(entry.FullPath);
                    RemoveDescriptionAfterDelete(entry.FullPath, entry.Name, errors);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               ArgumentException or NotSupportedException or
                                               System.Security.SecurityException)
            {
                errors.Add($"{entry.Name}: {exception.Message}");
            }
        }

        await RefreshFolderAsync();
        if (errors.Count > 0)
        {
            ConfirmDialog.ShowError(this, "Some items could not be deleted or refreshed",
                string.Join(Environment.NewLine, errors));
        }
    }

    private async void DeletePermanently_Click(object sender, RoutedEventArgs e) =>
        await DeleteSelectedPermanentlyAsync();

    private async Task DeleteSelectedPermanentlyAsync()
    {
        if (_isComputerView || _currentDirectory is null || _isDeletingPermanently)
        {
            return;
        }

        var selected = GetSelectedEntries()
            .Where(entry => !entry.IsParentDirectory && !entry.IsDrive)
            .ToList();
        if (selected.Count == 0)
        {
            return;
        }

        var dialog = new ConfirmPermanentDeleteDialog(selected.Select(entry => entry.Name).ToArray())
        {
            Owner = this
        };
        if (dialog.ShowDialog() != true)
        {
            FocusFileList();
            return;
        }

        var nextSelectionIndex = GetNavigableEntryIndex(selected[0]);
        _isDeletingPermanently = true;
        var errors = new List<string>();
        var deletedDirectory = false;
        try
        {
            _folderRefreshDebounceTimer.Stop();
            foreach (var entry in selected)
            {
                try
                {
                    if (entry.Kind == BrowserEntryKind.Directory)
                    {
                        PermanentDeleteService.DeleteDirectory(entry.FullPath);
                        _quickPreviewCache.InvalidateDirectory(entry.FullPath);
                        _imageCache.InvalidateDirectory(entry.FullPath);
                        _imageProperties.InvalidateDirectory(entry.FullPath);
                        deletedDirectory = true;
                        RemoveDescriptionAfterDelete(entry.FullPath, entry.Name, errors);
                    }
                    else
                    {
                        PermanentDeleteService.DeleteFile(entry.FullPath);
                        _quickPreviewCache.Invalidate(entry.FullPath);
                        _imageCache.Invalidate(entry.FullPath);
                        _imageProperties.Invalidate(entry.FullPath);
                        RemoveDescriptionAfterDelete(entry.FullPath, entry.Name, errors);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                   ArgumentException or NotSupportedException or
                                                   System.Security.SecurityException or
                                                   System.ComponentModel.Win32Exception)
                {
                    errors.Add(
                        $"Could not permanently delete \"{entry.Name}\". It may be in use or you may not have permission.");
                }
            }

            _folderRefreshDebounceTimer.Stop();
            await RefreshFolderAsync(selectNextIfMissing: false);
            var nextSelection = _browserView.Cast<BrowserEntry>()
                .Where(entry => !entry.IsParentDirectory)
                .ElementAtOrDefault(Math.Clamp(nextSelectionIndex, 0, Math.Max(0, GetNavigableEntryCount() - 1)));
            SelectBrowserEntry(nextSelection);
            if (deletedDirectory)
            {
                await RefreshExpandedTreeChildrenAsync(_currentDirectory);
            }
        }
        finally
        {
            _isDeletingPermanently = false;
            FocusFileList();
        }

        if (errors.Count > 0)
        {
            ConfirmDialog.ShowError(this, "Some items could not be permanently deleted",
                string.Join(Environment.NewLine, errors));
            FocusFileList();
        }
    }

    private static void RemoveDescriptionAfterDelete(
        string path,
        string name,
        ICollection<string> errors)
    {
        try
        {
            DescriptIonService.RemoveEntry(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or
                                           System.Security.SecurityException)
        {
            errors.Add(
                $"\"{name}\" was deleted, but its description could not be removed: {exception.Message}");
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e) =>
        PutSelectedFilesOnClipboard(DragDropEffects.Copy);

    private async void CopyImage_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedEntries();
        if (_isComputerView || selected.Count != 1 ||
            selected[0].Kind != BrowserEntryKind.Image)
        {
            return;
        }

        var entry = selected[0].Image;
        if (entry is null)
        {
            return;
        }

        try
        {
            var image = await _imageCache.GetImageAsync(entry, CancellationToken.None);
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

    private async void CopyTo_Click(object sender, RoutedEventArgs e) =>
        await TransferSelectedAsync(FileTransferMode.Copy);

    private async void MoveTo_Click(object sender, RoutedEventArgs e) =>
        await TransferSelectedAsync(FileTransferMode.Move);

    private async Task TransferSelectedAsync(FileTransferMode mode)
    {
        if (_isComputerView || _currentDirectory is null)
        {
            return;
        }

        var selected = GetSelectedEntries()
            .Where(entry => !entry.IsParentDirectory && !entry.IsDrive)
            .ToList();
        if (selected.Count == 0)
        {
            return;
        }

        var firstIndex = GetNavigableEntryIndex(selected[0]);
        var recentFolders = new RecentFoldersService();
        await recentFolders.LoadAsync();
        var subtitle = selected.Count == 1 ? selected[0].Name : $"{selected.Count} items selected";
        var dialog = new CopyMoveDialog(mode, subtitle, recentFolders) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            FocusFileList();
            return;
        }

        var destination = dialog.DestinationFolder;
        var transferService = new FileTransferService(_imageCache, _imageProperties);
        var result = await transferService.TransferAsync(
            selected.Select(entry => entry.FullPath).ToArray(),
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

        if (result.TransferredCount > 0 || result.FailedCount > 0)
        {
            if (mode == FileTransferMode.Move)
            {
                foreach (var source in result.TransferredSourcePaths)
                {
                    var sourceEntry = selected.FirstOrDefault(entry =>
                        entry.FullPath.Equals(source, StringComparison.OrdinalIgnoreCase));
                    if (sourceEntry?.IsDirectory == true)
                    {
                        _quickPreviewCache.InvalidateDirectory(source);
                    }
                    else
                    {
                        _quickPreviewCache.Invalidate(source);
                    }
                }

                _quickPreviewCache.InvalidateDirectory(destination);
            }

            _folderRefreshDebounceTimer.Stop();
            await RefreshFolderAsync(selectNextIfMissing: false);

            var remainingSelection = selected.FirstOrDefault(entry =>
                !result.TransferredSourcePaths.Contains(entry.FullPath, StringComparer.OrdinalIgnoreCase) &&
                _browserEntries.Any(current =>
                    current.FullPath.Equals(entry.FullPath, StringComparison.OrdinalIgnoreCase)));
            var nextSelection = remainingSelection is null
                ? null
                : _browserEntries.First(entry =>
                    entry.FullPath.Equals(remainingSelection.FullPath, StringComparison.OrdinalIgnoreCase));
            if (nextSelection is null && mode == FileTransferMode.Move && GetNavigableEntryCount() > 0)
            {
                nextSelection = _browserView.Cast<BrowserEntry>()
                    .Where(entry => !entry.IsParentDirectory)
                    .ElementAtOrDefault(Math.Clamp(firstIndex, 0, GetNavigableEntryCount() - 1));
            }

            if (nextSelection is null)
            {
                nextSelection = _browserEntries.FirstOrDefault(entry =>
                    selected.Any(item => item.FullPath.Equals(entry.FullPath, StringComparison.OrdinalIgnoreCase)));
            }

            SelectBrowserEntry(nextSelection);
            if (selected.Any(entry => entry.IsDirectory))
            {
                await RefreshExpandedTreeChildrenAsync(_currentDirectory);
            }
        }

        if (result.TransferredCount > 0)
        {
            var action = mode == FileTransferMode.Copy ? "Copied" : "Moved";
            var itemText = result.TransferredCount == 1
                ? selected.First(entry =>
                    result.TransferredSourcePaths.Contains(entry.FullPath, StringComparer.OrdinalIgnoreCase)).Name
                : $"{result.TransferredCount} items";
            ShowTransientStatus($"{action} {itemText} to {destination}");
        }
        else if (result.SkippedCount > 0)
        {
            ShowTransientStatus(mode == FileTransferMode.Move
                ? "No items moved; the selected items were already in the destination or skipped."
                : "No items copied; existing destination items were skipped.");
        }
        else if (result.FailedCount > 0)
        {
            ShowTransientStatus("The transfer could not be completed.");
        }

        if (errors.Count > 0)
        {
            ConfirmDialog.ShowError(this, "Some items could not be transferred",
                string.Join(Environment.NewLine, errors));
        }

        FocusFileList();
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
        var targets = GetSelectedEntries()
            .Where(entry => !entry.IsParentDirectory && !entry.IsDrive)
            .Select(entry => entry.FullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (_isComputerView || targets.Count == 0)
        {
            return;
        }

        try
        {
            var dialog = new PropertiesDialog(
                targets,
                PropertiesTab.Timestamps,
                async result =>
                {
                    await RefreshAfterTimestampChangeAsync(targets);
                    ShowTimestampResult(result);
                    FocusFileList();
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

    private void Properties_Click(object sender, RoutedEventArgs e)
    {
        var targets = GetSelectedEntries()
            .Where(entry => !entry.IsParentDirectory && !entry.IsDrive)
            .Select(entry => entry.FullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (_isComputerView || targets.Count == 0)
        {
            return;
        }

        try
        {
            var dialog = new PropertiesDialog(
                targets,
                PropertiesTab.General,
                async result =>
                {
                    await RefreshAfterTimestampChangeAsync(targets);
                    ShowTimestampResult(result);
                    FocusFileList();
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

    private async Task RefreshAfterTimestampChangeAsync(IReadOnlyCollection<string> targetPaths)
    {
        if (_isComputerView || _currentDirectory is null)
        {
            return;
        }

        foreach (var targetPath in targetPaths)
        {
            _quickPreviewCache.Invalidate(targetPath);
        }

        await RefreshFolderAsync(selectNextIfMissing: false);
        var matchingEntries = _browserEntries
            .Where(entry => targetPaths.Contains(entry.FullPath, StringComparer.OrdinalIgnoreCase))
            .ToList();

        var list = _thumbnailMode ? ThumbnailList : DetailsList;
        list.SelectedItems.Clear();
        foreach (var entry in matchingEntries)
        {
            list.SelectedItems.Add(entry);
        }

        if (matchingEntries.Count == 1)
        {
            ScrollItemIntoViewWhenReady(
                list,
                matchingEntries[0],
                Volatile.Read(ref _navigationVersion));
        }
    }

    private void ShowTimestampResult(TimestampApplyResult result)
    {
        if (result.FailedCount > 0)
        {
            var skipped = result.SkippedNoExifCount > 0
                ? $" ({result.SkippedNoExifCount} skipped without EXIF Date Taken)"
                : string.Empty;
            ShowTransientStatus(
                $"Updated {result.UpdatedCount} item(s){skipped}; {result.FailedCount} failed");
        }
        else if (result.SkippedNoExifCount > 0)
        {
            ShowTransientStatus(
                $"Updated {result.UpdatedCount} item(s) ({result.SkippedNoExifCount} skipped without EXIF Date Taken)");
        }
        else
        {
            ShowTransientStatus(
                result.UpdatedCount == 1
                    ? "Timestamp updated"
                    : $"Updated timestamps on {result.UpdatedCount} item(s)");
        }
    }

    private void ClearWallpaper_Click(object sender, RoutedEventArgs e)
    {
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
        var selected = GetSelectedEntries();
        if (_isComputerView ||
            selected.Count != 1 ||
            selected[0].Kind != BrowserEntryKind.Image ||
            selected[0].Image is null ||
            !_imageSource.IsSupportedImage(selected[0].FullPath))
        {
            return;
        }

        try
        {
            await WallpaperService.SetWallpaperAsync(
                selected[0].FullPath,
                style,
                _imageCache);
            ShowTransientStatus($"Desktop wallpaper set ({style})");
        }
        catch (Exception exception)
        {
            ShowTransientStatus($"Could not set wallpaper: {exception.Message}");
        }
    }

    private void Cut_Click(object sender, RoutedEventArgs e) =>
        PutSelectedFilesOnClipboard(DragDropEffects.Move);

    private void PutSelectedFilesOnClipboard(DragDropEffects preferredDropEffect)
    {
        if (_isComputerView)
        {
            return;
        }

        var selected = GetSelectedEntries().Where(entry => !entry.IsParentDirectory).ToList();
        if (selected.Count == 0)
        {
            return;
        }

        var files = selected.Select(entry => entry.FullPath).ToArray();
        ImageClipboardService.CopyFiles(files, preferredDropEffect);
        var cut = preferredDropEffect == DragDropEffects.Move;
        SetStatusMessage(cut ? $"{selected.Count} item(s) cut" : $"{selected.Count} item(s) copied");
    }

    private async void Paste_Click(object sender, RoutedEventArgs e)
    {
        var destinationDirectory = _currentDirectory;
        var dataObject = Clipboard.GetDataObject();
        if (_isComputerView || destinationDirectory is null ||
            dataObject?.GetData(DataFormats.FileDrop) is not string[] files)
        {
            return;
        }

        var effectData = dataObject.GetData("Preferred DropEffect");
        var isCut = effectData is MemoryStream effectStream &&
                    effectStream.Length >= sizeof(int) &&
                    (DragDropEffects)BitConverter.ToInt32(effectStream.ToArray(), 0) == DragDropEffects.Move;
        var sources = files
            .Where(source => !string.IsNullOrWhiteSpace(source))
            .Select(source => source!)
            .ToArray();
        if (sources.Length != files.Length)
        {
            ConfirmDialog.ShowError(this, "Some files could not be pasted",
                "The clipboard contains an empty file path.");
        }

        if (sources.Length == 0)
        {
            return;
        }

        var transferService = new FileTransferService(_imageCache, _imageProperties);
        var mode = isCut ? FileTransferMode.Move : FileTransferMode.Copy;
        var result = await transferService.TransferAsync(
            sources,
            destinationDirectory,
            mode,
            FileConflictResolution.AutoRename);
        foreach (var source in result.TransferredSourcePaths)
        {
            if (Directory.Exists(source))
            {
                if (!isCut)
                {
                    continue;
                }

                _quickPreviewCache.InvalidateDirectory(source);
            }
            else if (isCut)
            {
                _quickPreviewCache.Invalidate(source);
            }
        }

        if (isCut && result.TransferredCount > 0)
        {
            Clipboard.Clear();
        }

        await RefreshFolderAsync();
        if (result.Errors.Count > 0)
        {
            ConfirmDialog.ShowError(this, "Some files could not be pasted",
                string.Join(Environment.NewLine, result.Errors));
        }
    }

    private List<string> GetImagesUnderDirectory(string directory, ICollection<string> errors)
    {
        var imagePaths = new List<string>();
        var pendingDirectories = new Stack<string>();
        pendingDirectories.Push(directory);
        while (pendingDirectories.TryPop(out var current))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(current))
                {
                    if (_imageSource.IsSupportedImage(file))
                    {
                        imagePaths.Add(file);
                    }
                }

                foreach (var child in Directory.EnumerateDirectories(current))
                {
                    try
                    {
                        if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                        {
                            pendingDirectories.Push(child);
                        }
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                       System.Security.SecurityException)
                    {
                        errors.Add($"{child}: {exception.Message}");
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               System.Security.SecurityException)
            {
                errors.Add($"{current}: {exception.Message}");
            }
        }

        return imagePaths;
    }

    private void DetailsView_Click(object sender, RoutedEventArgs e) =>
        SetBrowserViewMode(BrowserViewMode.Details);
    private void DescriptionsView_Click(object sender, RoutedEventArgs e) =>
        SetBrowserViewMode(BrowserViewMode.Descriptions);
    private void ThumbnailsView_Click(object sender, RoutedEventArgs e) =>
        SetBrowserViewMode(BrowserViewMode.Thumbnails);
    private void CycleViewMode_Click(object sender, RoutedEventArgs e) => CycleViewMode();

    private void CycleViewMode(int step = 1)
    {
        var modes = Enum.GetValues<BrowserViewMode>();
        if (modes.Length == 0)
        {
            return;
        }

        var currentIndex = Array.IndexOf(modes, _browserViewMode);
        if (currentIndex < 0)
        {
            currentIndex = 0;
        }

        var normalizedStep = step % modes.Length;
        var nextIndex = (currentIndex + normalizedStep + modes.Length) % modes.Length;
        SetBrowserViewMode(modes[nextIndex]);
    }

    private void SetBrowserViewMode(BrowserViewMode mode)
    {
        if (_settingsService.Current.BrowserViewMode == mode)
        {
            ApplyBrowserViewMode(mode);
            return;
        }

        try
        {
            var settings = _settingsService.Current.Clone();
            settings.BrowserViewMode = mode;
            _settingsService.Save(settings);
            ApplyBrowserViewMode(mode);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException or InvalidOperationException)
        {
            ShowTransientStatus($"Could not save the browser view mode: {exception.Message}");
        }
    }

    private void ApplyBrowserViewMode(BrowserViewMode mode)
    {
        var enabled = mode == BrowserViewMode.Thumbnails;
        var descriptionsEnabled = mode == BrowserViewMode.Descriptions;
        var descriptionColumnPresent = DetailsGridView.Columns.Contains(DescriptionColumn);
        UpdateViewMenuChecks(mode, descriptionsEnabled, enabled);
        if (_browserViewMode == mode &&
            DetailsList.Visibility == (enabled ? Visibility.Collapsed : Visibility.Visible) &&
            ThumbnailList.Visibility == (enabled ? Visibility.Visible : Visibility.Collapsed) &&
            descriptionColumnPresent == descriptionsEnabled)
        {
            return;
        }

        CancelInlineEditors();
        var source = _thumbnailMode ? ThumbnailList : DetailsList;
        var selected = GetSelectedEntries();
        var focusItem = source.SelectedItem;
        _browserViewMode = mode;
        _thumbnailMode = enabled;
        DetailsList.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ThumbnailList.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (descriptionsEnabled && !descriptionColumnPresent)
        {
            DetailsGridView.Columns.Insert(
                Math.Max(0, DetailsGridView.Columns.Count - 1),
                DescriptionColumn);
        }
        else if (!descriptionsEnabled && descriptionColumnPresent)
        {
            DetailsGridView.Columns.Remove(DescriptionColumn);
        }

        DetailsViewButton.Tag = mode == BrowserViewMode.Details ? "Active" : null;
        DescriptionsViewButton.Tag = descriptionsEnabled ? "Active" : null;
        ThumbnailViewButton.Tag = enabled ? "Active" : null;
        var target = enabled ? ThumbnailList : DetailsList;
        _syncingSelection = true;
        try
        {
            target.SelectedItems.Clear();
            foreach (var entry in selected)
            {
                target.SelectedItems.Add(entry);
            }
        }
        finally
        {
            _syncingSelection = false;
        }

        CancelThumbnailLoad();
        if (enabled && _images.Count > 0)
        {
            StartThumbnailLoad(_images.ToArray(), Volatile.Read(ref _navigationVersion));
        }

        FocusFileList(focusItem: focusItem);
        UpdateBrowserCommands();
    }

    private void UpdateViewMenuChecks(BrowserViewMode mode, bool descriptionsEnabled, bool thumbnailsEnabled)
    {
        var detailsEnabled = mode == BrowserViewMode.Details;
        DetailsViewMenuItem.IsChecked = detailsEnabled;
        DescriptionsViewMenuItem.IsChecked = descriptionsEnabled;
        ThumbnailsViewMenuItem.IsChecked = thumbnailsEnabled;
        DetailsDetailsViewContextMenuItem.IsChecked = detailsEnabled;
        DetailsDescriptionsViewContextMenuItem.IsChecked = descriptionsEnabled;
        DetailsThumbnailsViewContextMenuItem.IsChecked = thumbnailsEnabled;
        ThumbnailDetailsViewContextMenuItem.IsChecked = detailsEnabled;
        ThumbnailDescriptionsViewContextMenuItem.IsChecked = descriptionsEnabled;
        ThumbnailThumbnailsViewContextMenuItem.IsChecked = thumbnailsEnabled;
    }

    private bool HasVisibleOwnedWindow() =>
        OwnedWindows.Cast<Window>().Any(window => window.IsVisible);

    private async void OpenImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open image",
            Filter = "Supported images|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.ico|All files|*.*"
        };
        if (dialog.ShowDialog(this) == true)
        {
            if (!_imageSource.IsSupportedImage(dialog.FileName))
            {
                SetStatusMessage($"Unsupported image format: {Path.GetExtension(dialog.FileName)}");
                return;
            }

            var parentDirectory = Path.GetDirectoryName(dialog.FileName);
            if (string.IsNullOrWhiteSpace(parentDirectory))
            {
                SetStatusMessage($"Cannot open image: {dialog.FileName}");
                return;
            }

            await NavigateToFolderFromOpenDialogAsync(parentDirectory, dialog.FileName);
            OpenViewer(dialog.FileName);
        }
    }

    private async void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Multiselect = false,
            Title = "Select folder"
        };
        if (_currentDirectory is not null && Directory.Exists(_currentDirectory))
        {
            dialog.InitialDirectory = _currentDirectory;
        }

        if (dialog.ShowDialog(this) == true)
        {
            await NavigateToFolderFromOpenDialogAsync(dialog.FolderName);
        }
    }

    private async Task NavigateToFolderFromOpenDialogAsync(
        string folderPath,
        string? selectPathAfterNavigation = null)
    {
        await Dispatcher.Yield(DispatcherPriority.Loaded);
        await NavigateToFolderAsync(folderPath, selectPathAfterNavigation);
    }

    private void FullscreenViewer_Click(object sender, RoutedEventArgs e) => OpenViewer(fullscreen: true);

    private void ToggleWindowState_Click(object sender, RoutedEventArgs e)
    {
        ToggleWindowState();
        FocusFileList();
    }

    private void ToggleWindowState()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Slideshow_Click(object sender, RoutedEventArgs e) => StartSlideshow();

    private void StartSlideshow(bool startFromSelection = true)
    {
        if (_isComputerView || _images.Count == 0)
        {
            return;
        }

        var selectedImage = startFromSelection ? GetSelectedImages().FirstOrDefault() : null;
        OpenViewer(selectedImage?.FullPath ?? _images[0].FullPath, startSlideshow: true);
    }

    private void SlideshowSettings_Click(object sender, RoutedEventArgs e)
    {
        ShowOptions(OptionsTab.Slideshow);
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
        var viewer = new ViewerWindow(
            _images.ToArray(), index, _imageCache, _imageProperties, fullscreen: false,
            imageDeletedCallback: SyncAfterViewerImageDeletedAsync);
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

    private void UpdateImageCommands(ImageEntry? selected)
    {
        var enabled = selected is not null;
        PreviousButton.IsEnabled = enabled;
        NextButton.IsEnabled = enabled;
        ZoomInButton.IsEnabled = enabled;
        ZoomOutButton.IsEnabled = enabled;
        FitButton.IsEnabled = enabled;
        ActualSizeButton.IsEnabled = enabled;
        MaximizeBrowserButton.IsEnabled = true;
        FullscreenViewerMenuItem.IsEnabled = enabled;
        UpdateRotationCommands(selected);
        UpdateWallpaperCommands();
    }

    private void UpdateWallpaperCommands()
    {
        var selected = GetSelectedEntries();
        var styleEnabled =
            !_isComputerView &&
            selected.Count == 1 &&
            selected[0].IsImage &&
            _imageSource.IsSupportedImage(selected[0].FullPath);

        SetWallpaperSubmenu.IsEnabled = styleEnabled;
        SetWallpaperContextMenuItem.IsEnabled = styleEnabled;
        SetWallpaperThumbnailContextMenuItem.IsEnabled = styleEnabled;
        WallpaperFillMenuItem.IsEnabled = styleEnabled;
        WallpaperFitMenuItem.IsEnabled = styleEnabled;
        WallpaperStretchMenuItem.IsEnabled = styleEnabled;
        WallpaperTileMenuItem.IsEnabled = styleEnabled;
        WallpaperCenterMenuItem.IsEnabled = styleEnabled;

        WallpaperFillContextMenuItem.IsEnabled = styleEnabled;
        WallpaperFitContextMenuItem.IsEnabled = styleEnabled;
        WallpaperStretchContextMenuItem.IsEnabled = styleEnabled;
        WallpaperTileContextMenuItem.IsEnabled = styleEnabled;
        WallpaperCenterContextMenuItem.IsEnabled = styleEnabled;

        WallpaperFillThumbnailContextMenuItem.IsEnabled = styleEnabled;
        WallpaperFitThumbnailContextMenuItem.IsEnabled = styleEnabled;
        WallpaperStretchThumbnailContextMenuItem.IsEnabled = styleEnabled;
        WallpaperTileThumbnailContextMenuItem.IsEnabled = styleEnabled;
        WallpaperCenterThumbnailContextMenuItem.IsEnabled = styleEnabled;
    }

    private void FileList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not Selector selector)
        {
            UpdateWallpaperCommands();
            return;
        }

        var position = Mouse.GetPosition(selector);
        var hit = VisualTreeHelper.HitTest(selector, position);
        DependencyObject? current = hit?.VisualHit;
        object? item = null;

        while (current is not null && !ReferenceEquals(current, selector))
        {
            if (selector is ListView &&
                current is ListViewItem listViewItem)
            {
                item = listViewItem.DataContext;
                break;
            }

            if (selector is ListBox &&
                current is ListBoxItem listBoxItem)
            {
                item = listBoxItem.DataContext;
                break;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        if (item is null &&
            Mouse.RightButton != MouseButtonState.Pressed &&
            selector.SelectedItem is BrowserEntry keyboardSelectedItem)
        {
            item = keyboardSelectedItem;
        }

        if (item is BrowserEntry browserEntry)
        {
            if (selector is ListView listView)
            {
                if (!listView.SelectedItems.Contains(browserEntry))
                {
                    listView.SelectedItems.Clear();
                    listView.SelectedItems.Add(browserEntry);
                }
            }
            else if (selector is ListBox listBox)
            {
                if (!listBox.SelectedItems.Contains(browserEntry))
                {
                    listBox.SelectedItems.Clear();
                    listBox.SelectedItems.Add(browserEntry);
                }
            }
        }
        else
        {
            if (selector is ListView listView)
            {
                listView.SelectedItems.Clear();
            }
            else if (selector is ListBox listBox)
            {
                listBox.SelectedItems.Clear();
            }
        }

        SetFileListContextMenuVisibility(
            selector.ContextMenu,
            item is BrowserEntry);
        UpdateWallpaperCommands();
        UpdateBrowserCommands();
    }

    private static void SetFileListContextMenuVisibility(
        ContextMenu? contextMenu,
        bool openedOnItem)
    {
        if (contextMenu is null)
        {
            return;
        }

        foreach (var element in contextMenu.Items.OfType<FrameworkElement>())
        {
            if (element.Tag is not string tag)
            {
                continue;
            }

            var visible = tag switch
            {
                "ItemOnly" => openedOnItem,
                "BackgroundOnly" => !openedOnItem,
                "ItemOrBackground" => true,
                _ => true
            };
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void UpdateBrowserCommands()
    {
        var selected = GetSelectedEntries();
        var hasMutableSelection = !_isComputerView &&
                                  selected.Any(entry => !entry.IsParentDirectory && !entry.IsDrive);
        var canChangeTimestamp = !_isComputerView &&
                                 selected.Any(entry => !entry.IsParentDirectory && !entry.IsDrive);
        var canCopyImage = !_isComputerView &&
                           selected.Count == 1 &&
                           selected[0].Kind == BrowserEntryKind.Image &&
                           selected[0].Image is not null;
        var canRename = !_isComputerView && selected.Count == 1 &&
                        !selected[0].IsParentDirectory && !selected[0].IsDrive;
        var selectedFileCount = selected.Count(entry =>
            !entry.IsParentDirectory &&
            !entry.IsDirectory &&
            !entry.IsDrive);
        var canBatchRename = !_isComputerView && selectedFileCount > 0;
        var canPaste = CanPasteIntoCurrentDirectory();
        var canCreateItem = CanWriteToCurrentDirectory();
        NewFolderMenuItem.IsEnabled = canCreateItem;
        NewFileMenuItem.IsEnabled = canCreateItem;
        RenameMenuItem.IsEnabled = !_isComputerView && selected.Count == 1 &&
                                   !selected[0].IsParentDirectory && !selected[0].IsDrive;
        BatchRenameMenuItem.IsEnabled = canBatchRename;
        var canEditDescription = _browserViewMode == BrowserViewMode.Descriptions &&
                                 !_isComputerView &&
                                 selected.Count == 1 &&
                                 !selected[0].IsParentDirectory &&
                                 !selected[0].IsDrive;
        EditDescriptionMenuItem.IsEnabled = canEditDescription;
        EditDescriptionContextMenuItem.IsEnabled = canEditDescription;
        DeleteMenuItem.IsEnabled = hasMutableSelection;
        DeletePermanentlyMenuItem.IsEnabled = hasMutableSelection;
        DeleteButton.IsEnabled = hasMutableSelection;
        CopyMenuItem.IsEnabled = hasMutableSelection;
        CopyToMenuItem.IsEnabled = hasMutableSelection;
        MoveToMenuItem.IsEnabled = hasMutableSelection;
        CopyToContextMenuItem.IsEnabled = hasMutableSelection;
        MoveToContextMenuItem.IsEnabled = hasMutableSelection;
        CopyToThumbnailContextMenuItem.IsEnabled = hasMutableSelection;
        MoveToThumbnailContextMenuItem.IsEnabled = hasMutableSelection;
        CopyImageMenuItem.IsEnabled = canCopyImage;
        CopyImageButton.IsEnabled = canCopyImage;
        CopyImageContextMenuItem.IsEnabled = canCopyImage;
        CopyImageThumbnailContextMenuItem.IsEnabled = canCopyImage;
        CutMenuItem.IsEnabled = hasMutableSelection;
        PasteMenuItem.IsEnabled = canPaste;
        OpenDetailsContextMenuItem.IsEnabled = selected.Count == 1;
        OpenThumbnailContextMenuItem.IsEnabled = selected.Count == 1;
        CutDetailsContextMenuItem.IsEnabled = hasMutableSelection;
        CutThumbnailContextMenuItem.IsEnabled = hasMutableSelection;
        CopyFileDetailsContextMenuItem.IsEnabled = hasMutableSelection;
        CopyFileThumbnailContextMenuItem.IsEnabled = hasMutableSelection;
        CopyImageContextMenuItem.Visibility = canCopyImage ? Visibility.Visible : Visibility.Collapsed;
        CopyImageThumbnailContextMenuItem.Visibility = canCopyImage ? Visibility.Visible : Visibility.Collapsed;
        PasteDetailsContextMenuItem.IsEnabled = canPaste;
        PasteThumbnailContextMenuItem.IsEnabled = canPaste;
        NewFolderDetailsContextMenuItem.IsEnabled = canCreateItem;
        NewFolderThumbnailContextMenuItem.IsEnabled = canCreateItem;
        NewFileDetailsContextMenuItem.IsEnabled = canCreateItem;
        NewFileThumbnailContextMenuItem.IsEnabled = canCreateItem;
        RenameDetailsContextMenuItem.IsEnabled = canRename;
        RenameThumbnailContextMenuItem.IsEnabled = canRename;
        var showBatchContextMenu = !_isComputerView && selectedFileCount >= 2;
        BatchRenameDetailsContextMenuItem.IsEnabled = showBatchContextMenu;
        BatchRenameThumbnailContextMenuItem.IsEnabled = showBatchContextMenu;
        BatchRenameDetailsContextMenuItem.Visibility = showBatchContextMenu
            ? Visibility.Visible
            : Visibility.Collapsed;
        BatchRenameThumbnailContextMenuItem.Visibility = showBatchContextMenu
            ? Visibility.Visible
            : Visibility.Collapsed;
        DeleteDetailsContextMenuItem.IsEnabled = hasMutableSelection;
        DeleteThumbnailContextMenuItem.IsEnabled = hasMutableSelection;
        RefreshDetailsContextMenuItem.IsEnabled = !_isComputerView && _currentDirectory is not null;
        RefreshThumbnailContextMenuItem.IsEnabled = !_isComputerView && _currentDirectory is not null;
        BackButton.IsEnabled = _folderHistory.Count > 0;
        UpButton.IsEnabled = !_isComputerView && _currentDirectory is not null;
        ChangeTimestampMenuItem.IsEnabled = canChangeTimestamp;
        ChangeTimestampContextMenuItem.IsEnabled = canChangeTimestamp;
        ChangeTimestampThumbnailContextMenuItem.IsEnabled = canChangeTimestamp;
        PropertiesMenuItem.IsEnabled = canChangeTimestamp;
        PropertiesContextMenuItem.IsEnabled = canChangeTimestamp;
        PropertiesThumbnailContextMenuItem.IsEnabled = canChangeTimestamp;
        var hasSingleShellTarget = !_isComputerView &&
                                   selected.Count == 1 &&
                                   !selected[0].IsParentDirectory &&
                                   !selected[0].IsDrive;
        var canOpenInEditor = hasSingleShellTarget &&
                              selected[0].Kind == BrowserEntryKind.Image &&
                              selected[0].Image is not null;
        ShellMenuItem.IsEnabled = hasSingleShellTarget;
        ShellContextMenuItem.IsEnabled = hasSingleShellTarget;
        ShellThumbnailContextMenuItem.IsEnabled = hasSingleShellTarget;
        ShowInExplorerMenuItem.IsEnabled = hasSingleShellTarget;
        ShowInExplorerContextMenuItem.IsEnabled = hasSingleShellTarget;
        ShowInExplorerThumbnailContextMenuItem.IsEnabled = hasSingleShellTarget;
        ExternalEditorMenuItem.IsEnabled = canOpenInEditor;
        ExternalEditorContextMenuItem.IsEnabled = canOpenInEditor;
        ExternalEditorThumbnailContextMenuItem.IsEnabled = canOpenInEditor;
        OpenWithDefaultMenuItem.IsEnabled = hasSingleShellTarget;
        OpenWithDefaultContextMenuItem.IsEnabled = hasSingleShellTarget;
        OpenWithDefaultThumbnailContextMenuItem.IsEnabled = hasSingleShellTarget;
        WindowsPropertiesMenuItem.IsEnabled = hasSingleShellTarget;
        WindowsPropertiesContextMenuItem.IsEnabled = hasSingleShellTarget;
        WindowsPropertiesThumbnailContextMenuItem.IsEnabled = hasSingleShellTarget;
    }

    private bool CanPasteIntoCurrentDirectory()
    {
        if (!CanWriteToCurrentDirectory())
        {
            return false;
        }

        try
        {
            return Clipboard.ContainsFileDropList();
        }
        catch (COMException)
        {
            return false;
        }
    }

    private bool CanWriteToCurrentDirectory()
    {
        var directory = _currentDirectory;
        if (_isComputerView || directory is null || !Directory.Exists(directory))
        {
            return false;
        }

        const uint desiredAccess = 0x00000006;
        const uint shareMode = 0x00000007;
        const uint openExisting = 3;
        const uint backupSemantics = 0x02000000;
        var handle = CreateFile(
            directory,
            desiredAccess,
            shareMode,
            IntPtr.Zero,
            openExisting,
            backupSemantics,
            IntPtr.Zero);
        if (handle == new IntPtr(-1))
        {
            return false;
        }

        try
        {
            return true;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    private void RecordFolderHistory(string destination)
    {
        var currentLocation = _isComputerView ? ComputerPath : _currentDirectory;
        if (currentLocation is not null &&
            !currentLocation.Equals(destination, StringComparison.OrdinalIgnoreCase))
        {
            _folderHistory.Push(currentLocation);
        }

        BackButton.IsEnabled = _folderHistory.Count > 0;
    }

    private void UpdateSlideshowCommands()
    {
        var enabled = !_isComputerView && _images.Count > 0;
        SlideshowButton.IsEnabled = enabled;
        SlideshowMenuItem.IsEnabled = enabled;
    }

    private async void RefreshSavedImage(string path)
    {
        var navigationVersion = Volatile.Read(ref _navigationVersion);
        var entry = _images.FirstOrDefault(image =>
            image.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            return;
        }

        try
        {
            var thumbnail = await Task.Run(() => ImageDecodeService.Decode(entry.FullPath, 120));
            if (!IsCurrentNavigation(navigationVersion) || !_images.Contains(entry))
            {
                return;
            }

            entry.Thumbnail = thumbnail;
            var selected = GetSelectedImages().FirstOrDefault();
            if (selected is not null &&
                selected.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase))
            {
                LoadQuickPreview(entry);
            }
        }
        catch (OperationCanceledException) when (!IsCurrentNavigation(navigationVersion))
        {
        }
        catch (ObjectDisposedException) when (_isClosing || !IsCurrentNavigation(navigationVersion))
        {
        }
        catch (Exception exception)
        {
            if (IsCurrentNavigation(navigationVersion))
            {
                SetStatusMessage($"Could not refresh {entry.Name}: {exception.Message}");
            }
        }
    }

    private void StartImagePropertiesScan(long navigationVersion)
    {
        CancelImagePropertiesScan();
        if (_images.Count == 0 || Dispatcher.HasShutdownStarted ||
            !IsCurrentNavigation(navigationVersion))
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        _imagePropertiesCancellation = cancellation;
        var token = cancellation.Token;
        _ = LoadImagePropertiesAsync(_images.ToArray(), cancellation, token, navigationVersion);
    }

    private async Task LoadImagePropertiesAsync(
        ImageEntry[] entries,
        CancellationTokenSource cancellation,
        CancellationToken token,
        long navigationVersion)
    {
        var updates = new ConcurrentQueue<(ImageEntry Entry, string Properties)>();
        var unavailableCount = 0;
        try
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background, token);
            var nextIndex = -1;
            var producer = Task.WhenAll(
                Enumerable.Range(0, Math.Min(4, entries.Length))
                .Select(_ => Task.Run(() =>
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
                        var properties = _imageProperties.GetProperties(entry.FullPath, 0, token);
                        token.ThrowIfCancellationRequested();
                        updates.Enqueue((entry, properties));
                    }
                }, token)));

            while (!token.IsCancellationRequested)
            {
                await Task.Delay(50, token);
                var batch = new List<(ImageEntry Entry, string Properties)>(64);
                while (batch.Count < 64 &&
                       updates.TryDequeue(out var update))
                {
                    batch.Add(update);
                }

                if (!IsCurrentNavigation(navigationVersion) ||
                    !ReferenceEquals(_imagePropertiesCancellation, cancellation))
                {
                    return;
                }

                foreach (var update in batch)
                {
                    update.Entry.ImageProperties = update.Properties;
                    if (GetSelectedEntries() is { Count: 1 } selected &&
                        ReferenceEquals(selected[0].Image, update.Entry) &&
                        selected[0].ImageDimensions.Length > 0)
                    {
                        SetSingleImageSelectionSummary(update.Entry, selected[0].ImageDimensions);
                    }

                    if (string.IsNullOrEmpty(update.Properties))
                    {
                        unavailableCount++;
                    }
                }

                if (producer.IsCompleted && updates.IsEmpty)
                {
                    await producer;
                    if (unavailableCount > 0)
                    {
                        SetStatusMessage(
                            $"Image properties unavailable for {unavailableCount} item(s)");
                    }

                    return;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested ||
                                                 !IsCurrentNavigation(navigationVersion))
        {
        }
        catch (ObjectDisposedException) when (_isClosing || token.IsCancellationRequested ||
                                              !IsCurrentNavigation(navigationVersion))
        {
        }
        catch (Exception exception)
        {
            if (!Dispatcher.HasShutdownStarted && IsCurrentNavigation(navigationVersion) &&
                !token.IsCancellationRequested)
            {
                SetStatusMessage($"Could not load image properties: {exception.Message}");
            }
        }
        finally
        {
            CompleteCancellationSource(ref _imagePropertiesCancellation, cancellation);
        }
    }

    private void CancelImagePropertiesScan()
    {
        var cancellation = _imagePropertiesCancellation;
        _imagePropertiesCancellation = null;
        CancelWithoutDisposing(cancellation);
    }

    private void ImageCache_ImageInvalidated(object? sender, ImageInvalidatedEventArgs e)
    {
        _quickPreviewCache.Invalidate(e.Path);
        _imageProperties.Invalidate(e.Path);
        var navigationVersion = Volatile.Read(ref _navigationVersion);
        if (!Dispatcher.CheckAccess())
        {
            if (!Dispatcher.HasShutdownStarted)
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                    UpdateInvalidatedImageEntry(e.Path, navigationVersion)));
            }

            return;
        }

        UpdateInvalidatedImageEntry(e.Path, navigationVersion);
    }

    private void UpdateInvalidatedImageEntry(string path, long navigationVersion)
    {
        if (!IsCurrentNavigation(navigationVersion))
        {
            return;
        }

        var entry = _images.FirstOrDefault(image =>
            image.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (entry is not null)
        {
            entry.ImageProperties = string.Empty;
            StartImagePropertiesScan(navigationVersion);
        }

        if (File.Exists(path))
        {
            RefreshSavedImage(path);
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void KeyboardShortcuts_Click(object sender, RoutedEventArgs e) => ShowKeyboardShortcuts();

    private void ReportIssue_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(
                "https://github.com/marcelxl/VibeSee/issues/new/choose")
            {
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            ConfirmDialog.ShowError(
                this,
                "Could not open the VibeSee issue page",
                $"VibeSee could not open the default browser: {exception.Message}");
        }

        FocusFileList();
    }

    private void ShowKeyboardShortcuts()
    {
        var dialog = new KeyboardShortcutsDialog(KeyboardShortcutContext.Browser) { Owner = this };
        dialog.ShowDialog();
        FocusFileList();
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AboutWindow { Owner = this };
        dialog.ShowDialog();
        FocusFileList();
    }

    private void Options_Click(object sender, RoutedEventArgs e) => ShowOptions();

    private void ThemeMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } ||
            !Enum.TryParse<AppThemeMode>(tag, out var mode))
        {
            return;
        }

        TrySaveTheme(mode);
        UpdateThemeMenuChecks();
    }

    private async void ShowHiddenAndSystemFiles_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await ToggleHiddenAndSystemFilesAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException) when (_isClosing)
        {
        }
    }

    private async Task ToggleHiddenAndSystemFilesAsync()
    {
        var settings = _settingsService.Current.Clone();
        settings.ShowHiddenAndSystemFiles = !settings.ShowHiddenAndSystemFiles;
        _showHiddenAndSystemFiles = settings.ShowHiddenAndSystemFiles;
        ShowHiddenAndSystemFilesMenuItem.IsChecked = settings.ShowHiddenAndSystemFiles;
        try
        {
            _settingsService.Save(settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException or InvalidOperationException)
        {
            _showHiddenAndSystemFiles = _settingsService.Current.ShowHiddenAndSystemFiles;
            ShowHiddenAndSystemFilesMenuItem.IsChecked = _showHiddenAndSystemFiles;
            ShowError("Options", new IOException($"Could not save the setting: {exception.Message}", exception));
            return;
        }

        await RefreshHiddenFileVisibilityAsync();
    }

    private async Task RefreshHiddenFileVisibilityAsync()
    {
        await RefreshFolderAsync();
        await PopulateDriveTreeAsync();
        if (_currentDirectory is not null)
        {
            await SyncFolderTreeToPath(_currentDirectory);
        }

        FocusFileList();
    }

    private void TrySaveTheme(AppThemeMode mode)
    {
        try
        {
            var settings = _settingsService.Current.Clone();
            settings.ThemeMode = mode;
            _settingsService.Save(settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException or InvalidOperationException)
        {
            ShowError("Options", new IOException($"Could not save the theme: {exception.Message}", exception));
        }
    }

    private void ShowOptions(OptionsTab initialTab = OptionsTab.General)
    {
        var canStartSlideshow = !_isComputerView && _images.Count > 0;
        var dialog = new OptionsDialog(initialTab, canStartSlideshow) { Owner = this };
        dialog.ShowDialog();
        if (dialog.StartSlideshowRequested)
        {
            StartSlideshow();
        }
        else
        {
            FocusFileList();
        }
    }

    private void ShowInExplorer_Click(object sender, RoutedEventArgs e) => ShowInExplorer();

    private void ShowInExplorer()
    {
        if (GetSingleShellTarget() is { } path)
        {
            RunShellAction(() => ShellService.ShowInFileExplorer(path));
        }
    }

    private void OpenInExternalEditor_Click(object sender, RoutedEventArgs e) =>
        OpenSelectedInExternalEditor();

    private void OpenSelectedInExternalEditor()
    {
        if (GetSingleShellTarget(requireImage: true) is not { } path)
        {
            return;
        }

        RunShellAction(() =>
        {
            var status = ShellService.OpenInExternalEditor(path, _settingsService.Current);
            if (status == ShellOperationStatus.Started)
            {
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
        if (GetSingleShellTarget() is { } path)
        {
            RunShellAction(() => ShellService.OpenWithDefaultApp(path));
        }
    }

    private void WindowsProperties_Click(object sender, RoutedEventArgs e)
    {
        if (GetSingleShellTarget() is { } path)
        {
            RunShellAction(() =>
                ShellService.ShowWindowsProperties(path, new WindowInteropHelper(this).Handle));
        }
    }

    private string? GetSingleShellTarget(bool requireImage = false)
    {
        var selected = GetSelectedEntries();
        if (_isComputerView ||
            selected.Count != 1 ||
            selected[0].IsParentDirectory ||
            selected[0].IsDrive ||
            requireImage &&
            (selected[0].Kind != BrowserEntryKind.Image || selected[0].Image is null))
        {
            return null;
        }

        return selected[0].FullPath;
    }

    private void RunShellAction(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            ShowTransientStatus(exception.Message);
            FocusFileList();
        }
    }

    private async void SettingsService_SettingsChanged(object? sender, AppSettingsChangedEventArgs e)
    {
        ApplyBrowserViewMode(e.Settings.BrowserViewMode);
        UpdateBrowserCommands();
        UpdateThemeMenuChecks(e.Settings.ThemeMode);
        ShowHiddenAndSystemFilesMenuItem.IsChecked = e.Settings.ShowHiddenAndSystemFiles;
        if (_showHiddenAndSystemFiles != e.Settings.ShowHiddenAndSystemFiles)
        {
            _showHiddenAndSystemFiles = e.Settings.ShowHiddenAndSystemFiles;
            try
            {
                await RefreshHiddenFileVisibilityAsync();
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException) when (_isClosing)
            {
            }
        }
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

    private void SetStatusMessage(string message)
    {
        _statusResetTimer.Stop();
        StatusMessage.Text = message;
    }

    private void ShowTransientStatus(string message)
    {
        if (!_statusResetTimer.IsEnabled)
        {
            _statusBeforeTransient = StatusMessage.Text;
        }

        _statusResetTimer.Stop();
        StatusMessage.Text = message;
        _statusResetTimer.Start();
    }

    private void StatusResetTimer_Tick(object? sender, EventArgs e)
    {
        _statusResetTimer.Stop();
        StatusMessage.Text = _statusBeforeTransient;
    }

    private void ShowError(string title, Exception exception) =>
        ConfirmDialog.ShowError(this, title, exception.Message);

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        _isClosing = true;
        Interlocked.Increment(ref _navigationVersion);
        Interlocked.Increment(ref _sortVersion);
        CancelThumbnailLoad();
        var folderLoadCancellation = _folderLoadCancellation;
        _folderLoadCancellation = null;
        CancelWithoutDisposing(folderLoadCancellation);
        CancelQuickPreviewLoad();
        CancelImagePropertiesScan();
        if (_settingsSaved)
        {
            return;
        }

        var settings = _settingsService.Current.Clone();
        if (settings.RememberWindowBounds)
        {
            settings.MainWindowBounds = AppSettingsService.CaptureWindowBounds(this);
        }

        if (!_isComputerView && !string.IsNullOrWhiteSpace(_currentDirectory))
        {
            settings.LastVisitedFolder = _currentDirectory;
        }

        try
        {
            _settingsService.Save(settings);
            _settingsSaved = true;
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

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _isClosing = true;
        Interlocked.Increment(ref _navigationVersion);
        Interlocked.Increment(ref _folderTreeVersion);
        Interlocked.Increment(ref _sortVersion);
        DisposeFolderWatcher();
        _typeAheadResetTimer.Stop();
        _statusResetTimer.Stop();
        CancelThumbnailLoad();
        var folderLoadCancellation = _folderLoadCancellation;
        _folderLoadCancellation = null;
        CancelWithoutDisposing(folderLoadCancellation);
        CancelQuickPreviewLoad();
        CancelImagePropertiesScan();
        _quickPreviewCache.Clear();
        _settingsService.SettingsChanged -= SettingsService_SettingsChanged;
    }
}
