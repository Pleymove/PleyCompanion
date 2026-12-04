// Pley Tasks (0.14): what the assistant does with the person's tasks, for the spoken and typed commands
// (TaskVoiceCommands), the pley_tasks tool (TaskAssistantTool) and the launcher. Every change goes through the engine
// (IPleyTaskService: the Markdown files stay the source of truth, written field by field); nothing is kept here but
// the conversation's short memory:
//
// - « cette tâche »: the task the assistant last spoke about (created, listed alone, changed) or the one the person
//   selected in the manager, the notch or the widget (Focus), for ten minutes.
// - A proposal: more than one change at once (« transforme ta réponse en tâches », the model asking to postpone several
//   tasks) is never written before the person says « oui » or presses « Ajouter »; it expires after two minutes.
// - Undo: « annule ça » takes back the last change (or the last confirmed proposal, all of it) for five minutes.
//
// Only the base connected in Pley Tasks is ever read (the service reads nothing else); a task PleyCompanion may not
// write is never changed. Nothing here is logged but the kind of command and its outcome.

using OpenClicky.Core.Launcher;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.TaskAssistant;

/// <summary>Which Pley Tasks window to show after a command.</summary>
public enum TaskWindowRequest
{
    None,
    Manager,
    Task,
    ConnectBase,
}

/// <summary>One change the assistant may make.</summary>
public abstract record TaskChange
{
    public sealed record Create(PleyTaskDraft Draft) : TaskChange;
    public sealed record Complete(string Id, string Title) : TaskChange;
    public sealed record Reschedule(string Id, string Title, DateOnly Due, TimeOnly? DueTime) : TaskChange;
    public sealed record SetReminder(string Id, string Title, DateTimeOffset At) : TaskChange;

    public string Describe(DateTime now) => this switch
    {
        Create create => create.Draft.Due is { } due ? $"{create.Draft.Title} ({TaskWhen.Describe(due, create.Draft.DueTime, now)})" : create.Draft.Title,
        Complete complete => $"terminer « {complete.Title} »",
        Reschedule reschedule => $"reporter « {reschedule.Title} » à {TaskWhen.Describe(reschedule.Due, reschedule.DueTime, now)}",
        SetReminder reminder => $"rappeler « {reminder.Title} » {TaskWhen.Describe(DateOnly.FromDateTime(reminder.At.LocalDateTime), TimeOnly.FromDateTime(reminder.At.LocalDateTime), now)}",
        _ => "",
    };
}

/// <summary>Changes waiting for the person's « oui ».</summary>
public sealed record TaskProposal(IReadOnlyList<TaskChange> Changes, DateTimeOffset ExpiresAt, string Question);

/// <summary>What a command did, in French.</summary>
public sealed record TaskCommandOutcome(string Sentence, bool Succeeded)
{
    public TaskWindowRequest Open { get; init; }
    public string? TaskId { get; init; }

    /// <summary>Set when the command left a proposal waiting (show « Ajouter » / « Annuler »).</summary>
    public TaskProposal? Proposal { get; init; }
}

public sealed class TaskAssistant
{
    public static readonly TimeSpan FocusLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ProposalLifetime = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan UndoLifetime = TimeSpan.FromMinutes(5);
    public const int MaximumSpoken = 5;
    private const int UndoDepth = 10;

    private readonly Func<IPleyTaskService?> service;
    private readonly Func<DateTimeOffset> clock;
    private readonly TimeZoneInfo? zone;
    private readonly Action<string> log;
    private readonly object gate = new();
    private (string Id, DateTimeOffset At)? focus;
    private TaskProposal? proposal;
    private readonly List<(IReadOnlyList<PleyTaskUndo> Steps, DateTimeOffset At)> undo = [];

    /// <param name="service">Pley Tasks' engine (PleyTasksHub.Service), read at each command; null while it is not started.</param>
    /// <param name="zone">The PC's time zone (TimeZoneInfo.Local), for the offset of a reminder.</param>
    public TaskAssistant(Func<IPleyTaskService?> service, Func<DateTimeOffset>? clock = null, TimeZoneInfo? zone = null, Action<string>? log = null)
    {
        this.service = service;
        this.clock = clock ?? (() => DateTimeOffset.Now);
        this.zone = zone;
        this.log = log ?? (_ => { });
    }

    private DateTime Now => clock().DateTime;

    /// <summary>The engine's last snapshot, or null while Pley Tasks is not started.</summary>
    public PleyTaskSnapshot? Snapshot => service()?.Snapshot;

    /// <summary>« Cette tâche » is now this one (selected in the manager, the notch or the widget).</summary>
    public void Focus(string? id)
    {
        lock (gate) focus = id is null ? null : (id, clock());
    }

    /// <summary>The proposal waiting for « oui », or null.</summary>
    public TaskProposal? Pending
    {
        get
        {
            lock (gate)
            {
                if (proposal is { } waiting && waiting.ExpiresAt <= clock()) proposal = null;
                return proposal;
            }
        }
    }

    public bool CanUndo
    {
        get
        {
            lock (gate) return undo.Count > 0 && clock() - undo[^1].At <= UndoLifetime;
        }
    }

    /// <summary>
    /// True when <see cref="ExecuteAsync"/> answers this command. « Oui » and « non » only answer a waiting proposal, and
    /// « annule ça » only a recent change: otherwise they are not task commands and go on as usual.
    /// </summary>
    public bool Claims(TaskVoiceCommand command) => command switch
    {
        TaskVoiceCommand.Confirm or TaskVoiceCommand.Decline => Pending is not null,
        TaskVoiceCommand.Undo => CanUndo,
        _ => true,
    };

    /// <summary>Runs a command. Never throws: a failure comes back as a French sentence.</summary>
    public async Task<TaskCommandOutcome> ExecuteAsync(TaskVoiceCommand command, string? lastAnswer = null, CancellationToken cancellationToken = default)
    {
        log($"tasks: command {command.GetType().Name}");
        try
        {
            return command switch
            {
                TaskVoiceCommand.Confirm => await ConfirmAsync(cancellationToken).ConfigureAwait(false),
                TaskVoiceCommand.Decline => Decline(),
                TaskVoiceCommand.Undo => await UndoAsync(cancellationToken).ConfigureAwait(false),
                _ when NotReady(writing: command is not (TaskVoiceCommand.List or TaskVoiceCommand.OpenManager)) is { } notReady => notReady,
                TaskVoiceCommand.Add add => await AddAsync(add.Text, add.WithReminder, cancellationToken).ConfigureAwait(false),
                TaskVoiceCommand.List list => List(list.Request),
                TaskVoiceCommand.Complete complete => await CompleteAsync(complete.Title, cancellationToken).ConfigureAwait(false),
                TaskVoiceCommand.Postpone postpone => await PostponeAsync(postpone, cancellationToken).ConfigureAwait(false),
                TaskVoiceCommand.Remind remind => await RemindAsync(remind.Title, remind.At, cancellationToken).ConfigureAwait(false),
                TaskVoiceCommand.AnswerToTasks => ProposeFromAnswer(lastAnswer),
                TaskVoiceCommand.OpenManager => new TaskCommandOutcome("J’ouvre vos tâches.", true) { Open = TaskWindowRequest.Manager },
                _ => new TaskCommandOutcome("Je n’ai pas compris cette demande sur les tâches.", false),
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            log($"tasks: command failed ({error.GetType().Name})");
            return new TaskCommandOutcome("Les tâches n’ont pas pu être modifiées.", false);
        }
    }

    // MARK: - Connection

    /// <summary>Why the tasks can't be used now, as an outcome that opens the right window; null when they can.</summary>
    /// <summary>Why no task can be changed now (no base, vault offline…), or null when they can.</summary>
    public TaskCommandOutcome? NotReadyToWrite() => NotReady(writing: true);

    private TaskCommandOutcome? NotReady(bool writing)
    {
        if (service() is not { } engine) return new("Pley Tasks n’est pas disponible pour le moment.", false);
        var connection = engine.Snapshot.Connection;
        return connection.State switch
        {
            PleyTaskConnectionState.Connected => null,
            // The last snapshot stays readable while the vault is offline; writing says why it can't.
            PleyTaskConnectionState.Unavailable when !writing => null,
            PleyTaskConnectionState.Disabled => new("Pley Tasks est désactivé. Activez-le et connectez votre base Obsidian pour gérer vos tâches.", false) { Open = TaskWindowRequest.ConnectBase },
            PleyTaskConnectionState.NoVault => new("Choisissez d’abord votre coffre Obsidian, puis connectez ou créez votre base de tâches.", false) { Open = TaskWindowRequest.ConnectBase },
            PleyTaskConnectionState.NoBase => new("Aucune base de tâches n’est connectée. Connectez une base ou créez-la automatiquement.", false) { Open = TaskWindowRequest.ConnectBase },
            PleyTaskConnectionState.Loading => new("Vos tâches sont en cours de lecture. Réessayez dans un instant.", false),
            _ => new(connection.Problem ?? "Votre coffre Obsidian est inaccessible pour le moment.", false),
        };
    }

    private IPleyTaskService Engine => service() ?? throw new InvalidOperationException("Pley Tasks is not started.");

    // MARK: - Commands

    private async Task<TaskCommandOutcome> AddAsync(string text, bool withReminder, CancellationToken cancellationToken)
    {
        var now = clock();
        if (TaskQuickAdd.Parse(text, now, zone) is not { } draft) return new("Je n’ai pas compris le titre de la tâche.", false);
        if (withReminder && draft.Reminder is null) draft = draft with { Reminder = DefaultReminder(draft.Due, draft.DueTime) };
        var result = await Engine.CreateAsync(draft, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded || result.Task is not { } task) return Failure(result, "La tâche n’a pas pu être ajoutée.");
        Remember(task.Id, result.Undo);
        var sentence = $"Tâche ajoutée : « {task.Title} »";
        if (task.Due is { } due) sentence += $", {TaskWhen.Describe(due, task.DueTime, Now)}";
        sentence += ".";
        if (task.Reminder is { } at) sentence += $" Je vous le rappellerai {DescribeMoment(at)}.";
        return new(sentence, true) { TaskId = task.Id };
    }

    private TaskCommandOutcome List(TaskListRequest request)
    {
        var snapshot = Engine.Snapshot;
        var now = Now;
        var tasks = Select(snapshot, request, now);
        if (tasks.Count == 1) Focus(tasks[0].Id);
        var label = request switch
        {
            TaskListRequest.Today => "aujourd’hui",
            TaskListRequest.Tomorrow => "demain",
            TaskListRequest.Overdue => "en retard",
            TaskListRequest.ThisWeek => "cette semaine",
            TaskListRequest.Upcoming => "à venir",
            TaskListRequest.InProgress => "en cours",
            _ => "terminées récemment",
        };
        if (tasks.Count == 0)
        {
            var none = request switch
            {
                TaskListRequest.Today => "Rien à faire aujourd’hui : aucune tâche prévue ni en retard.",
                TaskListRequest.Overdue => "Aucune tâche en retard.",
                TaskListRequest.Done => "Aucune tâche terminée récemment.",
                _ => $"Aucune tâche {label}.",
            };
            return new(none, true);
        }
        var count = tasks.Count == 1 ? "une tâche" : $"{tasks.Count} tâches";
        var spoken = tasks.Take(MaximumSpoken).Select(task => SpokenLine(task, request, now)).ToList();
        var others = tasks.Count - spoken.Count;
        var list = others > 0 ? string.Join(", ", spoken) + $", et {others} autre{(others > 1 ? "s" : "")}" : JoinFrench(spoken);
        var lead = request == TaskListRequest.Overdue ? $"{Capitalized(count)} en retard" : $"{Capitalized(label)}, {count}";
        return new($"{lead} : {list}.", true) { TaskId = tasks.Count == 1 ? tasks[0].Id : null };
    }

    /// <summary>The tasks a spoken list reads, in the manager's smart order.</summary>
    public static IReadOnlyList<PleyTask> Select(PleyTaskSnapshot snapshot, TaskListRequest request, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        IEnumerable<PleyTask> tasks = request switch
        {
            TaskListRequest.Today => PleyTaskQueries.Run(snapshot, PleyTaskQuery.ForView(PleyTaskViews.Today), now),
            TaskListRequest.Overdue => PleyTaskQueries.Run(snapshot, PleyTaskQuery.ForView(PleyTaskViews.Overdue), now),
            TaskListRequest.Upcoming => PleyTaskQueries.Run(snapshot, PleyTaskQuery.ForView(PleyTaskViews.Upcoming), now),
            TaskListRequest.Done => PleyTaskQueries.Run(snapshot, PleyTaskQuery.ForView(PleyTaskViews.Done), now)
                .Where(task => task.Completed is not { } day || day >= today.AddDays(-7)),
            TaskListRequest.Tomorrow => PleyTaskQueries.Sort(snapshot.Tasks.Where(task => !task.IsFinished && task.Due == today.AddDays(1)), [new(PleyTaskSortField.Smart)], now),
            TaskListRequest.ThisWeek => PleyTaskQueries.Sort(snapshot.Tasks.Where(task => !task.IsFinished && task.Due is { } due && due <= today.AddDays(6)), [new(PleyTaskSortField.Smart)], now),
            TaskListRequest.InProgress => PleyTaskQueries.Sort(snapshot.Tasks.Where(task => task.Status == PleyTaskStatus.InProgress), [new(PleyTaskSortField.Smart)], now),
            _ => [],
        };
        return tasks.ToList();
    }

    private async Task<TaskCommandOutcome> CompleteAsync(string? title, CancellationToken cancellationToken)
    {
        var found = Resolve(title);
        if (found.Problem is { } problem) return new(problem, false);
        var task = found.Task!;
        if (task.IsFinished) return new($"« {task.Title} » est déjà terminée.", true) { TaskId = task.Id };
        return await ApplyAsync(new TaskChange.Complete(task.Id, task.Title), cancellationToken).ConfigureAwait(false);
    }

    private async Task<TaskCommandOutcome> PostponeAsync(TaskVoiceCommand.Postpone postpone, CancellationToken cancellationToken)
    {
        var found = Resolve(postpone.Title);
        if (found.Problem is { } problem) return new(problem, false);
        var task = found.Task!;
        var today = DateOnly.FromDateTime(Now);
        DateOnly due;
        var dueTime = task.DueTime;
        if (postpone.To is { } to)
        {
            due = to.Date;
            if (to.Time is { } time) dueTime = time;
        }
        else
        {
            var from = task.Due is { } current && current >= today ? current : today;
            due = from.AddDays(Math.Max(1, postpone.ByDays));
        }
        return await ApplyAsync(new TaskChange.Reschedule(task.Id, task.Title, due, dueTime), cancellationToken).ConfigureAwait(false);
    }

    private async Task<TaskCommandOutcome> RemindAsync(string? title, TaskMoment? at, CancellationToken cancellationToken)
    {
        var found = Resolve(title);
        if (found.Problem is { } problem) return new(problem, false);
        var task = found.Task!;
        var now = clock();
        var moment = at is { } said
            ? TaskQuickAdd.At(said.Date, said.Time ?? new TimeOnly(9, 0), now, zone)
            : DefaultReminder(task.Due, task.DueTime);
        if (moment <= now) return new("Ce moment est déjà passé. Dites par exemple « rappelle-moi cette tâche dans une heure ».", false);
        return await ApplyAsync(new TaskChange.SetReminder(task.Id, task.Title, moment), cancellationToken).ConfigureAwait(false);
    }

    private TaskCommandOutcome ProposeFromAnswer(string? lastAnswer)
    {
        var items = TaskListExtractor.Items(lastAnswer);
        if (items.Count == 0)
            return new(lastAnswer is null ? "Je n’ai pas encore de réponse à transformer en tâches." : "Ma dernière réponse ne contient pas de liste à transformer en tâches.", false);
        var now = clock();
        var drafts = items.Take(TaskListExtractor.MaximumItems)
            .Select(item => TaskQuickAdd.Parse(item, now, zone))
            .OfType<PleyTaskDraft>()
            .Select(draft => (TaskChange)new TaskChange.Create(draft))
            .ToList();
        if (drafts.Count == 0) return new("Ma dernière réponse ne contient pas de liste à transformer en tâches.", false);
        return Propose(drafts, cut: items.Count > TaskListExtractor.MaximumItems);
    }

    /// <summary>
    /// Changes asked by the model or a list: one is made at once, several wait for the person's « oui » (a proposal).
    /// Creating several tasks is always proposed first, even from a single sentence.
    /// </summary>
    public async Task<TaskCommandOutcome> RequestAsync(IReadOnlyList<TaskChange> changes, CancellationToken cancellationToken = default)
    {
        if (changes.Count == 0) return new("Aucune modification demandée.", false);
        if (NotReady(writing: true) is { } notReady) return notReady;
        if (changes.Count == 1) return await ApplyAsync(changes[0], cancellationToken).ConfigureAwait(false);
        return Propose(changes.Take(TaskListExtractor.MaximumItems).ToList(), cut: changes.Count > TaskListExtractor.MaximumItems);
    }

    private TaskCommandOutcome Propose(IReadOnlyList<TaskChange> changes, bool cut)
    {
        var now = Now;
        var creates = changes.All(change => change is TaskChange.Create);
        var names = changes.Take(MaximumSpoken).Select(change => change.Describe(now)).ToList();
        var more = changes.Count - names.Count;
        var list = more > 0 ? string.Join(", ", names) + $", et {more} autre{(more > 1 ? "s" : "")}" : JoinFrench(names);
        var question = creates
            ? $"Je peux créer {(changes.Count == 1 ? "une tâche" : $"{changes.Count} tâches")} : {list}.{(cut ? $" Seuls les {TaskListExtractor.MaximumItems} premiers éléments sont repris." : "")} Je les ajoute ?"
            : $"Je propose {changes.Count} modifications : {list}. Je les fais ?";
        var waiting = new TaskProposal(changes, clock() + ProposalLifetime, question);
        lock (gate) proposal = waiting;
        log($"tasks: proposal of {changes.Count} change(s) waiting");
        return new(question, true) { Proposal = waiting };
    }

    /// <summary>Makes the waiting proposal (« oui », or the « Ajouter » button).</summary>
    public async Task<TaskCommandOutcome> ConfirmAsync(CancellationToken cancellationToken = default)
    {
        TaskProposal? waiting;
        lock (gate)
        {
            waiting = proposal is { } p && p.ExpiresAt > clock() ? p : null;
            proposal = null;
        }
        if (waiting is null) return new("Aucune proposition en attente.", false);
        if (NotReady(writing: true) is { } notReady) return notReady;
        var steps = new List<PleyTaskUndo>();
        var done = 0;
        string? lastId = null;
        var problems = new List<string>();
        foreach (var change in waiting.Changes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await RunAsync(change, cancellationToken).ConfigureAwait(false);
            if (result.Succeeded)
            {
                done++;
                lastId = result.Task?.Id ?? lastId;
                if (result.Undo is { } step) steps.Add(step);
            }
            else if (result.Problem is { } problem && problems.Count < 2) problems.Add(problem);
        }
        if (steps.Count > 0) PushUndo(steps);
        if (done == waiting.Changes.Count && done == 1 && lastId is not null) Focus(lastId);
        var creates = waiting.Changes.All(change => change is TaskChange.Create);
        var what = creates ? (done == 1 ? "Une tâche ajoutée" : $"{done} tâches ajoutées") : (done == 1 ? "Une modification faite" : $"{done} modifications faites");
        if (done == waiting.Changes.Count) return new($"{what}.", true);
        var failed = waiting.Changes.Count - done;
        return new($"{(done == 0 ? "Rien n’a pu être fait" : what)} ; {failed} n’{(failed > 1 ? "ont" : "a")} pas pu l’être.{(problems.Count > 0 ? " " + problems[0] : "")}", done > 0);
    }

    /// <summary>Drops the waiting proposal (« non », or the « Annuler » button).</summary>
    public TaskCommandOutcome Decline()
    {
        lock (gate) proposal = null;
        return new("D’accord, je ne change rien.", true);
    }

    /// <summary>Takes back the last change (all of a confirmed proposal).</summary>
    public async Task<TaskCommandOutcome> UndoAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PleyTaskUndo> steps;
        lock (gate)
        {
            if (undo.Count == 0 || clock() - undo[^1].At > UndoLifetime) return new("Il n’y a rien à annuler.", false);
            steps = undo[^1].Steps;
            undo.RemoveAt(undo.Count - 1);
        }
        var undone = 0;
        foreach (var step in steps.Reverse())
        {
            var result = await Engine.UndoAsync(step, cancellationToken).ConfigureAwait(false);
            if (result.Succeeded) undone++;
        }
        if (undone == steps.Count) return new(steps.Count == 1 ? $"Annulé : {Lower(steps[0].Description)}." : $"{steps.Count} modifications annulées.", true);
        return new(undone == 0 ? "La modification n’a pas pu être annulée : la tâche a changé depuis." : $"{undone} modification{(undone > 1 ? "s" : "")} sur {steps.Count} annulée{(undone > 1 ? "s" : "")}.", undone > 0);
    }

    // MARK: - Making one change

    private async Task<TaskCommandOutcome> ApplyAsync(TaskChange change, CancellationToken cancellationToken)
    {
        var result = await RunAsync(change, cancellationToken).ConfigureAwait(false);
        var fallback = change switch
        {
            TaskChange.Create => "La tâche n’a pas pu être ajoutée.",
            TaskChange.Complete => "La tâche n’a pas pu être terminée.",
            TaskChange.Reschedule => "La tâche n’a pas pu être reportée.",
            _ => "Le rappel n’a pas pu être enregistré.",
        };
        if (!result.Succeeded) return Failure(result, fallback);
        var task = result.Task;
        if (task is not null) Remember(task.Id, result.Undo);
        var now = Now;
        var sentence = change switch
        {
            TaskChange.Create create => $"Tâche ajoutée : « {task?.Title ?? create.Draft.Title} »{(create.Draft.Due is { } due ? ", " + TaskWhen.Describe(due, create.Draft.DueTime, now) : "")}.",
            TaskChange.Complete complete => $"« {complete.Title} » est terminée."
                + (result.NextOccurrence is { Due: { } next } occurrence ? $" Prochaine fois : {TaskWhen.Describe(next, occurrence.DueTime, now)}." : ""),
            TaskChange.Reschedule reschedule => $"« {reschedule.Title} » est reportée à {TaskWhen.Describe(reschedule.Due, reschedule.DueTime, now)}.",
            TaskChange.SetReminder reminder => $"Je vous rappellerai « {reminder.Title} » {DescribeMoment(reminder.At)}.",
            _ => "C’est fait.",
        };
        return new(sentence, true) { TaskId = task?.Id };
    }

    private async Task<PleyTaskResult> RunAsync(TaskChange change, CancellationToken cancellationToken)
    {
        var engine = Engine;
        switch (change)
        {
            case TaskChange.Create create:
                return await engine.CreateAsync(create.Draft, cancellationToken).ConfigureAwait(false);
            case TaskChange.Complete complete:
                return await engine.CompleteAsync(complete.Id, cancellationToken).ConfigureAwait(false);
            case TaskChange.Reschedule reschedule:
            {
                if (Writable(engine.Snapshot.Find(reschedule.Id)) is not { } task) return Missing(engine.Snapshot.Find(reschedule.Id));
                var reminder = task.Reminder;
                // A reminder set at the task's moment moves with it; another one moves by as many days.
                if (reminder is { } at && task.Due is { } oldDue)
                {
                    var oldMoment = task.DueTime is { } oldTime ? TaskQuickAdd.At(oldDue, oldTime, at, zone) : (DateTimeOffset?)null;
                    reminder = oldMoment == at && reschedule.DueTime is { } newTime
                        ? TaskQuickAdd.At(reschedule.Due, newTime, at, zone)
                        : Shift(at, reschedule.Due.DayNumber - oldDue.DayNumber);
                }
                return await engine.UpdateAsync(task with { Due = reschedule.Due, DueTime = reschedule.DueTime, Reminder = reminder }, cancellationToken).ConfigureAwait(false);
            }
            case TaskChange.SetReminder setReminder:
            {
                if (Writable(engine.Snapshot.Find(setReminder.Id)) is not { } task) return Missing(engine.Snapshot.Find(setReminder.Id));
                return await engine.UpdateAsync(task with { Reminder = setReminder.At }, cancellationToken).ConfigureAwait(false);
            }
            default:
                return PleyTaskResult.Refused("Modification inconnue.");
        }
    }

    private DateTimeOffset Shift(DateTimeOffset at, int days)
    {
        var local = at.DateTime.AddDays(days);
        return new DateTimeOffset(local, zone?.GetUtcOffset(local) ?? at.Offset);
    }

    private static PleyTask? Writable(PleyTask? task) => task is { IsWritable: true } ? task : null;

    private static PleyTaskResult Missing(PleyTask? task) => task is null
        ? PleyTaskResult.NotFound()
        : PleyTaskResult.Refused(task.ReadOnlyReason ?? "Cette tâche ne peut pas être modifiée par PleyCompanion.");

    // MARK: - Finding « cette tâche »

    private sealed record Found(PleyTask? Task, string? Problem);

    /// <summary>The task named (by its title, among the open ones first), or « cette tâche » when no title is given.</summary>
    private Found Resolve(string? title)
    {
        var snapshot = Engine.Snapshot;
        if (string.IsNullOrWhiteSpace(title))
        {
            (string Id, DateTimeOffset At)? current;
            lock (gate) current = focus;
            if (current is { } known && clock() - known.At <= FocusLifetime && snapshot.Find(known.Id) is { } focused) return Checked(focused);
            return new(null, "De quelle tâche parlez-vous ? Dites par exemple « termine la tâche Appeler Marc ».");
        }
        var wanted = title.Trim();
        var ranked = snapshot.Tasks
            .Select(task => (Task: task, Score: LauncherSearch.Score(task.Title, wanted)))
            .Where(entry => entry.Score >= 60)
            .OrderBy(entry => entry.Task.IsFinished)
            .ThenByDescending(entry => entry.Score)
            .ThenBy(entry => entry.Task.DueAt ?? DateTime.MaxValue)
            .ToList();
        if (ranked.Count == 0) return new(null, $"Je ne trouve pas de tâche « {wanted} ».");
        var best = ranked[0];
        var rivals = ranked.Skip(1).Where(entry => entry.Task.IsFinished == best.Task.IsFinished && entry.Score == best.Score).Take(2).ToList();
        if (rivals.Count > 0 && best.Score < 100)
            return new(null, $"Plusieurs tâches correspondent : {JoinFrench([.. new[] { best }.Concat(rivals).Select(entry => $"« {entry.Task.Title} »")], "ou")}. Laquelle ?");
        return Checked(best.Task);
    }

    private static Found Checked(PleyTask task) => task.IsWritable
        ? new(task, null)
        : new(null, $"« {task.Title} » ne peut pas être modifiée ici : {Lower(task.ReadOnlyReason ?? "PleyCompanion ne sait pas l’écrire sans risque")}.");

    private void Remember(string id, PleyTaskUndo? step)
    {
        Focus(id);
        if (step is not null) PushUndo([step]);
    }

    private void PushUndo(IReadOnlyList<PleyTaskUndo> steps)
    {
        lock (gate)
        {
            undo.Add((steps, clock()));
            if (undo.Count > UndoDepth) undo.RemoveAt(0);
        }
    }

    // MARK: - Words

    /// <summary>The reminder of a task with no moment said: its hour when still to come, its day at 9 h, else in an hour.</summary>
    private DateTimeOffset DefaultReminder(DateOnly? due, TimeOnly? dueTime)
    {
        var now = clock();
        if (due is { } day)
        {
            var at = TaskQuickAdd.At(day, dueTime ?? new TimeOnly(9, 0), now, zone);
            if (at > now) return at;
        }
        return now.AddHours(1);
    }

    private string DescribeMoment(DateTimeOffset at)
    {
        var local = zone is null ? at.DateTime : TimeZoneInfo.ConvertTime(at, zone).DateTime;
        var now = Now;
        var minutes = (local - now).TotalMinutes;
        if (minutes is > 0 and < 60) return $"dans {Math.Max(1, (int)Math.Round(minutes))} minute{(Math.Round(minutes) > 1 ? "s" : "")}";
        return TaskWhen.Describe(DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local), now);
    }

    /// <summary>« Appeler Marc à 14 h », « Réviser, en retard depuis lundi 30 novembre », « Envoyer le devis demain ».</summary>
    public static string SpokenLine(PleyTask task, TaskListRequest request, DateTime now)
    {
        var line = task.Title;
        var today = DateOnly.FromDateTime(now);
        if (task.IsOverdue(now) && request != TaskListRequest.Overdue && task.Due is { } late && late < today)
            line += $", en retard depuis {WithoutArticle(TaskWhen.Describe(late, null, now))}";
        else if (task.Due is { } due)
        {
            if (due == today || (request == TaskListRequest.Tomorrow && due == today.AddDays(1)))
            {
                if (task.DueTime is { } time) line += $" à {TaskWhen.Hour(time)}";
            }
            else line += $" {TaskWhen.Describe(due, task.DueTime, now)}";
        }
        if (task.Priority >= PleyTaskPriority.High) line += $" (priorité {PleyTaskWords.Priority(task.Priority).ToLowerInvariant()})";
        return line;
    }

    private static TaskCommandOutcome Failure(PleyTaskResult result, string fallback) => result.Outcome switch
    {
        PleyTaskOutcome.Conflict => new("La tâche a été modifiée dans Obsidian entre-temps : rien n’a été changé. Vérifiez-la dans Pley Tasks.", false)
        {
            Open = result.Task is null ? TaskWindowRequest.None : TaskWindowRequest.Task,
            TaskId = result.Task?.Id,
        },
        _ => new(result.Problem ?? fallback, false),
    };

    public static string JoinFrench(IReadOnlyList<string> parts, string last = "et") => parts.Count switch
    {
        0 => "",
        1 => parts[0],
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + $" {last} " + parts[^1],
    };

    private static string WithoutArticle(string text) => text.StartsWith("le ", StringComparison.Ordinal) ? text[3..] : text;

    private static string Capitalized(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string Lower(string text)
    {
        var clean = text.Trim().TrimEnd('.');
        return clean.Length == 0 ? clean : char.ToLowerInvariant(clean[0]) + clean[1..];
    }
}
