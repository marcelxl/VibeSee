using System.Windows;
using System.Windows.Input;
using VibeSee.Services;

namespace VibeSee;

public partial class ConfirmPermanentDeleteDialog : Window
{
    public ConfirmPermanentDeleteDialog(IReadOnlyList<string> itemNames)
    {
        ArgumentNullException.ThrowIfNull(itemNames);
        if (itemNames.Count == 0)
        {
            throw new ArgumentException("At least one item must be selected.", nameof(itemNames));
        }

        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        MessageText.Text = itemNames.Count == 1
            ? $"Are you sure you want to permanently delete \"{itemNames[0]}\"?{Environment.NewLine}{Environment.NewLine}" +
              "This item will be permanently deleted and cannot be recovered from the Recycle Bin."
            : $"Are you sure you want to permanently delete these {itemNames.Count} items?{Environment.NewLine}{Environment.NewLine}" +
              "These items will be permanently deleted and cannot be recovered from the Recycle Bin.";
    }

    private void ConfirmPermanentDeleteDialog_Loaded(object sender, RoutedEventArgs e)
    {
        CancelButton.Focus();
        Keyboard.Focus(CancelButton);
    }

    private void DeletePermanentlyButton_Click(object sender, RoutedEventArgs e) =>
        DialogResult = true;
}
