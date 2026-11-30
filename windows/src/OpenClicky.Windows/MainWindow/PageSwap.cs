// Replacing the page shown in the settings window without tripping a WPF animation teardown bug (0.12.9).
//
// Pierre's log (0.12.8, 2026-11-30 15:18): a click in the sidebar threw
//   ArgumentNullException: Value cannot be null. (Parameter 'defaultDestinationValue')
//   at DoubleAnimationBase.GetCurrentValue ← StyleHelper.ClearGeneratedSubTree ← ContentPresenter.OnContentChanged
//   ← DictationWindow.Render ← DictationWindowModel.Select ← NavigationViewItem.OnClick
// WPF-UI's scroll bar animates its arrow buttons' "(Border.Background).(SolidColorBrush.Opacity)" on hover, and the
// storyboard holds its end value for good. The page's brushes come from a resource scope on the page area
// (MainWindowTheme.AddScope): once the page leaves it, the arrow's Background no longer resolves, the held animation
// is asked for a value with nothing to start from, and WPF throws in the middle of the swap. The app's handler swallowed
// the exception, the window was left half-way (the new page remembered as shown, the old one still on screen), and
// later clicks did nothing: the frozen menu.
//
// So, before a page leaves: its held animations are dropped, and the theme stays reachable from it, so nothing it
// shows stops resolving while it is torn down. If WPF throws anyway, the swap is retried on a clean host and logged,
// and the window never stays half-way.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Windows.AppWindow;

internal static class PageSwap
{
    /// <summary>Off only for the navigation stress test's control run, to show the bug it guards against.</summary>
    public static bool Mitigates { get; set; } = true;

    /// <summary>How many swaps threw (the stress test reads it).</summary>
    public static int FailureCount { get; private set; }

    /// <summary>
    /// Shows <paramref name="next"/> in <paramref name="host"/>. <paramref name="scope"/> holds the theme the pages draw
    /// with. Returns false when WPF threw and the page went in on a second try.
    /// </summary>
    public static bool Replace(ContentControl host, object? next, FrameworkElement? scope = null)
    {
        if (Mitigates && host.Content is DependencyObject leaving)
        {
            DropAnimations(leaving);
            if ((scope ?? ThemeScopeAbove(host)) is { } themeScope) KeepThemeReachable(leaving, themeScope);
        }
        try
        {
            host.Content = next;
            return true;
        }
        catch (ArgumentNullException error) when (Mitigates)
        {
            FailureCount++;
            AppLog.Write($"settings: a page swap threw ({error.Message}); retrying on a clean page area");
            // The presenter may be half-way through clearing the old page: start again from an empty one.
            try { host.Content = null; }
            catch (ArgumentNullException) { }
            host.Content = next;
            return false;
        }
        catch (ArgumentNullException)
        {
            FailureCount++;
            throw;
        }
    }

    private static readonly DependencyProperty[] AnimatedProperties =
    [
        UIElement.OpacityProperty,
        FrameworkElement.WidthProperty,
        FrameworkElement.HeightProperty,
        UIElement.RenderTransformProperty,
    ];

    /// <summary>Removes every animation held on the elements of <paramref name="root"/> (hover states that ended long ago).</summary>
    public static void DropAnimations(DependencyObject root)
    {
        var pending = new Stack<DependencyObject>();
        pending.Push(root);
        var visited = 0;
        while (pending.Count > 0 && visited < 20_000)
        {
            var element = pending.Pop();
            visited++;
            if (element is UIElement uiElement && uiElement.HasAnimatedProperties)
            {
                foreach (var property in AnimatedProperties) uiElement.BeginAnimation(property, null);
                switch (uiElement)
                {
                    case Border border:
                        border.BeginAnimation(Border.BackgroundProperty, null);
                        border.BeginAnimation(Border.BorderBrushProperty, null);
                        break;
                    case Control control:
                        control.BeginAnimation(Control.BackgroundProperty, null);
                        control.BeginAnimation(Control.ForegroundProperty, null);
                        control.BeginAnimation(Control.BorderBrushProperty, null);
                        break;
                    case Panel panel:
                        panel.BeginAnimation(Panel.BackgroundProperty, null);
                        break;
                    case Shape shape:
                        shape.BeginAnimation(Shape.FillProperty, null);
                        shape.BeginAnimation(Shape.StrokeProperty, null);
                        break;
                }
            }
            if (element is not Visual) continue;
            var count = VisualTreeHelper.GetChildrenCount(element);
            for (var index = 0; index < count; index++) pending.Push(VisualTreeHelper.GetChild(element, index));
        }
    }

    /// <summary>The nearest element above <paramref name="element"/> that installs WPF-UI's theme (MainWindowTheme.AddScope).</summary>
    private static FrameworkElement? ThemeScopeAbove(DependencyObject element)
    {
        for (var current = element; current is not null;
             current = (current is Visual ? VisualTreeHelper.GetParent(current) : null) ?? LogicalTreeHelper.GetParent(current))
        {
            if (current is FrameworkElement framework && framework.Resources.MergedDictionaries.OfType<Wpf.Ui.Markup.ThemesDictionary>().Any())
                return framework;
        }
        return null;
    }

    /// <summary>Lets the leaving page reach the theme of <paramref name="scope"/> on its own, so its brushes and styles
    /// still resolve while it is detached (the same dictionary instances, nothing is loaded again).</summary>
    public static void KeepThemeReachable(DependencyObject leaving, FrameworkElement scope)
    {
        if (leaving is not FrameworkElement page) return;
        foreach (var dictionary in scope.Resources.MergedDictionaries.ToList())
        {
            if (!page.Resources.MergedDictionaries.Contains(dictionary)) page.Resources.MergedDictionaries.Add(dictionary);
        }
    }
}
