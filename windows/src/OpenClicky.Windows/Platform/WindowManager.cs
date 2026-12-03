// The launcher's window management (Mission 4): the Alt + Tab list, switching, and laying windows out on their screen.
// Coordinates are physical pixels (the app is per-monitor-v2 DPI aware). The geometry is in Core/Windowing/WindowLayout.
//
// Windows refuses some of these calls on purpose: an unelevated process cannot move or close an elevated application's
// window (UIPI), and a hung window is left alone. Every method then returns false; nothing is retried with elevation.

using System.Runtime.InteropServices;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Windowing;
using static OpenClicky.Windows.Platform.NativeMethods;

namespace OpenClicky.Windows.Platform;

public sealed class WindowManager : IWindowManager
{
    private const long WS_EX_APPWINDOW = 0x00040000;
    private const int SW_MAXIMIZE = 3;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOOWNERZORDER = 0x0200;

    /// <summary>Shell windows that are never switched to.</summary>
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
    };

    private readonly bool includeOwnWindows;

    public WindowManager() : this(includeOwnWindows: false)
    {
    }

    /// <param name="includeOwnWindows">Only for the CI probe, which lays out a window of its own.</param>
    internal WindowManager(bool includeOwnWindows) => this.includeOwnWindows = includeOwnWindows;

    public IReadOnlyList<SwitchableWindow> SwitchableWindows()
    {
        var screens = Monitors();
        var names = new Dictionary<int, (string Name, string? Path)>();
        var windows = new List<SwitchableWindow>();
        var ownProcess = Environment.ProcessId;
        EnumWindows((handle, _) =>
        {
            try
            {
                if (!IsSwitchable(handle)) return true;
                var processId = ProcessIdOf(handle);
                if (processId == 0 || processId == ownProcess && !includeOwnWindows) return true;
                var title = WindowTitle(handle).Trim();
                if (title.Length == 0) return true;
                // A Store app's frame belongs to ApplicationFrameHost: name the app hosted inside it instead.
                var appProcess = WindowClassName(handle) == "ApplicationFrameWindow" ? HostedProcess(handle, processId) : processId;
                if (!names.TryGetValue(appProcess, out var name))
                {
                    var description = ProcessDescriber.Describe(appProcess);
                    var friendly = description.DisplayName is { Length: > 0 } display ? display : description.ImageName ?? title;
                    name = (friendly, description.ExecutablePath);
                    names[appProcess] = name;
                }
                var frame = VisibleFrame(handle);
                windows.Add(new SwitchableWindow(handle, title, name.Name, name.Path, appProcess, IsIconic(handle), IsZoomed(handle),
                    ScreenIndexOf(handle, screens), PixelRect.FromEdges(frame.Left, frame.Top, frame.Right, frame.Bottom)));
            }
            catch (Exception error)
            {
                AppLog.Write($"window manager: skipped a window: {error.GetType().Name}: {error.Message}");
            }
            return true;
        }, 0);
        return windows;
    }

    public bool Activate(nint window)
    {
        if (!CanControl(window)) return false;
        if (IsIconic(window)) ShowWindowAsync(window, SW_RESTORE);
        ForceForeground(window);
        return true;
    }

    public bool Place(nint window, WindowPlacement placement)
    {
        if (!CanControl(window)) return false;
        switch (placement)
        {
            case WindowPlacement.Minimize:
                return ShowWindowAsync(window, SW_MINIMIZE) || IsIconic(window);
            case WindowPlacement.Maximize:
                ShowWindowAsync(window, SW_MAXIMIZE);
                ForceForeground(window);
                return true;
            case WindowPlacement.Restore:
                ShowWindowAsync(window, SW_RESTORE);
                ForceForeground(window);
                return true;
        }
        if (WorkAreaOf(window) is not { } workArea) return false;
        if (!Normal(window)) return false;
        var current = Frame(window);
        if (WindowLayout.Target(placement, workArea, current) is not { } target) return false;
        return MoveFrame(window, target);
    }

    public bool MoveToScreen(nint window, int direction)
    {
        if (!CanControl(window)) return false;
        var screens = Monitors();
        if (screens.Count < 2) return false;
        var from = ScreenIndexOf(window, screens);
        var to = WindowLayout.NextScreen(from, screens.Count, direction);
        var wasMaximized = IsZoomed(window);
        if (!Normal(window)) return false;
        var target = WindowLayout.MoveBetween(Frame(window), screens[from].WorkArea, screens[to].WorkArea);
        if (!MoveFrame(window, target)) return false;
        // A maximised window stays maximised, on its new screen.
        if (wasMaximized) ShowWindowAsync(window, SW_MAXIMIZE);
        return true;
    }

    public bool Close(nint window) => CanControl(window) && PostMessage(window, WM_CLOSE, 0, 0);

    // MARK: - Helpers

    /// <summary>A top-level window that still exists, is not ours (except for the probe) and is not hung.</summary>
    private bool CanControl(nint window)
    {
        if (window == 0 || !IsWindow(window)) return false;
        if (!includeOwnWindows && ProcessIdOf(window) == Environment.ProcessId) return false;
        if (GetAncestor(window, GA_ROOT) != window) return false;
        return !IsHungAppWindow(window);
    }

    /// <summary>The Alt + Tab rule: visible, not cloaked, no owner (unless it asks for a taskbar button), not a tool window.</summary>
    private static bool IsSwitchable(nint handle)
    {
        if (!IsWindowVisible(handle) || IsCloaked(handle)) return false;
        var exStyle = (long)GetWindowLongPtr(handle, GWL_EXSTYLE);
        var appWindow = (exStyle & WS_EX_APPWINDOW) != 0;
        if ((exStyle & WS_EX_TOOLWINDOW) != 0 && !appWindow) return false;
        if ((exStyle & WS_EX_NOACTIVATE) != 0 && !appWindow) return false;
        if (GetWindow(handle, GW_OWNER) != 0 && !appWindow) return false;
        return !ShellClasses.Contains(WindowClassName(handle));
    }

    /// <summary>The process of the first child window that belongs to another process (the Store app inside its frame).</summary>
    private static int HostedProcess(nint frame, int frameProcess)
    {
        var hosted = frameProcess;
        EnumChildWindows(frame, (child, _) =>
        {
            var processId = ProcessIdOf(child);
            if (processId == 0 || processId == frameProcess) return true;
            hosted = processId;
            return false;
        }, 0);
        return hosted;
    }

    /// <summary>A normal (not minimised, not maximised) window, so that SetWindowPos moves its restored frame.</summary>
    private static bool Normal(nint window)
    {
        if (!IsIconic(window) && !IsZoomed(window)) return true;
        ShowWindow(window, SW_RESTORE);
        return !IsIconic(window) && !IsZoomed(window);
    }

    private static PixelRect Frame(nint window)
    {
        var frame = VisibleFrame(window);
        return PixelRect.FromEdges(frame.Left, frame.Top, frame.Right, frame.Bottom);
    }

    /// <summary>
    /// Puts the visible frame on <paramref name="target"/>, adding back the invisible resize border. Moving to a screen
    /// with another scale changes that border, so the frame is checked once more and corrected.
    /// </summary>
    private static bool MoveFrame(nint window, PixelRect target)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (!GetWindowRect(window, out var outerRect)) return false;
            var outer = PixelRect.FromEdges(outerRect.Left, outerRect.Top, outerRect.Right, outerRect.Bottom);
            var position = WindowLayout.WithInvisibleBorder(target, outer, Frame(window));
            if (!SetWindowPos(window, 0, position.Left, position.Top, position.Width, position.Height,
                    SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER))
            {
                return false;
            }
            var placed = Frame(window);
            if (Math.Abs(placed.Left - target.Left) <= 1 && Math.Abs(placed.Top - target.Top) <= 1
                && Math.Abs(placed.Right - target.Right) <= 1 && Math.Abs(placed.Bottom - target.Bottom) <= 1)
            {
                break;
            }
        }
        ForceForeground(window);
        return true;
    }

    private sealed record MonitorArea(nint Handle, PixelRect Bounds, PixelRect WorkArea);

    /// <summary>The screens, left to right then top to bottom (the order « écran 1, écran 2 » follows).</summary>
    private static List<MonitorArea> Monitors()
    {
        var monitors = new List<MonitorArea>();
        EnumDisplayMonitors(0, 0, (nint monitor, nint deviceContext, ref RECT monitorRect, nint data) =>
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                monitors.Add(new MonitorArea(monitor,
                    PixelRect.FromEdges(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom),
                    PixelRect.FromEdges(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom)));
            }
            return true;
        }, 0);
        monitors.Sort((a, b) => a.Bounds.Left != b.Bounds.Left ? a.Bounds.Left.CompareTo(b.Bounds.Left) : a.Bounds.Top.CompareTo(b.Bounds.Top));
        return monitors;
    }

    private static int ScreenIndexOf(nint window, List<MonitorArea> screens)
    {
        var monitor = MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);
        var index = screens.FindIndex(screen => screen.Handle == monitor);
        return Math.Max(0, index);
    }

    private static PixelRect? WorkAreaOf(nint window)
    {
        var monitor = MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);
        if (monitor == 0) return null;
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(monitor, ref info)) return null;
        return PixelRect.FromEdges(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
    }

    /// <summary>Windows gives the foreground only to the thread that has input: join the front window's input queue for the call.</summary>
    private static void ForceForeground(nint window)
    {
        var front = GetForegroundWindow();
        var frontThread = front == 0 ? 0 : GetWindowThreadProcessId(front, out _);
        var ownThread = GetCurrentThreadId();
        var attached = frontThread != 0 && frontThread != ownThread && AttachThreadInput(ownThread, frontThread, true);
        try
        {
            BringWindowToTop(window);
            SetForegroundWindow(window);
        }
        finally
        {
            if (attached) AttachThreadInput(ownThread, frontThread, false);
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsHungAppWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(nint hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);
}
