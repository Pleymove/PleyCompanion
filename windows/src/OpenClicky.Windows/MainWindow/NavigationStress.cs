// The settings window's navigation stress test (0.12.9), run by the Windows CI:
//   PleyCompanion.exe --openclicky-window-demo --pley-navigation-stress <report.txt> [--without-fix]
// It reproduces the freeze from Pierre's log: a page whose scroll bar arrows were hovered holds a WPF-UI hover
// animation, and leaving that page threw ArgumentNullException ('defaultDestinationValue') in the middle of the swap.
// For every page and section: show it, hover its scroll bar arrows (the real pointer when the desktop allows it, and
// the same storyboard WPF-UI runs), then leave it. Then a few hundred quick clicks through the sidebar and the search,
// and a model download that reports progress 20,000 times. The report lists what threw, the slowest page and the
// slowest heartbeat of the UI thread. Exit code 0 only when nothing threw and the window kept answering.
// --without-fix turns PageSwap's protection off, to show the bug the test catches.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Speech;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.AppWindow;

internal static class NavigationStress
{
    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    private sealed class Results
    {
        public readonly List<string> Failures = [];
        public int Navigations;
        public int HoversArmed;
        public int RealHovers;
        public int TemplateHovers;
        public string SlowestPage = "";
        public double SlowestPageMilliseconds;

        public void Navigate(DictationWindow window, DictationDestination destination, string label)
        {
            Navigations++;
            var watch = Stopwatch.StartNew();
            try
            {
                window.Model.Select(destination);
            }
            catch (Exception error)
            {
                Failures.Add($"{label}: {error.GetType().Name}: {error.Message}");
            }
            var elapsed = watch.Elapsed.TotalMilliseconds;
            if (elapsed > SlowestPageMilliseconds)
            {
                SlowestPageMilliseconds = elapsed;
                SlowestPage = label;
            }
        }
    }

    public static async Task RunAsync(DictationWindow window, PlatformServices platform, string reportPath)
    {
        var watchdog = UiThreadWatchdog.Start(window.Dispatcher);
        var results = new Results();
        var unhandled = 0;
        Application.Current.DispatcherUnhandledException += (_, arguments) =>
        {
            unhandled++;
            results.Failures.Add($"unhandled: {arguments.Exception.GetType().Name}: {arguments.Exception.Message}");
            arguments.Handled = true;
        };
        window.Topmost = true;
        await MainWindowDemo.Delay(1200);

        DictationDestination[] destinations =
        [
            .. DictationDestination.SidebarOrder,
            .. DictationSettingsPages.AllCases.Where(page => page.SidebarPage() != page).Select(DictationDestination.Of),
            .. DictationSettingsPages.SidebarPages.SelectMany(page => SettingsLayout.SectionsOf(page).Select(section => DictationDestination.Of(page, section.Title!))),
            .. DictationSections.AllCases.Select(DictationDestination.Of),
        ];

        // 1. Hover, then leave: every page in turn.
        for (var round = 0; round < 2; round++)
        {
            foreach (var destination in destinations)
            {
                results.Navigate(window, destination, $"open {destination}");
                await MainWindowDemo.Delay(250);
                if (MainWindowDemo.FindScroller(window) is { } scroller)
                {
                    scroller.ScrollToVerticalOffset(scroller.ScrollableHeight / 2);
                    await MainWindowDemo.Delay(80);
                    if (round == 0) results.RealHovers += await HoverWithThePointerAsync(scroller);
                    results.HoversArmed += ArmScrollBarHovers(scroller);
                    // The templates' own hover storyboards (EventTriggers on MouseEnter and MouseLeave), as the pointer
                    // crossing the page would start them; the next page replaces this one while they still run.
                    results.TemplateHovers += RaiseHoverEvents(scroller, Mouse.MouseEnterEvent);
                    await MainWindowDemo.Delay(120);
                    results.TemplateHovers += RaiseHoverEvents(scroller, Mouse.MouseLeaveEvent);
                    await MainWindowDemo.Delay(round == 0 ? 0 : 20);
                }
            }
        }

        // 2. Quick clicks through the sidebar and the search, without waiting for anything to settle.
        var random = new Random(129);
        for (var click = 0; click < 300; click++)
        {
            var destination = destinations[random.Next(destinations.Length)];
            results.Navigate(window, destination, $"quick {destination}");
            if (click % 25 == 0)
            {
                window.Model.SearchText = click % 50 == 0 ? "voix" : "clé";
                await MainWindowDemo.Delay(30);
                window.Model.SearchText = "";
            }
            if (click % 10 == 0) await MainWindowDemo.Delay(15);
        }
        await MainWindowDemo.Delay(500);

        // 3. A download reporting progress 20,000 times (Pocket Estelle reported every chunk read).
        var downloadWatch = Stopwatch.StartNew();
        var finished = await FloodedDownloadAsync(platform.MainThread);
        var downloadSeconds = downloadWatch.Elapsed.TotalSeconds;
        await MainWindowDemo.Delay(800);

        // 4. The window still navigates.
        results.Navigate(window, DictationDestination.Of(DictationSettingsPage.General), "final General");
        await MainWindowDemo.Delay(300);
        var landed = window.Model.Destination == DictationDestination.Of(DictationSettingsPage.General);

        var worst = watchdog.WorstLatency.TotalMilliseconds;
        var passed = results.Failures.Count == 0 && landed && finished && worst < 2000;
        var report = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"navigation stress: {(passed ? "PASSED" : "FAILED")}")
            .AppendLine(CultureInfo.InvariantCulture, $"protection (PageSwap): {(PageSwap.Mitigates ? "on" : "off")}")
            .AppendLine(CultureInfo.InvariantCulture, $"pages and sections: {destinations.Length}, navigations: {results.Navigations}")
            .AppendLine(CultureInfo.InvariantCulture, $"scroll bar hovers armed: {results.HoversArmed} (with the real pointer: {results.RealHovers}); template hover events: {results.TemplateHovers}")
            .AppendLine(CultureInfo.InvariantCulture, $"exceptions: {results.Failures.Count} (unhandled: {unhandled}); swaps retried: {PageSwap.FailureCount}")
            .AppendLine(CultureInfo.InvariantCulture, $"slowest page: {results.SlowestPageMilliseconds:0} ms ({results.SlowestPage})")
            .AppendLine(CultureInfo.InvariantCulture, $"flooded download: {(finished ? "installed" : "did not finish")} in {downloadSeconds:0.0} s")
            .AppendLine(CultureInfo.InvariantCulture, $"{watchdog.Summary()}")
            .AppendLine(CultureInfo.InvariantCulture, $"last navigation landed: {landed}");
        foreach (var failure in results.Failures.Distinct().Take(20)) report.AppendLine("  " + failure);
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        File.WriteAllText(reportPath, report.ToString());
        Console.Out.Write(report.ToString());
        watchdog.Dispose();
        Environment.ExitCode = passed ? 0 : 1;
        window.Close();
    }

    /// <summary>Moves the real pointer over the scroll bar's arrows and away, as a person scrolling would. Returns how many it reached.</summary>
    private static async Task<int> HoverWithThePointerAsync(ScrollViewer scroller)
    {
        var reached = 0;
        foreach (var arrow in LineButtons(scroller).Take(2))
        {
            if (!arrow.IsVisible || arrow.ActualWidth <= 0) continue;
            var middle = arrow.PointToScreen(new Point(arrow.ActualWidth / 2, arrow.ActualHeight / 2));
            SetCursorPos((int)middle.X, (int)middle.Y);
            await MainWindowDemo.Delay(220);
            if (arrow.IsMouseOver) reached++;
        }
        SetCursorPos(0, 0);
        await MainWindowDemo.Delay(220);
        return reached;
    }

    /// <summary>Runs on each scroll bar arrow the storyboard WPF-UI runs when the pointer leaves it: it holds its end value.</summary>
    private static int ArmScrollBarHovers(ScrollViewer scroller)
    {
        var armed = 0;
        foreach (var arrow in LineButtons(scroller))
        {
            if (arrow.Template?.FindName("Border", arrow) is not Border border || border.Background is null) continue;
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(40));
            Storyboard.SetTargetProperty(fade, new PropertyPath("(Border.Background).(SolidColorBrush.Opacity)"));
            var storyboard = new Storyboard();
            storyboard.Children.Add(fade);
            storyboard.Begin(border);
            armed++;
        }
        return armed;
    }

    /// <summary>Raises <paramref name="routedEvent"/> (MouseEnter or MouseLeave) on every visible element under <paramref name="root"/>, so
    /// the templates' EventTrigger storyboards run as they do under a real pointer. Returns how many elements got it.</summary>
    private static int RaiseHoverEvents(DependencyObject root, RoutedEvent routedEvent)
    {
        var raised = 0;
        var pending = new Stack<DependencyObject>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element is UIElement { IsVisible: true } visible)
            {
                try
                {
                    visible.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = routedEvent });
                    raised++;
                }
                catch (Exception error)
                {
                    // A template that throws here is the bug itself: the run reports it.
                    AppLog.Write($"navigation stress: {routedEvent.Name} on {element.GetType().Name} threw {error.GetType().Name}");
                }
            }
            if (element is not Visual) continue;
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++) pending.Push(VisualTreeHelper.GetChild(element, index));
        }
        return raised;
    }

    /// <summary>The arrow buttons of every scroll bar under <paramref name="root"/>, templates applied.</summary>
    private static IEnumerable<RepeatButton> LineButtons(DependencyObject root)
    {
        var found = new List<RepeatButton>();
        var pending = new Stack<DependencyObject>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element is Control control) control.ApplyTemplate();
            if (element is RepeatButton button && button.Template?.FindName("Border", button) is Border) found.Add(button);
            if (element is not Visual) continue;
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++) pending.Push(VisualTreeHelper.GetChild(element, index));
        }
        return found;
    }

    private sealed class NoProcesses : IProcessRunner
    {
        public string? ResolveExecutable(string command) => command;
        public IRunningProcess Start(ProcessLaunchRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProcessRunResult> RunAsync(ProcessLaunchRequest request, string? standardInput = null, TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>A pretend model whose install reports progress 20,000 times, through the real main thread.</summary>
    private static async Task<bool> FloodedDownloadAsync(IMainThread mainThread)
    {
        var installed = false;
        var package = new VoiceModelPackage("StressTest-" + Guid.NewGuid().ToString("N"), "model",
            new ModelDownload(new Uri("https://example.invalid/model.tar.bz2"), new string('0', 64), 1), _ => installed)
        {
            InstallOverride = (_, progress, _) =>
            {
                for (var index = 1; index <= 20_000; index++) progress(index / 20_001.0);
                installed = true;
                return Task.CompletedTask;
            },
        };
        var voice = new LocalSpeechVoice(VoiceModelCatalog.Kokoro with { Package = package }, new NoProcesses(), "PleyCompanion.exe", mainThread);
        voice.Download();
        for (var attempt = 0; attempt < 300; attempt++)
        {
            if (voice.State is ModelInstallState.InstalledState) return true;
            await MainWindowDemo.Delay(50);
        }
        return false;
    }
}
