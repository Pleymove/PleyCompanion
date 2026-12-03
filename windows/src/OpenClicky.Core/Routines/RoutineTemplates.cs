// Ready-to-fill routines offered when the person creates one. A template is only a starting point: its arguments are
// empty or examples, it is never saved by itself, and it uses the registry's action ids (declared by the built-in
// actions extension). A template whose actions are missing or whose arguments are empty is reported by the validator
// like any other routine, so it cannot run before the person fills it in.

namespace OpenClicky.Core.Routines;

/// <summary>The action ids the templates use; stable, written in routines.json.</summary>
public static class RoutineActionIds
{
    /// <summary>Parameter « app »: an installed application's name.</summary>
    public const string AppsOpen = "apps.open";

    /// <summary>Parameter « url »: an http(s) address.</summary>
    public const string WebOpen = "web.open";

    /// <summary>Parameter « path »: a folder.</summary>
    public const string FoldersOpen = "folders.open";

    /// <summary>Parameter « path »: a document, never a program. Sensitive: confirmed before it runs.</summary>
    public const string FilesOpen = "files.open";

    /// <summary>Parameters « title » and « text »: a new Pley note.</summary>
    public const string NotesCreate = "notes.create";

    /// <summary>Parameter « text ».</summary>
    public const string ClipboardCopy = "clipboard.copy";

    /// <summary>Parameter « seconds », 1 to 60.</summary>
    public const string Wait = "routine.wait";

    /// <summary>Parameter « text »: a short notice from PleyCompanion.</summary>
    public const string Notice = "pley.notice";
}

public sealed record RoutineTemplate(string Id, string Name, string Glyph, string Description, IReadOnlyList<RoutineStep> Steps)
{
    /// <summary>A new, unsaved routine from this template (no id: RoutineStore.Save gives one).</summary>
    public Routine CreateRoutine() => new()
    {
        Name = Name,
        Glyph = Glyph,
        Description = Description,
        Steps = Steps.Select(step => step with { Arguments = new(step.Arguments, StringComparer.Ordinal) }).ToList(),
    };
}

public static class RoutineTemplates
{
    public static IReadOnlyList<RoutineTemplate> All { get; } =
    [
        new("work", "Mode Travail", "", "Ouvre vos outils de travail en une fois.",
        [
            Step(RoutineActionIds.AppsOpen, "Messagerie", ("app", "")),
            Step(RoutineActionIds.AppsOpen, "Éditeur", ("app", "")),
            Step(RoutineActionIds.WebOpen, "Agenda", ("url", "")),
            Step(RoutineActionIds.FoldersOpen, "Dossier du projet", ("path", "")),
            Step(RoutineActionIds.Notice, null, ("text", "Mode Travail prêt.")),
        ]),
        new("creation", "Mode Création", "", "Prépare votre espace de création.",
        [
            Step(RoutineActionIds.AppsOpen, "Logiciel de création", ("app", "")),
            Step(RoutineActionIds.FoldersOpen, "Dossier des projets", ("path", "")),
            Step(RoutineActionIds.WebOpen, "Inspiration", ("url", "")),
            Step(RoutineActionIds.NotesCreate, "Idées du jour", ("title", "Idées du jour"), ("text", "")),
            Step(RoutineActionIds.Notice, null, ("text", "Mode Création prêt.")),
        ]),
        new("meeting", "Préparer une réunion", "", "Ouvre la visio et le document, et prépare une note.",
        [
            Step(RoutineActionIds.WebOpen, "Lien de la visio", ("url", "")),
            Step(RoutineActionIds.FilesOpen, "Document de la réunion", ("path", "")),
            Step(RoutineActionIds.NotesCreate, "Compte rendu", ("title", "Réunion"), ("text", "Participants :\nOrdre du jour :\nDécisions :")),
            Step(RoutineActionIds.ClipboardCopy, "Copier le lien de la visio", ("text", "")),
            Step(RoutineActionIds.Wait, null, ("seconds", "2")),
            Step(RoutineActionIds.Notice, null, ("text", "La réunion est prête.")),
        ]),
        new("idea", "Capturer une idée", "", "Crée une note pour noter une idée tout de suite.",
        [
            Step(RoutineActionIds.NotesCreate, "Nouvelle idée", ("title", "Idée"), ("text", "")),
            Step(RoutineActionIds.Notice, null, ("text", "Idée enregistrée dans Pley Notes.")),
        ]),
        new("selection", "Ouvrir une sélection", "", "Ouvre ensemble un dossier, un document et une page web.",
        [
            Step(RoutineActionIds.FoldersOpen, "Dossier", ("path", "")),
            Step(RoutineActionIds.FilesOpen, "Document", ("path", "")),
            Step(RoutineActionIds.WebOpen, "Page web", ("url", "")),
        ]),
    ];

    public static RoutineTemplate? Find(string id) => All.FirstOrDefault(template => template.Id == id);

    private static RoutineStep Step(string actionId, string? label, params (string Key, string Value)[] arguments) =>
        new(actionId, arguments.ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal), label: label);
}
