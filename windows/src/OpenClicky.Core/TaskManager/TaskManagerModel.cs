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
