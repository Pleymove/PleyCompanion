// What a routine will do, shown before it runs (in the launcher's preview pane and in the routine window): one line
// per step with its description, whether it will be confirmed, whether its extension is on, and its problems.

using System.Text;
using OpenClicky.Core.Extensions;

namespace OpenClicky.Core.Routines;

/// <param name="Number">Counted from 1.</param>
/// <param name="Description">From ActionRegistry.Describe (« Ouvrir https://exemple.fr »).</param>
/// <param name="Label">The person's name for the step, when given.</param>
/// <param name="IsSensitive">Asked before it runs.</param>
/// <param name="IsAvailable">The action exists and its extension is on.</param>
/// <param name="Errors">Its problems, already prefixed by « Étape N : ».</param>
public sealed record RoutinePlanLine(
    int Number,
    string ActionId,
    string Description,
    string? Label,
    string Glyph,
    bool IsSensitive,
    bool IsAvailable,
    bool ContinueOnError,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

public sealed class RoutinePlan
{
    private RoutinePlan(Routine routine, IReadOnlyList<RoutinePlanLine> lines, IReadOnlyList<string> errors)
    {
        Routine = routine;
        Lines = lines;
        Errors = errors;
    }

    public Routine Routine { get; }

    public IReadOnlyList<RoutinePlanLine> Lines { get; }

    /// <summary>Every problem, the routine's own first, then each step's.</summary>
    public IReadOnlyList<string> Errors { get; }

    public bool HasSensitiveSteps => Lines.Any(line => line.IsSensitive);

    public int SensitiveCount => Lines.Count(line => line.IsSensitive);

    /// <summary>Nothing would stop it before it starts.</summary>
    public bool CanRun => Errors.Count == 0 && Lines.Count > 0;

    /// <summary>The plan of <paramref name="routine"/> as the registry sees it now.</summary>
    public static RoutinePlan Build(Routine routine, ActionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(routine);
        ArgumentNullException.ThrowIfNull(registry);
        var errors = new List<string>(routine.CheckShape());
        var lines = new List<RoutinePlanLine>();
        var steps = routine.Steps ?? [];
        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            var action = step is null ? null : registry.Find(step.ActionId);
            var stepErrors = RoutineValidator.ValidateStep(step!, index, registry);
            errors.AddRange(stepErrors);
            lines.Add(new RoutinePlanLine(
                index + 1,
                step?.ActionId ?? "",
                step is null ? "Étape vide" : registry.Describe(step.ActionId, step.ToArguments()),
                step?.Label,
                action?.Glyph ?? "",
                action?.IsSensitive ?? false,
                action is not null && registry.IsAvailable(action),
                step?.ContinueOnError ?? false,
                stepErrors));
        }
        return new RoutinePlan(routine, lines, errors);
    }

    /// <summary>Plain text for a preview: one numbered line per step, then the problems.</summary>
    public string ToText()
    {
        var text = new StringBuilder();
        if (Routine.Description.Length > 0) text.AppendLine(Routine.Description).AppendLine();
        foreach (var line in Lines)
        {
            text.Append(line.Number).Append(". ");
            text.Append(line.Label is { Length: > 0 } label ? $"{label} · {line.Description}" : line.Description);
            if (line.IsSensitive) text.Append(" (demande une confirmation)");
            if (line.ContinueOnError) text.Append(" (continue en cas d’échec)");
            if (!line.IsAvailable) text.Append(" (indisponible)");
            text.AppendLine();
        }
        if (Errors.Count > 0)
        {
            text.AppendLine().AppendLine("À corriger avant de lancer :");
            foreach (var error in Errors) text.Append("• ").AppendLine(error);
        }
        return text.ToString().TrimEnd();
    }
}
