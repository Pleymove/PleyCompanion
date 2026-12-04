// What the Pley Tasks manager window decides without drawing anything (lot 2), so it is tested: its own undo stack
// (bounded, the newest first, one engine PleyTaskUndo per change), which service call moves a task between the Kanban
// columns, and the sub-task progress shown on a row. The changes themselves go through IPleyTaskService (lot 1).

using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.TaskManager;

/// <summary>The manager's « Annuler » stack: the last changes made from the window, newest first, at most
/// <see cref="Capacity"/>. Thread-confined to the window (no lock).</summary>
public sealed class TaskUndoHistory
{
    public const int Capacity = 30;

    private readonly LinkedList<(PleyTaskUndo Undo, string Label)> entries = new();

    /// <summary>What « Annuler » would take back, in French (« Annuler : Tâche terminée »), or null.</summary>
    public string? NextLabel => entries.First?.Value.Label;

    public int Count => entries.Count;

    /// <summary>Remembers a change that succeeded (ignored when the service gave no undo).</summary>
    public void Push(PleyTaskUndo? undo, string label)
    {
        if (undo is null) return;
        entries.AddFirst((undo, label));
        while (entries.Count > Capacity) entries.RemoveLast();
    }

    /// <summary>Takes the newest change off the stack (null when empty).</summary>
    public (PleyTaskUndo Undo, string Label)? Pop()
    {
        if (entries.First is not { } first) return null;
        entries.RemoveFirst();
        return first.Value;
    }

    public void Clear() => entries.Clear();
}

/// <summary>The three Kanban columns.</summary>
public enum TaskBoardColumn
{
    Todo,
    InProgress,
    Finished,
}

/// <summary>How to move a task to another column: which call to make on the service.</summary>
public enum TaskMove
{
    /// <summary>Already there: nothing to do.</summary>
    None,
    /// <summary><see cref="IPleyTaskService.CompleteAsync"/> (a repeating task gets its next occurrence).</summary>
    Complete,
    /// <summary><see cref="IPleyTaskService.ReopenAsync"/> (back to « À faire » from a finished task).</summary>
    Reopen,
    /// <summary><see cref="IPleyTaskService.UpdateAsync"/> with the new status.</summary>
    SetStatus,
}

public static class TaskBoard
{
    public static IReadOnlyList<(TaskBoardColumn Column, string Title)> Columns { get; } =
    [
        (TaskBoardColumn.Todo, "À faire"),
        (TaskBoardColumn.InProgress, "En cours"),
        (TaskBoardColumn.Finished, "Terminées"),
    ];

    public static TaskBoardColumn ColumnOf(PleyTask task) => task.Status switch
    {
        PleyTaskStatus.InProgress => TaskBoardColumn.InProgress,
        PleyTaskStatus.Done or PleyTaskStatus.Cancelled => TaskBoardColumn.Finished,
        _ => TaskBoardColumn.Todo,
    };

    public static PleyTaskStatus StatusOf(TaskBoardColumn column) => column switch
    {
        TaskBoardColumn.InProgress => PleyTaskStatus.InProgress,
        TaskBoardColumn.Finished => PleyTaskStatus.Done,
        _ => PleyTaskStatus.Todo,
    };

    /// <summary>The call that puts <paramref name="task"/> in <paramref name="target"/>. Finishing always goes through
    /// CompleteAsync (the next occurrence of a repeating task, the « ✅ » date); a finished task going back to « À faire »
    /// through ReopenAsync; « En cours » from a finished task is a reopen followed by the status (SetStatus does both: the
    /// window calls Reopen first when the task is finished).</summary>
    public static TaskMove Move(PleyTask task, TaskBoardColumn target)
    {
        if (ColumnOf(task) == target) return TaskMove.None;
        return target switch
        {
            TaskBoardColumn.Finished => TaskMove.Complete,
            TaskBoardColumn.Todo when task.IsFinished => TaskMove.Reopen,
            _ => TaskMove.SetStatus,
        };
    }

    /// <summary>The status a checkbox click gives: finished tasks are reopened, the others completed.</summary>
    public static TaskMove Toggle(PleyTask task) => task.IsFinished ? TaskMove.Reopen : TaskMove.Complete;
}

/// <summary>« 2/5 » for a task with sub-tasks, null without.</summary>
public static class TaskProgress
{
    public static string? Of(PleyTaskSnapshot snapshot, PleyTask task)
    {
        var children = snapshot.Children(task.Id);
        if (children.Count == 0) return null;
        return $"{children.Count(child => child.IsFinished)}/{children.Count}";
    }
}

/// <summary>Edits of the details panel carried over to another version of the task.</summary>
public static class TaskEdits
{
    /// <summary>
    /// <paramref name="basis"/> (the version now in the vault) with only the fields the person changed, that is where
    /// <paramref name="edited"/> differs from <paramref name="original"/> (the version they started from). A field they
    /// didn't touch keeps the vault's value, so « Réappliquer mes changements » never writes back an old description,
    /// date or tag changed in Obsidian meanwhile. The completion date follows the status.
    /// </summary>
    public static PleyTask Rebase(PleyTask original, PleyTask edited, PleyTask basis)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(edited);
        ArgumentNullException.ThrowIfNull(basis);
        var result = basis;
        if (!string.Equals(edited.Title, original.Title, StringComparison.Ordinal)) result = result with { Title = edited.Title };
        if (edited.Status != original.Status) result = result with { Status = edited.Status, Completed = edited.Completed };
        if (edited.Due != original.Due) result = result with { Due = edited.Due };
        if (edited.DueTime != original.DueTime) result = result with { DueTime = edited.DueTime };
        if (edited.Priority != original.Priority) result = result with { Priority = edited.Priority };
        if (!string.Equals(edited.Project, original.Project, StringComparison.Ordinal)) result = result with { Project = edited.Project };
        if (!edited.Tags.SequenceEqual(original.Tags, StringComparer.Ordinal)) result = result with { Tags = edited.Tags };
        if (!string.Equals(edited.Recurrence?.Text, original.Recurrence?.Text, StringComparison.Ordinal)) result = result with { Recurrence = edited.Recurrence };
        if (edited.Reminder != original.Reminder) result = result with { Reminder = edited.Reminder };
        if (!string.Equals(edited.Description, original.Description, StringComparison.Ordinal)) result = result with { Description = edited.Description };
        return result;
    }
}
