using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VibeSee.Services;

namespace VibeSee;

public enum PropertiesTab
{
    General,
    ExifMetadata,
    Timestamps
}

public partial class PropertiesDialog : Window
{
    private readonly IReadOnlyList<string> _targets;
    private readonly Func<TimestampApplyResult, Task>? _updatedCallback;
    private readonly ImagePropertiesService _imageProperties = new();
    private readonly ExifMetadataService _exifMetadata = new();
    private readonly HashSet<string> _supportedImageExtensions =
    [
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".ico"
    ];
    private bool _isInitialized;
    private DateTime? _singleExifDateTaken;
    private CancellationTokenSource? _metadataCancellation;
    private ExifMetadataResult? _metadataResult;
    private bool _metadataLoaded;

    public PropertiesDialog(
        IReadOnlyList<string> targets,
        PropertiesTab initialTab = PropertiesTab.General,
        Func<TimestampApplyResult, Task>? updatedCallback = null)
    {
        InitializeComponent();
        _targets = targets.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _updatedCallback = updatedCallback;

        RefreshGeneralTab();
        InitializeTimestampTab();
        ConfigureMetadataTab();

        PropertiesTabs.SelectedItem = initialTab switch
        {
            PropertiesTab.ExifMetadata when ExifMetadataTab.IsEnabled => ExifMetadataTab,
            PropertiesTab.Timestamps => TimestampsTab,
            _ => GeneralTab
        };
        Closed += PropertiesDialog_Closed;
        _isInitialized = true;
        ValidateTimestampInputs();
        if (ReferenceEquals(PropertiesTabs.SelectedItem, ExifMetadataTab))
        {
            _ = LoadMetadataAsync();
        }
    }

    private void ConfigureMetadataTab()
    {
        ExifMetadataTab.IsEnabled = _targets.Count == 1 &&
                                    File.Exists(_targets[0]) &&
                                    _supportedImageExtensions.Contains(
                                        Path.GetExtension(_targets[0]).ToLowerInvariant());
    }

    private void PropertiesDialog_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!ReferenceEquals(PropertiesTabs.SelectedItem, ExifMetadataTab) ||
            Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down:
                ExifScrollViewer.ScrollToVerticalOffset(Math.Min(
                    ExifScrollViewer.ScrollableHeight,
                    ExifScrollViewer.VerticalOffset + 32));
                e.Handled = true;
                break;
            case Key.Up:
                ExifScrollViewer.ScrollToVerticalOffset(Math.Max(
                    0,
                    ExifScrollViewer.VerticalOffset - 32));
                e.Handled = true;
                break;
            case Key.PageDown:
                ExifScrollViewer.PageDown();
                e.Handled = true;
                break;
            case Key.PageUp:
                ExifScrollViewer.PageUp();
                e.Handled = true;
                break;
            case Key.Home when Keyboard.FocusedElement is not TextBox:
                ExifScrollViewer.ScrollToHome();
                e.Handled = true;
                break;
            case Key.End when Keyboard.FocusedElement is not TextBox:
                ExifScrollViewer.ScrollToEnd();
                e.Handled = true;
                break;
        }
    }

    private void RefreshGeneralTab()
    {
        if (_targets.Count == 0)
        {
            ContextText.Text = "No items selected";
            GeneralName.Text = "No items selected";
            GeneralDetails.Text = "Not available";
            return;
        }

        if (_targets.Count == 1)
        {
            var path = _targets[0];
            var name = Path.GetFileName(path.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar));
            ContextText.Text = name;
            GeneralName.Text = name;
            GeneralIcon.Source = Directory.Exists(path)
                ? ShellIconService.GetFolderIcon()
                : ShellIconService.GetFileIcon(Path.GetExtension(path));

            if (Directory.Exists(path))
            {
                GeneralDetails.Text =
                    $"Type: Folder\n" +
                    $"Location: {Path.GetDirectoryName(path)}\n" +
                    $"Size: {FormatDirectorySize(path)}\n" +
                    $"Created: {FormatTimestamp(Directory.GetCreationTime(path))}\n" +
                    $"Modified: {FormatTimestamp(Directory.GetLastWriteTime(path))}\n" +
                    $"Accessed: {FormatTimestamp(Directory.GetLastAccessTime(path))}";
            }
            else
            {
                var info = new FileInfo(path);
                var exifAvailable = TimestampService.TryReadExifDateTaken(path, out var exifDateTaken);
                _singleExifDateTaken = exifAvailable ? exifDateTaken : null;

                var extension = Path.GetExtension(path);
                var type = GetFileTypeName(extension);
                var isSupportedImage = _supportedImageExtensions.Contains(extension.ToLowerInvariant());
                var exifText = exifAvailable
                    ? FormatTimestamp(exifDateTaken)
                    : "Not available";
                var imageText = isSupportedImage
                    ? $"\nImage Properties: {GetImageProperties(path)}"
                    : string.Empty;

                GeneralDetails.Text =
                    $"Type: {type}\n" +
                    $"Location: {info.DirectoryName}\n" +
                    $"File Size: {FormatBytes(info.Length)} ({info.Length:N0} bytes)\n" +
                    $"Created: {FormatTimestamp(info.CreationTime)}\n" +
                    $"Modified: {FormatTimestamp(info.LastWriteTime)}\n" +
                    $"Accessed: {FormatTimestamp(info.LastAccessTime)}\n" +
                    $"EXIF Date Taken: {exifText}" +
                    imageText;
            }

            return;
        }

        var imageCount = 0;
        var folderCount = 0;
        var fileCount = 0;
        long totalSize = 0;
        var exifCount = 0;
        string? parentLocation = null;

        foreach (var path in _targets)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    folderCount++;
                }
                else if (File.Exists(path))
                {
                    var info = new FileInfo(path);
                    totalSize += info.Length;
                    var extension = Path.GetExtension(path).ToLowerInvariant();
                    if (_supportedImageExtensions.Contains(extension))
                    {
                        imageCount++;
                        if (TimestampService.TryReadExifDateTaken(path, out _))
                        {
                            exifCount++;
                        }
                    }
                    else
                    {
                        fileCount++;
                    }
                }

                var location = Directory.Exists(path)
                    ? Path.GetDirectoryName(path)
                    : Path.GetDirectoryName(path);
                if (parentLocation is null)
                {
                    parentLocation = location;
                }
            }
            catch (Exception)
            {
            }
        }

        ContextText.Text = $"{_targets.Count} items selected";
        GeneralName.Text = $"{_targets.Count} items selected";
        GeneralIcon.Source = ShellIconService.GetComputerIcon();
        GeneralDetails.Text =
            $"{_targets.Count} items selected ({imageCount} images, {fileCount} files, {folderCount} folders)\n" +
            $"Total File Size: {FormatBytes(totalSize)} ({totalSize:N0} bytes)\n" +
            $"Location: {parentLocation ?? "Multiple locations"}\n" +
            $"EXIF Date Taken available for {exifCount} image(s)";
    }

    private void InitializeTimestampTab()
    {
        if (_targets.Count == 1)
        {
            var path = _targets[0];
            if (Directory.Exists(path))
            {
                var initial = Directory.GetLastWriteTime(path);
                SpecificDate.SelectedDate = initial.Date;
                SpecificTime.Text = initial.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                ExifRadio.IsEnabled = false;
                ExifNote.Text = "EXIF Date Taken is not available for folders";
            }
            else
            {
                var initial = File.GetLastWriteTime(path);
                SpecificDate.SelectedDate = initial.Date;
                SpecificTime.Text = initial.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

                if (_singleExifDateTaken is { } exifDateTaken)
                {
                    ExifRadio.IsEnabled = true;
                    ExifNote.Text = $"EXIF Date Taken: {FormatTimestamp(exifDateTaken)}";
                }
                else
                {
                    ExifRadio.IsEnabled = false;
                    ExifNote.Text = "EXIF Date Taken is not available for this file";
                }
            }
        }
        else
        {
            var now = DateTime.Now;
            SpecificDate.SelectedDate = now.Date;
            SpecificTime.Text = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            ExifRadio.IsEnabled = true;

            var exifCount = 0;
            foreach (var path in _targets)
            {
                if (File.Exists(path) &&
                    _supportedImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()) &&
                    TimestampService.TryReadExifDateTaken(path, out _))
                {
                    exifCount++;
                }
            }

            ExifNote.Text = exifCount == 0
                ? "No selected images have an EXIF Date Taken; non-images and missing metadata will be skipped"
                : $"{exifCount} selected image(s) have EXIF Date Taken; non-images and missing metadata will be skipped";
        }
    }

    private async void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateTimestampInputs() ||
            GetTimestampOptions() is not { } options)
        {
            return;
        }

        ApplyButton.IsEnabled = false;
        try
        {
            var result = await Task.Run(() =>
                TimestampService.ApplyTimestamps(_targets, options));

            RefreshGeneralTab();
            ApplyFeedbackText.Text = FormatTimestampResult(result);
            ApplyFeedbackText.Visibility = Visibility.Visible;
            if (_updatedCallback is not null)
            {
                await _updatedCallback(result);
            }
        }
        catch (Exception exception)
        {
            ApplyFeedbackText.Text = $"Could not apply timestamps: {exception.Message}";
            ApplyFeedbackText.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
            ApplyFeedbackText.Visibility = Visibility.Visible;
        }
        finally
        {
            ValidateTimestampInputs();
        }
    }

    private TimestampApplyOptions? GetTimestampOptions()
    {
        var changeModified = ModifiedCheck.IsChecked == true;
        var changeCreated = CreatedCheck.IsChecked == true;
        var changeAccessed = AccessedCheck.IsChecked == true;

        if (SpecificRadio.IsChecked == true)
        {
            if (SpecificDate.SelectedDate is not { } date ||
                !TryParseTime(SpecificTime.Text, out var time))
            {
                return null;
            }

            var specific = new DateTime(
                date.Year, date.Month, date.Day,
                time.Hours, time.Minutes, time.Seconds,
                DateTimeKind.Local);
            return new TimestampApplyOptions(
                TimestampMode.Specific, specific, null,
                changeModified, changeCreated, changeAccessed);
        }

        if (ShiftRadio.IsChecked == true &&
            TryParseOffset(DaysText.Text, out var days) &&
            TryParseOffset(HoursText.Text, out var hours) &&
            TryParseOffset(MinutesText.Text, out var minutes) &&
            TryParseOffset(SecondsText.Text, out var seconds))
        {
            try
            {
                var shift = new TimeSpan(days, hours, minutes, seconds);
                if (ShiftDirection.SelectedIndex == 1)
                {
                    shift = shift.Negate();
                }

                return new TimestampApplyOptions(
                    TimestampMode.Shift, null, shift,
                    changeModified, changeCreated, changeAccessed);
            }
            catch (OverflowException)
            {
                return null;
            }
        }

        if (ExifRadio.IsChecked == true)
        {
            return new TimestampApplyOptions(
                TimestampMode.Exif, null, null,
                changeModified, changeCreated, changeAccessed);
        }

        return null;
    }

    private bool ValidateTimestampInputs()
    {
        if (!_isInitialized)
        {
            return false;
        }

        var error = string.Empty;
        if (ModifiedCheck.IsChecked != true &&
            CreatedCheck.IsChecked != true &&
            AccessedCheck.IsChecked != true)
        {
            error = "Select at least one timestamp to change.";
        }
        else if (SpecificRadio.IsChecked == true)
        {
            if (SpecificDate.SelectedDate is not { } date)
            {
                error = "Select a valid date.";
            }
            else if (date.Year is < 1601 or > 9999)
            {
                error = "The date must be between the years 1601 and 9999.";
            }
            else if (!TryParseTime(SpecificTime.Text, out _))
            {
                error = "Enter a valid time in HH:mm:ss format.";
            }
        }
        else if (ShiftRadio.IsChecked == true &&
                 (!TryParseOffset(DaysText.Text, out _) ||
                  !TryParseOffset(HoursText.Text, out _) ||
                  !TryParseOffset(MinutesText.Text, out _) ||
                  !TryParseOffset(SecondsText.Text, out _)))
        {
            error = "Days, hours, minutes, and seconds must be non-negative integers.";
        }
        else if (ExifRadio.IsChecked == true &&
                 _targets.Count == 1 &&
                 _singleExifDateTaken is null)
        {
            error = "EXIF Date Taken is not available for this item.";
        }

        ValidationText.Text = error;
        ValidationText.Visibility = string.IsNullOrEmpty(error)
            ? Visibility.Collapsed
            : Visibility.Visible;
        ApplyButton.IsEnabled = string.IsNullOrEmpty(error);
        return string.IsNullOrEmpty(error);
    }

    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        SpecificPanel.IsEnabled = SpecificRadio.IsChecked == true;
        ShiftPanel.IsEnabled = ShiftRadio.IsChecked == true;
        ValidateTimestampInputs();
    }

    private void SpecificDate_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitialized)
        {
            ValidateTimestampInputs();
        }
    }

    private void SpecificTime_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitialized)
        {
            ValidateTimestampInputs();
        }
    }

    private void Now_Click(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        var now = DateTime.Now;
        SpecificDate.SelectedDate = now.Date;
        SpecificTime.Text = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private void OffsetChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitialized)
        {
            ValidateTimestampInputs();
        }
    }

    private void TimestampSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitialized)
        {
            ValidateTimestampInputs();
        }
    }

    private async void PropertiesTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || !ReferenceEquals(PropertiesTabs.SelectedItem, ExifMetadataTab))
        {
            return;
        }

        ExifScrollViewer.ScrollToTop();
        await LoadMetadataAsync();
    }

    private async Task LoadMetadataAsync()
    {
        ExifScrollViewer.ScrollToTop();
        if (_metadataLoaded || !ExifMetadataTab.IsEnabled)
        {
            return;
        }

        _metadataCancellation?.Cancel();
        _metadataCancellation?.Dispose();
        _metadataCancellation = new CancellationTokenSource();
        var cancellation = _metadataCancellation.Token;
        MetadataStatus.Visibility = Visibility.Visible;
        MetadataGroups.Visibility = Visibility.Collapsed;
        MetadataNote.Visibility = Visibility.Collapsed;
        CopyAllMetadataButton.IsEnabled = false;

        try
        {
            var path = _targets[0];
            var result = await Task.Run(() => _exifMetadata.Read(path, cancellation), cancellation);
            cancellation.ThrowIfCancellationRequested();

            _metadataResult = result;
            _metadataLoaded = true;
            MetadataGroups.ItemsSource = result.Groups;
            MetadataGroups.Visibility = Visibility.Visible;
            MetadataStatus.Visibility = Visibility.Collapsed;
            ExifScrollViewer.ScrollToTop();
            CopyAllMetadataButton.IsEnabled = result.Groups.Count > 0;
            if (!result.HasCameraMetadata)
            {
                MetadataNote.Text = "No EXIF camera metadata found in this file.";
                MetadataNote.Visibility = Visibility.Visible;
            }

            var gpsVisibility = result.HasGpsCoordinates
                ? Visibility.Visible
                : Visibility.Collapsed;
            CopyCoordinatesButton.Visibility = gpsVisibility;
            OpenInMapsButton.Visibility = gpsVisibility;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or InvalidOperationException or
                                           NotSupportedException)
        {
            MetadataStatus.Text = $"Could not read image metadata: {exception.Message}";
        }
    }

    private void CopyMetadataValue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string value })
        {
            TryCopyMetadataText(value);
        }
    }

    private void CopyAllMetadata_Click(object sender, RoutedEventArgs e)
    {
        if (_metadataResult is not { } result)
        {
            return;
        }

        var text = string.Join(
            Environment.NewLine,
            result.Groups.SelectMany(group =>
                group.Entries.Select(entry => $"{group.Category} / {entry.Property}: {entry.Value}")));
        TryCopyMetadataText(text);
    }

    private void CopyCoordinates_Click(object sender, RoutedEventArgs e)
    {
        if (_metadataResult is not { HasGpsCoordinates: true } result)
        {
            return;
        }

        TryCopyMetadataText(
            $"{result.Latitude!.Value.ToString("0.00000000", CultureInfo.InvariantCulture)}, " +
            $"{result.Longitude!.Value.ToString("0.00000000", CultureInfo.InvariantCulture)}");
    }

    private void OpenInMaps_Click(object sender, RoutedEventArgs e)
    {
        if (_metadataResult is not { HasGpsCoordinates: true } result)
        {
            return;
        }

        var latitude = result.Latitude!.Value.ToString("0.########", CultureInfo.InvariantCulture);
        var longitude = result.Longitude!.Value.ToString("0.########", CultureInfo.InvariantCulture);
        try
        {
            Process.Start(new ProcessStartInfo(
                $"https://www.openstreetmap.org/?mlat={latitude}&mlon={longitude}#map=15/{latitude}/{longitude}")
            {
                UseShellExecute = true
            });
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or
                                           ArgumentException or NotSupportedException)
        {
            MetadataCopyFeedback.Text = $"Could not open maps: {exception.Message}";
            MetadataCopyFeedback.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
            MetadataCopyFeedback.Visibility = Visibility.Visible;
        }
    }

    private void TryCopyMetadataText(string text)
    {
        try
        {
            Clipboard.SetText(text);
            MetadataCopyFeedback.Text = "Copied to clipboard";
            MetadataCopyFeedback.Foreground = new SolidColorBrush(Color.FromRgb(22, 101, 52));
            MetadataCopyFeedback.Visibility = Visibility.Visible;
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or
                                           ArgumentException)
        {
            MetadataCopyFeedback.Text = $"Could not copy metadata: {exception.Message}";
            MetadataCopyFeedback.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
            MetadataCopyFeedback.Visibility = Visibility.Visible;
        }
    }

    private void PropertiesDialog_Closed(object? sender, EventArgs e)
    {
        _metadataCancellation?.Cancel();
        _metadataCancellation?.Dispose();
        _metadataCancellation = null;
    }

    private static bool TryParseTime(string text, out TimeSpan time)
    {
        time = default;
        if (!DateTime.TryParseExact(
                   text.Trim(),
                   "HH:mm:ss",
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.None,
                   out var parsed))
        {
            return false;
        }

        time = parsed.TimeOfDay;
        return time >= TimeSpan.Zero;
    }

    private static bool TryParseOffset(string text, out int value) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
        value >= 0;

    private static string FormatTimestamp(DateTime value) =>
        value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.#} {units[unit]}";
    }

    private static string FormatDirectorySize(string path)
    {
        try
        {
            var size = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Sum(file => 
                {
                    try { return new FileInfo(file).Length; }
                    catch (Exception) { return 0L; }
                });
            return FormatBytes(size);
        }
        catch (Exception)
        {
            return "Not available";
        }
    }

    private string GetImageProperties(string path)
    {
        try
        {
            var properties = _imageProperties.GetProperties(path);
            return string.IsNullOrWhiteSpace(properties) ? "Not available" : properties;
        }
        catch (Exception)
        {
            return "Not available";
        }
    }

    private static string GetFileTypeName(string extension)
    {
        return extension.ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "JPEG Image",
            ".png" => "PNG Image",
            ".bmp" => "Bitmap Image",
            ".gif" => "GIF Image",
            ".tif" or ".tiff" => "TIFF Image",
            ".webp" => "WebP Image",
            ".ico" => "Icon Image",
            _ => string.IsNullOrWhiteSpace(extension) ? "File" : $"File ({extension.TrimStart('.')})"
        };
    }

    private static string FormatTimestampResult(TimestampApplyResult result)
    {
        if (result.UpdatedCount == 0 && result.FailedCount == 0)
        {
            return result.SkippedNoExifCount > 0
                ? $"Updated 0 items ({result.SkippedNoExifCount} skipped without EXIF Date Taken)"
                : "No timestamps updated";
        }

        var skipped = result.SkippedNoExifCount > 0
            ? $" ({result.SkippedNoExifCount} skipped without EXIF Date Taken)"
            : string.Empty;
        var failed = result.FailedCount > 0
            ? $"; {result.FailedCount} failed"
            : string.Empty;
        return $"Updated {result.UpdatedCount} item(s){skipped}{failed}";
    }
}
