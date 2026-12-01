// The handle's status dot (0.13.1, mission spec §5.5): a 6-DIP dot on the closed island's handle, so something waiting is
// seen without opening it. Violet: an agent finished and its result has not been looked at since (opening the panel
// counts as looking). Amber: something needs the person (the dictation engine cannot run). Nothing otherwise.

namespace OpenClicky.Core.Companion;

public enum IslandBadge
{
    None,
    /// <summary>An agent's result waits (violet).</summary>
    Unread,
    /// <summary>An action is needed (amber); outranks <see cref="Unread"/>.</summary>
    Attention,
}

public sealed class IslandBadgeTracker
{
    private string? pendingKey;
    private string? seenKey;

    /// <summary>The agent card as the island mirrors it. A finished run (a thread, a status, nothing running) becomes
    /// unread once; the same thread and status republished stays read. A new run forgets what was seen, so its result is
    /// new even when the thread is reused and the status is the same (follow-ups; Codex review of PR #25).</summary>
    public void ObserveAgent(string? threadId, string? status, bool isRunning)
    {
        if (isRunning)
        {
            seenKey = null;
            return;
        }
        if (string.IsNullOrEmpty(threadId) || string.IsNullOrEmpty(status)) return;
        var key = threadId + "\n" + status;
        if (key == seenKey || key == pendingKey) return;
        pendingKey = key;
    }

    /// <summary>The panel opened: whatever waited has been seen.</summary>
    public void MarkSeen()
    {
        if (pendingKey is null) return;
        seenKey = pendingKey;
        pendingKey = null;
    }

    public bool HasUnread => pendingKey is not null;

    public IslandBadge Current(bool needsAction) =>
        needsAction ? IslandBadge.Attention : HasUnread ? IslandBadge.Unread : IslandBadge.None;
}
