using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace VibeSee.Helpers;

public static class MenuNavigationBehavior
{
    public static readonly DependencyProperty EnableWrapAroundProperty =
        DependencyProperty.RegisterAttached(
            "EnableWrapAround",
            typeof(bool),
            typeof(MenuNavigationBehavior),
            new PropertyMetadata(false, OnEnableWrapAroundChanged));

    public static bool GetEnableWrapAround(DependencyObject element) =>
        (bool)element.GetValue(EnableWrapAroundProperty);

    public static void SetEnableWrapAround(DependencyObject element, bool value) =>
        element.SetValue(EnableWrapAroundProperty, value);

    private static void OnEnableWrapAroundChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs e)
    {
        if (dependencyObject is not UIElement element)
        {
            throw new InvalidOperationException(
                "MenuNavigationBehavior can only be enabled on a UIElement.");
        }

        if ((bool)e.NewValue)
        {
            element.PreviewKeyDown += Element_PreviewKeyDown;
        }
        else
        {
            element.PreviewKeyDown -= Element_PreviewKeyDown;
        }
    }

    private static void Element_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled ||
            Keyboard.Modifiers != ModifierKeys.None ||
            e.Key is not (Key.Up or Key.Down) ||
            FindAncestorOrSelf<MenuItem>(e.OriginalSource as DependencyObject) is not
            {
                } focusedItem ||
            focusedItem.Role is MenuItemRole.TopLevelHeader or MenuItemRole.TopLevelItem)
        {
            return;
        }

        var owner = ItemsControl.ItemsControlFromItemContainer(focusedItem);
        if (owner is null)
        {
            return;
        }

        var eligibleItems = owner.Items
            .OfType<MenuItem>()
            .Where(item => item.IsEnabled && item.IsVisible)
            .ToList();
        var focusedIndex = eligibleItems.IndexOf(focusedItem);
        if (focusedIndex < 0 || eligibleItems.Count == 0)
        {
            return;
        }

        MenuItem? target = null;
        if (e.Key == Key.Up && focusedIndex == 0)
        {
            target = eligibleItems[^1];
        }
        else if (e.Key == Key.Down && focusedIndex == eligibleItems.Count - 1)
        {
            target = eligibleItems[0];
        }

        if (target is null)
        {
            return;
        }

        if (target.Focus())
        {
            Keyboard.Focus(target);
            e.Handled = true;
        }
    }

    private static T? FindAncestorOrSelf<T>(DependencyObject? element)
        where T : DependencyObject
    {
        for (var current = element; current is not null; current = GetParent(current))
        {
            if (current is T match)
            {
                return match;
            }
        }

        return null;
    }

    private static DependencyObject? GetParent(DependencyObject element) =>
        element is Visual or Visual3D
            ? VisualTreeHelper.GetParent(element)
            : LogicalTreeHelper.GetParent(element);
}
