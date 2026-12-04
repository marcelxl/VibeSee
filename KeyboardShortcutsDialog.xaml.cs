using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VibeSee.Services;

namespace VibeSee;

public enum KeyboardShortcutContext
{
    Browser,
    Viewer
}

public sealed record KeyboardShortcut(string Keys, string Action);

public sealed record KeyboardShortcutGroup(
    string Title,
    IReadOnlyList<KeyboardShortcut> Shortcuts);

public partial class KeyboardShortcutsDialog : Window
{
    public KeyboardShortcutsDialog(KeyboardShortcutContext context)
    {
        InitializeComponent();
        ThemeService.Instance.RegisterWindow(this);
        DataContext = this;
        ShortcutTabs.SelectedItem = context == KeyboardShortcutContext.Viewer
            ? ViewerTab
            : BrowserTab;
        Loaded += (_, _) => ((TabItem)ShortcutTabs.SelectedItem).Focus();
    }

    public IReadOnlyList<KeyboardShortcutGroup> BrowserGroups { get; } =
    [
        new("Navigation", [
            new("Enter", "Open the selected folder, image, or associated file; in the path box, navigate to the typed path."),
            new("Up / Down", "Move the file-list selection one item."),
            new("PageUp / PageDown", "Move the file-list selection by one visible page."),
            new("Home / End", "Select the first or last file-list item."),
            new("Backspace / Alt+Up", "Go to the parent folder, or from a drive root to Computer."),
            new("Letter or digit", "Type ahead to the next matching file, folder, or drive letter.")
        ]),
        new("Selection and clipboard", [
            new("Ctrl+A", "Select all entries in the current file list."),
            new("Shift+navigation key", "Extend the selection with Up, Down, PageUp, PageDown, Home, or End."),
            new("Ctrl+C", "Copy the selected file or files."),
            new("Alt+C", "Open Copy to Folder... for the selected files or folders."),
            new("Alt+M", "Open Move to Folder... for the selected files or folders."),
            new("Ctrl+Shift+C", "Copy the selected image pixels."),
            new("Ctrl+X", "Cut the selected file or files."),
            new("Ctrl+V", "Paste files into the current folder."),
            new("Ctrl+Shift+V", "Open the selected image in the Viewer.")
        ]),
        new("Files and images", [
            new("F2", "Rename the selected file or folder."),
            new("Delete", "Move the selected items to the Recycle Bin."),
            new("Shift+Delete", "Permanently delete the selected items after confirmation."),
            new("Alt+Enter", "Open Properties for the selection."),
            new("Ctrl+T", "Open Properties on the Timestamps tab."),
            new("Ctrl+Shift+Left / Right", "Rotate the selected JPEG 90 degrees left or right."),
        ]),
        new("View and help", [
            new("Ctrl+H", "Show or hide hidden and system files and folders; ignored while an editable text box has focus."),
            new("Ctrl+F", "Open the selected image in the full-screen Viewer."),
            new("F5", "Start the slideshow with all supported images in the current folder, beginning at the selected image when possible."),
            new("F11", "Maximize or restore the Browser window."),
            new("F1", "Open Keyboard Shortcuts.")
        ]),
        new("Tools and shell", [
            new("Ctrl+O", "Open Options."),
            new("Ctrl+E", "Open the single selected image in the configured external editor."),
            new("Ctrl+Shift+E", "Show the single selected file or folder in File Explorer.")
        ])
    ];

    public IReadOnlyList<KeyboardShortcutGroup> ViewerGroups { get; } =
    [
        new("Image navigation", [
            new("Right / PageDown", "Show the next image."),
            new("Space", "Show the next image, or pause/resume an active slideshow."),
            new("Left / PageUp / Backspace", "Show the previous image."),
            new("Home / End", "Show the first or last image."),
            new("Mouse wheel down / up", "Show the next or previous image."),
            new("Middle mouse button", "Return to the Browser or close the Viewer.")
        ]),
        new("Zoom and rotation", [
            new("+ / = / Num+", "Zoom in."),
            new("- / Num-", "Zoom out."),
            new("Ctrl+mouse wheel up / down", "Zoom in or out."),
            new("* / Num*", "Fit the image to the window without upscaling."),
            new("/ / \\ / Num/", "Show the image at actual size (1:1)."),
            new("Ctrl+Shift+Left / Right", "Rotate a JPEG 90 degrees left or right.")
        ]),
        new("Slideshow and window", [
            new("F5 / S", "Start or stop the slideshow."),
            new("Space", "Pause or resume an active slideshow."),
            new("Left / Right", "Step backward or forward through an active slideshow."),
            new("Enter / Ctrl+F / F11", "Toggle full screen when focus is not in an editable or keyboard-activatable control and no modal dialog is open."),
            new("Esc", "Stop the slideshow, leave full screen, or close the Viewer, in that order.")
        ]),
        new("Files and clipboard", [
            new("Ctrl+C", "Copy the current image pixels."),
            new("Ctrl+Shift+C", "Copy the current image file."),
            new("Alt+C", "Open Copy to Folder... for the current image file."),
            new("Alt+M", "Open Move to Folder... for the current image file."),
            new("F2", "Rename the current image."),
            new("Delete", "Move the current image to the Recycle Bin."),
            new("Shift+Delete", "Permanently delete the current image after confirmation."),
            new("Alt+Enter", "Open Properties for the current image."),
            new("Ctrl+T", "Open Properties on the Timestamps tab."),
            new("F1", "Open Keyboard Shortcuts.")
        ]),
        new("Tools and shell", [
            new("Ctrl+O", "Open Options when no slideshow is active."),
            new("Ctrl+E", "Open the current image in the configured external editor when no slideshow is active."),
            new("Ctrl+Shift+E", "Show the current image in File Explorer when no slideshow is active.")
        ])
    ];

    public IReadOnlyList<KeyboardShortcutGroup> DialogGroups { get; } =
    [
        new("Properties tabs", [
            new("Left / Right", "Switch to the previous or next Properties tab when a tab header has focus."),
            new("Ctrl+Tab", "Switch to the next Properties tab."),
            new("Ctrl+Shift+Tab", "Switch to the previous Properties tab.")
        ]),
        new("Options tabs", [
            new("Left / Right", "Switch to the previous or next Options tab when a tab header has focus."),
            new("Ctrl+Tab", "Switch to the next Options tab."),
            new("Ctrl+Shift+Tab", "Switch to the previous Options tab.")
        ]),
        new("Scrollable dialogs", [
            new("Up / Down", "Scroll the active Help, Properties, or Options content up or down."),
            new("PageUp / PageDown", "Scroll the active Help, Properties, or Options content by one page."),
            new("Home / End", "Scroll to the start or end when a read-only text box is not focused.")
        ]),
        new("Modal controls", [
            new("Tab / Shift+Tab", "Move focus forward or backward between dialog controls."),
            new("Enter", "Activate the dialog's default button."),
            new("F1", "Close Keyboard Shortcuts."),
            new("Esc", "Cancel or close a dialog that defines a cancel action.")
        ]),
        new("Copy and Move dialog", [
            new("Up / Down", "Choose among recent destination folders; Down from the destination box enters the recent list."),
            new("Enter", "Confirm the copy or move to the selected destination."),
            new("Alt+B", "Browse for a destination folder."),
            new("Delete", "Remove the selected recent destination while the recent list has focus.")
        ])
    ];

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void KeyboardShortcutsDialog_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            Close();
            e.Handled = true;
        }
    }
}
