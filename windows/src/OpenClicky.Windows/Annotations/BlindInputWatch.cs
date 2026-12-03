// Annotation contextuelle, lot A2b (docs/etudes/suivi-de-secours.md, option A) : le suivi « à l'aveugle ».
//
// Une ancre posée sur une fenêtre qui n'expose ni élément précis ni zone de défilement à UI Automation (un jeu, un bureau à
// distance, un canevas) ne peut pas être suivie : son contenu peut défiler sans que rien ne le dise. Plutôt que de laisser
// un tracé au mauvais endroit, une entrée qui peut avoir changé ce contenu (molette, clic, touche de navigation) dans cette
// fenêtre masque ses tracés. Rien n'est lu du contenu ni des touches au-delà de « une touche de navigation » : seulement la
// fenêtre visée et l'heure de l'entrée. Les crochets n'existent que tant qu'une telle ancre est suivie.
//
// Avec l'option B (empreinte du contenu, désactivée par défaut), l'heure de la dernière entrée sert à relire la zone une
// seule fois quand l'entrée est finie (BlindContentCheck, dans Core).

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using OpenClicky.Windows.Platform;
using static OpenClicky.Windows.Platform.NativeMethods;

namespace OpenClicky.Windows.Annotations;

internal sealed class BlindInputWatch : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104, WM_LBUTTONDOWN = 0x0201, WM_MOUSEWHEEL = 0x020A, WM_MOUSEHWHEEL = 0x020E;
    private const uint GA_ROOT = 2;

    private readonly object gate = new();
    private readonly ConcurrentDictionary<IntPtr, int> watched = new();
    private readonly ConcurrentDictionary<IntPtr, DateTimeOffset> touched = new();
    private MessageLoopThread? hookThread;
    private LowLevelKeyboardProc? mouseProcedure, keyboardProcedure;
    private nint mouseHook, keyboardHook;

    /// <summary>Starts watching a window (counted: one call per blind anchor, matched by <see cref="Unwatch"/>).</summary>
    public void Watch(IntPtr root)
    {
        if (root == IntPtr.Zero) return;
        watched.AddOrUpdate(root, 1, (_, count) => count + 1);
        lock (gate)
        {
            if (hookThread is not null) return;
            hookThread = new MessageLoopThread("PleyCompanion annotation input watch");
            mouseProcedure = OnMouse;
            keyboardProcedure = OnKeyboard;
            mouseHook = hookThread.Invoke(() => SetWindowsHookEx(WH_MOUSE_LL, mouseProcedure!, GetModuleHandle(null), 0));
            keyboardHook = hookThread.Invoke(() => SetWindowsHookEx(WH_KEYBOARD_LL, keyboardProcedure!, GetModuleHandle(null), 0));
        }
    }

    public void Unwatch(IntPtr root)
    {
        if (root == IntPtr.Zero) return;
        if (watched.AddOrUpdate(root, 0, (_, count) => count - 1) <= 0)
        {
            watched.TryRemove(root, out _);
            touched.TryRemove(root, out _);
        }
        if (watched.IsEmpty) Stop();
    }

    /// <summary>Whether the window got an input that may have changed its content since it was first watched.</summary>
    public bool WasTouched(IntPtr root) => touched.ContainsKey(root);

    /// <summary>When the window last got such an input, or null.</summary>
    public DateTimeOffset? LastInput(IntPtr root) => touched.TryGetValue(root, out var at) ? at : null;

    private nint OnMouse(int code, nint message, nint data)
    {
        if (code >= 0 && (message == WM_MOUSEWHEEL || message == WM_MOUSEHWHEEL || message == WM_LBUTTONDOWN))
        {
            var point = Marshal.PtrToStructure<POINT>(data);
            // The hook must return at once: the window lookup goes to the thread pool.
            var at = DateTimeOffset.UtcNow;
            ThreadPool.QueueUserWorkItem(_ => Mark(GetAncestor(WindowFromPoint(point), GA_ROOT), at));
        }
        return CallNextHookEx(0, code, message, data);
    }

    private nint OnKeyboard(int code, nint message, nint data)
    {
        if (code >= 0 && (message == WM_KEYDOWN || message == WM_SYSKEYDOWN))
        {
            var key = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data).vkCode;
            // Space, Page Up/Down, End, Home, arrows: the keys that scroll or move through a page.
            if (key is >= 0x20 and <= 0x28)
            {
                var at = DateTimeOffset.UtcNow;
                ThreadPool.QueueUserWorkItem(_ => Mark(GetAncestor(GetForegroundWindow(), GA_ROOT), at));
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    private void Mark(IntPtr root, DateTimeOffset at)
    {
        if (root != IntPtr.Zero && watched.ContainsKey(root)) touched.AddOrUpdate(root, at, (_, before) => at > before ? at : before);
    }

    private void Stop()
    {
        lock (gate)
        {
            if (hookThread is null) return;
            var (mouse, keyboard) = (mouseHook, keyboardHook);
            hookThread.Invoke(() =>
            {
                if (mouse != 0) UnhookWindowsHookEx(mouse);
                if (keyboard != 0) UnhookWindowsHookEx(keyboard);
            });
            hookThread.Dispose();
            (hookThread, mouseHook, keyboardHook, mouseProcedure, keyboardProcedure) = (null, 0, 0, null, null);
        }
    }

    public void Dispose()
    {
        watched.Clear();
        touched.Clear();
        Stop();
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
}
