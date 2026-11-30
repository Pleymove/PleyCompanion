using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Launcher;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Launcher;

internal static class LauncherProbe
{
    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        OpenClickyPaths.OverrideRoots(folder, folder);
        try { return RunIsolated(folder); }
        catch (Exception e) { File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString()); return 1; }
        finally { OpenClickyPaths.ResetOverrides(); }
    }

    private static int RunIsolated(string folder)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var screens = new Screens();
        using var blocker = new HwndSource(new HwndSourceParameters("Launcher conflict probe") { ParentWindow = new nint(-3) });
        if (!RegisterHotKey(blocker.Handle, 91, 0x4001, 0x20))
            throw new InvalidOperationException($"Cannot reserve Alt+Space: {Marshal.GetLastWin32Error()}");
        var preferences = new Preferences(Path.Combine(folder, "probe.json"));
        var window = new LauncherWindow(screens, new DesktopActionExecutor(), preferences, new LocalToolRegistry());
        app.Startup += async (_, _) =>
        {
            try
            {
                if (window.HasShortcut || window.ShortcutError != 1409)
                    throw new InvalidOperationException($"Expected conflict 1409, got {window.ShortcutError}.");
                UnregisterHotKey(blocker.Handle, 91);
                window.RetryShortcut();
                SetCursorPos(0, 0); // Avoid a pointer-hover highlight obscuring the keyboard selection in exports.
                await TriggerShortcutAsync(window);
                await Task.Delay(160);
                Capture("loading");
                await window.Load();
                await Settle();
                Capture("home");
                var target = window.Results.Items.Cast<object>().FirstOrDefault(row => Property(row, "Detail") == "Application");
                string? name = target == null ? null : Property(target, "Name");
                if (string.IsNullOrEmpty(name)) throw new InvalidOperationException("Catalogue applicatif vide.");

                // Identical harness compiled into both revisions; no real applications are launched.
                var phases = new Dictionary<string, List<double>>();
                bool recordPhases = false;
                long phaseStart = 0;
                Action<string> phase = stage =>
                {
                    if (stage != "start" && recordPhases)
                    {
                        if (!phases.TryGetValue(stage, out var values)) phases[stage] = values = [];
                        values.Add(Stopwatch.GetElapsedTime(phaseStart).TotalMilliseconds);
                    }
                    phaseStart = Stopwatch.GetTimestamp();
                };
                typeof(LauncherWindow).GetProperty("OpenPhase", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(window, phase);
                var opens = new List<double>();
                var layouts = new List<double>();
                var frames = new List<double>();
                var searches = new List<double>();
                var allocations = new List<double>();
                for (int i = 0; i < 30; i++)
                {
                    window.Hide();
                    recordPhases = i >= 5;
                    var timer = Stopwatch.StartNew();
                    var firstFrame = new TaskCompletionSource<double>();
                    EventHandler rendering = (_, _) => firstFrame.TrySetResult(timer.Elapsed.TotalMilliseconds);
                    CompositionTarget.Rendering += rendering;
                    try
                    {
                        window.Toggle();
                        window.UpdateLayout();
                        if (i >= 5) layouts.Add(timer.Elapsed.TotalMilliseconds);
                        double frame = await firstFrame.Task.WaitAsync(TimeSpan.FromSeconds(3));
                        if (i >= 5) frames.Add(frame);
                        CompositionTarget.Rendering -= rendering;
                        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                        if (i >= 5) opens.Add(timer.Elapsed.TotalMilliseconds);
                    }
                    finally { CompositionTarget.Rendering -= rendering; }
                    window.Query.Text = "";
                    long allocated = GC.GetAllocatedBytesForCurrentThread();
                    timer.Restart();
                    window.Query.Text = name;
                    window.UpdateLayout();
                    if (window.Results.Items.Count == 0) throw new InvalidOperationException("Recherche sans résultat.");
                    if (i >= 5)
                    {
                        searches.Add(timer.Elapsed.TotalMilliseconds);
                        allocations.Add(GC.GetAllocatedBytesForCurrentThread() - allocated);
                    }
                    await Settle();
                }
                recordPhases = false;
                // Compare the same settled search state, before the remaining screenshot exports.
                // One probe-only full collection prevents PNG buffers from dominating this sample.
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                long privateMemory = Process.GetCurrentProcess().PrivateMemorySize64;
                long managedMemory = GC.GetTotalMemory(false);
                Capture("search");
                window.Query.Text = "";
                await Settle();
                if (window.Results.Items.Count < 2) throw new InvalidOperationException("Need two rows for navigation.");
                Press(Key.Down);
                Check(window.Results.SelectedIndex == 1, "Down selection");
                Press(Key.Up);
                Check(window.Results.SelectedIndex == 0, "Up selection");
                window.Results.SelectedItem = window.Results.Items.Cast<object>().Single(row => Property(row, "Name") == "Rechercher des fichiers");
                Press(Key.Enter);
                Check(window.IsVisible && window.Query.Text == "" && window.Results.Items.Count == 0, "File command must remain open");
                Capture("files-empty");
                window.Query.Text = "pley-no-match-08a78117b5c64755";
                await Settle();
                Check(window.Results.Items.Count == 0, "No-results query");
                Capture("no-results");
                Press(Key.Escape);
                await Task.Delay(160);
                Check(!window.IsVisible, "Escape dismissal");
                window.Toggle();
                window.Query.Text = "2 * (3,5 + 4)";
                await Settle();
                Check(Property(window.Results.Items[0], "Name") == "15", "Calculator result");
                Capture("calculator");
                Press(Key.Enter);
                Check(!window.IsVisible && Clipboard.GetText() == "15", "Calculator copy");
                window.Toggle();
                window.Query.Text = "pley-no-match-08a78117b5c64755";
                window.Query.Text = "1+1";
                await Settle();
                Check(Property(window.Results.Items[0], "Name") == "2", "Obsolete-search cancellation");
                // Optional on 0.12.5: exercise the new UI's inherited reduced-motion preference.
                var appearance = typeof(LauncherWindow).Assembly.GetType("OpenClicky.Windows.Theme.PleyAppearance");
                if (appearance?.GetField("MotionEnabledProperty")?.GetValue(null) is DependencyProperty motion)
                {
                    preferences.Set("dictation.reduceAnimation", true);
                    await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    Check(window.GetValue(motion) is false, "Application reduced-motion preference");
                    Press(Key.Escape);
                    Check(!window.IsVisible, "Immediate reduced-motion dismissal");
                    window.Toggle();
                    Check(window.Opacity == 1 && !window.HasAnimatedProperties, "Reduced-motion opening");
                    Capture("reduced-motion");
                }
                double Percentile(List<double> values, double percentile) => values.Order().ElementAt((int)Math.Ceiling(values.Count * percentile) - 1);
                var metrics = new
                {
                    version = typeof(LauncherWindow).Assembly.GetName().Version?.ToString(),
                    framework = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription,
                    samples = opens.Count,
                    openFirstLayoutP50Ms = Percentile(layouts, .5), openFirstLayoutP95Ms = Percentile(layouts, .95),
                    openFirstRenderP50Ms = Percentile(frames, .5), openFirstRenderP95Ms = Percentile(frames, .95),
                    openLayoutP50Ms = Percentile(opens, .5), openLayoutP95Ms = Percentile(opens, .95),
                    searchLayoutP50Ms = Percentile(searches, .5), searchLayoutP95Ms = Percentile(searches, .95),
                    searchAllocationP50Bytes = Percentile(allocations, .5),
                    privateMemoryBytes = privateMemory, managedMemoryBytes = managedMemory, applicationQuery = name,
                    openingStageP50Ms = phases.ToDictionary(pair => pair.Key, pair => Percentile(pair.Value, .5))
                };
                File.WriteAllText(Path.Combine(folder, "metrics.json"), JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
                File.WriteAllLines(Path.Combine(folder, "timings.txt"), [
                    "RegisterHotKey conflict 1409, retry, SendInput Alt+Space and WM_HOTKEY delivery: passed",
                    "WPF keyboard Up/Down, file command, empty query, no results, Escape, calculator copy and obsolete-search cancellation: passed",
                    $"First synchronous layout p50/p95: {metrics.openFirstLayoutP50Ms:F2}/{metrics.openFirstLayoutP95Ms:F2} ms",
                    $"First WPF Rendering callback p50/p95: {metrics.openFirstRenderP50Ms:F2}/{metrics.openFirstRenderP95Ms:F2} ms (before GPU presentation)",
                    $"25 samples after 5 warmups. Open to dispatcher idle p50/p95: {metrics.openLayoutP50Ms:F2}/{metrics.openLayoutP95Ms:F2} ms",
                    $"Query assignment + synchronous first layout p50/p95: {metrics.searchLayoutP50Ms:F2}/{metrics.searchLayoutP95Ms:F2} ms",
                    "PNG: WPF raster exports at 96/120/144/192 DPI; physical mixed-monitor validation remains separate. Animations settled before export."
                ]);
                window.Close();
                app.Shutdown(0);
            }
            catch (Exception e)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString());
                app.Shutdown(1);
            }
        };
        return app.Run();

        void Press(Key key) => window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(window), Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

        async Task Settle()
        {
            var timer = Stopwatch.StartNew();
            var field = typeof(LauncherWindow).GetField("pending", BindingFlags.Instance | BindingFlags.NonPublic)!;
            while (field.GetValue(window) != null && timer.Elapsed < TimeSpan.FromSeconds(15)) await Task.Delay(20);
            if (field.GetValue(window) != null) throw new TimeoutException("Launcher search did not settle.");
            await Task.Delay(160);
            window.UpdateLayout();
        }

        void Capture(string state)
        {
            window.BeginAnimation(UIElement.OpacityProperty, null);
            window.Opacity = 1;
            window.UpdateLayout();
            var root = (FrameworkElement)window.Content;
            foreach (int dpi in new[] { 96, 120, 144, 192 })
            {
                var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi / 96),
                    (int)Math.Ceiling(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
                image.Render(root);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using var output = File.Create(Path.Combine(folder, $"{state}-{dpi}dpi.png"));
                png.Save(output);
            }
            if (state == "home")
            {
                // Capture the actual hosted desktop too, including native window chrome.
                NativeMethods.GetWindowRect(new WindowInteropHelper(window).Handle, out var bounds);
                using var bitmap = new System.Drawing.Bitmap(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
                using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                    graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bitmap.Size);
                bitmap.Save(Path.Combine(folder, "home-desktop-native.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }

    private static string? Property(object row, string name) => row.GetType().GetProperty(name)?.GetValue(row) as string;
    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }

    [DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32", SetLastError = true)] private static extern bool RegisterHotKey(nint hwnd, int id, uint mods, uint key);
    [DllImport("user32", SetLastError = true)] private static extern bool UnregisterHotKey(nint hwnd, int id);

    private static async Task TriggerShortcutAsync(LauncherWindow window)
    {
        window.RetryShortcut();
        if (!window.HasShortcut) throw new InvalidOperationException($"RegisterHotKey: error {window.ShortcutError}");
        var received = window.HotkeyMessages;
        var sent = NativeMethods.Send(
            NativeMethods.VirtualKeyInput(0x12, false), NativeMethods.VirtualKeyInput(0x20, false),
            NativeMethods.VirtualKeyInput(0x20, true), NativeMethods.VirtualKeyInput(0x12, true));
        if (sent != 4) throw new InvalidOperationException("SendInput did not inject Alt+Space.");
        var deadline = Stopwatch.StartNew();
        while (window.HotkeyMessages == received && deadline.Elapsed < TimeSpan.FromSeconds(3)) await Task.Delay(20);
        if (window.HotkeyMessages != received + 1 || !window.IsVisible)
            throw new InvalidOperationException("Global Alt+Space did not deliver WM_HOTKEY and open the launcher.");
    }
}
