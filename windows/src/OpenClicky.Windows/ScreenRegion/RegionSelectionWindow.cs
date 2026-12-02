//
//  RegionSelectionWindow.cs
//  PleyCompanion (Windows, 0.14)
//
//  The screen region selection's window (Core's IScreenRegionSurface): the frozen screenshot of the monitor under the
//  pointer, dimmed, over the whole monitor. The person drags a rectangle (Enter or Ctrl + A takes the whole screen, the
//  arrows move it, Maj + arrows resize it), then picks an action in a menu shaped like the launcher's Ctrl + K: a search
//  field, one line per action with its key and where it goes (« Sur ce PC » or « IA distante »), greyed lines with their
//  reason. Esc goes back one step (menu → selection → closed), a right click too.
//
//  The window shows a picture already taken, so nothing under it can change or be clicked while it is open, and it is
//  left out of screenshots like PleyCompanion's other windows. The picture is dropped when the window closes.
//


using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenRegion;
using OpenClicky.Windows.Overlay;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.ScreenRegion;

public sealed class RegionSelectionWindow : IScreenRegionSurface
{
    private const double MenuWidth = 380;
    private const double RowHeight = 44;

    private readonly IScreens screens;
    private Window? window;
    private Canvas? canvas;
    private Path? dim;
    private Rectangle? frame;
    private Border? sizeBadge;
    private TextBlock? sizeText;
    private Border? hint;
    private Border? menu;
    private TextBox? search;
    private StackPanel? rows;
    private TextBlock? reasonLine;
    private RegionSelectionRequest? request;
    private Action<RegionSelectionResult?>? done;
    private nint previousForeground;
    private PixelRect? selection;
    private Point? dragStart;
    private IReadOnlyList<RegionMenuEntry> shown = [];
    private int selectedRow = -1;

    public RegionSelectionWindow(IScreens screens)
    {
        this.screens = screens;
    }

    public bool IsOpen => window is not null;

    /// <summary>Raised once the window shows its picture (the probe waits for it).</summary>
    internal event Action? Shown;

    // MARK: - IScreenRegionSurface

    public void Begin(RegionSelectionRequest request, Action<RegionSelectionResult?> done)
    {
        Close(null);
        var capture = request.Capture;
        var screen = screens.All().FirstOrDefault(each => each.DeviceName == capture.DeviceName) ?? screens.CursorScreen();
        BitmapSource? picture = Decode(capture.ImageData);
        if (screen is null || picture is null)
        {
            AppLog.Write("screen region: the picture could not be shown");
            done(null);
            return;
        }
        this.request = request;
        this.done = done;
        selection = null;
        dragStart = null;

        var highContrast = SystemParameters.HighContrast;
        canvas = new Canvas { Background = new ImageBrush(picture) { Stretch = Stretch.Fill }, Cursor = Cursors.Cross, Focusable = true };
        dim = new Path { Fill = new SolidColorBrush(Color.FromArgb(highContrast ? (byte)0xB0 : (byte)0x8C, 0x0B, 0x0B, 0x12)), IsHitTestVisible = false };
        frame = new Rectangle
        {
            Stroke = highContrast ? SystemColors.HighlightBrush : new SolidColorBrush(Color.FromRgb(0xC5, 0xAC, 0xFF)),
            StrokeThickness = 2, Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        sizeText = new TextBlock { FontSize = 12, Foreground = Brushes.White };
        sizeBadge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1A, 0x1A, 0x22)), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3), Child = sizeText, Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        hint = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x1A, 0x1A, 0x22)), CornerRadius = new CornerRadius(14),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x9B, 0x7B, 0xFF)), BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 9, 18, 9), IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = request.PresetAction is { } preset
                    ? $"Sélectionnez la zone à traiter : {RegionActions.Info(preset).Title.ToLowerInvariant()}  ·  Entrée : tout l’écran  ·  Échap : annuler"
                    : "Sélectionnez une zone de l’écran  ·  Entrée : tout l’écran  ·  Échap : annuler",
                Foreground = Brushes.White, FontSize = 14,
            },
        };
        canvas.Children.Add(dim);
        canvas.Children.Add(frame);
        canvas.Children.Add(sizeBadge);
        canvas.Children.Add(hint);
        UpdateDim();

        window = new Window
        {
            Content = canvas, Title = "Sélection de zone · PleyCompanion", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, Topmost = true, Background = Brushes.Black, UseLayoutRounding = true, SnapsToDevicePixels = true,
            Left = screen.BoundsInDips.X, Top = screen.BoundsInDips.Y, Width = screen.BoundsInDips.Width, Height = screen.BoundsInDips.Height,
            FontFamily = FontResource(),
        };
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{typeof(RegionSelectionWindow).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
        });
        var bounds = screen.Bounds;
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (!FloatingWindowSupport.AllowsScreenCapture) WindowCaptureExclusion.Exclude(handle);
            FloatingWindowSupport.PlaceInPixels(window, bounds);
        };
        window.Loaded += (_, _) =>
        {
            UpdateDim();
            Canvas.SetLeft(hint, Math.Max(0, (canvas.ActualWidth - hint.ActualWidth) / 2));
            Canvas.SetTop(hint, 28);
            Shown?.Invoke();
        };
        canvas.MouseLeftButtonDown += OnMouseDown;
        canvas.MouseMove += OnMouseMove;
        canvas.MouseLeftButtonUp += OnMouseUp;
        canvas.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            Back();
        };
        canvas.SizeChanged += (_, _) => UpdateDim();
        window.PreviewKeyDown += OnKeyDown;
        window.Deactivated += (_, _) =>
        {
            // Another window took the keyboard (Alt + Tab): the selection gives up rather than stay over the screen.
            if (window is { } open && !open.IsActive && menu is null && dragStart is null) Close(null);
        };
        window.Show();
        previousForeground = FloatingWindowSupport.TakeKeyboardFocus(window);
        canvas.Focus();
    }

    // MARK: - Selecting

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (canvas is null || menu is not null && menu.IsMouseOver) return;
        if (menu is not null) HideMenu();
        dragStart = e.GetPosition(canvas);
        canvas.CaptureMouse();
        if (hint is not null) hint.Visibility = Visibility.Collapsed;
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (canvas is null || dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var at = e.GetPosition(canvas);
        selection = ToImage(start, at);
        UpdateDim();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (canvas is null || dragStart is not { } start) return;
        canvas.ReleaseMouseCapture();
        dragStart = null;
        selection = ToImage(start, e.GetPosition(canvas));
        UpdateDim();
        if (selection is null)
        {
            if (hint is not null) hint.Visibility = Visibility.Visible;
            return;
        }
        Selected();
    }

    private PixelRect? ToImage(Point from, Point to)
    {
        if (canvas is null || request is null || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return null;
        var scaleX = request.Capture.ScreenshotWidthInPixels / canvas.ActualWidth;
        var scaleY = request.Capture.ScreenshotHeightInPixels / canvas.ActualHeight;
        return RegionSelection.FromDrag(from.X * scaleX, from.Y * scaleY, to.X * scaleX, to.Y * scaleY,
            request.Capture.ScreenshotWidthInPixels, request.Capture.ScreenshotHeightInPixels);
    }

    /// <summary>A zone is chosen: its preset action runs at once, otherwise the menu opens beside it.</summary>
    private void Selected()
    {
        if (request is null || selection is not { } zone) return;
        if (request.PresetAction is { } preset)
        {
            Close(new RegionSelectionResult(zone, preset));
            return;
        }
        ShowMenu();
    }

    // MARK: - Keys

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (request is null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var control = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (key == Key.Escape)
        {
            e.Handled = true;
            Back();
            return;
        }
        if (menu is null)
        {
            var width = request.Capture.ScreenshotWidthInPixels;
            var height = request.Capture.ScreenshotHeightInPixels;
            if (key == Key.Enter || (control && key == Key.A))
            {
                e.Handled = true;
                selection ??= RegionSelection.Whole(width, height);
                if (control && key == Key.A) selection = RegionSelection.Whole(width, height);
                UpdateDim();
                Selected();
                return;
            }
            if (selection is { } zone && key is Key.Left or Key.Right or Key.Up or Key.Down)
            {
                e.Handled = true;
                var dx = key == Key.Left ? -1 : key == Key.Right ? 1 : 0;
                var dy = key == Key.Up ? -1 : key == Key.Down ? 1 : 0;
                selection = RegionSelection.Nudge(zone, dx, dy, resize: shift, width, height, step: control ? 10 : 1);
                UpdateDim();
            }
            return;
        }
        switch (key)
        {
            case Key.Down:
            case Key.Up:
                e.Handled = true;
                MoveSelection(key == Key.Down ? 1 : -1);
                return;
            case Key.Enter:
                e.Handled = true;
                if (selectedRow >= 0 && selectedRow < shown.Count) Run(shown[selectedRow]);
                return;
        }
        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        var textSelected = search is { SelectionLength: > 0 } && search.IsKeyboardFocusWithin;
        if (RegionActions.Resolve(virtualKey, control, shift, alt, textSelected) is { } kind)
        {
            e.Handled = true;
            if (request.Menu.FirstOrDefault(entry => entry.Action.Kind == kind) is { } entry) Run(entry);
        }
    }

    /// <summary>Esc or a right click: the menu goes back to the selection, the selection closes the window.</summary>
    private void Back()
    {
        if (menu is not null)
        {
            HideMenu();
            canvas?.Focus();
            return;
        }
        Close(null);
    }

    // MARK: - The menu

    private void ShowMenu()
    {
        if (canvas is null || request is null) return;
        HideMenu();
        search = new TextBox
        {
            FontSize = 15, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(4, 6, 4, 6),
        };
        search.SetResourceReference(TextBox.CaretBrushProperty, "Pley.Accent");
        search.SetResourceReference(TextBox.ForegroundProperty, "Pley.Text");
        search.TextChanged += (_, _) => Fill();
        var placeholder = new TextBlock { Text = "Rechercher une action…", FontSize = 15, Margin = new Thickness(8, 6, 4, 6), IsHitTestVisible = false };
        placeholder.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        search.TextChanged += (_, _) => placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var searchBox = new Grid();
        searchBox.Children.Add(placeholder);
        searchBox.Children.Add(search);
        rows = new StackPanel();
        reasonLine = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 6, 14, 0), Visibility = Visibility.Collapsed };
        reasonLine.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        var footer = new TextBlock
        {
            Text = "↵ Lancer  ·  ↑↓ Choisir  ·  Échap Retour", FontSize = 12, Margin = new Thickness(14, 8, 14, 10),
        };
        footer.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        var divider = new Border { Height = 1, Margin = new Thickness(0, 4, 0, 4) };
        divider.SetResourceReference(Border.BackgroundProperty, "Pley.Divider");
        var layout = new StackPanel();
        layout.Children.Add(new Border { Padding = new Thickness(10, 6, 10, 2), Child = searchBox });
        layout.Children.Add(divider);
        layout.Children.Add(rows);
        layout.Children.Add(reasonLine);
        layout.Children.Add(footer);
        menu = new Border
        {
            Width = MenuWidth, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Child = layout,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.45, Color = Colors.Black },
            Cursor = Cursors.Arrow,
        };
        menu.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        menu.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        menu.MouseLeftButtonDown += (_, e) => e.Handled = true;
        canvas.Children.Add(menu);
        Fill();
        menu.Measure(new Size(MenuWidth, double.PositiveInfinity));
        PlaceMenu(menu.DesiredSize.Height);
        search.Focus();
        Keyboard.Focus(search);
    }

    private void PlaceMenu(double menuHeight)
    {
        if (canvas is null || menu is null || request is null || selection is not { } zone) return;
        var scaleX = canvas.ActualWidth / request.Capture.ScreenshotWidthInPixels;
        var scaleY = canvas.ActualHeight / request.Capture.ScreenshotHeightInPixels;
        var (left, top) = RegionSelection.MenuPlacement(zone.Left * scaleX, zone.Top * scaleY, zone.Right * scaleX, zone.Bottom * scaleY,
            MenuWidth, menuHeight, canvas.ActualWidth, canvas.ActualHeight);
        Canvas.SetLeft(menu, left);
        Canvas.SetTop(menu, top);
    }

    private void Fill()
    {
        if (rows is null || request is null) return;
        shown = RegionActions.Filter(request.Menu, search?.Text ?? "");
        rows.Children.Clear();
        for (var i = 0; i < shown.Count; i++) rows.Children.Add(Row(shown[i], i));
        if (shown.Count == 0)
        {
            var empty = new TextBlock { Text = "Aucune action ne correspond.", Margin = new Thickness(14, 10, 14, 10), FontSize = 13 };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
            rows.Children.Add(empty);
        }
        Select(RegionActions.FirstEnabled(shown));
    }

    private Border Row(RegionMenuEntry entry, int index)
    {
        var glyph = new TextBlock { Text = entry.Action.Glyph, FontSize = 16, Width = 28, VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        glyph.SetResourceReference(TextBlock.ForegroundProperty, entry.IsEnabled ? "Pley.Accent" : "Pley.Text.Secondary");
        var title = new TextBlock { Text = entry.Title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, entry.IsEnabled ? "Pley.Text" : "Pley.Text.Secondary");
        var badge = new Border
        {
            CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = entry.Action.LocalityLabel, FontSize = 11 },
        };
        badge.SetResourceReference(Border.BorderBrushProperty, entry.Action.Locality == RegionActionLocality.Local ? "Pley.Border" : "Pley.Accent");
        ((TextBlock)badge.Child).SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        var key = new TextBlock { Text = entry.Action.ShortcutLabel, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        key.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(glyph, Dock.Left);
        DockPanel.SetDock(key, Dock.Right);
        DockPanel.SetDock(badge, Dock.Right);
        line.Children.Add(glyph);
        line.Children.Add(key);
        line.Children.Add(badge);
        line.Children.Add(title);
        var row = new Border
        {
            Height = RowHeight, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(6, 1, 6, 1), CornerRadius = new CornerRadius(9),
            Background = Brushes.Transparent, Child = line, Tag = index,
            ToolTip = entry.IsEnabled ? entry.Action.Subtitle : entry.DisabledReason,
            Opacity = entry.IsEnabled ? 1 : 0.55,
        };
        AutomationProperties(row, entry);
        row.MouseEnter += (_, _) => { if (entry.IsEnabled) Select(index); };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Run(entry);
        };
        return row;
    }

    private static void AutomationProperties(Border row, RegionMenuEntry entry) =>
        System.Windows.Automation.AutomationProperties.SetName(row,
            $"{entry.Title}, {entry.Action.LocalityLabel}, {entry.Action.ShortcutLabel}" + (entry.IsEnabled ? "" : $", indisponible : {entry.DisabledReason}"));

    private void MoveSelection(int step)
    {
        var next = RegionActions.Move(shown, selectedRow < 0 ? (step > 0 ? -1 : 0) : selectedRow, step);
        Select(next);
    }

    private void Select(int index)
    {
        selectedRow = index;
        if (rows is null) return;
        foreach (var child in rows.Children.OfType<Border>())
        {
            if (child.Tag is int at && at == index) child.SetResourceReference(Border.BackgroundProperty, "Pley.Selection");
            else child.Background = Brushes.Transparent;
        }
        if (reasonLine is null) return;
        var reason = index >= 0 && index < shown.Count ? null : shown.FirstOrDefault(entry => !entry.IsEnabled)?.DisabledReason;
        reasonLine.Text = reason ?? "";
        reasonLine.Visibility = reason is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Run(RegionMenuEntry entry)
    {
        if (selection is not { } zone) return;
        if (!entry.IsEnabled)
        {
            if (reasonLine is not null)
            {
                reasonLine.Text = entry.DisabledReason ?? "";
                reasonLine.Visibility = Visibility.Visible;
            }
            return;
        }
        Close(new RegionSelectionResult(zone, entry.Action.Kind));
    }

    private void HideMenu()
    {
        if (menu is not null) canvas?.Children.Remove(menu);
        menu = null;
        search = null;
        rows = null;
        reasonLine = null;
        shown = [];
        selectedRow = -1;
    }

    // MARK: - Drawing the selection

    /// <summary>The dim everywhere but the selection, the selection's frame and its size.</summary>
    private void UpdateDim()
    {
        if (canvas is null || dim is null || frame is null || sizeBadge is null || sizeText is null || request is null) return;
        var whole = new RectangleGeometry(new Rect(0, 0, Math.Max(canvas.ActualWidth, 1), Math.Max(canvas.ActualHeight, 1)));
        if (selection is not { } zone || canvas.ActualWidth <= 0)
        {
            dim.Data = whole;
            frame.Visibility = Visibility.Collapsed;
            sizeBadge.Visibility = Visibility.Collapsed;
            return;
        }
        var scaleX = canvas.ActualWidth / request.Capture.ScreenshotWidthInPixels;
        var scaleY = canvas.ActualHeight / request.Capture.ScreenshotHeightInPixels;
        var rect = new Rect(zone.Left * scaleX, zone.Top * scaleY, zone.Width * scaleX, zone.Height * scaleY);
        dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, whole, new RectangleGeometry(rect));
        frame.Width = rect.Width;
        frame.Height = rect.Height;
        Canvas.SetLeft(frame, rect.Left);
        Canvas.SetTop(frame, rect.Top);
        frame.Visibility = Visibility.Visible;
        sizeText.Text = RegionSelection.SizeLabel(zone);
        Canvas.SetLeft(sizeBadge, rect.Left);
        Canvas.SetTop(sizeBadge, rect.Top >= 28 ? rect.Top - 26 : rect.Bottom + 6);
        sizeBadge.Visibility = Visibility.Visible;
        if (menu is not null) PlaceMenu(menu.ActualHeight > 0 ? menu.ActualHeight : menu.DesiredSize.Height);
    }

    // MARK: - Closing

    private void Close(RegionSelectionResult? result)
    {
        var report = done;
        done = null;
        // Cleared first: handing the keyboard back deactivates the window, whose handler must then find nothing to close.
        var open = window;
        window = null;
        if (open is not null)
        {
            FloatingWindowSupport.ReturnKeyboardFocus(open, previousForeground);
            open.Close();
        }
        canvas = null;
        dim = null;
        frame = null;
        sizeBadge = null;
        sizeText = null;
        hint = null;
        menu = null;
        search = null;
        rows = null;
        reasonLine = null;
        request = null;
        selection = null;
        dragStart = null;
        shown = [];
        selectedRow = -1;
        previousForeground = 0;
        report?.Invoke(result);
    }

    // MARK: - The probe's hand

    /// <summary>Selects <paramref name="zone"/> (the picture's pixels) as a drag would, then opens the menu.</summary>
    internal void SelectForProbe(PixelRect zone)
    {
        if (request is null) return;
        selection = zone;
        UpdateDim();
        Selected();
    }

    /// <summary>The menu's lines as shown now (after a search).</summary>
    internal IReadOnlyList<RegionMenuEntry> ShownForProbe => shown;

    /// <summary>Types in the menu's search field.</summary>
    internal void SearchForProbe(string text)
    {
        if (search is not null) search.Text = text;
    }

    /// <summary>Runs an action as its Ctrl key would.</summary>
    internal bool RunForProbe(RegionActionKind kind)
    {
        if (request?.Menu.FirstOrDefault(entry => entry.Action.Kind == kind) is not { } entry || !entry.IsEnabled) return false;
        Run(entry);
        return true;
    }

    internal bool MenuIsOpen => menu is not null;

    /// <summary>The window's handle once shown, 0 otherwise.</summary>
    internal nint HandleForProbe => window is null ? 0 : new WindowInteropHelper(window).Handle;

    /// <summary>The picture with the selection and the menu, for the probe's screenshots.</summary>
    internal UIElement? ContentForProbe => canvas;

    internal void BackForProbe() => Back();

    // MARK: - Helpers

    private static BitmapSource? Decode(byte[] data)
    {
        try
        {
            using var stream = new System.IO.MemoryStream(data);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is NotSupportedException or System.IO.FileFormatException or System.IO.IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private static FontFamily FontResource() =>
        Application.Current?.TryFindResource("Pley.Font") as FontFamily ?? new FontFamily("Segoe UI Variable Text, Segoe UI");
}
