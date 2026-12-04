// Pley Tasks (0.14): local reminders. A reminder is the task's own « rappel » property, written in its Markdown file, so
// it survives a restart, a reinstall and follows the vault to another PC. This planner only decides, from the engine's
// snapshot, which reminders are due now and when to look again; the app shows them (TaskRemindersModule) and remembers
// which ones it showed in %LOCALAPPDATA%\PleyCompanion\tasks-reminders.json, so a reminder is shown once on this PC
// even after a restart, and again only when its moment is changed (« plus tard », another time).
//
// Reminders only fire while Windows and PleyCompanion are running. One that came while they were off is shown at the
// next start as missed; one missed more than a week ago is only marked as shown, so an old vault never floods the screen.
// A finished task is never reminded.

using System.Text.Json;
using System.Text.Json.Nodes;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.TaskAssistant;

/// <summary>A reminder to show. <paramref name="Missed"/>: its moment passed while the app was not running (or long ago).</summary>
public sealed record TaskReminderDue(PleyTask Task, DateTimeOffset At, bool Missed);

public static class TaskReminderPlanner
{
    /// <summary>Missed reminders older than this are not shown, only marked as shown.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(7);

    /// <summary>A reminder shown this late (the PC woke up, the app was busy) still counts as on time.</summary>
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(5);

    /// <summary>The longest wait between two looks: a sleeping PC or a changed clock is noticed within this.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(1);

    /// <summary>The reminders due at <paramref name="now"/> not shown yet, oldest first; and the stale ones to mark silently.</summary>
    /// <param name="startedAt">When the app started: a moment before it was missed.</param>
    public static (IReadOnlyList<TaskReminderDue> Due, IReadOnlyList<(string Id, DateTimeOffset At)> Stale) Due(
        PleyTaskSnapshot snapshot, TaskReminderLog log, DateTimeOffset now, DateTimeOffset startedAt)
    {
        var due = new List<TaskReminderDue>();
        var stale = new List<(string, DateTimeOffset)>();
        foreach (var task in snapshot.Tasks)
        {
            if (task.IsFinished || task.Reminder is not { } at || at > now || log.WasShown(task.Id, at)) continue;
            if (now - at > StaleAfter) { stale.Add((task.Id, at)); continue; }
            due.Add(new TaskReminderDue(task, at, Missed: at < startedAt || now - at > Late));
        }
        return (due.OrderBy(entry => entry.At).ToList(), stale);
    }

    /// <summary>How long to wait before looking again: until the next reminder, at most <see cref="LongestWait"/>.</summary>
    public static TimeSpan Wait(PleyTaskSnapshot snapshot, TaskReminderLog log, DateTimeOffset now)
    {
        var next = snapshot.Tasks
            .Where(task => !task.IsFinished && task.Reminder is { } at && at > now && !log.WasShown(task.Id, at))
            .Select(task => task.Reminder!.Value)
            .DefaultIfEmpty(DateTimeOffset.MaxValue)
            .Min();
        if (next == DateTimeOffset.MaxValue) return LongestWait;
        var wait = next - now;
        return wait < TimeSpan.FromMilliseconds(200) ? TimeSpan.FromMilliseconds(200) : wait > LongestWait ? LongestWait : wait;
    }

    /// <summary>« Rappel : Appeler Marc », « Rappel manqué : Appeler Marc ».</summary>
    public static string Title(TaskReminderDue reminder) => $"{(reminder.Missed ? "Rappel manqué" : "Rappel")} : {reminder.Task.Title}";

    /// <summary>« Prévue aujourd’hui à 14 h · Projet », « Rappel prévu hier à 9 h, pendant que PleyCompanion était fermé ».</summary>
    public static string Detail(TaskReminderDue reminder, DateTime now)
    {
        var parts = new List<string>();
        if (reminder.Missed)
        {
            var at = reminder.At.LocalDateTime;
            parts.Add($"Rappel prévu {TaskWhen.Describe(DateOnly.FromDateTime(at), TimeOnly.FromDateTime(at), now)}");
        }
        if (reminder.Task.Due is { } due) parts.Add($"Échéance {TaskWhen.Describe(due, reminder.Task.DueTime, now)}");
        if (reminder.Task.Project is { Length: > 0 } project) parts.Add(project);
        return parts.Count == 0 ? "Pley Tasks" : string.Join(" · ", parts);
    }
}

/// <summary>Which reminders were shown on this PC (task id → the reminder's moment). Bounded; never holds a title.</summary>
public sealed class TaskReminderLog
{
    public const int MaximumEntries = 2000;

    private readonly object gate = new();
    private readonly Dictionary<string, DateTimeOffset> shown = new(StringComparer.Ordinal);
    private readonly string? path;
    private readonly Action<string> log;

    /// <param name="path">The JSON file, or null to keep it in memory only (tests).</param>
    public TaskReminderLog(string? path = null, Action<string>? log = null)
    {
        this.path = path;
        this.log = log ?? (_ => { });
    }

    public int Count
    {
        get { lock (gate) return shown.Count; }
    }

    public bool WasShown(string id, DateTimeOffset at)
    {
        lock (gate) return shown.TryGetValue(id, out var when) && when == at;
    }

    public void MarkShown(string id, DateTimeOffset at)
    {
        lock (gate) shown[id] = at;
    }

    /// <summary>Forgets tasks that no longer exist or have no reminder, and keeps the newest entries within the bound.</summary>
    public void Prune(PleyTaskSnapshot snapshot)
    {
        if (snapshot.Connection.State != PleyTaskConnectionState.Connected) return;
        var reminders = snapshot.Tasks.Where(task => task.Reminder is not null).Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
        lock (gate)
        {
            foreach (var id in shown.Keys.Where(id => !reminders.Contains(id)).ToList()) shown.Remove(id);
            foreach (var oldest in shown.OrderBy(entry => entry.Value).Take(Math.Max(0, shown.Count - MaximumEntries)).Select(entry => entry.Key).ToList())
                shown.Remove(oldest);
        }
    }

    /// <summary>Reads the file; a missing or damaged one is an empty log (nothing is re-shown before its moment anyway).</summary>
    public void Load()
    {
        if (path is null || !File.Exists(path)) return;
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            if (root?["shown"] is not JsonObject entries) return;
            lock (gate)
            {
                foreach (var (id, value) in entries)
                    if (value is JsonValue text && text.TryGetValue<string>(out var raw) && DateTimeOffset.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at))
                        shown[id] = at;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            log($"tasks: reminder log not read ({error.GetType().Name})");
        }
    }

    /// <summary>Writes the file through a temporary one, so a crash never leaves half of it.</summary>
    public void Save()
    {
        if (path is null) return;
        JsonObject entries;
        lock (gate)
        {
            entries = new JsonObject();
            foreach (var (id, at) in shown.OrderBy(entry => entry.Key, StringComparer.Ordinal)) entries[id] = at.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, new JsonObject { ["version"] = 1, ["shown"] = entries }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log($"tasks: reminder log not written ({error.GetType().Name})");
        }
    }
}
