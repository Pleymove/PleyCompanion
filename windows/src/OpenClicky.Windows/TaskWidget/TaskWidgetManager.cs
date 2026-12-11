// Runs the floating tasks widget: shows or hides it (switched on, « Masquer pendant… », a full-screen app in front),
// puts it on its screen and corner in physical pixels for that screen's scale, opens the pill's list after the pointer
// has rested on it, lets clicks through in passive mode (its handle wakes it), follows the screens being plugged,
// unplugged or rescaled, and keeps every choice in the preferences (TaskWidgetSettings). The rules are Core's
// (OpenClicky.Core.TaskWidget); this class only applies them.
//
// The pointer is polled (GetCursorPos, every 100 ms while it is near the widget, 250 ms otherwise) only while the
// widget is on screen; the full-screen check and the backdrop reading of the transparent look run every 2 s while the
// widget is switched on. Nothing runs at all while it is off.

using System.Windows;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Platform;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskWidget;
using OpenClicky.Windows.Island;
using OpenClicky.Windows.Notes;
using OpenClicky.Windows.Overlay;

namespace OpenClicky.Windows.TaskWidget;

internal sealed class TaskWidgetManager : IDisposable
{
    private readonly Preferences preferences;
    private readonly TaskWidgetSettings settings;
    private readonly IScreens screens;
    private readonly TaskWidgetHover hover;
    private readonly TaskWidgetPassive passive = new();
    private readonly DispatcherTimer pointerTimer;
    private readonly DispatcherTimer slowTimer;
    private readonly IDisposable settingsObservation;
    private TaskWidgetWindow? window;
    private TaskWidgetGrip? grip;
    private bool fullScreenInFront;
    private bool applyScheduled;
    private (string View, int Max, TaskWidgetFields Fields)? shownBoard;
    private bool disposed;
    private nint keyboardBefore;
    private IDisposable? typingHold;
    private IDisposable? menuHold;
    private (int CursorX, double Width)? resizeStart;
    private double? resizingWidth;
    private bool autoDarkText;
    private PixelRect shownRect;
    private ScreenInfo? shownScreen;

    /// <summary>The app's widget, once started (null in tests and before startup).</summary>
    public static TaskWidgetManager? Current { get; private set; }

    /// <summary>Starts the widget's manager; the widget shows only if it was switched on. Call once, on the UI thread.</summary>
    public static TaskWidgetManager Start(Preferences preferences, IScreens screens)
    {
        Current?.Dispose();
        Current = new TaskWidgetManager(preferences, screens);
        return Current;
    }

    /// <summary>« Épingler le widget » (from the notch): switched on and shown now, even if it was hidden for a while.</summary>
    public static void Pin()
    {
        if (Current is not { } manager) return;
        manager.settings.HiddenUntil = null;
        manager.settings.IsEnabled = true;
        manager.ScheduleApply();
    }

    public static bool IsPinned => Current?.settings.IsEnabled == true;

    private TaskWidgetManager(Preferences preferences, IScreens screens)
    {
        this.preferences = preferences;
        this.screens = screens;
        settings = new TaskWidgetSettings(preferences);
        hover = new TaskWidgetHover(TimeSpan.FromMilliseconds(settings.HoverDelayMs));
        pointerTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        pointerTimer.Tick += (_, _) => PollPointer();
        slowTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        slowTimer.Tick += (_, _) => SlowTick();
        settingsObservation = settings.Observe(ScheduleApply);
        screens.DisplaysChanged += OnDisplaysChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        Apply();
    }

    /// <summary>The window (Windows probe).</summary>
    internal TaskWidgetWindow? Window => window;

    /// <summary>The passive handle (Windows probe).</summary>
    internal TaskWidgetGrip? Grip => grip;

    internal TaskWidgetSettings Settings => settings;

    /// <summary>Whether clicks go through the widget now (Windows probe).</summary>
    internal bool LetsClicksThrough => passive.LetsClicksThrough(settings.IsPassive) && typingHold is null && menuHold is null;

    /// <summary>The rectangle applied last, in physical pixels (Windows probe).</summary>
    internal PixelRect ShownRect => shownRect;

    /// <summary>Why the widget is or is not on screen now.</summary>
    internal TaskWidgetVisibilityReason Visibility =>
        TaskWidgetVisibility.Decide(settings.IsEnabled, settings.HiddenUntil, DateTimeOffset.Now, settings.HidesInFullScreen, fullScreenInFront);

    // MARK: - Applying

    internal void ScheduleApply()
    {
        if (applyScheduled || disposed) return;
        applyScheduled = true;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            applyScheduled = false;
            Apply();
        }, DispatcherPriority.Background);
    }

    /// <summary>Everything at once, from the settings and the moment: cheap enough to run after any change.</summary>
    internal void Apply()
    {
        if (disposed) return;
        hover.OpenDelay = TimeSpan.FromMilliseconds(settings.HoverDelayMs);
        if (settings.IsEnabled) { if (!slowTimer.IsEnabled) slowTimer.Start(); }
        else slowTimer.Stop();
        if (Visibility != TaskWidgetVisibilityReason.Shown)
        {
            HideWindows();
            return;
        }
        var allScreens = screens.All();
        if (TaskWidgetLayout.ScreenFor(allScreens, settings.ScreenDeviceName) is not { } screen)
        {
            HideWindows();
            return;
        }
        var current = EnsureWindow();
        var mode = settings.Mode;
        var showList = mode != TaskWidgetMode.Compact || hover.IsOpen || typingHold is not null;
        var alignsRight = TaskWidgetLayout.AlignsRight(settings.Anchor, settings.FreeX);
        var growsUp = TaskWidgetLayout.GrowsUpward(settings.Anchor, settings.FreeY);
        current.Present(showList, mode, settings.Opacity, settings.IsPassive, alignsRight);
        if (mode != TaskWidgetMode.Transparent) current.SetPaint(TaskPaint.Dark);
        // A new view, number of tasks or set of details redraws the list now, not at the engine's next change (Revue Codex).
        var board = (settings.ViewId, settings.MaxTasks, settings.Fields);
        if (shownBoard != board)
        {
            shownBoard = board;
            current.Board.Refresh();
        }
        UpdateHeader(current);

        var scale = screen.Scale > 0 ? screen.Scale : 1;
        var work = screen.WorkArea.IsEmpty ? screen.Bounds : screen.WorkArea;
        var maxHeightDips = work.Height / scale - 2 * TaskWidgetLayout.CornerMargin;
        PixelRect rect;
        if (!showList)
        {
            rect = TaskWidgetLayout.Place(allScreens, screen.DeviceName, settings.Anchor, settings.FreeX, settings.FreeY,
                TaskWidgetWindow.PillWidth, TaskWidgetWindow.PillHeight)!.Rect;
        }
        else
        {
            var width = resizingWidth ?? settings.Width;
            var height = current.ListHeight(width, maxHeightDips);
            if (mode == TaskWidgetMode.Compact)
            {
                var pill = TaskWidgetLayout.Place(allScreens, screen.DeviceName, settings.Anchor, settings.FreeX, settings.FreeY,
                    TaskWidgetWindow.PillWidth, TaskWidgetWindow.PillHeight)!.Rect;
                rect = TaskWidgetLayout.ExpandFrom(pill, work, (int)Math.Round(width * scale), (int)Math.Round(height * scale), growsUp, alignsRight);
            }
            else
            {
                rect = TaskWidgetLayout.Place(allScreens, screen.DeviceName, settings.Anchor, settings.FreeX, settings.FreeY, width, height)!.Rect;
            }
        }
        // The window's own size in DIPs of its screen, then the exact pixels (SetWindowPos), as the island does.
        current.Width = rect.Width / scale;
        current.Height = rect.Height / scale;
        if (!current.IsVisible) current.Show();
        FloatingWindowSupport.PlaceInPixels(current, rect);
        shownRect = rect;
        shownScreen = screen;
        ApplyStyles();
        PlaceGrip(rect, scale, alignsRight);
        if (!pointerTimer.IsEnabled) pointerTimer.Start();
    }

    private TaskWidgetWindow EnsureWindow()
    {
        if (window is not null) return window;
        window = new TaskWidgetWindow(settings, () => new TaskBoardOptions(settings.ViewId, settings.MaxTasks, settings.Fields), BeginTyping, EndTyping);
        window.PillClicked += () =>
        {
            hover.OpenNow();
            Apply();
        };
        window.DragFinished += OnDragFinished;
        window.Resizing += OnResizing;
        window.ResizeFinished += OnResizeFinished;
        window.ContentChanged += ScheduleApply;
        window.MenuRequested += ShowMenu;
        return window;
    }

    private void UpdateHeader(TaskWidgetWindow current)
    {
        var board = current.Board.Board ?? TaskLines.Board(TaskBoardSource.Snapshot, settings.ViewId, settings.MaxTasks, DateTime.Now);
        var spoken = !board.IsConnected ? "aucune base connectée"
            : board.Remaining == 0 ? "aucune tâche restante" : board.Remaining == 1 ? "1 tâche restante" : $"{board.Remaining} tâches restantes";
        current.SetHeader(board.ViewName, board.CountLabel, spoken);
    }

    private void ApplyStyles()
    {
        if (window is null) return;
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        // While typing the window is a normal one (it holds the keyboard); otherwise non-activating.
        FloatingWindowSupport.SetExtendedStyles(handle, clickThrough: LetsClicksThrough, noActivate: typingHold is null);
        window.AllowsActivation = typingHold is not null;
    }

    private void PlaceGrip(PixelRect rect, double scale, bool alignsRight)
    {
        if (!settings.IsPassive)
        {
            grip?.Hide();
            return;
        }
        grip ??= new TaskWidgetGrip(() =>
        {
            if (passive.IsAwake) passive.Sleep();
            else passive.Wake();
            Apply();
        });
        var size = (int)Math.Round(TaskWidgetGrip.Size * scale);
        var inset = (int)Math.Round(4 * scale);
        // On the widget's top corner on the side of its anchor, over the list.
        var left = alignsRight ? rect.Right - size - inset : rect.Left + inset;
        var gripRect = new PixelRect(left, rect.Top + inset, size, size);
        grip.Width = TaskWidgetGrip.Size;
        grip.Height = TaskWidgetGrip.Size;
        if (!grip.IsVisible) grip.Show();
        FloatingWindowSupport.PlaceInPixels(grip, gripRect);
        grip.SetAwake(passive.IsAwake);
    }

    private void HideWindows()
    {
        pointerTimer.Stop();
        if (typingHold is not null) EndTyping();
        window?.Hide();
        grip?.Hide();
        if (!hover.IsHeld) hover.CloseNow(pointerInside: false);
    }

    // MARK: - Pointer and the slow tick

    private void PollPointer()
    {
        if (window is not { IsVisible: true }) return;
        var cursor = FloatingWindowSupport.CursorPixel();
        var inside = shownRect.Inflated(2).Contains(cursor);
        var now = DateTimeOffset.Now;
        // A passive widget does not open under a pointer that is only passing by: its handle wakes it first.
        var hoverCounts = settings.Mode == TaskWidgetMode.Compact && !LetsClicksThrough;
        var changed = hover.Update(inside && hoverCounts, now);
        if (passive.Update(inside, typingHold is not null || menuHold is not null, now)) changed = true;
        window.SetPointerInside(inside, hover.Progress(now));
        pointerTimer.Interval = TimeSpan.FromMilliseconds(inside || hover.IsOpen || passive.IsAwake ? 100 : 250);
        if (changed) Apply();
    }

    private void SlowTick()
    {
        var before = Visibility;
        fullScreenInFront = settings.HidesInFullScreen && FullScreenApp.IsInFront();
        if (Visibility != before || (before != TaskWidgetVisibilityReason.Shown && window is { IsVisible: true })) Apply();
        if (settings.HiddenUntil is { } until && until <= DateTimeOffset.Now) settings.HiddenUntil = null;
        SampleBackdrop();
    }

    /// <summary>The transparent list's automatic colour: dark text above a light page, light above a dark one, read from
    /// a thin band around the widget as Pley Notes does (NoteBackdropSampler), never with « Ne pas regarder l’écran ».</summary>
    internal void SampleBackdropNow() => SampleBackdrop();

    private void SampleBackdrop()
    {
        if (window is not { IsVisible: true, ShowsList: true } || settings.Mode != TaskWidgetMode.Transparent) return;
        // High contrast: the system's colours on the system's background, whatever is behind (Revue Codex).
        if (SystemParameters.HighContrast)
        {
            if (window.Paint.IsLight) window.SetPaint(TaskPaint.Dark);
            return;
        }
        if (preferences.GetBool(Core.ScreenUnderstanding.ScreenPrivacySettings.PausedKey)) return;
        if (NoteBackdropSampler.Luminance(window) is not { } luminance) return;
        var dark = NoteBackdrop.WantsDarkText(luminance, autoDarkText);
        if (dark == autoDarkText && window.Paint.IsLight == dark) return;
        autoDarkText = dark;
        window.SetPaint(dark ? TaskPaint.Light : TaskPaint.Dark);
    }

    // MARK: - Typing, menus, dragging and resizing

    private void BeginTyping()
    {
        if (window is null || typingHold is not null) return;
        typingHold = hover.Hold();
        passive.Wake();
        Apply();
        keyboardBefore = FloatingWindowSupport.TakeKeyboardFocus(window);
    }

    private void EndTyping()
    {
        if (typingHold is null) return;
        typingHold.Dispose();
        typingHold = null;
        // The keyboard goes back to the app it came from only if the widget still has it: a click in another app that
        // ended the typing keeps that app in front.
        if (window is not null) FloatingWindowSupport.ReturnKeyboardFocus(window, window.IsActive ? keyboardBefore : 0);
        keyboardBefore = 0;
        ScheduleApply();
    }

    private void OnDragFinished(PixelRect rect)
    {
        if (window is null) return;
        // In the pill's mode the open list is dragged by its header: the pill goes where the list's anchored corner is.
        if (settings.Mode == TaskWidgetMode.Compact && window.ShowsList && shownScreen is { } screen)
        {
            var scale = screen.Scale > 0 ? screen.Scale : 1;
            var pillWidth = (int)Math.Round(TaskWidgetWindow.PillWidth * scale);
            var pillHeight = (int)Math.Round(TaskWidgetWindow.PillHeight * scale);
            var alignsRight = TaskWidgetLayout.AlignsRight(settings.Anchor, settings.FreeX);
            var growsUp = TaskWidgetLayout.GrowsUpward(settings.Anchor, settings.FreeY);
            rect = new PixelRect(alignsRight ? rect.Right - pillWidth : rect.Left, growsUp ? rect.Bottom - pillHeight : rect.Top, pillWidth, pillHeight);
        }
        if (TaskWidgetLayout.Drop(screens.All(), rect) is not { } drop) return;
        settings.ScreenDeviceName = drop.ScreenDeviceName;
        settings.FreeX = drop.FreeX;
        settings.FreeY = drop.FreeY;
        settings.Anchor = drop.Anchor;
        ScheduleApply();
    }

    private void OnResizing(double _)
    {
        if (shownScreen is not { } screen) return;
        var cursor = FloatingWindowSupport.CursorPixel();
        resizeStart ??= (cursor.X, settings.Width);
        var scale = screen.Scale > 0 ? screen.Scale : 1;
        var moved = (cursor.X - resizeStart.Value.CursorX) / scale;
        var alignsRight = TaskWidgetLayout.AlignsRight(settings.Anchor, settings.FreeX);
        resizingWidth = TaskWidgetSettings.ClampWidth(resizeStart.Value.Width + (alignsRight ? -moved : moved));
        ScheduleApply();
    }

    private void OnResizeFinished()
    {
        if (resizingWidth is { } width) settings.Width = width;
        resizingWidth = null;
        resizeStart = null;
        ScheduleApply();
    }

    private void ShowMenu(UIElement anchor)
    {
        var menu = TaskUi.Menu();
        menuHold ??= hover.Hold();
        menu.Closed += (_, _) =>
        {
            menuHold?.Dispose();
            menuHold = null;
            ScheduleApply();
        };
        ApplyStyles();

        var snapshot = TaskBoardSource.Snapshot;
        menu.Items.Add(TaskUi.Submenu("Vue", snapshot.Views.Select(view =>
            TaskUi.Item(view.IsInterpretable ? view.Name : $"{view.Name} (non prise en charge)", () => settings.ViewId = view.Id,
                isChecked: view.Id == settings.ViewId, isEnabled: view.IsInterpretable))));
        menu.Items.Add(TaskUi.Submenu("Apparence", TaskWidgetSettings.Modes.Select(mode =>
            TaskUi.Item(TaskWidgetSettings.Title(mode), () => settings.Mode = mode, isChecked: settings.Mode == mode))));
        menu.Items.Add(TaskUi.Submenu("Opacité de la fenêtre", new[] { 1.0, 0.9, 0.75, 0.6, 0.45 }.Select(opacity =>
            TaskUi.Item($"{opacity * 100:0} %", () => { settings.Opacity = opacity; if (settings.Mode != TaskWidgetMode.Floating) settings.Mode = TaskWidgetMode.Floating; },
                isChecked: Math.Abs(settings.Opacity - opacity) < 0.01))));
        menu.Items.Add(TaskUi.Submenu("Position", TaskWidgetSettings.Anchors.Select(anchor =>
            TaskUi.Item(TaskWidgetSettings.Title(anchor), () => settings.Anchor = anchor, isChecked: settings.Anchor == anchor))));
        var allScreens = screens.All();
        if (allScreens.Count > 1)
        {
            var current = TaskWidgetLayout.ScreenFor(allScreens, settings.ScreenDeviceName);
            menu.Items.Add(TaskUi.Submenu("Écran", allScreens.Select((screen, index) =>
                TaskUi.Item(screen.IsPrimary ? $"Écran {index + 1} (principal)" : $"Écran {index + 1}", () => settings.ScreenDeviceName = screen.DeviceName,
                    isChecked: current?.DeviceName == screen.DeviceName))));
        }
        menu.Items.Add(TaskUi.Submenu("Nombre de tâches", TaskWidgetSettings.MaxTaskChoices.Select(count =>
            TaskUi.Item(count.ToString(System.Globalization.CultureInfo.InvariantCulture), () => settings.MaxTasks = count, isChecked: settings.MaxTasks == count))));
        var fields = settings.Fields;
        menu.Items.Add(TaskUi.Submenu("Informations affichées", new[]
        {
            (TaskWidgetFields.Due, "Échéance"), (TaskWidgetFields.Priority, "Priorité"), (TaskWidgetFields.Project, "Projet"), (TaskWidgetFields.Tags, "Étiquettes"),
        }.Select(field => TaskUi.Item(field.Item2, () => settings.Fields = fields ^ field.Item1, isChecked: fields.HasFlag(field.Item1)))));
        menu.Items.Add(TaskUi.Submenu("Délai d’ouverture au survol", TaskWidgetSettings.HoverDelayChoices.Select(choice =>
            TaskUi.Item(choice.Title, () => settings.HoverDelayMs = choice.Milliseconds, isChecked: settings.HoverDelayMs == choice.Milliseconds))));
        menu.Items.Add(TaskUi.Divider());
        menu.Items.Add(TaskUi.Item("Mode passif (les clics traversent le widget)", () =>
        {
            passive.Sleep();
            settings.IsPassive = !settings.IsPassive;
        }, isChecked: settings.IsPassive));
        menu.Items.Add(TaskUi.Item("Masquer en plein écran (concentration)", () => settings.HidesInFullScreen = !settings.HidesInFullScreen,
            isChecked: settings.HidesInFullScreen));
        menu.Items.Add(TaskUi.Submenu("Masquer pendant", TaskWidgetVisibility.HideChoices.Select(choice =>
            TaskUi.Item(choice.Title, () => settings.HiddenUntil = choice.Until(DateTimeOffset.Now)))));
        menu.Items.Add(TaskUi.Divider());
        menu.Items.Add(TaskUi.Item("Ouvrir le gestionnaire de tâches", () => TaskActions.OpenManager(settings.ViewId)));
        menu.Items.Add(TaskUi.Item("Fermer le widget", () => settings.IsEnabled = false));
        TaskUi.Open(menu, anchor);
        LastMenu = menu;
    }

    /// <summary>The menu opened last (Windows probe).</summary>
    internal System.Windows.Controls.ContextMenu? LastMenu { get; private set; }

    // MARK: - System changes

    private void OnDisplaysChanged() => Application.Current?.Dispatcher.BeginInvoke(ScheduleApply);

    private void OnSystemParametersChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName is nameof(SystemParameters.HighContrast) or nameof(SystemParameters.WorkArea)) ScheduleApply();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pointerTimer.Stop();
        slowTimer.Stop();
        settingsObservation.Dispose();
        screens.DisplaysChanged -= OnDisplaysChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        typingHold?.Dispose();
        menuHold?.Dispose();
        window?.Close();
        grip?.Close();
        window = null;
        grip = null;
        if (ReferenceEquals(Current, this)) Current = null;
    }
}
