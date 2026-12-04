// The floating tasks widget (Pley Tasks, lot 3; Pierre's « priorité UX »): the list of tasks always in sight in a corner
// of a screen, without getting in the way.
//
// Three looks: a small pill with the number of tasks left that opens the list when the pointer rests on it; the tasks
// without a background, each letter haloed like a Pley note without a background (dark text over a light page, light
// over a dark one); or a full graphite panel at the chosen opacity. Like the island, the window is a non-activating tool
// window: clicking a box, a title or a button never takes the keyboard from the app in front, and it is never in Alt-Tab
// or the taskbar. Only the add field borrows the keyboard while it is typed in, and hands it back after.
//
// The window only draws. Where it goes, when it opens, closes, hides or lets clicks through is TaskWidgetManager's, with
// Core's rules (TaskWidgetLayout, TaskWidgetHover, TaskWidgetPassive, TaskWidgetVisibility).

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using OpenClicky.Core.Platform;
using OpenClicky.Core.TaskWidget;
using OpenClicky.Windows.Overlay;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.TaskWidget;

internal sealed class TaskWidgetWindow : Window
{
    /// <summary>The pill's size in DIPs (the counter and the check mark).</summary>
    public const double PillWidth = 64;
    public const double PillHeight = 32;
    public const double HeaderHeight = 38;

    private readonly TaskWidgetSettings settings;
    private readonly Border chrome;
    private readonly Border pill;
    private readonly TextBlock pillCount;
    private readonly TextBlock pillGlyph;
    private readonly Border pillFill;
    private readonly Border header;
    private readonly TextBlock headerTitle;
    private readonly TextBlock headerCount;
    private readonly TextBlock passiveMark;
    private readonly StackPanel headerButtons;
    private readonly Thumb resizeGrip;
    private readonly Grid listLayer;
    private TaskPaint paint = TaskPaint.Dark;
    private Point? pressPoint;
    private bool listShown;
    private bool transparent;
    private bool pointerInside;

    public TaskWidgetWindow(TaskWidgetSettings settings, Func<TaskBoardOptions> options, Action beginTyping, Action endTyping)
    {
        this.settings = settings;
        Title = "Tâches · PleyCompanion";
        FloatingWindowSupport.Configure(this, clickThrough: false, noActivate: true);
        TaskWindowActivation.RefuseMouseActivation(this, () => AllowsActivation);
        PleyTheme.Install(this);
        SizeToContent = SizeToContent.Manual;
        FontFamily = DS.Fonts.Ui;

        // MARK: Pill

        pillGlyph = TaskUi.Glyph("", 12, paint.Accent);
        pillCount = TaskUi.Text("", 13, paint.Text, FontWeights.SemiBold);
        pillCount.Margin = new Thickness(6, 0, 0, 1);
        var pillRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        pillRow.Children.Add(pillGlyph);
        pillRow.Children.Add(pillCount);
        // The rest gauge: a thin violet line that fills while the pointer rests (TaskWidgetHover.Progress).
        pillFill = new Border { Height = 2, Width = 0, CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3) };
        pillFill.Background = PleyIslandPalette.ProgressFill(isVertical: false);
        var pillLayer = new Grid();
        pillLayer.Children.Add(pillRow);
        pillLayer.Children.Add(pillFill);
        pill = new Border
        {
            Child = pillLayer,
            Width = PillWidth,
            Height = PillHeight,
            CornerRadius = new CornerRadius(PillHeight / 2),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetName(pill, "Tâches");
        pill.MouseLeftButtonDown += (_, eventArgs) => BeginPress(eventArgs);
        pill.MouseMove += (_, eventArgs) => DragIfMoved(eventArgs);
        pill.MouseLeftButtonUp += (_, eventArgs) =>
        {
            if (pressPoint is null) return;
            pressPoint = null;
            eventArgs.Handled = true;
            PillClicked?.Invoke();
        };

        // MARK: Header

        var glyph = TaskUi.Glyph("", 12, paint.Accent);
        glyph.Margin = new Thickness(12, 0, 8, 0);
        headerTitle = TaskUi.Text("Aujourd’hui", 13, paint.Text, FontWeights.SemiBold);
        headerCount = TaskUi.Text("", 12, paint.Secondary);
        headerCount.Margin = new Thickness(6, 0, 0, 0);
        passiveMark = TaskUi.Glyph("", 10, paint.Tertiary);
        passiveMark.Margin = new Thickness(8, 0, 0, 0);
        passiveMark.ToolTip = "Mode passif : les clics traversent le widget";
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(glyph);
        titleRow.Children.Add(headerTitle);
        titleRow.Children.Add(headerCount);
        titleRow.Children.Add(passiveMark);
        headerButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var headerDock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(headerButtons, Dock.Right);
        headerDock.Children.Add(headerButtons);
        headerDock.Children.Add(titleRow);
        header = new Border { Height = HeaderHeight, Background = Brushes.Transparent, Child = headerDock };
        header.MouseLeftButtonDown += (_, eventArgs) => BeginPress(eventArgs);
        header.MouseMove += (_, eventArgs) => DragIfMoved(eventArgs);
        header.MouseLeftButtonUp += (_, _) => pressPoint = null;

        // MARK: List

        Board = new TaskBoardView(paint, options, beginTyping, endTyping) { Margin = new Thickness(6, 0, 6, 8) };
        Board.Rebuilt += () => ContentChanged?.Invoke();
        var listDock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(header, Dock.Top);
        listDock.Children.Add(header);
        listDock.Children.Add(Board);

        resizeGrip = new Thumb { Width = 14, Height = 14, Cursor = Cursors.SizeWE, VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0, Focusable = false };
        resizeGrip.Template = GripTemplate();
        ToolTipService.SetToolTip(resizeGrip, "Glisser pour changer la largeur");
        resizeGrip.DragDelta += (_, eventArgs) => Resizing?.Invoke(eventArgs.HorizontalChange);
        resizeGrip.DragCompleted += (_, _) => ResizeFinished?.Invoke();

        listLayer = new Grid();
        listLayer.Children.Add(listDock);
        listLayer.Children.Add(resizeGrip);
        chrome = new Border { Child = listLayer, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), ClipToBounds = false };

        var root = new Grid();
        root.Children.Add(chrome);
        root.Children.Add(pill);
        Content = root;
        BuildHeaderButtons();
        ApplyPaint();
    }

    public TaskBoardView Board { get; }

    /// <summary>The pill was clicked (not dragged): open the list now.</summary>
    public event Action? PillClicked;

    /// <summary>The widget was dragged and dropped: its new rectangle in physical pixels.</summary>
    public event Action<PixelRect>? DragFinished;

    /// <summary>The width grip moved by this many DIPs (positive: towards the right).</summary>
    public event Action<double>? Resizing;

    public event Action? ResizeFinished;

    /// <summary>The list, the notice or the add field changed: the size may have to follow.</summary>
    public event Action? ContentChanged;

    /// <summary>« … » was clicked: the manager builds the menu (it knows the settings and the screens).</summary>
    public event Action<UIElement>? MenuRequested;

    /// <summary>« … » in the header (Windows probe).</summary>
    internal Border? MoreButton { get; private set; }

    /// <summary>The pill (Windows probe: real clicks).</summary>
    internal Border Pill => pill;

    /// <summary>While its add field is used the widget is a normal window (a click in it may take the keyboard).</summary>
    public bool AllowsActivation { get; set; }

    /// <summary>The panel's background opacity now (Windows probe).</summary>
    internal double SurfaceAlpha => chrome.Background is SolidColorBrush brush ? brush.Color.A / 255.0 : 0;

    /// <summary>The list is drawn (else the pill).</summary>
    public bool ShowsList => listShown;

    /// <summary>The pill or the list as it should be drawn now.</summary>
    /// <param name="showList">The list (else the pill).</param>
    /// <param name="mode">The look the person chose.</param>
    /// <param name="isPassive">Clicks go through: the header says so with a lock.</param>
    /// <param name="alignsRight">The resize grip sits on the side away from the anchor.</param>
    public void Present(bool showList, TaskWidgetMode mode, double opacity, bool isPassive, bool alignsRight)
    {
        listShown = showList;
        transparent = showList && mode == TaskWidgetMode.Transparent;
        pill.Visibility = showList ? Visibility.Collapsed : Visibility.Visible;
        chrome.Visibility = showList ? Visibility.Visible : Visibility.Collapsed;
        passiveMark.Visibility = isPassive ? Visibility.Visible : Visibility.Collapsed;
        resizeGrip.HorizontalAlignment = alignsRight ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        resizeGrip.Margin = alignsRight ? new Thickness(2, 0, 0, 2) : new Thickness(0, 0, 2, 2);
        var highContrast = SystemParameters.HighContrast;
        // A panel in « Pastille » mode that opened is a full panel; « Transparent » has no background (a 1/255 film keeps
        // the whole rectangle clickable, as a Pley note without a background does).
        var surface = highContrast ? SystemColors.WindowColor : PleyIslandPalette.Surface;
        var alpha = highContrast ? 1.0 : transparent ? (pointerInside ? 0.35 : 1 / 255.0) : mode == TaskWidgetMode.Floating ? opacity : 0.96;
        chrome.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), surface.R, surface.G, surface.B));
        if (transparent && !highContrast) ApplyVeil();
        chrome.BorderBrush = transparent && !highContrast ? Brushes.Transparent : DS.HUD.EdgeBrush;
        pill.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round((highContrast ? 1 : Math.Max(opacity, 0.85)) * 255), surface.R, surface.G, surface.B));
        pill.BorderBrush = DS.HUD.EdgeBrush;
        chrome.Effect = transparent || highContrast ? null : Shadow;
        ApplyHeaderVisibility();
        ApplyHalo();
    }

    /// <summary>The pointer is over the widget (polled by the manager): the transparent list shows its header and a light veil.</summary>
    public void SetPointerInside(bool inside, double restProgress)
    {
        pillFill.Width = Math.Max(0, (PillWidth - 24) * restProgress);
        if (pointerInside == inside) return;
        pointerInside = inside;
        ApplyHeaderVisibility();
        if (transparent && !SystemParameters.HighContrast) ApplyVeil();
    }

    /// <summary>The transparent list under the pointer: a veil of the backdrop's own tone (white over a light page,
    /// graphite over a dark one) so the tasks and buttons read well while they are used; at rest a 1/255 film only.</summary>
    private void ApplyVeil()
    {
        var tone = paint.IsLight ? Colors.White : PleyIslandPalette.Surface;
        var alpha = pointerInside || Board.IsTyping ? (paint.IsLight ? 0.6 : 0.5) : 1 / 255.0;
        chrome.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), tone.R, tone.G, tone.B));
    }

    /// <summary>Dark text over a light backdrop (transparent look, automatic colour), light text otherwise.</summary>
    public void SetPaint(TaskPaint newPaint)
    {
        if (newPaint.Key == paint.Key) return;
        paint = newPaint;
        Board.SetPaint(newPaint);
        ApplyPaint();
        ApplyHalo();
        if (transparent && !SystemParameters.HighContrast) ApplyVeil();
    }

    public TaskPaint Paint => paint;

    public void SetHeader(string viewName, string count, string spokenCount)
    {
        headerTitle.Text = viewName;
        headerCount.Text = count.Length == 0 ? "" : count;
        pillCount.Text = count.Length == 0 ? "0" : count;
        AutomationProperties.SetName(pill, $"Tâches, {spokenCount}");
        AutomationProperties.SetName(this, $"Tâches, {viewName}, {spokenCount}");
    }

    /// <summary>The list's height in DIPs for a width, header and notices included (the board scrolls past
    /// <paramref name="maxHeight"/>).</summary>
    public double ListHeight(double width, double maxHeight)
    {
        Board.MaxListHeight = Math.Max(80, maxHeight - HeaderHeight - 40);
        chrome.Measure(new Size(width, double.PositiveInfinity));
        return Math.Min(maxHeight, Math.Ceiling(chrome.DesiredSize.Height));
    }

    // MARK: - Pieces

    private void BuildHeaderButtons()
    {
        headerButtons.Children.Clear();
        headerButtons.Children.Add(TaskUi.IconButton("", "Ajouter une tâche", Board.ShowQuickAdd, paint));
        headerButtons.Children.Add(TaskUi.IconButton("", "Ouvrir le gestionnaire de tâches", () => TaskActions.OpenManager(settings.ViewId), paint));
        Border? more = null;
        more = TaskUi.IconButton("", "Réglages du widget", () => MenuRequested?.Invoke(more!), paint);
        MoreButton = more;
        headerButtons.Children.Add(more);
    }

    private void ApplyPaint()
    {
        pillGlyph.Foreground = paint.Accent;
        pillCount.Foreground = DS.HUD.TextBrush;
        headerTitle.Foreground = paint.Text;
        headerCount.Foreground = paint.Secondary;
        passiveMark.Foreground = paint.Tertiary;
        BuildHeaderButtons();
    }

    private void ApplyHeaderVisibility()
    {
        // Transparent: only the tasks show until the pointer comes; the header and its buttons appear on hover.
        header.Opacity = transparent && !pointerInside && !Board.IsTyping ? 0 : 1;
        resizeGrip.Opacity = pointerInside && listShown ? 0.9 : 0;
    }

    /// <summary>The halos of a Pley note without a background, only in the transparent look.</summary>
    private void ApplyHalo()
    {
        if (!transparent || SystemParameters.HighContrast)
        {
            Board.Effect = null;
            header.Effect = null;
            listLayer.Effect = null;
            return;
        }
        var (tight, wide) = TaskPaint.Halos(paint.HaloColor);
        Board.Effect = tight;
        header.Effect = tight;
        listLayer.Effect = wide;
    }

    private static readonly Effect Shadow = MakeShadow();

    private static Effect MakeShadow()
    {
        var shadow = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.35, Color = Colors.Black };
        shadow.Freeze();
        return shadow;
    }

    private static ControlTemplate GripTemplate()
    {
        var template = new ControlTemplate(typeof(Thumb));
        var glyph = new FrameworkElementFactory(typeof(TextBlock));
        glyph.SetValue(TextBlock.TextProperty, "");
        glyph.SetValue(TextBlock.FontFamilyProperty, DS.Fonts.Icons);
        glyph.SetValue(TextBlock.FontSizeProperty, 9.0);
        glyph.SetValue(TextBlock.ForegroundProperty, DS.HUD.Text3Brush);
        glyph.SetValue(TextBlock.BackgroundProperty, Brushes.Transparent);
        glyph.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        glyph.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        template.VisualTree = glyph;
        return template;
    }

    // MARK: - Dragging

    private void BeginPress(MouseButtonEventArgs eventArgs)
    {
        // The header's buttons mark their press handled, so only the empty header and the pill start a drag.
        pressPoint = eventArgs.GetPosition(this);
        eventArgs.Handled = true;
    }

    /// <summary>A press that moves more than 4 DIPs becomes a drag (DragMove, which keeps the window non-activating);
    /// the drop is handed to the manager, which snaps it to a corner or keeps it free.</summary>
    private void DragIfMoved(MouseEventArgs eventArgs)
    {
        if (pressPoint is not { } start || eventArgs.LeftButton != MouseButtonState.Pressed) return;
        var now = eventArgs.GetPosition(this);
        if (Math.Abs(now.X - start.X) < 4 && Math.Abs(now.Y - start.Y) < 4) return;
        pressPoint = null;
        try { DragMove(); }
        catch (InvalidOperationException) { return; }
        if (RectInPixels() is { } rect) DragFinished?.Invoke(rect);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    /// <summary>The window's rectangle in physical pixels.</summary>
    public PixelRect? RectInPixels()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0 || !GetWindowRect(handle, out var rect)) return null;
        return PixelRect.FromEdges(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }
}
