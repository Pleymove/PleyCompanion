// Pley Tasks (0.14) in Alt + Espace.
//
//   « taches » (or « tache », « todo ») today's tasks (late ones first); « taches demain », « taches retard », « taches semaine »,
//                                   « taches toutes », « taches terminees » for the other lists
//   « taches appeler marc demain 14h » the open tasks that match, and « Ajouter : Appeler Marc · demain à 14 h » (quick add)
//   anything else (3 letters or more) the open tasks whose title matches well, a few at most
//
// On a task: Entrée opens it in the manager, Ctrl + Entrée completes it, and Ctrl + K offers « Reporter à demain »,
// « Me le rappeler dans une heure », « Ouvrir dans Obsidian » and « Copier le titre ». Every change goes through
// TaskAssistant (the same rules and the same « annule ça » as the voice). Task rows are private: their titles are never
// remembered in launcher.json. Without a connected base, the keyword offers « Connecter une base » and « Créer ma base
// automatiquement ». Search is synchronous and reads only the engine's snapshot, already in memory.

using OpenClicky.Core.Launcher;
using OpenClicky.Core.Notes;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.TaskAssistant;

public sealed class TasksLauncherProvider : ILauncherProvider
{
    public const string ProviderId = "tasks";
    public const string Category = "Tâches";
    public const string Glyph = "";       // CheckboxComposite
    public const string OpenGlyph = "";   // Checklist
    public const string AddGlyph = "";    // Add
    public static readonly IReadOnlyList<string> Keywords = ["tache", "taches", "task", "tasks", "todo", "to-do"];

    private readonly TaskAssistant assistant;
    private readonly Func<IPleyTaskService?> service;
    private readonly Func<IPleyTasksWindow?> window;
    private readonly Action<string, string> openNote;
    private readonly Func<DateTimeOffset> clock;
    private readonly Action<string> log;

    /// <param name="openNote">Opens a note of the vault (vault path, relative path) in Obsidian, or with the app for .md files; off the UI thread.</param>
    public TasksLauncherProvider(TaskAssistant assistant, Func<IPleyTaskService?> service, Func<IPleyTasksWindow?> window, Action<string, string> openNote,
        Func<DateTimeOffset>? clock = null, Action<string>? log = null)
    {
        this.assistant = assistant;
        this.service = service;
        this.window = window;
        this.openNote = openNote;
        this.clock = clock ?? (() => DateTimeOffset.Now);
        this.log = log ?? (_ => { });
    }

    public string Id => ProviderId;

    public int Order => 22;

    public bool ClaimsQuery(LauncherQuery query) => Keywords.Contains(NoteSearch.Fold(query.Keyword));

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        var engine = service();
        var claimed = ClaimsQuery(query);
        if (engine is null) return [];
        var snapshot = engine.Snapshot;
        var connection = snapshot.Connection;
        if (!claimed)
        {
            // Outside the keyword: a few open tasks that match well, and only once three letters are typed.
            if (!connection.IsConnected || query.Trimmed.Length < 3) return [];
            return Matching(snapshot, query.Trimmed, minimum: 78).Take(LauncherProviderRegistry.MaxPerProviderEmpty);
        }
        if (!connection.IsConnected && connection.State != PleyTaskConnectionState.Unavailable) return Connect(connection);

        var now = clock();
        var text = query.Argument;
        var rows = new List<LauncherItem>();
        if (text.Length == 0 || ListOf(text) is not null)
        {
            var request = text.Length == 0 ? TaskListRequest.Today : ListOf(text)!.Value;
            var tasks = request == TaskListRequest.Upcoming && NoteSearch.Fold(text).StartsWith("tout", StringComparison.Ordinal)
                ? PleyTaskQueries.Run(snapshot, PleyTaskQuery.ForView(PleyTaskViews.All), now.DateTime)
                : TaskAssistant.Select(snapshot, request, now.DateTime);
            for (var index = 0; index < tasks.Count && index < LauncherProviderRegistry.MaxPerScope - 1; index++)
                rows.Add(Row(snapshot, tasks[index], 60 - Math.Min(index, 50)));
            if (tasks.Count == 0) rows.Add(OpenRow(text.Length == 0 ? "Rien pour aujourd’hui · ouvrir Pley Tasks" : "Aucune tâche ici · ouvrir Pley Tasks", 30));
            else rows.Add(OpenRow($"{tasks.Count} tâche{(tasks.Count > 1 ? "s" : "")} · ouvrir Pley Tasks", 5));
            return rows;
        }

        var matches = Matching(snapshot, text, minimum: 60).Take(LauncherProviderRegistry.MaxPerScope - 2).ToList();
        if (TaskQuickAdd.Parse(text, now) is { } draft) rows.Add(AddRow(draft, now.DateTime, matches.Count > 0 && matches[0].Score >= 85 ? 40 : 90));
        rows.AddRange(matches);
        rows.Add(OpenRow("Ouvrir Pley Tasks", 5));
        return rows;
    }

    public LauncherItem? Find(string id)
    {
        if (id == $"{ProviderId}:open") return OpenRow("Ouvrir Pley Tasks", 1);
        if (!id.StartsWith(ProviderId + ":task:", StringComparison.Ordinal) || service()?.Snapshot is not { } snapshot) return null;
        return snapshot.Find(id[(ProviderId.Length + 6)..]) is { } task ? Row(snapshot, task, 1) : null;
    }

    /// <summary>« demain », « retard », « semaine »… after the keyword: a list rather than a search.</summary>
    private static TaskListRequest? ListOf(string text) => NoteSearch.Fold(text).Trim() switch
    {
        "aujourd'hui" or "aujourdhui" or "auj" or "jour" => TaskListRequest.Today,
        "demain" => TaskListRequest.Tomorrow,
        "retard" or "en retard" => TaskListRequest.Overdue,
        "semaine" or "cette semaine" => TaskListRequest.ThisWeek,
        "a venir" or "venir" or "toutes" or "tout" => TaskListRequest.Upcoming,
        "en cours" => TaskListRequest.InProgress,
        "terminees" or "faites" or "finies" => TaskListRequest.Done,
        _ => null,
    };

    private IEnumerable<LauncherItem> Matching(PleyTaskSnapshot snapshot, string text, int minimum) =>
        snapshot.Tasks
            .Where(task => !task.IsFinished)
            .Select(task => (Task: task, Score: LauncherSearch.ScoreAny(task.Title, [.. task.Tags, task.Project ?? ""], text)))
            .Where(entry => entry.Score >= minimum)
            .OrderByDescending(entry => entry.Score)
            .ThenBy(entry => entry.Task.DueAt ?? DateTime.MaxValue)
            .Select(entry => Row(snapshot, entry.Task, entry.Score));

    private IEnumerable<LauncherItem> Connect(PleyTaskConnection connection)
    {
        var detail = connection.State switch
        {
            PleyTaskConnectionState.Disabled => "Désactivé · vos tâches restent dans des fichiers Markdown de votre coffre Obsidian",
            PleyTaskConnectionState.NoVault => "Choisissez d’abord votre coffre Obsidian",
            PleyTaskConnectionState.Loading => "Lecture de vos tâches en cours…",
            _ => connection.Problem ?? "Aucune base de tâches connectée",
        };
        yield return new LauncherItem($"{ProviderId}:connect", "Connecter une base", detail, OpenGlyph, Category, 30,
            new LauncherAction("Connecter", _ => Show(w => w.ShowConnectBase())));
        if (connection.State == PleyTaskConnectionState.NoBase)
            yield return new LauncherItem($"{ProviderId}:create", "Créer ma base automatiquement", "Crée « Pley Tasks » dans votre coffre, sans rien remplacer", AddGlyph, Category, 25,
                new LauncherAction("Créer", invocation => _ = CreateBaseAsync(invocation), KeepOpen: true));
    }

    private async Task CreateBaseAsync(LauncherInvocation invocation)
    {
        try
        {
            var connection = await service()!.CreateDefaultBaseAsync();
            invocation.Notify(connection.IsConnected ? "Base Pley Tasks créée et connectée." : connection.Problem ?? "La base n’a pas pu être créée.");
            if (connection.IsConnected) invocation.SetQuery("taches ");
        }
        catch (Exception error)
        {
            log($"tasks: launcher create base failed ({error.GetType().Name})");
            invocation.Notify("La base n’a pas pu être créée.");
        }
    }

    private LauncherItem OpenRow(string subtitle, int score) =>
        new($"{ProviderId}:open", "Ouvrir Pley Tasks", subtitle, OpenGlyph, Category, score, new LauncherAction("Ouvrir", _ => Show(w => w.Show())));

    private LauncherItem AddRow(PleyTaskDraft draft, DateTime now, int score)
    {
        var details = new List<string>();
        if (draft.Due is { } due) details.Add(TaskWhen.Describe(due, draft.DueTime, now));
        if (draft.Project is { } project) details.Add(project);
        details.AddRange(draft.Tags.Select(tag => "#" + tag));
        if (draft.Priority != PleyTaskPriority.Normal) details.Add($"priorité {PleyTaskWords.Priority(draft.Priority).ToLowerInvariant()}");
        if (draft.Recurrence is { IsUnderstood: true } rule) details.Add(rule.ToFrench());
        if (draft.Reminder is { } reminder) details.Add($"rappel {TaskWhen.Describe(DateOnly.FromDateTime(reminder.DateTime), TimeOnly.FromDateTime(reminder.DateTime), now)}");
        return new LauncherItem($"{ProviderId}:add", $"Ajouter : « {draft.Title} »", details.Count > 0 ? string.Join(" · ", details) : "Nouvelle tâche dans votre base Obsidian",
            AddGlyph, Category, score, new LauncherAction("Ajouter", invocation => _ = RunAsync(invocation, new TaskChange.Create(draft)), KeepOpen: true))
        {
            IsPrivate = true,
        };
    }

    private LauncherItem Row(PleyTaskSnapshot snapshot, PleyTask task, int score)
    {
        var now = clock().DateTime;
        var subtitle = new List<string> { Subtitle(task, now) };
        if (task.Project is { } project) subtitle.Add(project);
        if (task.Tags.Count > 0) subtitle.Add(string.Join(' ', task.Tags.Take(3).Select(tag => "#" + tag)));
        var actions = new List<LauncherAction>();
        if (task.IsWritable && !task.IsFinished)
        {
            // « Demain » is the day after the click, whatever the current due date (a task already due tomorrow does not offer it).
            if (task.Due != DateOnly.FromDateTime(now).AddDays(1))
                actions.Add(new LauncherAction("Reporter à demain", invocation =>
                {
                    var tomorrow = DateOnly.FromDateTime(clock().DateTime).AddDays(1);
                    _ = RunAsync(invocation, new TaskChange.Reschedule(task.Id, task.Title, tomorrow, task.DueTime));
                }, KeepOpen: true) { Glyph = "" });
            actions.Add(new LauncherAction("Me le rappeler dans une heure", invocation =>
                _ = RunAsync(invocation, new TaskChange.SetReminder(task.Id, task.Title, clock().AddHours(1))), KeepOpen: true) { Glyph = "" });
        }
        if (snapshot.Connection.VaultPath is { Length: > 0 } vault && PleyTaskLinks.ObsidianUri(task, vault) is not null)
            actions.Add(new LauncherAction("Ouvrir dans Obsidian", _ => openNote(vault, task.Source.RelativePath)) { Glyph = "" });
        actions.Add(new LauncherAction("Copier le titre", invocation => invocation.CopyText(task.Title)) { Shortcut = LauncherShortcut.CopyMore, Glyph = "" });

        LauncherAction? complete = task.IsWritable && !task.IsFinished
            ? new LauncherAction("Terminer", invocation => _ = RunAsync(invocation, new TaskChange.Complete(task.Id, task.Title)), KeepOpen: true) { Glyph = Glyph }
            : null;
        return new LauncherItem($"{ProviderId}:task:{task.Id}", task.Title, string.Join(" · ", subtitle), task.IsFinished ? "" : Glyph, Category, score,
            new LauncherAction("Ouvrir", _ =>
            {
                assistant.Focus(task.Id);
                Show(w => w.ShowTask(task.Id));
            }),
            complete)
        {
            IsPrivate = true,
            Actions = actions,
            Preview = Preview(task, now),
        };
    }

    private static string Subtitle(PleyTask task, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var status = task.IsFinished ? "terminée" : task.Status == PleyTaskStatus.InProgress ? "en cours" : null;
        string when;
        if (task.Due is { } due)
            when = task.IsOverdue(now) && due < today ? $"en retard depuis {TaskWhen.Describe(due, null, now)}" : TaskWhen.Describe(due, task.DueTime, now);
        else when = "sans échéance";
        var line = Capitalize(status is null ? when : $"{when} · {status}");
        if (task.Priority >= PleyTaskPriority.High) line += $" · priorité {PleyTaskWords.Priority(task.Priority).ToLowerInvariant()}";
        return line;
    }

    private static LauncherPreview Preview(PleyTask task, DateTime now)
    {
        var facts = new List<LauncherFact> { new("Statut", PleyTaskWords.Status(task.Status)) };
        if (task.Due is { } due) facts.Add(new("Échéance", Capitalize(TaskWhen.Describe(due, task.DueTime, now))));
        if (task.Priority != PleyTaskPriority.Normal) facts.Add(new("Priorité", PleyTaskWords.Priority(task.Priority)));
        if (task.Project is { } project) facts.Add(new("Projet", project));
        if (task.Recurrence is { } rule) facts.Add(new("Répétition", rule.IsUnderstood ? rule.ToFrench() : rule.Text));
        if (task.Reminder is { } reminder) facts.Add(new("Rappel", Capitalize(TaskWhen.Describe(DateOnly.FromDateTime(reminder.LocalDateTime), TimeOnly.FromDateTime(reminder.LocalDateTime), now))));
        if (!task.IsWritable) facts.Add(new("Lecture seule", task.ReadOnlyReason ?? "PleyCompanion ne l’écrit pas"));
        var description = task.Description.Length > 1500 ? task.Description[..1500] + "…" : task.Description;
        return new LauncherPreview(description.Length > 0 ? description : null) { Title = task.Title, Facts = facts };
    }

    private async Task RunAsync(LauncherInvocation invocation, TaskChange change)
    {
        try
        {
            var outcome = await assistant.RequestAsync([change]);
            invocation.Notify(outcome.Sentence);
            // The list shows the change at once: a new task among today's, a completed one gone.
            if (outcome.Succeeded) invocation.SetQuery(change is TaskChange.Create ? "taches " : invocation.Query.Text);
        }
        catch (Exception error)
        {
            log($"tasks: launcher action failed ({error.GetType().Name})");
            invocation.Notify("La tâche n’a pas pu être modifiée.");
        }
    }

    private void Show(Action<IPleyTasksWindow> open)
    {
        if (window() is { } tasksWindow) open(tasksWindow);
        else log("tasks: manager window not available");
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
