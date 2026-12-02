namespace OpenClicky.Core.Platform;

/// <summary>
/// A window the person can switch to, as Alt + Tab lists it: a visible or minimised top-level window with a title,
/// no owner, not a tool window, not cloaked, and not one of PleyCompanion's own windows.
/// </summary>
/// <param name="AppName">The application's friendly name (« Google Chrome »), never empty.</param>
/// <param name="ExecutablePath">The program's full path, for its icon; null when Windows does not tell it (elevated processes may).</param>
/// <param name="ScreenIndex">0-based, screens ordered left to right then top to bottom.</param>
/// <param name="Bounds">The visible frame in physical pixels (meaningless while minimised).</param>
public sealed record SwitchableWindow(
    nint Handle,
    string Title,
    string AppName,
    string? ExecutablePath,
    int ProcessId,
    bool IsMinimized,
    bool IsMaximized,
    int ScreenIndex,
    PixelRect Bounds);

/// <summary>How a window can be laid out on its screen (Windowing/WindowLayout.cs computes the geometric ones).</summary>
public enum WindowPlacement
{
    LeftHalf,
    RightHalf,
    TopHalf,
    BottomHalf,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
    LeftThird,
    CenterThird,
    RightThird,

    /// <summary>Same size (bounded to the work area), centred.</summary>
    Center,

    /// <summary>90 % of the work area, centred, still a normal window.</summary>
    AlmostMaximize,

    Maximize,
    Restore,
    Minimize,
}

/// <summary>
/// Lists and moves other applications' windows for the launcher. Every method returns false, never throws, when the
/// window is gone, belongs to PleyCompanion, or Windows refuses (an elevated application, a hung window).
/// </summary>
public interface IWindowManager
{
    /// <summary>The windows Alt + Tab would show, front to back. Cheap enough to call on a keystroke (a few milliseconds).</summary>
    IReadOnlyList<SwitchableWindow> SwitchableWindows();

    /// <summary>Restores the window when it is minimised and brings it to the front.</summary>
    bool Activate(nint window);

    /// <summary>Lays the window out on the screen it is on, then brings it to the front (except Minimize).</summary>
    bool Place(nint window, WindowPlacement placement);

    /// <summary>Moves the window to the next (+1) or previous (-1) screen, keeping its relative place and size.</summary>
    bool MoveToScreen(nint window, int direction);

    /// <summary>Asks the window to close, as its ✕ does: the application may still ask to save.</summary>
    bool Close(nint window);
}
