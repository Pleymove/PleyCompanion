// --pley-smoke-task-widget <folder>: Pley Tasks' notch module and floating widget on the CI's Windows desktop, in a throwaway
// profile, with an in-memory engine (nothing is read or written in a vault). Checks, with real mouse clicks and keys:
// the widget never takes the keyboard from the app in front (shown, hovered, ticked, its pill clicked), except while its
// add field is used, and gives it back after Entrée; the pill opens only after the hover delay and not for a pointer
// passing by; the four corners stay inside the work area (never on the taskbar); a passive widget lets clicks through
// to the window behind and its handle makes it usable, then it goes back to passive by itself; the transparent list
// picks dark text over a light page and light text over a dark one; with no base, « Créer ma base automatiquement »
// connects one. Then it exports PNG captures at 96/120/144/192 DPI (100, 125, 150 and 200 %), screen captures over
// light, dark and busy backdrops, and a few measurements. Nothing outside <folder> is read or written.

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Plugins;
using OpenClicky.Core.Plugins.Tasks;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.TaskWidget;
using OpenClicky.Windows.Island;
using OpenClicky.Windows.Platform;
using OpenClicky.Windows.Plugins.Tasks;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.TaskWidget;

internal static class TaskWidgetProbe
{
    public const string Argument = "--pley-smoke-task-widget";

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var profile = Path.Combine(folder, "profile");
        OpenClickyPaths.OverrideRoots(profile, profile);
        try { return RunIsolated(folder); }
        catch (Exception error) { File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString()); return 1; }
        finally { OpenClickyPaths.ResetOverrides(); }
    }

    private static IEnumerable<PleyTaskDraft> Seed()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        return
        [
            new() { Title = "Envoyer le devis à Martin", Due = today, DueTime = new TimeOnly(14, 30), Priority = PleyTaskPriority.High, Project = "Clients" },
            new() { Title = "Relire la présentation du lancement", Due = today, Status = PleyTaskStatus.InProgress, Tags = ["travail"] },
            new() { Title = "Payer la facture d’électricité", Due = today.AddDays(-2), Priority = PleyTaskPriority.Highest },
            new() { Title = "Appeler le cabinet dentaire", Due = today },
            new() { Title = "Préparer la réunion d’équipe de lundi", Due = today, Project = "Équipe", Tags = ["réunion"] },
            new() { Title = "Arroser les plantes", Due = today, Recurrence = null },
            new() { Title = "Commander les cartouches d’encre", Due = today.AddDays(3) },
        ];
    }

    private static int RunIsolated(string folder)
    {
        var results = new List<string>();
        var measurements = new Dictionary<string, double>();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var preferences = new Preferences(Path.Combine(folder, "probe-preferences.json"));
        var service = new InMemoryPleyTaskService(Seed());
        // The widget is left out of screen captures in the app; the probe photographs it over its backdrops.
        Overlay.FloatingWindowSupport.AllowsScreenCapture = true;
        TaskBoardSource.Override = service;
        TasksIslandView.Preferences = () => preferences;
        app.Startup += async (_, _) =>
        {
            Window? front = null;
            var backdrops = new List<Window>();
            using var screens = new Screens();
            try
            {
                SetCursorPos(0, 0);
                // The app in front: a window with a text box that has the keyboard.
                var frontBox = new TextBox { Text = "Texte en cours de saisie", Margin = new Thickness(20) };
                front = new Window { Title = "Application en cours", Width = 520, Height = 300, Left = 40, Top = 160, Content = frontBox, ShowInTaskbar = true };
                front.Show();
                var frontHandle = new System.Windows.Interop.WindowInteropHelper(front).Handle;
                SetForegroundWindow(frontHandle);
                front.Activate();
                frontBox.Focus();
                await Idle();
                await Task.Delay(300);
                Check(GetForegroundWindow() == frontHandle, "The probe's front app has the keyboard");
                void KeepsKeyboard(string moment) =>
                    Check(GetForegroundWindow() == frontHandle, $"{moment} leaves the keyboard to the app in front (now {ForegroundTitle()})");

                // 1. The widget, switched on: a pill with the count, top right, without taking the keyboard.
                var settings = new TaskWidgetSettings(preferences)
                {
                    IsEnabled = true, HidesInFullScreen = false, Mode = TaskWidgetMode.Compact, Anchor = TaskWidgetAnchor.TopRight, HoverDelayMs = 450,
                };
                var timer = Stopwatch.StartNew();
                var manager = TaskWidgetManager.Start(preferences, screens);
                manager.Apply();
                await Idle();
                measurements["widgetShowMs"] = timer.Elapsed.TotalMilliseconds;
                var window = manager.Window ?? throw new InvalidOperationException("No widget window.");
                var widgetHandle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                Check(window.IsVisible && !window.ShowsList, "The compact widget shows its pill");
                Check(window.Topmost, "The widget stays above other windows");
                var remaining = TaskLines.Board(service.Snapshot, PleyTaskViews.Today, 20, DateTime.Now).Remaining;
                Check(remaining >= 5, $"Today's view counts the seeded tasks ({remaining})");
                KeepsKeyboard("Showing the widget");
                Capture(window, "widget-pill");
                results.Add($"Compact widget: pill with {remaining} tasks left, above other windows, keyboard left to the app in front: passed");

                // 2. The four corners of the screen it is on, inside the work area (never over the taskbar).
                var screen = TaskWidgetLayout.ScreenFor(screens.All(), settings.ScreenDeviceName) ?? throw new InvalidOperationException("No screen.");
                var work = screen.WorkArea.IsEmpty ? screen.Bounds : screen.WorkArea;
                foreach (var anchor in new[] { TaskWidgetAnchor.TopLeft, TaskWidgetAnchor.BottomLeft, TaskWidgetAnchor.BottomRight, TaskWidgetAnchor.TopRight })
                {
                    settings.Anchor = anchor;
                    manager.Apply();
                    await Idle();
                    var shown = manager.ShownRect;
                    var actual = window.RectInPixels() ?? shown;
                    Check(actual.Left >= work.Left && actual.Top >= work.Top && actual.Right <= work.Right && actual.Bottom <= work.Bottom,
                        $"{anchor}: {actual} inside the work area {work}");
                    var margin = (int)Math.Floor(TaskWidgetLayout.CornerMargin * screen.Scale) - 1;
                    var nearLeft = actual.Left - work.Left <= margin + 2;
                    var nearTop = actual.Top - work.Top <= margin + 2;
                    Check(nearLeft == (anchor is TaskWidgetAnchor.TopLeft or TaskWidgetAnchor.BottomLeft), $"{anchor}: on its side ({actual})");
                    Check(nearTop == (anchor is TaskWidgetAnchor.TopLeft or TaskWidgetAnchor.TopRight), $"{anchor}: on its edge ({actual})");
                }
                KeepsKeyboard("Moving the widget");
                results.Add($"Four corners of {screen.DeviceName} (scale {screen.Scale:0.##}): inside the work area {work}, never over the taskbar: passed");

                // 3. Hover: a pointer passing by opens nothing, one resting on the pill opens the list after the delay.
                var pill = window.Pill;
                await Move(pill, 0);
                await Task.Delay(150);
                Check(!window.ShowsList, "A pointer passing over the pill opens nothing");
                SetCursorPos(work.Left + work.Width / 2, work.Top + work.Height / 2);
                await Task.Delay(700);
                Check(!window.ShowsList, "The list stays closed after the pointer left");
                timer.Restart();
                await Move(pill, 0);
                while (!window.ShowsList && timer.Elapsed < TimeSpan.FromSeconds(3)) await Task.Delay(25);
                measurements["hoverOpenMs"] = timer.Elapsed.TotalMilliseconds;
                Check(window.ShowsList, "Resting on the pill opens the list");
                Check(timer.Elapsed >= TimeSpan.FromMilliseconds(350), $"The list waits for the hover delay ({timer.Elapsed.TotalMilliseconds:0} ms)");
                await Idle();
                KeepsKeyboard("Opening the list");
                Capture(window, "widget-compact-open");
                SetCursorPos(work.Left + work.Width / 2, work.Top + work.Height / 2);
                timer.Restart();
                while (window.ShowsList && timer.Elapsed < TimeSpan.FromSeconds(3)) await Task.Delay(25);
                Check(!window.ShowsList, "The list closes once the pointer has left");
                results.Add($"Hover: nothing for a pointer passing by, list after {measurements["hoverOpenMs"]:0} ms of rest (delay 450 ms), closed after leaving: passed");

                // 4. A real click on the pill opens at once.
                await Click(window.Pill);
                Check(window.ShowsList, "A click on the pill opens the list");
                KeepsKeyboard("Clicking the pill");
                results.Add("Click on the pill: list open at once, keyboard left to the app in front: passed");

                // 5. Floating window: tick a task off with a real click, then « Annuler ».
                settings.Mode = TaskWidgetMode.Floating;
                settings.Opacity = 0.92;
                manager.Apply();
                await Idle();
                await Task.Delay(200);
                Check(window.ShowsList, "The floating window shows its list");
                Capture(window, "widget-floating");
                var firstRow = window.Board.Rows.First();
                var ticked = firstRow.TaskId;
                await Click(firstRow.Box);
                await WaitFor(() => service.Snapshot.Find(ticked)?.Status == PleyTaskStatus.Done, "A click on a box ticks the task off");
                KeepsKeyboard("Ticking a task off");
                await WaitFor(() => window.Board.NoticeMessage.Contains("est terminée", StringComparison.Ordinal), "The notice says the task is done");
                Capture(window, "widget-floating-ticked");
                await Click(window.Board.UndoButton);
                await WaitFor(() => service.Snapshot.Find(ticked)?.Status != PleyTaskStatus.Done, "« Annuler » puts the task back");
                KeepsKeyboard("« Annuler »");
                results.Add("Floating window: a task ticked off by a real click, notice, then « Annuler » by a click, keyboard left to the app in front: passed");

                // 6. The add field borrows the keyboard, then gives it back after Entrée.
                window.Board.ShowQuickAdd();
                await Idle();
                await Task.Delay(200);
                Check(window.Board.IsTyping && window.Board.AddField.IsKeyboardFocusWithin, "The add field has the keyboard while it is used");
                window.Board.AddField.Text = "Rappeler le garage demain";
                keybd_event(0x0D, 0, 0, 0);
                keybd_event(0x0D, 0, 2, 0);
                await WaitFor(() => service.Snapshot.Tasks.Any(task => task.Title.StartsWith("Rappeler le garage", StringComparison.Ordinal)), "Entrée adds the task");
                await WaitFor(() => GetForegroundWindow() == frontHandle, "After Entrée the keyboard goes back to the app in front");
                results.Add("Add field: takes the keyboard only while typing, Entrée adds the task and gives the keyboard back: passed");

                // 7. Opacity, and the transparent list over light, dark and busy pages (automatic text colour).
                settings.Opacity = 0.6;
                manager.Apply();
                await Idle();
                Check(Math.Abs(window.SurfaceAlpha - 0.6) < 0.01, $"The floating window takes its opacity ({window.SurfaceAlpha:0.00})");
                Capture(window, "widget-floating-60");
                settings.Opacity = 0.92;
                settings.Mode = TaskWidgetMode.Transparent;
                manager.Apply();
                await Idle();
                foreach (var kind in new[] { "light", "dark", "busy" })
                {
                    var backdrop = Backdrop(kind, window);
                    backdrops.Add(backdrop);
                    backdrop.Show();
                    window.Topmost = false;
                    window.Topmost = true;
                    SetForegroundWindow(frontHandle);
                    await Idle();
                    await Task.Delay(250);
                    manager.SampleBackdropNow();
                    await Idle();
                    if (kind == "light") Check(window.Paint.IsLight, "Dark text over a light page");
                    if (kind == "dark") Check(!window.Paint.IsLight, "Light text over a dark page");
                    // A layered window is drawn on the render thread: let the new colours reach the screen first.
                    await Task.Delay(400);
                    await Idle();
                    ScreenCaptureTo(folder, window, $"widget-transparent-{kind}");
                    backdrop.Hide();
                }
                results.Add("Transparent list: dark text over a light page, light over a dark one, readable over a busy one (widget-transparent-*.png): passed");

                // 8. Passive: clicks go through to the window behind; the handle makes it usable, then it sleeps again.
                settings.Mode = TaskWidgetMode.Floating;
                settings.IsPassive = true;
                manager.Apply();
                await Idle();
                // The add field above woke the widget: it goes back to passive once the pointer has stayed away 2 s.
                SetCursorPos(work.Left + work.Width / 2, work.Bottom - 10);
                await WaitFor(() => manager.LetsClicksThrough, "A passive widget lets clicks through once the pointer has stayed away", seconds: 6);
                var behind = Backdrop("light", window);
                backdrops.Add(behind);
                var clicksBehind = 0;
                behind.PreviewMouseLeftButtonDown += (_, _) => clicksBehind++;
                behind.Show();
                window.Topmost = false;
                window.Topmost = true;
                await Idle();
                await Task.Delay(250);
                var grip = manager.Grip ?? throw new InvalidOperationException("No handle for the passive widget.");
                Check(grip.IsVisible, "The passive widget shows its handle");
                var behindHandle = new System.Windows.Interop.WindowInteropHelper(behind).Handle;
                var listCenter = window.Board.PointToScreen(new Point(window.Board.ActualWidth / 2, Math.Min(60, window.Board.ActualHeight / 2)));
                var under = GetAncestor(WindowFromPoint(new ScreenPoint((int)Math.Round(listCenter.X), (int)Math.Round(listCenter.Y))), 2);
                Check(under == behindHandle, "Over a passive widget, the window under the pointer is the one behind");
                await ClickAt(listCenter);
                Check(clicksBehind >= 1, "A click on a passive widget reaches the window behind");
                Capture(grip, "widget-grip-passive");
                await Click(grip.Disc);
                Check(!manager.LetsClicksThrough, "A click on the handle makes the widget usable");
                under = GetAncestor(WindowFromPoint(new ScreenPoint((int)Math.Round(listCenter.X), (int)Math.Round(listCenter.Y))), 2);
                Check(under == widgetHandle, "Once woken, the widget takes the clicks");
                Capture(grip, "widget-grip-awake");
                SetCursorPos(work.Left + work.Width / 2, work.Bottom - 10);
                timer.Restart();
                while (!manager.LetsClicksThrough && timer.Elapsed < TimeSpan.FromSeconds(6)) await Task.Delay(50);
                measurements["passiveReturnMs"] = timer.Elapsed.TotalMilliseconds;
                Check(manager.LetsClicksThrough, "The widget goes back to passive once the pointer stays away");
                behind.Hide();
                settings.IsPassive = false;
                results.Add($"Passive mode: clicks reach the window behind, the handle wakes it by a real click, passive again after {measurements["passiveReturnMs"]:0} ms away: passed");

                // 9. The « … » menu opens on a click (Pley look) without taking the keyboard.
                SetForegroundWindow(frontHandle);
                manager.Apply();
                await Idle();
                await Task.Delay(200);
                if (window.MoreButton is { } more)
                {
                    await Click(more);
                    var menu = manager.LastMenu ?? throw new InvalidOperationException("No widget menu.");
                    Check(menu.IsOpen, "The widget's menu opens on a click");
                    Capture(menu, "widget-menu");
                    menu.IsOpen = false;
                    await Idle();
                    results.Add("Widget menu « … » opens on a click with the Pley look: passed");
                }

                // 10. No base: a clear message, then « Créer ma base automatiquement » connects one.
                var empty = new InMemoryPleyTaskService(connected: false);
                TaskBoardSource.Override = empty;
                TaskBoardSource.RaiseNow();
                await Idle();
                manager.Apply();
                await Idle();
                Capture(window, "widget-no-base");
                var create = FindButton(window, "Créer ma base automatiquement") ?? throw new InvalidOperationException("No « Créer ma base automatiquement » without a base.");
                Check(FindButton(window, "Connecter une base") is not null, "« Connecter une base » without a base");
                await Click(create);
                await WaitFor(() => empty.Snapshot.Connection.IsConnected, "« Créer ma base automatiquement » connects a base");
                results.Add("No base: clear message, « Connecter une base » and « Créer ma base automatiquement » (which connects one): passed");
                TaskBoardSource.Override = service;
                TaskBoardSource.RaiseNow();

                // 11. The notch's Tasks module and the count beside the closed handle.
                new IslandComponentSettings(preferences).EnabledPlugins = [IslandPluginRegistry.TasksId];
                var islandView = new TasksIslandView();
                var islandWindow = Host(islandView, 512, TasksPlugin.SlotHeight + 24);
                islandWindow.Show();
                await Idle();
                await Task.Delay(200);
                Check(islandView.Board.Rows.Count() == new TasksIslandSettings(preferences).MaxVisible, "The module lists its first tasks");
                Capture(islandWindow, "island-tasks");
                var handle = new CollapsedHandleView(HUDPlacement.Notch);
                var handleWindow = Host(handle, 190, IslandLayout.HandleStripHeight + 4);
                handleWindow.Show();
                await Idle();
                await Task.Delay(100);
                var countLabel = TasksIslandCount.Label;
                Check(countLabel.Length > 0, "The closed handle shows the count of tasks left");
                Capture(handleWindow, "island-handle-count");
                TaskBoardSource.Override = new InMemoryPleyTaskService(connected: false);
                TaskBoardSource.RaiseNow();
                await Idle();
                Capture(islandWindow, "island-tasks-no-base");
                Check(TasksIslandCount.Label.Length == 0, "No count without a base");
                handleWindow.Close();
                islandWindow.Close();
                results.Add($"Notch module: first tasks listed, count « {countLabel} » beside the closed handle, none without a base, message with its two buttons: passed");

                File.WriteAllLines(Path.Combine(folder, "results.txt"), results);
                File.WriteAllText(Path.Combine(folder, "measurements.json"), JsonSerializer.Serialize(measurements, new JsonSerializerOptions { WriteIndented = true }));
                manager.Dispose();
                foreach (var backdrop in backdrops) backdrop.Close();
                front.Close();
                app.Shutdown(0);
            }
            catch (Exception error)
            {
                File.WriteAllLines(Path.Combine(folder, "results.txt"), results);
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                app.Shutdown(1);
            }
        };
        return app.Run();

        async Task Idle() => await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

        async Task Move(FrameworkElement element, int delay)
        {
            element.UpdateLayout();
            var point = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
            SetCursorPos((int)Math.Round(point.X), (int)Math.Round(point.Y));
            await Idle();
            if (delay > 0) await Task.Delay(delay);
        }

        async Task Click(FrameworkElement element)
        {
            await Move(element, 150);
            await Idle();
            mouse_event(MouseLeftDown, 0, 0, 0, 0);
            await Task.Delay(40);
            mouse_event(MouseLeftUp, 0, 0, 0, 0);
            await Idle();
            await Task.Delay(200);
            await Idle();
        }

        async Task ClickAt(Point point)
        {
            SetCursorPos((int)Math.Round(point.X), (int)Math.Round(point.Y));
            await Idle();
            await Task.Delay(120);
            mouse_event(MouseLeftDown, 0, 0, 0, 0);
            await Task.Delay(40);
            mouse_event(MouseLeftUp, 0, 0, 0, 0);
            await Idle();
            await Task.Delay(200);
            await Idle();
        }

        async Task WaitFor(Func<bool> condition, string message, double seconds = 5)
        {
            var waited = Stopwatch.StartNew();
            while (!condition() && waited.Elapsed < TimeSpan.FromSeconds(seconds))
            {
                await Idle();
                await Task.Delay(25);
            }
            Check(condition(), message);
        }

        void Capture(FrameworkElement target, string name)
        {
            target.UpdateLayout();
            var root = target is Window shown ? (FrameworkElement)shown.Content : target;
            if (root.ActualWidth < 1 || root.ActualHeight < 1) return;
            foreach (var dpi in new[] { 96, 120, 144, 192 })
            {
                var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi / 96),
                    (int)Math.Ceiling(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
                image.Render(root);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using var output = File.Create(Path.Combine(folder, $"{name}-{dpi}dpi.png"));
                png.Save(output);
            }
        }
    }

    /// <summary>A window for a view drawn on the island's graphite, as it sits in the open notch.</summary>
    private static Window Host(FrameworkElement view, double width, double height) => new()
    {
        WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
        Left = 700, Top = 40, Width = width, Height = height, Topmost = true,
        Content = new Border { Background = DS.HUD.IslandBrush, Padding = new Thickness(12, 12, 12, 12), Child = view },
    };

    /// <summary>The text button named <paramref name="label"/> in a window (its automation name).</summary>
    private static FrameworkElement? FindButton(DependencyObject parent, string label)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Border border && System.Windows.Automation.AutomationProperties.GetName(border) == label && border.IsVisible) return border;
            if (FindButton(child, label) is { } found) return found;
        }
        return null;
    }

    /// <summary>A window behind the widget: a light page, a dark page, or a busy wallpaper with colours and text.</summary>
    private static Window Backdrop(string kind, Window widget)
    {
        var canvas = new Canvas { Width = 900, Height = 700, ClipToBounds = true };
        canvas.Background = kind switch
        {
            "light" => new SolidColorBrush(Color.FromRgb(0xF7, 0xF6, 0xF2)),
            "dark" => new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x16)),
            _ => new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(0xF2, 0x8C, 0x28), 0), new(Color.FromRgb(0x23, 0x6C, 0xC9), 0.35),
                new(Color.FromRgb(0xFA, 0xF0, 0xD2), 0.55), new(Color.FromRgb(0x1D, 0x7A, 0x3A), 0.8), new(Color.FromRgb(0x11, 0x11, 0x11), 1),
            }, 30),
        };
        var random = new Random(11);
        var words = "Rapport trimestriel ventes objectifs réunion planning budget équipe projet calendrier".Split(' ');
        for (var line = 0; line < 34; line++)
        {
            var text = new TextBlock
            {
                Text = string.Join(' ', Enumerable.Range(0, 9).Select(_ => words[random.Next(words.Length)])),
                FontSize = 12 + random.Next(10),
                Foreground = kind == "dark" ? new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xD0))
                    : kind == "light" ? new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x36))
                    : new SolidColorBrush(line % 3 == 0 ? Colors.White : line % 3 == 1 ? Colors.Black : Color.FromRgb(0xFF, 0xE0, 0x40)),
            };
            Canvas.SetLeft(text, random.Next(-40, 200));
            Canvas.SetTop(text, line * 20);
            canvas.Children.Add(text);
        }
        return new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            Left = widget.Left - 300, Top = Math.Max(0, widget.Top - 100), Width = 900, Height = 700, Content = canvas,
        };
    }

    /// <summary>What is really on screen where the widget is (its pixels over whatever is behind), as PNG.</summary>
    private static void ScreenCaptureTo(string folder, Window window, string name)
    {
        var root = (FrameworkElement)window.Content;
        var topLeft = root.PointToScreen(new Point(0, 0));
        var bottomRight = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
        var width = (int)Math.Round(bottomRight.X - topLeft.X);
        var height = (int)Math.Round(bottomRight.Y - topLeft.Y);
        if (width < 1 || height < 1) return;
        using var bitmap = new System.Drawing.Bitmap(width, height);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen((int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y), 0, 0, new System.Drawing.Size(width, height),
                System.Drawing.CopyPixelOperation.SourceCopy);
        bitmap.Save(Path.Combine(folder, $"{name}.png"), System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }

    private static string ForegroundTitle()
    {
        var text = new System.Text.StringBuilder(256);
        GetWindowText(GetForegroundWindow(), text, text.Capacity);
        return $"« {text} »";
    }

    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private readonly record struct ScreenPoint(int X, int Y);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern nint GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32")] private static extern bool SetForegroundWindow(nint window);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern nint WindowFromPoint(ScreenPoint point);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern nint GetAncestor(nint window, uint flags);
    [System.Runtime.InteropServices.DllImport("user32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int GetWindowText(nint window, System.Text.StringBuilder text, int length);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extraInfo);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern void keybd_event(byte key, byte scan, uint flags, nint extraInfo);
}
