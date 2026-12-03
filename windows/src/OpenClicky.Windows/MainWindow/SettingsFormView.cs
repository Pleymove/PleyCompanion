// Ports SettingsFormView (Dictation/UI/SettingsPages.swift) and the .settingsTourTarget modifier
// (SettingsTour.swift): a page, or the search results, as a scrolling column of sections — a small
// uppercase heading, then its rows together in one rounded container divided by hairlines (Handy's
// settings, since 0.12.7), the notes under them. The voice model cards stay cards of their own. Every row reports where it is on screen to
// SettingsTourTargets under its item id, and the page scrolls a row the tour asks for into view.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.Settings;

namespace OpenClicky.Windows.AppWindow;

internal static class TourTarget
{
    /// <summary>Reports <paramref name="element"/>'s place on screen to the Settings tour under <paramref name="targetId"/> while it is loaded.</summary>
    public static void Attach(FrameworkElement element, string targetId, SettingsTourTargets? targets = null)
    {
        targets ??= SettingsTourTargets.Shared;
        IDisposable? registration = null;
        element.Loaded += (_, _) =>
        {
            registration?.Dispose();
            registration = targets.Register(targetId, () => element.Dispatcher.CheckAccess()
                ? ScreenRectOf(element)
                : element.Dispatcher.Invoke(() => ScreenRectOf(element)));
        };
        element.Unloaded += (_, _) =>
        {
            registration?.Dispose();
            registration = null;
        };
    }

    /// <summary>
    /// The element's rectangle in screen DIPs, or null when it isn't shown or the spot the pointer
    /// would rest on is scrolled out of its page.
    /// </summary>
    public static ScreenRect? ScreenRectOf(FrameworkElement element)
    {
        if (!element.IsVisible || element.ActualWidth <= 0 || PresentationSource.FromVisual(element) is null) return null;
        var rectInElement = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
        var spot = SettingsTourTargets.PointerSpot(new ScreenRect(0, 0, rectInElement.Width, rectInElement.Height));
        // The resting spot must be inside the scrolled page's viewport.
        for (DependencyObject? parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is ScrollViewer scroller)
            {
                var spotInScroller = element.TransformToAncestor(scroller).Transform(new Point(spot.X, spot.Y));
                if (spotInScroller.Y < 0 || spotInScroller.Y > scroller.ViewportHeight || spotInScroller.X < 0 || spotInScroller.X > scroller.ActualWidth) return null;
                break;
            }
        }
        var dpi = VisualTreeHelper.GetDpi(element);
        var topLeft = element.PointToScreen(new Point(0, 0));
        var bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        return new ScreenRect(topLeft.X / dpi.DpiScaleX, topLeft.Y / dpi.DpiScaleY,
            (bottomRight.X - topLeft.X) / dpi.DpiScaleX, (bottomRight.Y - topLeft.Y) / dpi.DpiScaleY);
    }
}

internal sealed class SettingsFormView : ScrollViewer
{
    /// <summary>One section of a page shown one at a time: its title and line, where it is among them, and the next one (its title,
    /// and what opens it) for the button at the foot; null after the last.</summary>
    public sealed record SectionLook(string Title, string Intro, string Position, string? NextTitle, Action? OpenNext);

    private readonly Dictionary<string, FrameworkElement> rowsById = new(StringComparer.Ordinal);
    /// <summary>For a row inside a folded group: opens that group (the tour asks for rows by id).</summary>
    private readonly Dictionary<string, Action> openFoldFor = new(StringComparer.Ordinal);

    /// <param name="page">The page drawn, for its header card; null for search results, which show <paramref name="title"/> and never fold.</param>
    /// <param name="section">One section of <paramref name="page"/> (a page shown one at a time): its header instead of the page's,
    /// and its Next button at the foot.</param>
    public SettingsFormView(string title, IReadOnlyList<SettingsSectionGroup> groups, Func<SettingsItem, UIElement> buildRow, string? emptySentence = null,
        DictationSettingsPage? page = null, SectionLook? section = null)
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
        var column = page is { } shownPage
            ? PageColumn(section is null ? PageHeader(shownPage) : SectionHeaderCard(shownPage, section))
            : PageColumn(title);
        if (groups.Count == 0 && emptySentence is not null)
        {
            var empty = Ui.Text(emptySentence, SettingsLook.RowTitleSize, SettingsLook.TextSecondary);
            empty.Margin = new Thickness(0, 40, 0, 0);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            column.Children.Add(empty);
        }
        foreach (var group in groups)
        {
            var rows = column;
            if (group.IsAdvanced)
            {
                rows = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
                column.Children.Add(new Border { Height = 20 });
                column.Children.Add(FoldRow(group, rows, out var open));
                column.Children.Add(rows);
                foreach (var item in group.Items) openFoldFor[item.Id] = open;
            }
            else if (group.Title.Length > 0) column.Children.Add(SectionHeader(group.Title));
            else if (column.Children.Count > 1) column.Children.Add(new Border { Height = 20 });
            // A voice model is a card of its own (its state, its bars, its buttons); every other row joins its section's container.
            var target = rows;
            if (!group.Items.Any(IsVoiceModelCard))
            {
                var (container, inside) = GroupContainer();
                rows.Children.Add(container);
                target = inside;
            }
            foreach (var item in group.Items)
            {
                var row = buildRow(item);
                if (row is FrameworkElement rowElement)
                {
                    TourTarget.Attach(rowElement, item.Id);
                    rowsById[item.Id] = rowElement;
                }
                AddRow(target, row);
            }
            foreach (var footer in group.Footers) rows.Children.Add(buildRow(footer));
        }
        if (section is not null) column.Children.Add(SectionFoot(section));
        Content = column;
        void OnScrollRequested(string targetId) => Dispatcher.BeginInvoke(() => ScrollIntoView(targetId));
        Loaded += (_, _) => SettingsTourTargets.Shared.ScrollRequested += OnScrollRequested;
        Unloaded += (_, _) => SettingsTourTargets.Shared.ScrollRequested -= OnScrollRequested;
    }

    private static bool IsVoiceModelCard(SettingsItem item) =>
        item.Id.StartsWith("voiceModel.", StringComparison.Ordinal) && item.Id != "voiceModel.stt.test";

    /// <summary>
    /// A section's rounded container. The cards inside it lose their own fill and outline (their keys are
    /// overridden here), so its rows read as one list, Handy-style, divided by hairlines.
    /// </summary>
    public static (Border Container, StackPanel Inside) GroupContainer()
    {
        // The cards' 3-DIP gap under each row is taken back at the foot.
        var inside = new StackPanel { Margin = new Thickness(0, 0, 0, -3) };
        var container = new Border
        {
            Child = inside,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            ClipToBounds = false,
            SnapsToDevicePixels = true,
        };
        container.SetResourceReference(Border.BackgroundProperty, SettingsLook.GroupBackground);
        container.SetResourceReference(Border.BorderBrushProperty, SettingsLook.GroupStroke);
        inside.Resources[SettingsLook.CardBackground] = Brushes.Transparent;
        inside.Resources[SettingsLook.CardStroke] = Brushes.Transparent;
        return (container, inside);
    }

    /// <summary>Adds a row to a section's container, with a hairline between it and the row above.</summary>
    public static void AddRow(Panel inside, UIElement row)
    {
        if (inside.Children.Count > 0)
        {
            var hairline = new Border { Height = 1, Margin = new Thickness(16, -3, 16, 0), SnapsToDevicePixels = true };
            hairline.SetResourceReference(Border.BackgroundProperty, SettingsLook.Divider);
            // A row that hides itself takes its hairline with it.
            if (row is FrameworkElement element)
            {
                hairline.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = element });
            }
            inside.Children.Add(hairline);
        }
        inside.Children.Add(row);
    }

    /// <summary>The page's column: its title, then its sections, no wider than reads well.</summary>
    public static StackPanel PageColumn(string title)
    {
        // A page opened from a row passes its English key ("Your words"); what is drawn is French (SettingsSectionTitles).
        var heading = Ui.Text(SettingsSectionTitles.Display(title), SettingsLook.PageTitleSize, SettingsLook.TextPrimary, FontWeights.SemiBold, wrap: false);
        heading.Margin = new Thickness(0, 0, 0, 10);
        return PageColumn(heading);
    }

    private static StackPanel PageColumn(UIElement heading)
    {
        var column = new StackPanel { Margin = new Thickness(36, 8, 36, 40), MaxWidth = 920 };
        column.Children.Add(heading);
        return column;
    }

    /// <summary>The card at the top of a page, like Windows Settings' own: the page's icon large in its coloured tile, its name, and a line on what it holds.</summary>
    public static UIElement PageHeader(DictationSettingsPage page)
    {
        var icon = DictationWindow.PageIcon(page);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(page.Title(), SettingsLook.PageTitleSize, SettingsLook.TextPrimary, FontWeights.SemiBold, wrap: false));
        text.Children.Add(Ui.Text(page.Subtitle(), SettingsLook.CaptionSize, SettingsLook.TextSecondary));
        var header = Ui.HStack(14, icon, text);
        header.Margin = new Thickness(0, 4, 0, 14);
        return header;
    }

    /// <summary>A section's header: the page's icon, "Clicky › Drawings" above the section's own title, and its line.</summary>
    private static UIElement SectionHeaderCard(DictationSettingsPage page, SectionLook section)
    {
        var icon = DictationWindow.PageIcon(page);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var sectionTitle = SettingsSectionTitles.Display(section.Title);
        text.Children.Add(Ui.Text($"{page.Title()} › {sectionTitle}", SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false));
        text.Children.Add(Ui.Text(sectionTitle, SettingsLook.PageTitleSize, SettingsLook.TextPrimary, FontWeights.SemiBold, wrap: false));
        if (section.Intro.Length > 0) text.Children.Add(Ui.Text(section.Intro, SettingsLook.CaptionSize, SettingsLook.TextSecondary));
        var header = Ui.HStack(14, icon, text);
        header.Margin = new Thickness(0, 0, 0, 14);
        return header;
    }

    /// <summary>Under a section: where it is among its page's ("Section 4 of 6") and a button to the next one.</summary>
    private static UIElement SectionFoot(SectionLook section)
    {
        var foot = new DockPanel { Margin = new Thickness(2, 22, 0, 0), LastChildFill = false };
        var position = Ui.Text(section.Position, SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false);
        position.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(position, Dock.Left);
        foot.Children.Add(position);
        if (section is { NextTitle: { } nextKey, OpenNext: { } openNext })
        {
            var nextTitle = SettingsSectionTitles.Display(nextKey);
            var next = Ui.Button($"Suivant : {nextTitle}", openNext, Wpf.Ui.Controls.ControlAppearance.Secondary, toolTip: $"Passer à {nextTitle}");
            DockPanel.SetDock(next, Dock.Right);
            foot.Children.Add(next);
        }
        return foot;
    }

    /// <summary>
    /// A page's folded group ("More"): one card, closed by default with "N settings" at its right;
    /// a click anywhere on it opens the rows under it, and again closes them.
    /// </summary>
    private static Button FoldRow(SettingsSectionGroup group, StackPanel rows, out Action open)
    {
        var chevron = new TextBlock
        {
            Text = "",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(0),
            Margin = new Thickness(0, 0, 10, 0),
        };
        chevron.SetResourceReference(TextBlock.ForegroundProperty, SettingsLook.TextSecondary);
        var groupTitle = SettingsSectionTitles.Display(group.Title);
        var title = Ui.Text(groupTitle, SettingsLook.RowTitleSize, SettingsLook.TextPrimary, wrap: false);
        title.VerticalAlignment = VerticalAlignment.Center;
        var count = Ui.Text(group.Items.Count == 1 ? "1 paramètre" : $"{group.Items.Count} paramètres", SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false);
        count.VerticalAlignment = VerticalAlignment.Center;
        var line = new DockPanel();
        DockPanel.SetDock(count, Dock.Right);
        line.Children.Add(count);
        DockPanel.SetDock(chevron, Dock.Left);
        line.Children.Add(chevron);
        line.Children.Add(title);
        var button = new Button
        {
            Content = Ui.Card(line),
            Template = Ui.TransparentButtonTemplate(),
            Cursor = System.Windows.Input.Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        void Show(bool isOpen)
        {
            rows.Visibility = isOpen ? Visibility.Visible : Visibility.Collapsed;
            ((RotateTransform)chevron.RenderTransform).Angle = isOpen ? 90 : 0;
            count.Visibility = isOpen ? Visibility.Collapsed : Visibility.Visible;
            Ui.AutomationProperties(button, groupTitle, isOpen ? "Ouvert" : "Fermé");
        }
        Show(false);
        button.Click += (_, _) => Show(rows.Visibility != Visibility.Visible);
        open = () => Show(true);
        return button;
    }

    /// <summary>A section's heading, Handy-style: small, uppercase, spaced out, in the secondary colour.</summary>
    public static TextBlock SectionHeader(string title)
    {
        // The key stays English (SettingsLayout); what is drawn and read aloud is French (SettingsSectionTitles).
        title = SettingsSectionTitles.Display(title);
        var header = Ui.Text(title.ToUpper(System.Globalization.CultureInfo.CurrentCulture), SettingsLook.MicroSize, SettingsLook.TextSecondary,
            FontWeights.SemiBold, wrap: false);
        header.Margin = new Thickness(4, 24, 0, 8);
        System.Windows.Automation.AutomationProperties.SetName(header, title);
        System.Windows.Automation.AutomationProperties.SetHeadingLevel(header, System.Windows.Automation.AutomationHeadingLevel.Level2);
        return header;
    }

    /// <summary>Scrolls a row to the middle of the page (the tour asks before pointing at it).</summary>
    public void ScrollIntoView(string targetId)
    {
        if (openFoldFor.TryGetValue(targetId, out var openFold) && rowsById.TryGetValue(targetId, out var folded) && !folded.IsVisible)
        {
            openFold();
            UpdateLayout();
        }
        if (!rowsById.TryGetValue(targetId, out var row) || !row.IsVisible) return;
        var rowTop = row.TransformToAncestor(this).Transform(new Point(0, 0)).Y + VerticalOffset;
        ScrollToVerticalOffset(Math.Max(0, rowTop - (ViewportHeight - row.ActualHeight) / 2));
    }
}
