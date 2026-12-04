// Which note property holds which task field, for a base of task notes. The Pley Tasks base uses the French names
// below; an existing base can map its own (« status », « due », « priority »…). Values are read in French and in
// English, so a base made for another tool keeps working; PleyCompanion writes a value in the form the file already
// uses when it can (a property that held « done » gets « done », not « terminée »).

using System.Text.Json.Serialization;

namespace OpenClicky.Core.PleyTasks;

public sealed record PleyTaskFieldMap
{
    /// <summary>Null: the title is the note's file name (Obsidian's usual way). Else a property (« titre », « title »).</summary>
    [JsonPropertyName("title")] public string? Title { get; init; }
    [JsonPropertyName("status")] public string Status { get; init; } = "statut";
    /// <summary>A checkbox property (true = done) used instead of, or with, the status (« terminée », « done », « completed »).</summary>
    [JsonPropertyName("doneCheckbox")] public string? DoneCheckbox { get; init; }
    [JsonPropertyName("due")] public string Due { get; init; } = "échéance";
    /// <summary>Null: the time is kept in the due property (« 2026-12-05T14:00 »). Else a separate text property (« heure »).</summary>
    [JsonPropertyName("dueTime")] public string? DueTime { get; init; } = "heure";
    [JsonPropertyName("start")] public string Start { get; init; } = "début";
    [JsonPropertyName("scheduled")] public string Scheduled { get; init; } = "prévue";
    [JsonPropertyName("priority")] public string Priority { get; init; } = "priorité";
    [JsonPropertyName("project")] public string Project { get; init; } = "projet";
    [JsonPropertyName("tags")] public string Tags { get; init; } = "tags";
    [JsonPropertyName("parent")] public string Parent { get; init; } = "parent";
    [JsonPropertyName("recurrence")] public string Recurrence { get; init; } = "récurrence";
    [JsonPropertyName("reminder")] public string Reminder { get; init; } = "rappel";
    [JsonPropertyName("created")] public string Created { get; init; } = "créée";
    [JsonPropertyName("completed")] public string Completed { get; init; } = "terminée le";

    /// <summary>PleyCompanion's own identity property, written once in a note it creates or changes.</summary>
    public const string IdProperty = "pley-id";

    public static PleyTaskFieldMap Default { get; } = new();

    /// <summary>The English names (Obsidian Tasks, TaskNotes and most templates).</summary>
    public static PleyTaskFieldMap English { get; } = new()
    {
        Status = "status",
        Due = "due",
        DueTime = null,
        Start = "start",
        Scheduled = "scheduled",
        Priority = "priority",
        Project = "project",
        Tags = "tags",
        Parent = "parent",
        Recurrence = "recurrence",
        Reminder = "reminder",
        Created = "created",
        Completed = "completed",
    };

    /// <summary>The fields with their property, in the order of the mapping screen (French field name, property).</summary>
    public IEnumerable<(string Field, string? Property)> Fields()
    {
        yield return ("Titre", Title);
        yield return ("Statut", Status);
        yield return ("Case « terminée »", DoneCheckbox);
        yield return ("Échéance", Due);
        yield return ("Heure", DueTime);
        yield return ("Début", Start);
        yield return ("Prévue", Scheduled);
        yield return ("Priorité", Priority);
        yield return ("Projet", Project);
        yield return ("Étiquettes", Tags);
        yield return ("Tâche parente", Parent);
        yield return ("Récurrence", Recurrence);
        yield return ("Rappel", Reminder);
        yield return ("Créée", Created);
        yield return ("Terminée le", Completed);
    }

    /// <summary>The mapping for a base that uses these properties: the English names when the base uses more of them
    /// than of the French ones, else the default; each field then takes a property of the base with a usual name for it.</summary>
    public static PleyTaskFieldMap Guess(IEnumerable<string> properties)
    {
        var set = new HashSet<string>(properties, StringComparer.OrdinalIgnoreCase);
        var english = English.Fields().Count(field => field.Property is { } name && set.Contains(name));
        var french = Default.Fields().Count(field => field.Property is { } name && set.Contains(name));
        var map = english > french ? English : Default;
        string Pick(string current, params string[] names) => set.Contains(current) ? current : names.FirstOrDefault(set.Contains) ?? current;
        return map with
        {
            Title = new[] { "titre", "title" }.FirstOrDefault(set.Contains),
            Status = Pick(map.Status, "statut", "status", "état", "etat", "state"),
            DoneCheckbox = new[] { "terminée", "terminé", "fait", "done", "completed", "complete" }.FirstOrDefault(set.Contains),
            Due = Pick(map.Due, "échéance", "echeance", "due", "due date", "deadline", "date"),
            Priority = Pick(map.Priority, "priorité", "priorite", "priority"),
            Project = Pick(map.Project, "projet", "project", "projects", "projets"),
        };
    }
}

/// <summary>How status and priority values are read and written in note properties.</summary>
public static class PleyTaskValues
{
    private static readonly string[] TodoWords = ["à faire", "a faire", "todo", "to do", "to-do", "open", "ouvert", "ouverte", "nouveau", "new", "backlog", "pas commencé", "pas commence", "not started"];
    private static readonly string[] InProgressWords = ["en cours", "in progress", "in-progress", "doing", "started", "commencé", "commence", "active"];
    private static readonly string[] DoneWords = ["terminée", "terminee", "terminé", "termine", "fait", "faite", "done", "complete", "completed", "finished", "fini", "finie", "x"];
    private static readonly string[] CancelledWords = ["annulée", "annulee", "annulé", "annule", "cancelled", "canceled", "abandonné", "abandonne", "-"];

    /// <summary>The status a property value means, or null for a value PleyCompanion doesn't know (kept as is).</summary>
    public static PleyTaskStatus? ReadStatus(string? value)
    {
        if (value is null) return PleyTaskStatus.Todo;
        var text = value.Trim().ToLowerInvariant();
        if (text.Length == 0) return PleyTaskStatus.Todo;
        if (Matches(text, DoneWords)) return PleyTaskStatus.Done;
        if (Matches(text, InProgressWords)) return PleyTaskStatus.InProgress;
        if (Matches(text, CancelledWords)) return PleyTaskStatus.Cancelled;
        if (Matches(text, TodoWords)) return PleyTaskStatus.Todo;
        return null;
    }

    private static bool Matches(string text, string[] words) => words.Any(word => word.Trim().Length > 0 && text == word.Trim());

    /// <summary>The value to write for a status: the file's own word when it already means it, else a word in the
    /// language of <paramref name="previous"/> (the value the file had).</summary>
    public static string WriteStatus(PleyTaskStatus status, string? previous)
    {
        if (previous is { } same && same.Trim().Length > 0 && ReadStatus(same) == status) return same.Trim();
        var english = previous is { } old && IsEnglish(old);
        return (status, english) switch
        {
            (PleyTaskStatus.InProgress, false) => "en cours",
            (PleyTaskStatus.InProgress, true) => "in-progress",
            (PleyTaskStatus.Done, false) => "terminée",
            (PleyTaskStatus.Done, true) => "done",
            (PleyTaskStatus.Cancelled, false) => "annulée",
            (PleyTaskStatus.Cancelled, true) => "cancelled",
            (_, false) => "à faire",
            (_, true) => "todo",
        };
    }

    private static bool IsEnglish(string value)
    {
        var text = value.Trim().ToLowerInvariant();
        return text is "todo" or "to do" or "to-do" or "open" or "new" or "backlog" or "not started" or "in progress" or "in-progress" or "doing"
            or "started" or "active" or "done" or "complete" or "completed" or "finished" or "cancelled" or "canceled";
    }

    /// <summary>The priority a value means (« haute », « high », « 1 »… ), or null when unknown.</summary>
    public static PleyTaskPriority? ReadPriority(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return PleyTaskPriority.Normal;
        var text = PleyTaskRecurrence.Normalize(value);
        return text switch
        {
            "urgente" or "urgent" or "highest" or "critique" or "critical" or "tres haute" or "p0" => PleyTaskPriority.Highest,
            "haute" or "high" or "elevee" or "importante" or "important" or "p1" or "1" => PleyTaskPriority.High,
            "moyenne" or "medium" or "normale+" or "p2" or "2" => PleyTaskPriority.Medium,
            "normale" or "normal" or "none" or "aucune" or "3" => PleyTaskPriority.Normal,
            "basse" or "low" or "faible" or "p3" or "4" => PleyTaskPriority.Low,
            "tres basse" or "lowest" or "p4" or "5" => PleyTaskPriority.Lowest,
            _ => null,
        };
    }

    public static string WritePriority(PleyTaskPriority priority, string? previous)
    {
        var english = previous is { } old && ReadPriority(old) is not null && PleyTaskRecurrence.Normalize(old) is "urgent" or "highest" or "critical" or "high" or "medium" or "normal" or "none" or "low" or "lowest";
        return (priority, english) switch
        {
            (PleyTaskPriority.Highest, false) => "urgente",
            (PleyTaskPriority.High, false) => "haute",
            (PleyTaskPriority.Medium, false) => "moyenne",
            (PleyTaskPriority.Low, false) => "basse",
            (PleyTaskPriority.Lowest, false) => "très basse",
            (PleyTaskPriority.Normal, false) => "normale",
            (PleyTaskPriority.Highest, true) => "highest",
            (PleyTaskPriority.High, true) => "high",
            (PleyTaskPriority.Medium, true) => "medium",
            (PleyTaskPriority.Low, true) => "low",
            (PleyTaskPriority.Lowest, true) => "lowest",
            _ => "normal",
        };
    }
}
