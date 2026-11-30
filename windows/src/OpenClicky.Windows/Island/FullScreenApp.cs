// Whether a full-screen app (a game, a presentation, a video) is in front: the island then does not open on rest
// (0.12.9). Windows' own answer, the one it uses to hold back notifications.

using System.Runtime.InteropServices;

namespace OpenClicky.Windows.Island;

internal static class FullScreenApp
{
    private const int QunsBusy = 2;
    private const int QunsRunningD3DFullScreen = 3;
    private const int QunsPresentationMode = 4;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    public static bool IsInFront()
    {
        try
        {
            return SHQueryUserNotificationState(out var state) == 0
                && state is QunsBusy or QunsRunningD3DFullScreen or QunsPresentationMode;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}
