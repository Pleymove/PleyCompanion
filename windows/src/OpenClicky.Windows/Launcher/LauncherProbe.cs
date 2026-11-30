using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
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
        finally { OpenClickyPaths.ResetOverrides(); }
    }

    private static int RunIsolated(string folder)
    {
        Directory.CreateDirectory(folder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var screens = new Screens();
        using var blocker = new HwndSource(new HwndSourceParameters("Launcher conflict probe") { ParentWindow = new nint(-3) });
        if (!RegisterHotKey(blocker.Handle, 91, 0x4001, 0x20))
            throw new InvalidOperationException($"Cannot reserve Alt+Space for conflict probe: {Marshal.GetLastWin32Error()}");
        var window = new LauncherWindow(screens, new DesktopActionExecutor(),
            new Preferences(Path.Combine(folder, "probe.json")), new LocalToolRegistry());
        app.Startup += async (_, _) =>
        {
            try
            {
                if (window.HasShortcut || window.ShortcutError != 1409)
                    throw new InvalidOperationException($"Expected hotkey conflict 1409, got {window.ShortcutError}.");
                UnregisterHotKey(blocker.Handle, 91);
                window.RetryShortcut();
                if (!window.HasShortcut) throw new InvalidOperationException("Hotkey retry failed after releasing conflict.");
                await window.Load();
                await TriggerShortcutAsync(window);
                await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                window.Hide();
                var timer = Stopwatch.StartNew();
                await TriggerShortcutAsync(window);
                await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                double warm = timer.Elapsed.TotalMilliseconds;
                // Select a real installed app regardless of the runner's display language.
                var target = window.Results.Items.Cast<object>().FirstOrDefault(row =>
                    row.GetType().GetProperty("Detail")?.GetValue(row) as string == "Application");
                string? name = target?.GetType().GetProperty("Name")?.GetValue(target) as string;
                if (string.IsNullOrEmpty(name)) throw new InvalidOperationException("Catalogue applicatif vide.");
                timer.Restart();
                window.Query.Text = name;
                window.UpdateLayout();
                if (window.Results.Items.Count == 0) throw new InvalidOperationException("Recherche sans résultat.");
                double search = timer.Elapsed.TotalMilliseconds;
                await Task.Delay(300);
                var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                image.Render(window);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using var output = File.Create(Path.Combine(folder, "launcher.png"));
                png.Save(output);
                File.WriteAllLines(Path.Combine(folder, "timings.txt"), [
                    "RegisterHotKey conflict 1409, retry, SendInput Alt+Space and WM_HOTKEY delivery: passed",
                    $"Ouverture à chaud jusqu’au dispatcher inactif (1 essai) : {warm:F1} ms",
                    $"Saisie du nom et disposition des premiers résultats (1 essai) : {search:F1} ms"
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
    }
    [DllImport("user32", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint mods, uint key);
    [DllImport("user32", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);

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
