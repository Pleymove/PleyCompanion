// What the notch's Tasks module and the floating widget show for a view of Pley Tasks: the first lines (title, due day
// in plain French, priority, project, tags), how many are left, how many more the manager holds, and, when there is
// nothing to list, the message and the buttons that fit (no base connected, vault missing, empty view…). Pure: it reads
// the engine's in-memory snapshot (PleyTaskQueries), never the disk, so it runs on the interface thread at each change.

using System.Globalization;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.TaskWidget;

/// <summary>One task as a short line.</summary>
public sealed record TaskLine(
    string Id,
    string Title,
    PleyTaskStatus Status,
    string? DueLabel,
    bool IsOverdue,
    bool IsDueToday,
    PleyTaskPriority Priority,
    string? Project,
    IReadOnlyList<string> Tags,
    int SubtaskCount,
    int SubtasksDone,
    bool IsRecurring,
    bool IsWritable,
    string? ReadOnlyReason)
{
    public bool IsFinished => Status is PleyTaskStatus.Done or PleyTaskStatus.Cancelled;

    /// <summary>A priority worth a mark (« ! » to « !!! »), null for normal or lower.</summary>
    public string? PriorityMark => Priority switch
    {
        PleyTaskPriority.Highest => "!!!",
        PleyTaskPriority.High => "!!",
        PleyTaskPriority.Medium => "!",
        _ => null,
    };

    /// <summary>The line read out by Narrator: title, state, due day, priority.</summary>
    public string SpokenName
    {
        get
        {
            var parts = new List<string> { Title, PleyTaskWords.Status(Status) };
            if (DueLabel is not null) parts.Add(IsOverdue ? $"en retard, {DueLabel}" : DueLabel);
            if (Priority > PleyTaskPriority.Normal) parts.Add($"priorité {PleyTaskWords.Priority(Priority).ToLowerInvariant()}");
            if (SubtaskCount > 0) parts.Add($"{SubtasksDone} sous-tâches terminées sur {SubtaskCount}");
            return string.Join(", ", parts);
        }
    }
}

/// <summary>What to show when there are no lines: why, and which buttons.</summary>
public sealed record TaskBoardNotice(string Title, string Detail, bool OffersConnect, bool OffersCreate, bool IsProblem);

/// <summary>A view, ready to draw.</summary>
public sealed record TaskBoard(
    string ViewId,
    string ViewName,
    IReadOnlyList<TaskLine> Lines,
    int Remaining,
    int Hidden,
    TaskBoardNotice? Notice,
    string? Warning,
    bool IsConnected)
{
    /// <summary>The counter on the pill and the closed notch: « 3 », « 99+ », or empty for none.</summary>
    public string CountLabel => TaskLines.CountLabel(Remaining);
}

public static class TaskLines
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    public static string CountLabel(int remaining) => remaining <= 0 ? "" : remaining > 99 ? "99+" : remaining.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The board for <paramref name="viewId"/>: at most <paramref name="maxLines"/> top-level tasks, unfinished first (a
    /// view of finished tasks shows them as they are), and the number of tasks left.
    /// </summary>
    public static TaskBoard Board(PleyTaskSnapshot snapshot, string viewId, int maxLines, DateTime now)
    {
        var view = snapshot.FindView(viewId) ?? snapshot.FindView(PleyTaskViews.Today) ?? PleyTaskViews.BuiltIn[0];
        var connection = snapshot.Connection;
        var notice = ConnectionNotice(connection);
        if (notice is not null && snapshot.Tasks.Count == 0)
            return new TaskBoard(view.Id, view.Name, [], 0, 0, notice, null, false);

        if (!view.IsInterpretable)
        {
            var problem = new TaskBoardNotice("Vue non prise en charge",
                view.Problem ?? "PleyCompanion ne sait pas lire les filtres de cette vue. Choisissez une autre vue dans les réglages.",
                OffersConnect: false, OffersCreate: false, IsProblem: true);
            return new TaskBoard(view.Id, view.Name, [], 0, 0, problem, null, connection.IsConnected);
        }

        var all = PleyTaskQueries.Run(snapshot, new PleyTaskQuery { ViewId = view.Id, IncludeSubtasks = false }, now);
        var remaining = PleyTaskQueries.CountRemaining(snapshot, view.Id, now);
        var shown = all.Take(Math.Max(0, maxLines)).Select(task => Line(snapshot, task, now)).ToList();
        var hidden = Math.Max(0, all.Count - shown.Count);
        // A connection that broke after a first reading keeps the last tasks, with a warning above them.
        var warning = connection.State is PleyTaskConnectionState.Unavailable ? connection.Problem ?? "Le coffre est momentanément illisible." : null;
        // The notice only stands in for lines: tasks still in the snapshot (a base being read again) are shown.
        TaskBoardNotice? empty = shown.Count == 0
            ? notice ?? new TaskBoardNotice(EmptyTitle(view.Id), EmptyDetail(view.Id), false, false, IsProblem: false)
            : null;
        return new TaskBoard(view.Id, view.Name, shown, remaining, hidden, empty, warning, connection.IsConnected);
    }

    /// <summary>Why nothing can be listed, or null when the connection is fine.</summary>
    public static TaskBoardNotice? ConnectionNotice(PleyTaskConnection connection) => connection.State switch
    {
        PleyTaskConnectionState.Connected or PleyTaskConnectionState.Unavailable => null,
        PleyTaskConnectionState.Loading => new TaskBoardNotice("Lecture du coffre…", "Vos tâches arrivent dans un instant.", false, false, false),
        PleyTaskConnectionState.Disabled => new TaskBoardNotice("Aucune base connectée",
            "Connectez une base Obsidian ou créez la base Pley Tasks. Vos tâches restent des fichiers Markdown de votre coffre.", true, true, false),
        PleyTaskConnectionState.NoVault => new TaskBoardNotice("Aucun coffre Obsidian choisi",
            connection.Problem ?? "Choisissez d’abord un coffre dans Paramètres › Mémoire, puis connectez une base. Obsidian n’a pas besoin d’être ouvert.", true, false, false),
        _ => new TaskBoardNotice("Aucune base connectée",
            "Connectez une base Obsidian existante ou créez la base Pley Tasks, prête à l’emploi.", true, true, false),
    };

    public static TaskLine Line(PleyTaskSnapshot snapshot, PleyTask task, DateTime now)
    {
        var children = snapshot.Children(task.Id);
        var today = DateOnly.FromDateTime(now);
        return new TaskLine(task.Id, task.Title.Trim().Length == 0 ? "Sans titre" : task.Title.Trim(), task.Status, DueLabel(task, now),
            task.IsOverdue(now), task.Due == today, task.Priority, task.Project, task.Tags, children.Count,
            children.Count(child => child.IsFinished), task.Recurrence is not null, task.IsWritable, task.ReadOnlyReason);
    }

    /// <summary>« Aujourd’hui », « Aujourd’hui, 14 h 30 », « Demain », « Hier », « Il y a 3 jours », « Vendredi », « 7 déc. »,
    /// « 7 déc. 2027 »; null without a due day.</summary>
    public static string? DueLabel(PleyTask task, DateTime now)
    {
        if (task.Due is not { } due) return null;
        var today = DateOnly.FromDateTime(now);
        var days = due.DayNumber - today.DayNumber;
        var day = days switch
        {
            0 => "Aujourd’hui",
            1 => "Demain",
            -1 => "Hier",
            < -1 and >= -6 => $"Il y a {-days} jours",
            > 1 and <= 6 => Capitalize(due.ToString("dddd", French)),
            _ => due.Year == today.Year ? due.ToString("d MMM", French) : due.ToString("d MMM yyyy", French),
        };
        return task.DueTime is { } time ? $"{day}, {TimeLabel(time)}" : day;
    }

    /// <summary>« 14 h », « 14 h 30 », « 9 h 05 ».</summary>
    public static string TimeLabel(TimeOnly time) =>
        time.Minute == 0 ? $"{time.Hour} h" : $"{time.Hour} h {time.Minute:00}";

    public static string EmptyTitle(string viewId) => viewId switch
    {
        PleyTaskViews.Today => "Rien pour aujourd’hui",
        PleyTaskViews.Overdue => "Aucune tâche en retard",
        PleyTaskViews.Upcoming => "Rien de prévu",
        PleyTaskViews.Done => "Aucune tâche terminée",
        _ => "Aucune tâche",
    };

    public static string EmptyDetail(string viewId) => viewId switch
    {
        PleyTaskViews.Done => "Les tâches cochées apparaîtront ici.",
        _ => "Ajoutez une tâche avec le bouton +.",
    };

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], French) + text[1..];
}
