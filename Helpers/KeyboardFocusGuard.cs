using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace VibeSee.Helpers;

internal static class KeyboardFocusGuard
{
    public static bool IsMenuOrInteractiveControlFocused(Window window, DependencyObject? source) =>
        IsMenuOrInteractiveControl(source) ||
        IsMenuOrInteractiveControl(Keyboard.FocusedElement as DependencyObject) ||
        HasOpenTopLevelSubmenu(window);

    public static bool IsBrowserNavigationFocused(DependencyObject? source) =>
        IsFileListOrFolderTree(source) ||
        IsFileListOrFolderTree(Keyboard.FocusedElement as DependencyObject);

    private static bool IsMenuOrInteractiveControl(DependencyObject? source)
    {
        for (var current = source; current is not null; current = GetParent(current))
        {
            if (current is MenuBase or
                MenuItem or
                ComboBox or
                ComboBoxItem or
                ButtonBase or
                TextBoxBase or
                PasswordBox or
                DatePicker)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsFileListOrFolderTree(DependencyObject? source)
    {
        for (var current = source; current is not null; current = GetParent(current))
        {
            if (current is ListView or ListViewItem or TreeView or TreeViewItem)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasOpenTopLevelSubmenu(Window window) =>
        FindVisualDescendants<Menu>(window)
            .SelectMany(menu => menu.Items.OfType<MenuItem>())
            .Any(menuItem => menuItem.IsSubmenuOpen);

    private static IEnumerable<T> FindVisualDescendants<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in FindVisualDescendants<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private static DependencyObject? GetParent(DependencyObject element)
    {
        var visualParent = element is Visual or Visual3D
            ? VisualTreeHelper.GetParent(element)
            : null;
        return visualParent ?? LogicalTreeHelper.GetParent(element);
    }
}
