// The launcher's window management checked on a real desktop: how long the Alt + Tab list takes to read, and a real
// window of the probe laid out by WindowManager (left half, top-right quarter, centred), its visible frame compared with
// the target, then closed through WM_CLOSE. No other application's window is moved, and no window title is written.
//
// Run with "--pley-smoke-windows <folder>". Writes <folder>\results.json (checks and measures), or error.txt.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Windowing;
using OpenClicky.Windows.Platform;
using static OpenClicky.Windows.Platform.NativeMethods;

namespace OpenClicky.Windows.Windowing;

internal static class WindowsProbe
{
    internal const string Argument = "--pley-smoke-windows";

    /// <summary>How far, in physical pixels, the visible frame may land from its target.</summary>
    private const int Tolerance = 2;

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        try { return RunIsolated(folder); }
        catch (Exception e) { File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString()); return 1; }
    }

    private static int RunIsolated(string folder)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var checks = new List<object>();
        var metrics = new Dictionary<string, object?>();
        var failed = false;

        void Check(bool passed, string name, string detail = "")
        {
            checks.Add(new { name, passed, detail });
            if (!passed) failed = true;
        }

        app.Startup += async (_, _) =>
        {
            Window? window = null;
            try
            {
                var manager = new WindowManager(includeOwnWindows: true);

                // A. Reading the list, as the launcher does on a keystroke when its snapshot is older than a second.
                var timings = new List<double>();
                IReadOnlyList<SwitchableWindow> listed = [];
                for (int i = 0; i < 10; i++)
                {
                    var watch = Stopwatch.StartNew();
                    listed = manager.SwitchableWindows();
                    timings.Add(watch.Elapsed.TotalMilliseconds);
                }
                timings.Sort();
                metrics["listMedianMs"] = Math.Round(timings[timings.Count / 2], 2);
                metrics["listMaxMs"] = Math.Round(timings[^1], 2);
                metrics["listedWindows"] = listed.Count;
                Check(timings[timings.Count / 2] < 50, "La liste des fenêtres se lit en moins de 50 ms (médiane)", $"{timings[timings.Count / 2]:0.00} ms");

                // B. A real window of the probe, laid out like any other.
                window = new Window
                {
                    Title = "Sonde de gestion des fenêtres",
                    Width = 640,
                    Height = 480,
                    Left = 120,
                    Top = 120,
                    WindowStyle = WindowStyle.SingleBorderWindow,
                    ResizeMode = ResizeMode.CanResize,
                    ShowActivated = true,
                };
                var closed = new TaskCompletionSource();
                window.Closed += (_, _) => closed.TrySetResult();
                window.Show();
                await Task.Delay(400);
                var handle = new WindowInteropHelper(window).Handle;

                var found = manager.SwitchableWindows().FirstOrDefault(entry => entry.Handle == handle);
                Check(found is not null, "La fenêtre de la sonde figure dans la liste des fenêtres");
                Check(found is { IsMinimized: false, Title.Length: > 0, AppName.Length: > 0 }, "Elle a un titre, une application et n’est pas réduite");
                Check(new WindowManager().SwitchableWindows().All(entry => entry.ProcessId != Environment.ProcessId),
                    "Les fenêtres de PleyCompanion sont exclues de la liste ordinaire");
                Check(!new WindowManager().Activate(handle), "Le gestionnaire ordinaire refuse de toucher une fenêtre de PleyCompanion");

                var workArea = WorkArea(handle);
                metrics["workArea"] = $"{workArea.Width}x{workArea.Height}";
                foreach (var placement in new[] { WindowPlacement.LeftHalf, WindowPlacement.TopRight, WindowPlacement.Center })
                {
                    var before = Frame(handle);
                    var target = WindowLayout.Target(placement, workArea, before)!.Value;
                    var done = manager.Place(handle, placement);
                    await Task.Delay(300);
                    var after = Frame(handle);
                    var distance = Math.Max(Math.Max(Math.Abs(after.Left - target.Left), Math.Abs(after.Top - target.Top)),
                        Math.Max(Math.Abs(after.Right - target.Right), Math.Abs(after.Bottom - target.Bottom)));
                    metrics[$"place{placement}OffsetPx"] = distance;
                    Check(done && distance <= Tolerance, $"Placement {placement} : le cadre visible tombe sur la cible", $"écart {distance} px");
                }

                Check(manager.Place(handle, WindowPlacement.Maximize), "Agrandir est accepté");
                await Task.Delay(300);
                Check(IsZoomed(handle), "La fenêtre est agrandie");
                Check(manager.Place(handle, WindowPlacement.LeftHalf), "Une fenêtre agrandie peut être placée à gauche");
                await Task.Delay(300);
                Check(!IsZoomed(handle) && Math.Abs(Frame(handle).Left - workArea.Left) <= Tolerance, "Elle est d’abord restaurée, puis placée");

                Check(manager.Place(handle, WindowPlacement.Minimize), "Réduire est accepté");
                await Task.Delay(300);
                Check(IsIconic(handle), "La fenêtre est réduite");
                Check(manager.Activate(handle), "Basculer vers une fenêtre réduite est accepté");
                await Task.Delay(300);
                Check(!IsIconic(handle), "La fenêtre réduite est restaurée en basculant");

                var screenCount = ScreenCount();
                metrics["screens"] = screenCount;
                if (screenCount > 1)
                {
                    var screenBefore = MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST);
                    Check(manager.MoveToScreen(handle, 1), "Déplacer vers l’écran suivant est accepté");
                    await Task.Delay(300);
                    Check(MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST) != screenBefore, "La fenêtre a changé d’écran");
                }
                else
                {
                    Check(!manager.MoveToScreen(handle, 1), "Avec un seul écran, le déplacement vers un autre écran est refusé sans rien bouger");
                }

                Check(!manager.Place(0, WindowPlacement.LeftHalf) && !manager.Close(0), "Une fenêtre absente est refusée");

                // C. Closing goes through WM_CLOSE, as the window's ✕.
                Check(manager.Close(handle), "Fermer la fenêtre est accepté");
                var closedInTime = await Task.WhenAny(closed.Task, Task.Delay(3000)) == closed.Task;
                Check(closedInTime, "La fenêtre se ferme");
                window = null;
                Check(!manager.Activate(handle), "Une fenêtre fermée est refusée");
            }
            catch (Exception e)
            {
                Check(false, "Exception", e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                window?.Close();
                var json = JsonSerializer.Serialize(new { passed = !failed, checks, metrics }, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(Path.Combine(folder, "results.json"), json);
                app.Shutdown(failed ? 1 : 0);
            }
        };
        return app.Run();
    }

    private static PixelRect Frame(nint handle)
    {
        var frame = VisibleFrame(handle);
        return PixelRect.FromEdges(frame.Left, frame.Top, frame.Right, frame.Bottom);
    }

    private static PixelRect WorkArea(nint handle)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        GetMonitorInfo(MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST), ref info);
        return PixelRect.FromEdges(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
    }

    private static int ScreenCount()
    {
        var count = 0;
        EnumDisplayMonitors(0, 0, (nint monitor, nint deviceContext, ref RECT monitorRect, nint data) => { count++; return true; }, 0);
        return count;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(nint hWnd);
}
