// Opening the island by resting the pointer on it, not by brushing past it (0.12.9).
//
// Pierre: the island opened as soon as the pointer neared the top of the screen and got in the way of the browser's
// tabs. Before, any pointer in the handle's zone showed the 530-pixel black peek band at once, and a click meant for
// a tab landed on it and pinned the panel open. Now the pointer has to rest on the handle: nothing shows for 150 ms
// (a pointer on its way to a tab), then a violet gauge fills in the handle, and the panel opens when it is full
// (0.6 s by default, after OpenClicky macOS's "rest to open"). Leaving the zone, pressing a button or moving along the
// edge (sweeping across the tabs) cancels it; a pointer that arrives with a button held (dragging a window to the top
// to maximize it or to Windows 11's snap layouts) never arms it; nor does a full-screen app.
// See /mnt/project-files/missions/0.12.9-encoche-survol.md (the study for 0.13.1 keeps the full redesign).

namespace OpenClicky.Core.Companion;

public enum IslandHoverPhase
{
    /// <summary>Nothing under way: the handle alone.</summary>
    Resting,
    /// <summary>The pointer just arrived: nothing shows yet.</summary>
    Intent,
    /// <summary>The gauge fills.</summary>
    Charging,
    /// <summary>The gauge was full: the island is open for as long as the pointer stays.</summary>
    Open,
    /// <summary>Cancelled by a click or a held button: nothing until the pointer has left the zone.</summary>
    IgnoredUntilExit,
}

/// <summary>What one poll of the pointer sees.</summary>
public readonly record struct IslandHoverSample(
    double Seconds,
    bool IsInZone,
    double PointerX,
    double PointerY,
    bool IsButtonDown,
    bool IsFullScreenAppInFront = false,
    /// <summary>The island shows something hovering must not replace (setup, a card, speech, the composer).</summary>
    bool IsBlocked = false);

public sealed class IslandHoverIntent
{
    /// <summary>The first moments show nothing: a pointer on its way to a tab passes through.</summary>
    public const double IntentSeconds = 0.15;

    /// <summary>Moving further than this along the edge restarts the wait (the pointer is sweeping across tabs).</summary>
    public const double RestartDistanceDips = 24;

    public const double ShortDelaySeconds = 0.35;
    public const double NormalDelaySeconds = 0.6;
    public const double LongDelaySeconds = 1.0;

    public const string OpensOnRestKey = "pley.island.openOnRest";
    public const string RestDelayKey = "pley.island.restDelay";

    private double startedAt;
    private double originX;
    private double originY;

    /// <summary>False: the old behaviour, where hovering shows the peek band at once and a click on it opens the panel.</summary>
    public bool OpensOnRest { get; set; } = true;

    /// <summary>The wait, from the pointer's arrival to the panel opening.</summary>
    public double DelaySeconds { get; set; } = NormalDelaySeconds;

    public IslandHoverPhase Phase { get; private set; } = IslandHoverPhase.Resting;

    /// <summary>How full the gauge is, 0 to 1 (0 outside Charging and Open).</summary>
    public double Progress { get; private set; }

    /// <summary>Why the last wait ended without opening (left, click, fullscreen, button, blocked), for the log.</summary>
    public string? LastCancelReason { get; private set; }

    /// <summary>True while the island should open or stay open because of the pointer resting on it.</summary>
    public bool ShouldOpen => Phase == IslandHoverPhase.Open;

    /// <summary>The delay for a stored choice: "short", "long", anything else the normal one.</summary>
    public static double DelayFor(string? choice) => choice switch
    {
        "short" => ShortDelaySeconds,
        "long" => LongDelaySeconds,
        _ => NormalDelaySeconds,
    };

    /// <summary>Takes one poll; returns the phase it leads to.</summary>
    public IslandHoverPhase Update(IslandHoverSample sample)
    {
        switch (Phase)
        {
            case IslandHoverPhase.Resting:
                // Off: the caller keeps the old behaviour (hover peeks, a click opens).
                if (!sample.IsInZone || !OpensOnRest) break;
                if (sample.IsButtonDown) { Cancel("button", ignoreUntilExit: true); break; }
                if (sample.IsFullScreenAppInFront) { Cancel("fullscreen", ignoreUntilExit: true); break; }
                if (sample.IsBlocked) break;
                Begin(sample);
                break;

            case IslandHoverPhase.Intent:
            case IslandHoverPhase.Charging:
                if (!sample.IsInZone) { Cancel("left", ignoreUntilExit: false); break; }
                if (sample.IsButtonDown) { Cancel("click", ignoreUntilExit: true); break; }
                if (sample.IsFullScreenAppInFront) { Cancel("fullscreen", ignoreUntilExit: true); break; }
                if (sample.IsBlocked) { Cancel("blocked", ignoreUntilExit: false); break; }
                if (Math.Abs(sample.PointerX - originX) > RestartDistanceDips || Math.Abs(sample.PointerY - originY) > RestartDistanceDips)
                {
                    Begin(sample);
                    break;
                }
                var elapsed = sample.Seconds - startedAt;
                var delay = Math.Max(DelaySeconds, IntentSeconds + 0.05);
                if (elapsed >= delay)
                {
                    Phase = IslandHoverPhase.Open;
                    Progress = 1;
                }
                else if (elapsed >= IntentSeconds)
                {
                    Phase = IslandHoverPhase.Charging;
                    // Linear: an honest gauge.
                    Progress = Math.Clamp((elapsed - IntentSeconds) / (delay - IntentSeconds), 0, 1);
                }
                break;

            case IslandHoverPhase.Open:
                // The island's own margin decides when an open island is left (IslandWindowManager): out of the zone
                // here means the pointer went back to the edge after the panel closed.
                if (!sample.IsInZone) { Phase = IslandHoverPhase.Resting; Progress = 0; }
                break;

            case IslandHoverPhase.IgnoredUntilExit:
                if (!sample.IsInZone) Phase = IslandHoverPhase.Resting;
                break;
        }
        return Phase;
    }

    /// <summary>The panel just closed (a second click on the handle, a button in it, esc): resting must not open it again
    /// under a pointer that has not moved away. Nothing arms until the pointer has left the zone (0.13.1 hysteresis, the
    /// bounce HeyClicky's changelog reports).</summary>
    public void HoldUntilExit()
    {
        Phase = IslandHoverPhase.IgnoredUntilExit;
        Progress = 0;
    }

    /// <summary>The open island was left (its own hover margin): back to rest.</summary>
    public void Close()
    {
        if (Phase == IslandHoverPhase.Open) Phase = IslandHoverPhase.Resting;
        Progress = 0;
    }

    private void Begin(IslandHoverSample sample)
    {
        Phase = IslandHoverPhase.Intent;
        Progress = 0;
        startedAt = sample.Seconds;
        originX = sample.PointerX;
        originY = sample.PointerY;
        LastCancelReason = null;
    }

    private void Cancel(string reason, bool ignoreUntilExit)
    {
        Phase = ignoreUntilExit ? IslandHoverPhase.IgnoredUntilExit : IslandHoverPhase.Resting;
        Progress = 0;
        LastCancelReason = reason;
    }
}
