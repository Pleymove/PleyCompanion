// Pley Tasks' model: one task as read from the person's Obsidian vault. The Markdown files stay the source of truth:
// a PleyTask is only a picture of one note (a task note with front-matter properties, in an Obsidian base) or of one
// checkbox line (« - [ ] … », with the Obsidian Tasks emoji when present). Nothing here is stored anywhere else.
//
// Shared contract of the four Pley Tasks lots (engine, manager window, notch and widget, launcher and assistant):
// change it only in this folder, with the other lots told. See windows/docs/pley-tasks.md.

namespace OpenClicky.Core.PleyTasks;

/// <summary>Where a task stands. Unknown values in a file are read as <see cref="Todo"/> and never rewritten unless
/// the status is changed.</summary>
public enum PleyTaskStatus
{
    /// <summary>« À faire » (« - [ ] »).</summary>
    Todo,
    /// <summary>« En cours » (« - [/] »).</summary>
    InProgress,
    /// <summary>« Terminée » (« - [x] »).</summary>
    Done,
    /// <summary>« Annulée » (« - [-] », Obsidian Tasks). Shown with the finished ones.</summary>
    Cancelled,
}

/// <summary>The six levels of Obsidian Tasks (🔺 ⏫ 🔼 none 🔽 ⏬). <see cref="Normal"/> is « no priority ».</summary>
public enum PleyTaskPriority
{
    Lowest = -2,
    Low = -1,
    Normal = 0,
    Medium = 1,
    High = 2,
    Highest = 3,
}

/// <summary>How a task is written in the vault.</summary>
public enum PleyTaskKind
{
    /// <summary>One Markdown note per task, its fields in the front matter (Obsidian Bases).</summary>
    Note,
    /// <summary>One checkbox line inside a note (plain Markdown, or the Obsidian Tasks emoji format).</summary>
    Checkbox,
}

/// <summary>Where a task lives in the vault.</summary>
/// <param name="RelativePath">The note's path inside the vault, with « / » (« Pley Tasks/Tâches/Appeler Marc.md »).</param>
/// <param name="Line">For a checkbox, its 1-based line when it was read (it may move: the engine finds it again by its
/// text); for a note, null.</param>
/// <param name="BlockId">The « ^bloc » anchor at the end of a checkbox line, when it has one.</param>
public sealed record PleyTaskSource(PleyTaskKind Kind, string RelativePath, int? Line = null, string? BlockId = null);

/// <summary>One task. Immutable: change it with « with » and hand it to <see cref="IPleyTaskService.UpdateAsync"/>.</summary>
public sealed record PleyTask
{
    /// <summary>Stable identity. A note task keeps its « pley-id » property (written by PleyCompanion when it creates or
    /// changes the note); a note without one is known by its path. A checkbox keeps its « ^bloc » or « 🆔 » when it has
    /// one, else its path and text. Never shown to the person.</summary>
    public required string Id { get; init; }

    public required string Title { get; init; }

    public PleyTaskStatus Status { get; init; }

    /// <summary>The due day (« 📅 », « échéance »).</summary>
    public DateOnly? Due { get; init; }

    /// <summary>The time on the due day, when the task has one.</summary>
    public TimeOnly? DueTime { get; init; }

    /// <summary>The day the task can start (« 🛫 », « début »): before it, it is not in « Aujourd’hui ».</summary>
    public DateOnly? Start { get; init; }

    /// <summary>The day it is planned for (« ⏳ », « prévue »).</summary>
    public DateOnly? Scheduled { get; init; }

    public PleyTaskPriority Priority { get; init; }

    /// <summary>The project's name (« projet »; for a checkbox, the note's name when none is given), or null.</summary>
    public string? Project { get; init; }

    /// <summary>The tags, without « # », in their order in the file.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>The note's body (note tasks) or the indented lines under the checkbox, as Markdown. Empty for none.</summary>
    public string Description { get; init; } = "";

    /// <summary>The parent task's <see cref="Id"/> (« parent » property, or the checkbox this one is indented under).</summary>
    public string? ParentId { get; init; }

    /// <summary>The repeat rule (« 🔁 », « récurrence »), or null. When the rule can't be read, <see cref="PleyTaskRecurrence.IsUnderstood"/>
    /// is false: the text is kept as is and completing the task creates no next occurrence.</summary>
    public PleyTaskRecurrence? Recurrence { get; init; }

    /// <summary>When to remind the person (« rappel »), local time. Null for none. Reminders only fire while Windows and
    /// PleyCompanion are running; one missed while they were off is shown at the next start.</summary>
    public DateTimeOffset? Reminder { get; init; }

    /// <summary>When it was created (« ➕ », « créée »), or null.</summary>
    public DateTimeOffset? Created { get; init; }

    /// <summary>The day it was finished (« ✅ », « terminée le ») or cancelled (« ❌ »), or null.</summary>
    public DateOnly? Completed { get; init; }

    public required PleyTaskSource Source { get; init; }

    /// <summary>A fingerprint of what was read (the whole note, or the checkbox line and its indented lines). Hand it back
    /// with a change: the engine then merges with what was changed in Obsidian since, field by field.</summary>
    public required string Version { get; init; }

    /// <summary>False when PleyCompanion can show the task but not write it back safely (a property in a form it doesn't
    /// understand, a file it may not write). <see cref="ReadOnlyReason"/> says why, in French.</summary>
    public bool IsWritable { get; init; } = true;

    public string? ReadOnlyReason { get; init; }

    /// <summary>Done or cancelled.</summary>
    public bool IsFinished => Status is PleyTaskStatus.Done or PleyTaskStatus.Cancelled;

    /// <summary>The moment it is due (its day at its time, or the end of its day), local time.</summary>
    public DateTime? DueAt => Due is { } day ? day.ToDateTime(DueTime ?? new TimeOnly(23, 59, 59)) : null;

    /// <summary>Not finished, and its due day is before <paramref name="today"/> (or today, at a time already passed).</summary>
    public bool IsOverdue(DateTime now)
    {
        if (IsFinished || Due is not { } due) return false;
        var today = DateOnly.FromDateTime(now);
        if (due < today) return true;
        return due == today && DueTime is { } time && time < TimeOnly.FromDateTime(now);
    }
}

/// <summary>What a new task holds. Only <see cref="Title"/> is required; the engine chooses the identity, the file and
/// the version.</summary>
public sealed record PleyTaskDraft
{
    public required string Title { get; init; }
    public PleyTaskStatus Status { get; init; }
    public DateOnly? Due { get; init; }
    public TimeOnly? DueTime { get; init; }
    public DateOnly? Start { get; init; }
    public DateOnly? Scheduled { get; init; }
    public PleyTaskPriority Priority { get; init; }
    public string? Project { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    public string Description { get; init; } = "";
    /// <summary>Creates a sub-task of this task (its <see cref="PleyTask.Id"/>).</summary>
    public string? ParentId { get; init; }
    public PleyTaskRecurrence? Recurrence { get; init; }
    public DateTimeOffset? Reminder { get; init; }

    /// <summary>The draft of a task's copy (the next occurrence of a repeating task, a restored task).</summary>
    public static PleyTaskDraft From(PleyTask task) => new()
    {
        Title = task.Title,
        Status = task.Status,
        Due = task.Due,
        DueTime = task.DueTime,
        Start = task.Start,
        Scheduled = task.Scheduled,
        Priority = task.Priority,
        Project = task.Project,
        Tags = task.Tags,
        Description = task.Description,
        ParentId = task.ParentId,
        Recurrence = task.Recurrence,
        Reminder = task.Reminder,
    };
}

/// <summary>French words for the model, shared by every lot so the same thing is always called the same way.</summary>
public static class PleyTaskWords
{
    public static string Status(PleyTaskStatus status) => status switch
    {
        PleyTaskStatus.InProgress => "En cours",
        PleyTaskStatus.Done => "Terminée",
        PleyTaskStatus.Cancelled => "Annulée",
        _ => "À faire",
    };

    public static string Priority(PleyTaskPriority priority) => priority switch
    {
        PleyTaskPriority.Highest => "Urgente",
        PleyTaskPriority.High => "Haute",
        PleyTaskPriority.Medium => "Moyenne",
        PleyTaskPriority.Low => "Basse",
        PleyTaskPriority.Lowest => "Très basse",
        _ => "Normale",
    };
}
