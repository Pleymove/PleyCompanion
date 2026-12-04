// A Pley Tasks service that keeps its tasks in memory only: for tests, design galleries and the other lots while the
// vault engine is not wired. It follows the same rules as the real engine (versions, conflicts on a stale version,
// undo, next occurrence of a repeating task), but writes nothing anywhere.

using System.Security.Cryptography;
using System.Text;

namespace OpenClicky.Core.PleyTasks;

public sealed class InMemoryPleyTaskService : IPleyTaskService
{
    private readonly object gate = new();
    private readonly Func<DateTimeOffset> now;
    private readonly List<PleyTask> tasks = [];
    private readonly List<PleyTask> removed = [];
    private PleyTaskSnapshot snapshot;
    private int counter;

    public InMemoryPleyTaskService(IEnumerable<PleyTaskDraft>? seed = null, Func<DateTimeOffset>? now = null, bool connected = true)
    {
        this.now = now ?? (() => DateTimeOffset.Now);
        var connection = connected
            ? new PleyTaskConnection(PleyTaskConnectionState.Connected, "", "Pley Tasks/Pley Tasks.base", "Pley Tasks")
            : new PleyTaskConnection(PleyTaskConnectionState.NoBase, "", Problem: "Aucune base de tâches n’est connectée.");
        snapshot = PleyTaskSnapshot.Empty(connection);
        foreach (var draft in seed ?? []) tasks.Add(Make(draft));
        Publish(PleyTaskChangeOrigin.Connection, []);
    }

    public PleyTaskSnapshot Snapshot => Volatile.Read(ref snapshot);

    public event EventHandler<PleyTasksChangedEventArgs>? Changed;

    public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<PleyTaskResult> CreateAsync(PleyTaskDraft draft, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(draft.Title)) return Task.FromResult(PleyTaskResult.Refused("Une tâche a besoin d’un titre."));
        PleyTask task;
        lock (gate)
        {
            task = Make(draft);
            tasks.Add(task);
        }
        Publish(PleyTaskChangeOrigin.Local, [task.Id]);
        return Task.FromResult(new PleyTaskResult(PleyTaskOutcome.Succeeded, task, Undo: new PleyTaskUndo("Création") { After = task }));
    }

    public Task<PleyTaskResult> UpdateAsync(PleyTask changed, CancellationToken cancellationToken = default)
    {
        PleyTaskResult result;
        lock (gate)
        {
            var index = tasks.FindIndex(task => task.Id == changed.Id);
            if (index < 0) return Task.FromResult(PleyTaskResult.NotFound());
            var current = tasks[index];
            if (current.Version != changed.Version)
                return Task.FromResult(new PleyTaskResult(PleyTaskOutcome.Conflict, current, "Cette tâche a changé entre-temps.") { ConflictingFields = ["Tâche"] });
            var updated = Versioned(changed);
            tasks[index] = updated;
            result = new PleyTaskResult(PleyTaskOutcome.Succeeded, updated, Undo: new PleyTaskUndo("Modification") { Before = current, After = updated });
        }
        Publish(PleyTaskChangeOrigin.Local, [changed.Id]);
        return Task.FromResult(result);
    }

    public async Task<PleyTaskResult> CompleteAsync(string id, CancellationToken cancellationToken = default)
    {
        var current = Snapshot.Find(id);
        if (current is null) return PleyTaskResult.NotFound();
        if (current.IsFinished) return new PleyTaskResult(PleyTaskOutcome.Succeeded, current);
        var today = DateOnly.FromDateTime(now().LocalDateTime);
        var result = await UpdateAsync(current with { Status = PleyTaskStatus.Done, Completed = today }, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded || current.Recurrence is not { IsUnderstood: true } rule) return result;
        var nextDay = rule.Next(current.Due ?? current.Scheduled ?? current.Start, today);
        if (nextDay is not { } day) return result;
        var shift = current.Due is { } due ? day.DayNumber - due.DayNumber : 0;
        var next = await CreateAsync(PleyTaskDraft.From(current) with
        {
            Status = PleyTaskStatus.Todo,
            Due = current.Due is null ? null : day,
            Scheduled = current.Scheduled?.AddDays(shift),
            Start = current.Start?.AddDays(shift),
            Reminder = current.Reminder?.AddDays(shift),
        }, cancellationToken).ConfigureAwait(false);
        return result with { NextOccurrence = next.Task, Undo = result.Undo! with { CreatedOccurrence = next.Task } };
    }

    public async Task<PleyTaskResult> ReopenAsync(string id, CancellationToken cancellationToken = default)
    {
        var current = Snapshot.Find(id);
        if (current is null) return PleyTaskResult.NotFound();
        return await UpdateAsync(current with { Status = PleyTaskStatus.Todo, Completed = null }, cancellationToken).ConfigureAwait(false);
    }

    public Task<PleyTaskResult> DeleteAsync(string id, string expectedVersion, CancellationToken cancellationToken = default)
    {
        PleyTask current;
        lock (gate)
        {
            var index = tasks.FindIndex(task => task.Id == id);
            if (index < 0) return Task.FromResult(PleyTaskResult.NotFound());
            current = tasks[index];
            if (current.Version != expectedVersion)
                return Task.FromResult(new PleyTaskResult(PleyTaskOutcome.Conflict, current, "Cette tâche a changé entre-temps."));
            tasks.RemoveAt(index);
            removed.Add(current);
        }
        Publish(PleyTaskChangeOrigin.Local, [id]);
        return Task.FromResult(new PleyTaskResult(PleyTaskOutcome.Succeeded, current, Undo: new PleyTaskUndo("Suppression") { Before = current }));
    }

    public Task<PleyTaskResult> UndoAsync(PleyTaskUndo undo, CancellationToken cancellationToken = default)
    {
        PleyTask? restored;
        var changed = new List<string>();
        lock (gate)
        {
            if (undo.CreatedOccurrence is { } occurrence && tasks.RemoveAll(task => task.Id == occurrence.Id) > 0) changed.Add(occurrence.Id);
            if (undo.Before is null && undo.After is { } created)
            {
                tasks.RemoveAll(task => task.Id == created.Id);
                changed.Add(created.Id);
                restored = null;
            }
            else if (undo.Before is { } before)
            {
                var index = tasks.FindIndex(task => task.Id == before.Id);
                restored = Versioned(before);
                if (index >= 0) tasks[index] = restored;
                else tasks.Add(restored);
                removed.RemoveAll(task => task.Id == before.Id);
                changed.Add(before.Id);
            }
            else return Task.FromResult(PleyTaskResult.Refused("Rien à annuler."));
        }
        Publish(PleyTaskChangeOrigin.Local, changed);
        return Task.FromResult(new PleyTaskResult(PleyTaskOutcome.Succeeded, restored));
    }

    public Task<IReadOnlyList<PleyTaskBaseInfo>> FindBasesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PleyTaskBaseInfo>>([new PleyTaskBaseInfo("Pley Tasks/Pley Tasks.base", "Pley Tasks", true, null, [])]);

    public Task<PleyTaskConnection> ConnectBaseAsync(string baseRelativePath, string? viewId, PleyTaskFieldMap? map = null, CancellationToken cancellationToken = default)
    {
        var connection = new PleyTaskConnection(PleyTaskConnectionState.Connected, "", baseRelativePath, Path.GetFileNameWithoutExtension(baseRelativePath), viewId);
        Volatile.Write(ref snapshot, Snapshot with { Connection = connection });
        Publish(PleyTaskChangeOrigin.Connection, []);
        return Task.FromResult(connection);
    }

    public Task<PleyTaskConnection> CreateDefaultBaseAsync(CancellationToken cancellationToken = default) =>
        ConnectBaseAsync("Pley Tasks/Pley Tasks.base", null, null, cancellationToken);

    private PleyTask Make(PleyTaskDraft draft)
    {
        var id = $"memoire-{Interlocked.Increment(ref counter)}";
        return Versioned(new PleyTask
        {
            Id = id,
            Title = draft.Title.Trim(),
            Status = draft.Status,
            Due = draft.Due,
            DueTime = draft.DueTime,
            Start = draft.Start,
            Scheduled = draft.Scheduled,
            Priority = draft.Priority,
            Project = draft.Project,
            Tags = draft.Tags,
            Description = draft.Description,
            ParentId = draft.ParentId,
            Recurrence = draft.Recurrence,
            Reminder = draft.Reminder,
            Created = now(),
            Source = new PleyTaskSource(PleyTaskKind.Note, $"Pley Tasks/Tâches/{draft.Title.Trim()}.md"),
            Version = "",
        });
    }

    private static PleyTask Versioned(PleyTask task)
    {
        var text = string.Join('\u001f', task.Title, task.Status, task.Due, task.DueTime, task.Start, task.Scheduled, task.Priority, task.Project,
            string.Join(',', task.Tags), task.Description, task.ParentId, task.Recurrence?.Text, task.Reminder, task.Completed, Guid.NewGuid());
        return task with { Version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16] };
    }

    private void Publish(PleyTaskChangeOrigin origin, IReadOnlyCollection<string> ids)
    {
        PleyTaskSnapshot next;
        lock (gate)
        {
            next = Snapshot with { Tasks = tasks.ToList(), ReadAt = now() };
            Volatile.Write(ref snapshot, next);
        }
        Changed?.Invoke(this, new PleyTasksChangedEventArgs(next, origin, ids));
    }
}
