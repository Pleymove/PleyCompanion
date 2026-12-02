// Checks a routine against the action registry before it is saved, previewed or run: its shape (name, alias, number
// of steps) and every step through ActionRegistry.Validate. Errors are in French; a step's errors start with its
// number (« Étape 2 : « Adresse » doit être une adresse http:// ou https://. »).

using OpenClicky.Core.Extensions;

namespace OpenClicky.Core.Routines;

public static class RoutineValidator
{
    /// <summary>Words the launcher keeps for itself: typing them lists the routines.</summary>
    public static readonly IReadOnlySet<string> ReservedAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "routine", "routines",
    };

    /// <summary>
    /// Every problem of the routine, in French; empty when it can be saved and run.
    /// <paramref name="existing"/> are the other saved routines, for the alias check; null skips that check.
    /// </summary>
    public static IReadOnlyList<string> Validate(Routine routine, ActionRegistry registry, IEnumerable<Routine>? existing = null)
    {
        ArgumentNullException.ThrowIfNull(routine);
        ArgumentNullException.ThrowIfNull(registry);
        var errors = new List<string>(routine.CheckShape());
        if (existing is not null && AliasConflict(routine, existing) is { } aliasError) errors.Add(aliasError);
        var steps = routine.Steps ?? [];
        for (var index = 0; index < steps.Count; index++)
            errors.AddRange(ValidateStep(steps[index], index, registry));
        return errors;
    }

    /// <summary>One step's problems, each prefixed by « Étape N : » (N counted from 1).</summary>
    public static IReadOnlyList<string> ValidateStep(RoutineStep step, int index, ActionRegistry registry)
    {
        var prefix = $"Étape {index + 1} : ";
        if (step is null) return [prefix + "étape vide."];
        if (string.IsNullOrWhiteSpace(step.ActionId)) return [prefix + "aucune action choisie."];
        return registry.Validate(step.ActionId, step.ToArguments()).Select(error => prefix + error).ToList();
    }

    /// <summary>Why the routine's alias cannot be used (reserved, or taken by another routine), or null.</summary>
    public static string? AliasConflict(Routine routine, IEnumerable<Routine> existing)
    {
        var alias = Routine.CleanAlias(routine.Alias);
        if (alias is null) return null;
        if (ReservedAliases.Contains(alias)) return $"L’alias « {alias} » est réservé par le lanceur.";
        var other = existing.FirstOrDefault(r => r.Id != routine.Id && string.Equals(Routine.CleanAlias(r.Alias), alias, StringComparison.OrdinalIgnoreCase));
        return other is null ? null : $"L’alias « {alias} » est déjà utilisé par la routine « {other.Name} ».";
    }
}
