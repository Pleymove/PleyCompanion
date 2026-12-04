// The fields of a task, one by one: what changed between two versions, and the three-way merge used before each write
// (what the interface had, what is in the file now, what the person wants). A field changed only on one side is taken
// from that side; a field changed on both sides to different values is a conflict, and nothing is written.

namespace OpenClicky.Core.PleyTasks;

public enum PleyTaskField
{
    Title,
    Status,
    Due,
    Start,
    Scheduled,
    Priority,
    Project,
    Tags,
    Description,
    Parent,
    Recurrence,
    Reminder,
    Completed,
}

public static class PleyTaskFields
{
    public static IReadOnlyList<PleyTaskField> All { get; } = Enum.GetValues<PleyTaskField>();

    public static string French(PleyTaskField field) => field switch
    {
        PleyTaskField.Title => "Titre",
        PleyTaskField.Status => "Statut",
        PleyTaskField.Due => "Échéance",
        PleyTaskField.Start => "Début",
        PleyTaskField.Scheduled => "Prévue",
        PleyTaskField.Priority => "Priorité",
        PleyTaskField.Project => "Projet",
        PleyTaskField.Tags => "Étiquettes",
        PleyTaskField.Description => "Description",
        PleyTaskField.Parent => "Tâche parente",
        PleyTaskField.Recurrence => "Récurrence",
        PleyTaskField.Reminder => "Rappel",
        _ => "Terminée le",
    };

    public static bool Same(PleyTask a, PleyTask b, PleyTaskField field) => field switch
    {
        PleyTaskField.Title => a.Title == b.Title,
        PleyTaskField.Status => a.Status == b.Status,
        PleyTaskField.Due => a.Due == b.Due && a.DueTime == b.DueTime,
        PleyTaskField.Start => a.Start == b.Start,
        PleyTaskField.Scheduled => a.Scheduled == b.Scheduled,
        PleyTaskField.Priority => a.Priority == b.Priority,
        PleyTaskField.Project => string.Equals(a.Project ?? "", b.Project ?? "", StringComparison.Ordinal),
        PleyTaskField.Tags => a.Tags.SequenceEqual(b.Tags, StringComparer.Ordinal),
        PleyTaskField.Description => Normalize(a.Description) == Normalize(b.Description),
        PleyTaskField.Parent => a.ParentId == b.ParentId,
        PleyTaskField.Recurrence => (a.Recurrence?.Text ?? "") == (b.Recurrence?.Text ?? ""),
        PleyTaskField.Reminder => a.Reminder == b.Reminder,
        _ => a.Completed == b.Completed,
    };

    private static string Normalize(string text) => text.Replace("\r\n", "\n").Trim();

    public static IReadOnlyList<PleyTaskField> Changed(PleyTask before, PleyTask after) =>
        All.Where(field => !Same(before, after, field)).ToList();

    /// <summary>The fields to write so the file holds <paramref name="mine"/>'s changes, given that the interface read
    /// <paramref name="original"/> and the file now holds <paramref name="current"/>. Conflicts: fields changed on both
    /// sides to different values.</summary>
    public static (IReadOnlyList<PleyTaskField> ToWrite, IReadOnlyList<PleyTaskField> Conflicts) Merge(PleyTask original, PleyTask current, PleyTask mine)
    {
        var write = new List<PleyTaskField>();
        var conflicts = new List<PleyTaskField>();
        foreach (var field in All)
        {
            if (Same(original, mine, field)) continue;          // Not changed here: the file's value stays.
            if (Same(current, mine, field)) continue;           // Already as wanted.
            if (Same(original, current, field)) write.Add(field); // Changed only here.
            else conflicts.Add(field);                          // Changed on both sides.
        }
        return (write, conflicts);
    }
}
