using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using VibeSee.Services;

namespace VibeSee;

public partial class BatchRenameDialog : Window
{
    private readonly string _directory;
    private readonly IReadOnlyList<string> _sourcePaths;
    private readonly CancellationTokenSource _dateCancellation = new();
    private readonly Dictionary<string, DateTime> _transformationDates =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ObservableCollection<BatchRenamePreviewRow> _previewRows = [];
    private List<BatchRenamePreviewItem> _latestItems = [];
    private ListSortDirection? _currentNameSortDirection;
    private bool _isInitialized;
    private bool _isUpdatingDigits;
    private bool _datesLoaded;
    private bool _isExecuting;
    private string? _folderError;
    private string? _inputError;
    private string? _dateLoadError;

    public BatchRenameDialog(
        string directory,
        IReadOnlyList<string> sourcePaths)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(sourcePaths);
        if (sourcePaths.Count == 0)
        {
            throw new ArgumentException("At least one file is required.", nameof(sourcePaths));
        }

        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        _directory = Path.GetFullPath(directory);
        _sourcePaths = sourcePaths
            .Select(Path.GetFullPath)
            .ToArray();
        foreach (var path in _sourcePaths)
        {
            _transformationDates[path] = File.GetLastWriteTime(path);
        }

        ContextText.Text = $"Rename {_sourcePaths.Count} selected files in {_directory}";
        PreviewList.ItemsSource = _previewRows;
        _isInitialized = true;
        RecomputePreview();
        Loaded += BatchRenameDialog_Loaded;
        Closing += BatchRenameDialog_Closing;
        Closed += BatchRenameDialog_Closed;
    }

    public BatchRenameExecutionResult? ExecutionResult { get; private set; }

    private async void BatchRenameDialog_Loaded(object sender, RoutedEventArgs e)
    {
        TemplateTextBox.Focus();
        Keyboard.Focus(TemplateTextBox);
        TemplateTextBox.CaretIndex = TemplateTextBox.Text.Length;
        try
        {
            var dates = await BatchRenameService.ReadTransformationDatesAsync(
                _sourcePaths,
                _dateCancellation.Token);
            if (_dateCancellation.IsCancellationRequested)
            {
                return;
            }

            foreach (var pair in dates)
            {
                _transformationDates[pair.Key] = pair.Value;
            }

            _datesLoaded = true;
            RecomputePreview();
        }
        catch (OperationCanceledException) when (_dateCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException)
        {
            _dateLoadError = $"EXIF dates could not be loaded: {exception.Message}";
            _datesLoaded = true;
            RecomputePreview();
        }
    }

    private void BatchRenameDialog_Closing(object? sender, CancelEventArgs e)
    {
        if (_isExecuting)
        {
            e.Cancel = true;
            return;
        }

        if (DialogResult is null)
        {
            DialogResult = false;
        }
    }

    private void BatchRenameDialog_Closed(object? sender, EventArgs e)
    {
        _dateCancellation.Cancel();
        _dateCancellation.Dispose();
    }

    private void OptionValueChanged(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized || _isUpdatingDigits)
        {
            return;
        }

        RecomputePreview();
    }

    private void TemplateTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        var runLength = GetHashRunLength(TemplateTextBox.Text);
        if (runLength > 0)
        {
            _isUpdatingDigits = true;
            DigitsTextBox.Text = Math.Clamp(runLength, 1, 10).ToString(CultureInfo.InvariantCulture);
            _isUpdatingDigits = false;
        }

        RecomputePreview();
    }

    private void TokenButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string token })
        {
            return;
        }

        var start = TemplateTextBox.SelectionStart;
        var length = TemplateTextBox.SelectionLength;
        var text = TemplateTextBox.Text;
        TemplateTextBox.Text = text.Remove(start, length).Insert(start, token);
        TemplateTextBox.CaretIndex = start + token.Length;
        TemplateTextBox.Focus();
        Keyboard.Focus(TemplateTextBox);
    }

    private void IntegerTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsDigit);

    private void NumericTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not TextBox textBox)
        {
            return;
        }

        if (ReferenceEquals(textBox, StartAtTextBox))
        {
            var value = long.TryParse(
                textBox.Text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var parsed)
                ? Math.Max(parsed, 0)
                : 0;
            textBox.Text = value.ToString(CultureInfo.InvariantCulture);
        }
        else if (ReferenceEquals(textBox, IncrementTextBox))
        {
            var value = long.TryParse(
                textBox.Text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var parsed)
                ? Math.Max(parsed, 1)
                : 1;
            textBox.Text = value.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            var value = int.TryParse(
                textBox.Text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var parsed)
                ? Math.Clamp(parsed, 1, 10)
                : 3;
            textBox.Text = value.ToString(CultureInfo.InvariantCulture);
        }
    }

    private void PreviewCurrentNameHeader_Click(object sender, RoutedEventArgs e)
    {
        _currentNameSortDirection = _currentNameSortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;
        RecomputePreview();
    }

    private async void RenameButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!RenameButton.IsEnabled || _isExecuting)
            {
                return;
            }

            var readyItems = _latestItems
                .Where(item => item.Status == BatchRenameStatus.Ready)
                .Select(item => new BatchRenamePreviewItem(
                    item.SourcePath,
                    item.CurrentName,
                    item.NewName,
                    item.Status,
                    item.Detail))
                .ToArray();
            var targetDirectory = _directory;
            const bool updateDescriptions = true;

            _isExecuting = true;
            RenameButton.IsEnabled = false;
            CancelButton.IsEnabled = false;
            SetStatus("Renaming files...", isError: false);

            ExecutionResult = await Task.Run(
                () => BatchRenameService.Execute(
                    targetDirectory,
                    readyItems,
                    updateDescriptions));
            _isExecuting = false;
            CancelButton.IsEnabled = true;
            RecomputePreview();
            DialogResult = true;
        }
        catch (Exception exception)
        {
            _isExecuting = false;
            CancelButton.IsEnabled = true;
            RecomputePreview();
            SetStatus($"The rename operation failed: {exception.Message}", isError: true);

            if (exception is not IOException and not UnauthorizedAccessException and
                not ArgumentException and not NotSupportedException)
            {
                ConfirmDialog.ShowError(this, "Batch rename failed", exception.Message);
            }
        }
    }

    private void RecomputePreview()
    {
        if (!TryCreateOptions(out var options, out _inputError))
        {
            _latestItems = [];
            _previewRows.Clear();
            UpdateButtonAndStatus();
            return;
        }

        var orderedPaths = GetOrderedPaths();
        try
        {
            var preview = BatchRenameService.BuildPreview(
                _directory,
                orderedPaths,
                options,
                _transformationDates);
            _folderError = preview.FolderError;
            _latestItems = preview.Items.ToList();
        }
        catch (OverflowException)
        {
            _inputError = "The numbering values exceed the supported integer range.";
            _latestItems = [];
            _previewRows.Clear();
            UpdateButtonAndStatus();
            return;
        }

        _previewRows.Clear();
        foreach (var item in _latestItems)
        {
            _previewRows.Add(new BatchRenamePreviewRow(item));
        }

        UpdateButtonAndStatus();
    }

    private IReadOnlyList<string> GetOrderedPaths()
    {
        if (_currentNameSortDirection is null)
        {
            CurrentNameHeader.Content = "Current Name";
            return _sourcePaths;
        }

        var ascending = _currentNameSortDirection == ListSortDirection.Ascending;
        CurrentNameHeader.Content = ascending ? "Current Name ↑" : "Current Name ↓";
        var comparer = StringComparer.OrdinalIgnoreCase;
        var ordered = ascending
            ? _sourcePaths.OrderBy(Path.GetFileName, comparer).ThenBy(path => path, comparer)
            : _sourcePaths.OrderByDescending(Path.GetFileName, comparer).ThenByDescending(path => path, comparer);
        return ordered.ToArray();
    }

    private bool TryCreateOptions(out BatchRenameOptions options, out string? error)
    {
        options = null!;
        error = null;
        if (!long.TryParse(
                StartAtTextBox.Text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var startAt) ||
            startAt < 0)
        {
            error = "Start at must be an integer of 0 or greater.";
            return false;
        }

        if (!long.TryParse(
                IncrementTextBox.Text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var increment) ||
            increment < 1)
        {
            error = "Increment must be an integer of 1 or greater.";
            return false;
        }

        if (!int.TryParse(
                DigitsTextBox.Text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var digits) ||
            digits is < 1 or > 10)
        {
            error = "Digits must be between 1 and 10.";
            return false;
        }

        options = new BatchRenameOptions(
            FindTextBox.Text,
            ReplaceTextBox.Text,
            MatchCaseCheckBox.IsChecked == true,
            TemplateTextBox.Text,
            startAt,
            increment,
            digits,
            (BatchRenameCaseMode)CaseComboBox.SelectedIndex,
            (BatchRenameExtensionMode)ExtensionComboBox.SelectedIndex,
            AutoResolveCheckBox.IsChecked == true);
        return true;
    }

    private void UpdateButtonAndStatus()
    {
        var readyCount = _latestItems.Count(item => item.Status == BatchRenameStatus.Ready);
        var unresolved = _latestItems.Count(item =>
            item.Status is BatchRenameStatus.InvalidFilename or
                BatchRenameStatus.DuplicateTarget or
                BatchRenameStatus.AlreadyExists);
        var datePending = !_datesLoaded &&
                          BatchRenameService.RequiresDateTokens(TemplateTextBox.Text);
        var error = _inputError ??
                    _folderError ??
                    (datePending ? "Loading EXIF dates..." : null) ??
                    (unresolved > 0
                        ? $"{unresolved} file(s) have invalid or conflicting target names."
                        : null);

        RenameButton.IsEnabled = !_isExecuting &&
                                 error is null &&
                                 readyCount > 0;
        if (error is not null)
        {
            SetStatus(error, isError: !datePending);
            return;
        }

        if (_dateLoadError is not null &&
            BatchRenameService.RequiresDateTokens(TemplateTextBox.Text))
        {
            SetStatus(_dateLoadError, isError: false);
            return;
        }

        SetStatus(
            $"{readyCount} files will be renamed. No conflicts detected.",
            isError: false);
    }

    private void SetStatus(string text, bool isError)
    {
        StatusText.Text = text;
        StatusText.SetResourceReference(
            TextBlock.ForegroundProperty,
            isError ? "ValidationTextBrush" : "PrimaryTextBrush");
    }

    private static int GetHashRunLength(string template)
    {
        var start = template.IndexOf('#');
        if (start < 0)
        {
            return 0;
        }

        var length = 0;
        while (start + length < template.Length && template[start + length] == '#')
        {
            length++;
        }

        return length;
    }

    public sealed class BatchRenamePreviewRow
    {
        public BatchRenamePreviewRow(BatchRenamePreviewItem item)
        {
            Item = item;
        }

        public BatchRenamePreviewItem Item { get; }
        public string CurrentName => Item.CurrentName;
        public string NewName => Item.NewName;
        public string? Detail => Item.Detail;
        public bool IsChanged => !Item.CurrentName.Equals(Item.NewName, StringComparison.Ordinal);
        public bool HasError => Item.Status is
            BatchRenameStatus.InvalidFilename or
            BatchRenameStatus.DuplicateTarget or
            BatchRenameStatus.AlreadyExists;
        public string StatusText => Item.Status switch
        {
            BatchRenameStatus.Ready => "Ready",
            BatchRenameStatus.Unchanged => "Unchanged",
            BatchRenameStatus.InvalidFilename => "Invalid filename",
            BatchRenameStatus.DuplicateTarget => "Duplicate target",
            BatchRenameStatus.AlreadyExists => "Already exists",
            _ => Item.Status.ToString()
        };
    }
}
