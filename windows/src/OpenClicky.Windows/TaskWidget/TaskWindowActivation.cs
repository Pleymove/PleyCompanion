// A click on the tasks widget or its handle must never take the keyboard from the app in front, whatever the click
// lands on: WS_EX_NOACTIVATE alone lets WPF activate the window when its content changes under the click (the pill
// opening into the list), so WM_MOUSEACTIVATE is answered « do not activate » as Pley Notes does for its answers.

using System.Windows;
using System.Windows.Interop;

namespace OpenClicky.Windows.TaskWidget;

internal static class TaskWindowActivation
{
    private const int WmMouseActivate = 0x0021;
    private const nint MaNoActivate = 3;

    /// <summary>From the window's handle on, a click activates it only while <paramref name="allows"/> says so.</summary>
    public static void RefuseMouseActivation(Window window, Func<bool> allows)
    {
        void Hook(object? sender, EventArgs eventArgs)
        {
            window.SourceInitialized -= Hook;
            HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.AddHook((nint _, int message, nint _, nint _, ref bool handled) =>
            {
                if (message != WmMouseActivate || allows()) return 0;
                handled = true;
                return MaNoActivate;
            });
        }
        window.SourceInitialized += Hook;
    }
}
