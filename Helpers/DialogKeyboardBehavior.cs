using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Threading;

namespace VibeSee.Helpers;

public enum DialogButtonAction
{
    None,
    Yes,
    No
}

public static class DialogKeyboardBehavior
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(DialogKeyboardBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static readonly DependencyProperty ActionProperty =
        DependencyProperty.RegisterAttached(
            "Action",
            typeof(DialogButtonAction),
            typeof(DialogKeyboardBehavior),
            new PropertyMetadata(DialogButtonAction.None));

    public static readonly DependencyProperty IsPrimaryProperty =
        DependencyProperty.RegisterAttached(
            "IsPrimary",
            typeof(bool),
            typeof(DialogKeyboardBehavior),
            new PropertyMetadata(false));

    public static readonly DependencyProperty IsCancelActionProperty =
        DependencyProperty.RegisterAttached(
            "IsCancelAction",
            typeof(bool),
            typeof(DialogKeyboardBehavior),
            new PropertyMetadata(false));

    public static readonly DependencyProperty IsInitialFocusProperty =
        DependencyProperty.RegisterAttached(
            "IsInitialFocus",
            typeof(bool),
            typeof(DialogKeyboardBehavior),
            new PropertyMetadata(false));

    public static bool GetIsEnabled(Window window) =>
        (bool)window.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Window window, bool value) =>
        window.SetValue(IsEnabledProperty, value);

    public static DialogButtonAction GetAction(Button button) =>
        (DialogButtonAction)button.GetValue(ActionProperty);

    public static void SetAction(Button button, DialogButtonAction value) =>
        button.SetValue(ActionProperty, value);

    public static bool GetIsPrimary(Button button) =>
        (bool)button.GetValue(IsPrimaryProperty);

    public static void SetIsPrimary(Button button, bool value) =>
        button.SetValue(IsPrimaryProperty, value);

    public static bool GetIsCancelAction(Button button) =>
        (bool)button.GetValue(IsCancelActionProperty);

    public static void SetIsCancelAction(Button button, bool value) =>
        button.SetValue(IsCancelActionProperty, value);

    public static bool GetIsInitialFocus(Button button) =>
        (bool)button.GetValue(IsInitialFocusProperty);

    public static void SetIsInitialFocus(Button button, bool value) =>
        button.SetValue(IsInitialFocusProperty, value);

    private static void OnIsEnabledChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs e)
    {
        if (dependencyObject is not Window window)
        {
            throw new InvalidOperationException(
                "DialogKeyboardBehavior can only be enabled on a Window.");
        }

        if ((bool)e.NewValue)
        {
            window.PreviewKeyDown += Window_PreviewKeyDown;
            window.Loaded += Window_Loaded;
        }
        else
        {
            window.PreviewKeyDown -= Window_PreviewKeyDown;
            window.Loaded -= Window_Loaded;
        }
    }

    private static void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window)
        {
            return;
        }

        var initialButton = FindButtons(window)
            .FirstOrDefault(button =>
                GetIsInitialFocus(button) &&
                IsActionable(button));
        if (initialButton is null)
        {
            return;
        }

        window.Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(() =>
            {
                initialButton.Focus();
                Keyboard.Focus(initialButton);
            }));
    }

    private static void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not Window window)
        {
            return;
        }

        var focusedButton = FindAncestorOrSelf<Button>(
            Keyboard.FocusedElement as DependencyObject);
        var focusedText = FindAncestorOrSelf<TextBoxBase>(
            Keyboard.FocusedElement as DependencyObject);

        if ((e.Key is Key.Y or Key.N) &&
            (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 &&
            focusedText is null)
        {
            var action = e.Key == Key.Y
                ? DialogButtonAction.Yes
                : DialogButtonAction.No;
            e.Handled = true;
            InvokeFirst(window, button => GetAction(button) == action);
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (!InvokeFirst(window, GetIsCancelAction))
            {
                window.Close();
            }

            return;
        }

        if (e.Key != Key.Enter ||
            focusedText is RichTextBox or TextBox { AcceptsReturn: true })
        {
            return;
        }

        e.Handled = true;
        if (focusedButton is not null)
        {
            Invoke(focusedButton);
            return;
        }

        InvokeFirst(window, GetIsPrimary);
    }

    private static bool InvokeFirst(Window window, Predicate<Button> match)
    {
        var button = FindButtons(window).FirstOrDefault(button =>
            match(button) && IsActionable(button));
        if (button is null)
        {
            return false;
        }

        Invoke(button);
        return true;
    }

    private static void Invoke(Button button)
    {
        if (!IsActionable(button))
        {
            return;
        }

        if (new ButtonAutomationPeer(button)
            .GetPattern(PatternInterface.Invoke) is IInvokeProvider invokeProvider)
        {
            invokeProvider.Invoke();
        }
    }

    private static bool IsActionable(Button button) =>
        button is { IsVisible: true, IsEnabled: true };

    private static IEnumerable<Button> FindButtons(DependencyObject root)
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
             index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, index);
            if (child is Button button)
            {
                yield return button;
            }

            foreach (var descendant in FindButtons(child))
            {
                yield return descendant;
            }
        }
    }

    private static T? FindAncestorOrSelf<T>(DependencyObject? element)
        where T : DependencyObject
    {
        for (var current = element; current is not null;
             current = LogicalTreeHelper.GetParent(current) ??
                       System.Windows.Media.VisualTreeHelper.GetParent(current))
        {
            if (current is T match)
            {
                return match;
            }
        }

        return null;
    }
}
