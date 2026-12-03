using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace VibeSee.Helpers;

public static class KeyboardScrollBehavior
{
    private const double SmallScrollStep = 36;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(KeyboardScrollBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static readonly DependencyProperty ScrollViewerProperty =
        DependencyProperty.RegisterAttached(
            "ScrollViewer",
            typeof(ScrollViewer),
            typeof(KeyboardScrollBehavior),
            new PropertyMetadata(null));

    public static bool GetIsEnabled(Window window) =>
        (bool)window.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Window window, bool value) =>
        window.SetValue(IsEnabledProperty, value);

    public static ScrollViewer? GetScrollViewer(Window window) =>
        (ScrollViewer?)window.GetValue(ScrollViewerProperty);

    public static void SetScrollViewer(Window window, ScrollViewer? value) =>
        window.SetValue(ScrollViewerProperty, value);

    private static void OnIsEnabledChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs e)
    {
        if (dependencyObject is not Window window)
        {
            throw new InvalidOperationException(
                "KeyboardScrollBehavior can only be enabled on a Window.");
        }

        if ((bool)e.NewValue)
        {
            window.PreviewKeyDown += Window_PreviewKeyDown;
            window.AddHandler(
                Selector.SelectionChangedEvent,
                new SelectionChangedEventHandler(Window_SelectionChanged));
        }
        else
        {
            window.PreviewKeyDown -= Window_PreviewKeyDown;
            window.RemoveHandler(
                Selector.SelectionChangedEvent,
                new SelectionChangedEventHandler(Window_SelectionChanged));
        }
    }

    private static void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not Window window ||
            Keyboard.Modifiers != ModifierKeys.None ||
            !IsScrollKey(e.Key) ||
            FocusOwnsArrowKeys(Keyboard.FocusedElement as DependencyObject))
        {
            return;
        }

        var scrollViewer = ResolveActiveScrollViewer(window);
        if (scrollViewer is null || scrollViewer.ScrollableHeight <= 0)
        {
            return;
        }

        if (e.Key is Key.Home or Key.End &&
            FindAncestorOrSelf<TextBox>(Keyboard.FocusedElement as DependencyObject) is
            {
                IsReadOnly: true
            })
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down:
                scrollViewer.ScrollToVerticalOffset(Math.Min(
                    scrollViewer.ScrollableHeight,
                    scrollViewer.VerticalOffset + SmallScrollStep));
                break;
            case Key.Up:
                scrollViewer.ScrollToVerticalOffset(Math.Max(
                    0,
                    scrollViewer.VerticalOffset - SmallScrollStep));
                break;
            case Key.PageDown:
                scrollViewer.PageDown();
                break;
            case Key.PageUp:
                scrollViewer.PageUp();
                break;
            case Key.Home:
                scrollViewer.ScrollToHome();
                break;
            case Key.End:
                scrollViewer.ScrollToEnd();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private static void Window_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is Window &&
            e.OriginalSource is TabControl tabControl &&
            tabControl.SelectedItem is TabItem selectedTab)
        {
            FindActiveTabScrollViewer(tabControl)?.ScrollToTop();
            tabControl.Dispatcher.BeginInvoke(
                DispatcherPriority.Loaded,
                new Action(() =>
                {
                    if (ReferenceEquals(tabControl.SelectedItem, selectedTab))
                    {
                        FindActiveTabScrollViewer(tabControl)?.ScrollToTop();
                    }
                }));
        }
    }

    private static bool IsScrollKey(Key key) =>
        key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End;

    private static bool FocusOwnsArrowKeys(DependencyObject? focusedElement)
    {
        if (focusedElement is null)
        {
            return false;
        }

        if (FindAncestorOrSelf<TextBox>(focusedElement) is { IsReadOnly: false })
        {
            return true;
        }

        return HasAncestor<PasswordBox>(focusedElement) ||
               HasAncestor<ComboBox>(focusedElement) ||
               HasAncestor<DatePicker>(focusedElement) ||
               HasAncestor<Slider>(focusedElement) ||
               HasAncestor<RadioButton>(focusedElement) ||
               HasAncestor<ListBoxItem>(focusedElement) ||
               HasAncestor<ListViewItem>(focusedElement) ||
               HasAncestor<TreeViewItem>(focusedElement) ||
               HasAncestor<DataGridCell>(focusedElement) ||
               HasAncestor<ListBox>(focusedElement) ||
               HasAncestor<TreeView>(focusedElement) ||
               HasAncestor<DataGrid>(focusedElement);
    }

    private static bool HasAncestor<T>(DependencyObject element)
        where T : DependencyObject =>
        FindAncestorOrSelf<T>(element) is not null;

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

    private static ScrollViewer? ResolveActiveScrollViewer(Window window)
    {
        var configured = GetScrollViewer(window);
        if (configured is not null)
        {
            return configured.IsVisible ? configured : null;
        }

        if (Keyboard.FocusedElement is DependencyObject focusedElement &&
            FindScrollableAncestor(focusedElement) is { } focusedScroller)
        {
            return focusedScroller;
        }

        foreach (var tabControl in FindVisualDescendants<TabControl>(window))
        {
            if (tabControl.IsVisible)
            {
                var selectedScroller = FindActiveTabScrollViewer(tabControl);
                if (selectedScroller is not null)
                {
                    return selectedScroller;
                }
            }
        }

        return FindFirstScrollableScrollViewer(window);
    }

    private static ScrollViewer? FindScrollableAncestor(DependencyObject element)
    {
        for (var current = element; current is not null; current = GetParent(current))
        {
            if (current is ScrollViewer { IsVisible: true, ScrollableHeight: > 0 } scrollViewer)
            {
                return scrollViewer;
            }
        }

        return null;
    }

    private static ScrollViewer? FindActiveTabScrollViewer(TabControl tabControl) =>
        tabControl.SelectedContent is DependencyObject selectedContent
            ? FindFirstScrollableScrollViewer(selectedContent)
            : null;

    private static ScrollViewer? FindFirstScrollableScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer { IsVisible: true, ScrollableHeight: > 0 } rootScroller)
        {
            return rootScroller;
        }

        foreach (var scrollViewer in FindVisualDescendants<ScrollViewer>(root))
        {
            if (scrollViewer is { IsVisible: true, ScrollableHeight: > 0 })
            {
                return scrollViewer;
            }
        }

        return null;
    }

    private static IEnumerable<T> FindVisualDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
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

    private static DependencyObject? GetParent(DependencyObject element) =>
        element is Visual or Visual3D
            ? VisualTreeHelper.GetParent(element)
            : LogicalTreeHelper.GetParent(element);
}
