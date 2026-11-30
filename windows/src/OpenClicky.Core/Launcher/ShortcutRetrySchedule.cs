// When the launcher's shortcut cannot be registered at launch (0.12.9). Pierre's log showed RegisterHotKey failing with
// error 1409 (already registered) right after an install or an update restart, then working after a manual restart:
// the previous PleyCompanion was still holding Alt + Espace for a moment. The launcher now tries again on its own,
// quickly at first, then once a minute, and only tells the person when it still fails after half a minute.

namespace OpenClicky.Core.Launcher;

public sealed class ShortcutRetrySchedule
{
    /// <summary>Waits between tries: quick while a previous instance is closing, then once a minute.</summary>
    public static readonly IReadOnlyList<TimeSpan> Steps =
        [.. new[] { 0.5, 1, 2, 3, 5, 8, 13, 20, 30, 60 }.Select(TimeSpan.FromSeconds)];

    /// <summary>How long the shortcut may be missing before the person is told.</summary>
    public static readonly TimeSpan NotifyAfter = TimeSpan.FromSeconds(30);

    private int attempt;

    public int Attempts => attempt;

    /// <summary>The wait before the next try.</summary>
    public TimeSpan NextDelay() => Steps[Math.Min(attempt++, Steps.Count - 1)];

    public void Reset() => attempt = 0;

    /// <summary>Error 1409 (ERROR_HOTKEY_ALREADY_REGISTERED) is the one that goes away by itself; others are worth a try too.</summary>
    public static bool IsWorthRetrying(int win32Error) => win32Error != 0;
}
