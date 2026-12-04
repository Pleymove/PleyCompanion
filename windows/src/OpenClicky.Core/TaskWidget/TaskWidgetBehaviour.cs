// The floating tasks widget's timing rules, kept pure so they are tested without a window:
//
// - TaskWidgetHover: the pill opens only once the pointer has rested on it for the chosen delay (a pointer that merely
//   crosses it opens nothing), closes a moment after the pointer leaves (a slip outside the edge does not close it), and
//   once closed under a still pointer it waits for the pointer to leave before it can open again. Typing in the widget or
//   a menu holds it open.
// - TaskWidgetPassive: in passive mode clicks go through the widget; its handle makes it interactive for a while, and it
//   goes back to passive once the pointer has stayed away from it.
// - TaskWidgetVisibility: whether the widget shows at all now (switched on, not hidden for a while, no full-screen app in
//   front when concentration is on).

namespace OpenClicky.Core.TaskWidget;

public sealed class TaskWidgetHover
{
    /// <summary>How long the pointer may be outside before an open list closes.</summary>
    public static readonly TimeSpan CloseGrace = TimeSpan.FromMilliseconds(450);

    private DateTimeOffset? enteredAt;
    private DateTimeOffset? leftAt;
    private bool waitForExit;
    private int holds;

    public TaskWidgetHover(TimeSpan openDelay) => OpenDelay = openDelay;

    public TimeSpan OpenDelay { get; set; }

    public bool IsOpen { get; private set; }

    /// <summary>Between 0 and 1 while the pointer rests and the list is about to open (for a subtle fill on the pill).</summary>
    public double Progress(DateTimeOffset now) =>
        IsOpen || enteredAt is not { } entered || waitForExit || OpenDelay <= TimeSpan.Zero
            ? 0
            : Math.Clamp((now - entered).TotalMilliseconds / OpenDelay.TotalMilliseconds, 0, 1);

    /// <summary>The pointer's position at <paramref name="now"/>. Returns true when <see cref="IsOpen"/> changed.</summary>
    public bool Update(bool pointerInside, DateTimeOffset now)
    {
        var wasOpen = IsOpen;
        if (pointerInside)
        {
            leftAt = null;
            if (!IsOpen && !waitForExit)
            {
                enteredAt ??= now;
                if (now - enteredAt.Value >= OpenDelay) IsOpen = true;
            }
        }
        else
        {
            enteredAt = null;
            waitForExit = false;
            // While held the grace does not run; it starts again from the release.
            if (holds > 0) leftAt = null;
            else if (IsOpen)
            {
                leftAt ??= now;
                if (now - leftAt.Value >= CloseGrace)
                {
                    IsOpen = false;
                    leftAt = null;
                }
            }
        }
        return wasOpen != IsOpen;
    }

    /// <summary>A click on the pill opens at once, whatever the delay.</summary>
    public void OpenNow()
    {
        IsOpen = true;
        enteredAt = null;
        leftAt = null;
    }

    /// <summary>Closes now (Échap, a task opened elsewhere); the pointer must leave before resting opens it again.</summary>
    public void CloseNow(bool pointerInside)
    {
        IsOpen = false;
        enteredAt = null;
        leftAt = null;
        holds = 0;
        waitForExit = pointerInside;
    }

    /// <summary>Typing or a menu keeps the list open while the pointer is away; dispose to release.</summary>
    public IDisposable Hold()
    {
        holds++;
        return new Release(() => holds = Math.Max(0, holds - 1));
    }

    public bool IsHeld => holds > 0;

    private sealed class Release(Action release) : IDisposable
    {
        private Action? action = release;
        public void Dispose() => Interlocked.Exchange(ref action, null)?.Invoke();
    }
}

public sealed class TaskWidgetPassive
{
    /// <summary>How long the pointer must stay away from an awakened passive widget before clicks go through it again.</summary>
    public static readonly TimeSpan ReturnDelay = TimeSpan.FromSeconds(2);

    private DateTimeOffset? awayFrom;

    /// <summary>The widget is passive by choice and has not been woken: clicks go through it.</summary>
    public bool LetsClicksThrough(bool passiveSetting) => passiveSetting && !IsAwake;

    /// <summary>Woken by its handle (or the shortcut): interactive until the pointer stays away.</summary>
    public bool IsAwake { get; private set; }

    public void Wake()
    {
        IsAwake = true;
        awayFrom = null;
    }

    /// <summary>Ends the wake at once (« Revenir au mode passif »).</summary>
    public void Sleep()
    {
        IsAwake = false;
        awayFrom = null;
    }

    /// <summary>The pointer's position at <paramref name="now"/>; returns true when the widget goes back to passive.</summary>
    public bool Update(bool pointerInside, bool isHeld, DateTimeOffset now)
    {
        if (!IsAwake) return false;
        if (pointerInside || isHeld)
        {
            awayFrom = null;
            return false;
        }
        awayFrom ??= now;
        if (now - awayFrom.Value < ReturnDelay) return false;
        Sleep();
        return true;
    }
}

/// <summary>Why the widget is not on screen now (or <see cref="Shown"/>).</summary>
public enum TaskWidgetVisibilityReason
{
    Shown,
    SwitchedOff,
    /// <summary>« Masquer pendant… » until a moment that has not come yet.</summary>
    HiddenForAWhile,
    /// <summary>Concentration: a full-screen app is in front.</summary>
    FullScreenApp,
}

public static class TaskWidgetVisibility
{
    public static TaskWidgetVisibilityReason Decide(bool isEnabled, DateTimeOffset? hiddenUntil, DateTimeOffset now,
                                                    bool hidesInFullScreen, bool fullScreenAppInFront)
    {
        if (!isEnabled) return TaskWidgetVisibilityReason.SwitchedOff;
        if (hiddenUntil is { } until && until > now) return TaskWidgetVisibilityReason.HiddenForAWhile;
        if (hidesInFullScreen && fullScreenAppInFront) return TaskWidgetVisibilityReason.FullScreenApp;
        return TaskWidgetVisibilityReason.Shown;
    }

    /// <summary>The « Masquer pendant… » choices: 30 minutes, an hour, or until tomorrow morning (8 h) local time.</summary>
    public static IReadOnlyList<(string Title, Func<DateTimeOffset, DateTimeOffset> Until)> HideChoices { get; } =
    [
        ("30 minutes", now => now.AddMinutes(30)),
        ("1 heure", now => now.AddHours(1)),
        ("Jusqu’à demain matin", TomorrowMorning),
    ];

    /// <summary>Tomorrow at 8 h in <paramref name="now"/>'s own offset.</summary>
    public static DateTimeOffset TomorrowMorning(DateTimeOffset now) =>
        new DateTimeOffset(now.Date.AddDays(1).AddHours(8), now.Offset);
}
