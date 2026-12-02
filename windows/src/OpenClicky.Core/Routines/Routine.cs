// A personal routine: a named list of actions from the common registry (Core/Extensions/ExtensionActions.cs),
// run one after the other (« Mode Travail » opens the mail, the editor and the agenda). A routine only stores
// action ids and their typed arguments: it never holds a command line, and everything it does goes through
// ActionRegistry.RunAsync, which checks the arguments and confirms sensitive actions.
//
// Routines are kept in %LOCALAPPDATA%\PleyCompanion\routines.json (RoutineStore). The ids are stable: the launcher
// remembers a routine by « routines:<id> » (favourites, frequents), even after it is renamed.

using OpenClicky.Core.Extensions;

namespace OpenClicky.Core.Routines;

/// <summary>One step of a routine: an action of the registry and its arguments.</summary>
public sealed record RoutineStep
{
    public RoutineStep() { }

    public RoutineStep(string actionId, IReadOnlyDictionary<string, string>? arguments = null, bool continueOnError = false, string? label = null)
    {
        ActionId = actionId;
        Arguments = arguments is null ? new(StringComparer.Ordinal) : new(arguments, StringComparer.Ordinal);
        ContinueOnError = continueOnError;
        Label = label;
    }

    /// <summary>The registry id (« apps.open »).</summary>
    public string ActionId { get; init; } = "";

    /// <summary>The arguments by parameter key; a missing key reads as "".</summary>
    public Dictionary<string, string> Arguments { get; init; } = new(StringComparer.Ordinal);

    /// <summary>When this step fails, the routine goes on with the next one instead of stopping.</summary>
    public bool ContinueOnError { get; init; }

    /// <summary>A short name given by the person (« Messagerie »); the action's description is used when empty.</summary>
    public string? Label { get; init; }

    /// <summary>The arguments as the registry reads them.</summary>
    public ActionArguments ToArguments() => new(Arguments);
}

public sealed record Routine
{
    public const int MaxSteps = 40;
    public const int MaxNameLength = 60;
    public const int MaxAliasLength = 20;
    public const int MaxDescriptionLength = 300;

    /// <summary>Segoe Fluent Icons « LightningBolt ».</summary>
    public const string DefaultGlyph = "";

    /// <summary>Stable, never shown and never reused (32 hexadecimal characters).</summary>
    public string Id { get; init; } = "";

    public string Name { get; init; } = "";

    /// <summary>A Segoe Fluent Icons code point.</summary>
    public string Glyph { get; init; } = DefaultGlyph;

    /// <summary>A short word typed in the launcher to find the routine directly (« tr »); no spaces.</summary>
    public string? Alias { get; init; }

    public string Description { get; init; } = "";

    public IReadOnlyList<RoutineStep> Steps { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// What is wrong with the routine itself, whatever the actions: name, alias, number of steps. In French.
    /// The registry checks of each step are in <see cref="RoutineValidator"/>.
    /// </summary>
    public IReadOnlyList<string> CheckShape()
    {
        var errors = new List<string>();
        var name = (Name ?? "").Trim();
        if (name.Length == 0) errors.Add("Le nom de la routine est obligatoire.");
        else if (name.Length > MaxNameLength) errors.Add($"Le nom de la routine dépasse {MaxNameLength} caractères.");
        else if (name.Any(char.IsControl)) errors.Add("Le nom de la routine contient des caractères invalides.");
        if (AliasProblem(Alias) is { } aliasError) errors.Add(aliasError);
        if ((Description ?? "").Length > MaxDescriptionLength) errors.Add($"La description dépasse {MaxDescriptionLength} caractères.");
        var steps = Steps ?? [];
        if (steps.Count == 0) errors.Add("La routine doit contenir au moins une étape.");
        else if (steps.Count > MaxSteps) errors.Add($"Une routine contient au plus {MaxSteps} étapes.");
        return errors;
    }

    /// <summary>The alias's problem in French, or null when it is empty or fine.</summary>
    public static string? AliasProblem(string? alias)
    {
        var value = alias ?? "";
        if (value.Length == 0) return null;
        if (value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return "L’alias ne doit pas contenir d’espace.";
        if (value.Length > MaxAliasLength) return $"L’alias dépasse {MaxAliasLength} caractères.";
        return null;
    }

    /// <summary>The alias trimmed, or null when empty.</summary>
    public static string? CleanAlias(string? alias) => string.IsNullOrWhiteSpace(alias) ? null : alias.Trim();
}
