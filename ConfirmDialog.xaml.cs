using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VibeSee.Services;

namespace VibeSee;

public enum ConfirmDialogSeverity
{
    Info,
    Warning,
    Error
}

public enum ConfirmDialogButtons
{
    Ok,
    YesNo
}

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(
        string title,
        string message,
        ConfirmDialogSeverity severity = ConfirmDialogSeverity.Warning,
        ConfirmDialogButtons buttons = ConfirmDialogButtons.YesNo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        ApplySeverity(severity);
        ApplyButtonMode(buttons);
    }

    private void ConfirmDialog_Loaded(object sender, RoutedEventArgs e)
    {
        var button = OkButton.IsVisible ? OkButton : YesButton;
        button.Focus();
        Keyboard.Focus(button);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (DialogResult is null)
        {
            DialogResult = false;
        }

        base.OnClosing(e);
    }

    private void YesButton_Click(object sender, RoutedEventArgs e) =>
        DialogResult = true;

    private void NoButton_Click(object sender, RoutedEventArgs e) =>
        DialogResult = false;

    public static bool ShowConfirm(
        Window owner,
        string title,
        string message,
        ConfirmDialogSeverity severity = ConfirmDialogSeverity.Warning) =>
        new ConfirmDialog(title, message, severity, ConfirmDialogButtons.YesNo) { Owner = owner }
            .ShowDialog() == true;

    public static void ShowInfo(Window owner, string title, string message) =>
        ShowOk(owner, title, message, ConfirmDialogSeverity.Info);

    public static void ShowWarning(Window owner, string title, string message) =>
        ShowOk(owner, title, message, ConfirmDialogSeverity.Warning);

    public static void ShowError(Window owner, string title, string message) =>
        ShowOk(owner, title, message, ConfirmDialogSeverity.Error);

    private static void ShowOk(
        Window owner,
        string title,
        string message,
        ConfirmDialogSeverity severity)
    {
        new ConfirmDialog(title, message, severity, ConfirmDialogButtons.Ok) { Owner = owner }
            .ShowDialog();
    }

    private void ApplyButtonMode(ConfirmDialogButtons buttons)
    {
        var useYesNo = buttons == ConfirmDialogButtons.YesNo;
        YesButton.Visibility = useYesNo ? Visibility.Visible : Visibility.Collapsed;
        NoButton.Visibility = useYesNo ? Visibility.Visible : Visibility.Collapsed;
        OkButton.Visibility = useYesNo ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplySeverity(ConfirmDialogSeverity severity)
    {
        var resourceKey = severity switch
        {
            ConfirmDialogSeverity.Info => "InfoAccentBrush",
            ConfirmDialogSeverity.Warning => "WarningAccentBrush",
            ConfirmDialogSeverity.Error => "ErrorAccentBrush",
            _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, null)
        };
        IconBackground.SetResourceReference(BackgroundProperty, resourceKey);
        AccentBar.SetResourceReference(Border.BackgroundProperty, resourceKey);
        IconText.Text = severity switch
        {
            ConfirmDialogSeverity.Info => "i",
            ConfirmDialogSeverity.Warning => "!",
            ConfirmDialogSeverity.Error => "X",
            _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, null)
        };
    }
}
