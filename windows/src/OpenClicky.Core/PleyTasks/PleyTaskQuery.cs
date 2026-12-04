// Views, filters and sorts over Pley Tasks' in-memory snapshot. Pure and synchronous: the notch, the widget and the
// manager call PleyTaskQueries.Run on the interface thread, it never touches the disk.
//
// Built-in views (stable ids): « today » (Aujourd’hui: due or planned today, plus overdue, plus in progress),
// « overdue » (En retard), « upcoming » (À venir: due after today), « all » (Toutes, not finished), « done » (Terminées).
// A view of an Obsidian base has the id « base:<chemin du .base>#<nom de la vue> »: its tasks are the ones the engine
// matched with the base's filters when it read the vault (PleyTaskSnapshot.ViewMembers).

namespace OpenClicky.Core.PleyTasks;

public enum PleyTaskViewKind
{
    BuiltIn,
    /// <summary>A view read from an Obsidian « .base » file.</summary>
    Base,
}

/// <param name="Id">Stable: « today », « overdue », « upcoming », « all », « done », or « base:…#… ».</param>
/// <param name="Name">The French name to show.</param>
/// <param name="IsInterpretable">False when PleyCompanion can't evaluate the view's filters: it is listed, but shows
/// nothing, and <paramref name="Problem"/> says why, in French.</param>
/// <param name="Layout">The base view's type (« table », « cards », « list », « kanban »…), null for built-in views.</param>
public sealed record PleyTaskView(string Id, string Name, PleyTaskViewKind Kind, bool IsInterpretable = true, string? Problem = null, string? Layout = null)
{
    /// <summary>The base view's sort (« échéance » ascending…), when the base gives one PleyCompanion understands.</summary>
    public IReadOnlyList<PleyTaskSort> Sorts { get; init; } = [];

    /// <summary>The base view's « limit », or null.</summary>
    public int? Limit { get; init; }

    /// <summary>The base view's « groupBy » property mapped to a task field, or null.</summary>
    public PleyTaskSortField? GroupBy { get; init; }
}

public static class PleyTaskViews
{
    public const string Today = "today";
    public const string Overdue = "overdue";
    public const string Upcoming = "upcoming";
    public const string All = "all";
    public const string Done = "done";

    public static IReadOnlyList<PleyTaskView> BuiltIn { get; } =
    [
        new(Today, "Aujourd’hui", PleyTaskViewKind.BuiltIn),
        new(Overdue, "En retard", PleyTaskViewKind.BuiltIn),
        new(Upcoming, "À venir", PleyTaskViewKind.BuiltIn),
        new(All, "Toutes", PleyTaskViewKind.BuiltIn),
        new(Done, "Terminées", PleyTaskViewKind.BuiltIn),
    ];

    public static string BaseViewId(string baseRelativePath, string viewName) => $"base:{baseRelativePath}#{viewName}";

    public static bool IsBaseView(string viewId) => viewId.StartsWith("base:", StringComparison.Ordinal);
}

public enum PleyTaskSortField
{
    /// <summary>Overdue first, then by due moment, then priority (the default of every built-in view).</summary>
    Smart,
    Due,
    Priority,
    Title,
    Created,
    Project,
    Status,
    Completed,
}

public sealed record PleyTaskSort(PleyTaskSortField Field, bool Descending = false);

/// <summary>What to show. Every filter is optional; they all apply together.</summary>
public sealed record PleyTaskQuery
{
    public string ViewId { get; init; } = PleyTaskViews.Today;

    /// <summary>Words that must all appear in the title, the description, the project or the tags (accents and case ignored).</summary>
    public string? Text { get; init; }

    public string? Project { get; init; }

    /// <summary>Every one of these tags (without « # »).</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>At least this priority.</summary>
    public PleyTaskPriority? MinimumPriority { get; init; }

    public IReadOnlyList<PleyTaskStatus>? Statuses { get; init; }

    /// <summary>Sub-tasks are listed (true) or only top-level tasks (false, the notch and the widget).</summary>
    public bool IncludeSubtasks { get; init; } = true;

    /// <summary>Empty: the view's own sort, else <see cref="PleyTaskSortField.Smart"/>.</summary>
    public IReadOnlyList<PleyTaskSort> Sorts { get; init; } = [];

    /// <summary>At most this many tasks (null: all).</summary>
    public int? Limit { get; init; }

    public static PleyTaskQuery ForView(string viewId) => new() { ViewId = viewId };
}

public static class PleyTaskQueries
{
    /// <summary>The tasks of a view with the query's filters and sort. <paramref name="now"/> is local time.</summary>
    public static IReadOnlyList<PleyTask> Run(PleyTaskSnapshot snapshot, PleyTaskQuery query, DateTime now)
    {
        var view = snapshot.FindView(query.ViewId);
        IEnumerable<PleyTask> tasks = snapshot.Tasks;
        if (view is null) return [];
        if (view.Kind == PleyTaskViewKind.Base)
        {
            if (!view.IsInterpretable || !snapshot.ViewMembers.TryGetValue(view.Id, out var members)) return [];
            tasks = tasks.Where(task => members.Contains(task.Id));
        }
        else
        {
            tasks = tasks.Where(task => InBuiltInView(task, view.Id, now));
        }

        if (!query.IncludeSubtasks) tasks = tasks.Where(task => task.ParentId is null);
        if (query.Statuses is { Count: > 0 } statuses) tasks = tasks.Where(task => statuses.Contains(task.Status));
        if (query.MinimumPriority is { } minimum) tasks = tasks.Where(task => task.Priority >= minimum);
        if (!string.IsNullOrWhiteSpace(query.Project))
            tasks = tasks.Where(task => string.Equals(task.Project, query.Project.Trim(), StringComparison.OrdinalIgnoreCase));
        foreach (var tag in query.Tags.Select(tag => tag.TrimStart('#')).Where(tag => tag.Length > 0))
            tasks = tasks.Where(task => task.Tags.Any(own => string.Equals(own, tag, StringComparison.OrdinalIgnoreCase)
                || own.StartsWith(tag + "/", StringComparison.OrdinalIgnoreCase)));
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var words = PleyTaskRecurrence.Normalize(query.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            tasks = tasks.Where(task =>
            {
                var haystack = PleyTaskRecurrence.Normalize($"{task.Title} {task.Description} {task.Project} {string.Join(' ', task.Tags)}");
                return words.All(word => haystack.Contains(word, StringComparison.Ordinal));
            });
        }

        var sorts = query.Sorts.Count > 0 ? query.Sorts : view.Sorts.Count > 0 ? view.Sorts : DefaultSorts(view.Id);
        var sorted = Sort(tasks, sorts, now);
        var limit = query.Limit ?? view.Limit;
        return (limit is { } max ? sorted.Take(Math.Max(0, max)) : sorted).ToList();
    }

    /// <summary>The tasks left to do in a view (not finished), for the notch's counter.</summary>
    public static int CountRemaining(PleyTaskSnapshot snapshot, string viewId, DateTime now) =>
        Run(snapshot, new PleyTaskQuery { ViewId = viewId, Statuses = [PleyTaskStatus.Todo, PleyTaskStatus.InProgress] }, now).Count;

    public static bool InBuiltInView(PleyTask task, string viewId, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        return viewId switch
        {
            PleyTaskViews.Today => !task.IsFinished && (task.Status == PleyTaskStatus.InProgress
                || task.Due is { } due && due <= today
                || task.Scheduled is { } scheduled && scheduled <= today && (task.Start is null || task.Start <= today)),
            PleyTaskViews.Overdue => task.IsOverdue(now),
            PleyTaskViews.Upcoming => !task.IsFinished && (task.Due is { } due && due > today || task.Due is null && task.Scheduled is { } scheduled && scheduled > today),
            PleyTaskViews.All => !task.IsFinished,
            PleyTaskViews.Done => task.IsFinished,
            _ => false,
        };
    }

    private static IReadOnlyList<PleyTaskSort> DefaultSorts(string viewId) => viewId == PleyTaskViews.Done
        ? [new(PleyTaskSortField.Completed, Descending: true)]
        : [new(PleyTaskSortField.Smart)];

    public static IEnumerable<PleyTask> Sort(IEnumerable<PleyTask> tasks, IReadOnlyList<PleyTaskSort> sorts, DateTime now)
    {
        IOrderedEnumerable<PleyTask>? ordered = null;
        foreach (var sort in sorts)
        {
            ordered = sort.Field switch
            {
                PleyTaskSortField.Smart => Then(ordered, tasks, task => SmartKey(task, now), sort.Descending),
                PleyTaskSortField.Due => Then(ordered, tasks, task => task.DueAt ?? DateTime.MaxValue, sort.Descending),
                PleyTaskSortField.Priority => Then(ordered, tasks, task => -(int)task.Priority, sort.Descending),
                PleyTaskSortField.Title => Then(ordered, tasks, task => task.Title, sort.Descending, StringComparer.CurrentCultureIgnoreCase),
                PleyTaskSortField.Created => Then(ordered, tasks, task => task.Created ?? DateTimeOffset.MaxValue, sort.Descending),
                PleyTaskSortField.Project => Then(ordered, tasks, task => task.Project ?? "￿", sort.Descending, StringComparer.CurrentCultureIgnoreCase),
                PleyTaskSortField.Status => Then(ordered, tasks, task => task.Status switch { PleyTaskStatus.InProgress => 0, PleyTaskStatus.Todo => 1, PleyTaskStatus.Done => 2, _ => 3 }, sort.Descending),
                _ => Then(ordered, tasks, task => task.Completed ?? DateOnly.MinValue, sort.Descending),
            };
        }
        // Always the same order for equal keys: by title, then by identity.
        ordered = Then(ordered, tasks, task => task.Title, false, StringComparer.CurrentCultureIgnoreCase);
        return Then(ordered, tasks, task => task.Id, false, StringComparer.Ordinal);
    }

    private static (int Bucket, DateTime Due, int Priority) SmartKey(PleyTask task, DateTime now) =>
        (task.IsFinished ? 3 : task.IsOverdue(now) ? 0 : task.Due is null ? 2 : 1, task.DueAt ?? DateTime.MaxValue, -(int)task.Priority);

    private static IOrderedEnumerable<PleyTask> Then<TKey>(IOrderedEnumerable<PleyTask>? ordered, IEnumerable<PleyTask> source, Func<PleyTask, TKey> key, bool descending, IComparer<TKey>? comparer = null)
    {
        if (ordered is null) return descending ? source.OrderByDescending(key, comparer) : source.OrderBy(key, comparer);
        return descending ? ordered.ThenByDescending(key, comparer) : ordered.ThenBy(key, comparer);
    }
}
