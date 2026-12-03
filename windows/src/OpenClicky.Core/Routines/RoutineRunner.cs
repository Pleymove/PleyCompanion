// Runs a routine: its steps one after the other, each through ActionRegistry.RunAsync, which checks the arguments,
// asks before sensitive actions and never throws. The runner itself never starts a process or a command.
//
// - The routine is checked again just before it starts: when anything is wrong, nothing runs.
// - A failed step stops the routine (the next steps are Skipped), unless the step says ContinueOnError.
// - Cancelling stops before the next step; the steps not run are Cancelled.
// - One run at a time per routine: a second launch while it runs is refused with a message.

using OpenClicky.Core.Extensions;

namespace OpenClicky.Core.Routines;

public enum RoutineStepState
{
    Pending,
    Running,
    Succeeded,
    Failed,
    Skipped,
    Cancelled,
}

/// <summary>One change in a run, for the progress display.</summary>
/// <param name="Index">The step, counted from 0.</param>
/// <param name="Label">The step's name or its description.</param>
/// <param name="Message">The action's own line while it runs, or its result in French.</param>
public sealed record RoutineProgress(int Index, int Total, string Label, RoutineStepState State, string Message = "")
{
    public int Number => Index + 1;
}

public sealed record RoutineStepResult(int Index, string ActionId, string Label, RoutineStepState State, string Message)
{
    public int Number => Index + 1;
}

/// <param name="Succeeded">Every step ran, and none stopped the routine (a failed ContinueOnError step does not).</param>
/// <param name="Started">False when the routine was refused before its first step (invalid, already running).</param>
/// <param name="Message">One French sentence (« Routine « Travail » terminée : 4 étapes sur 4. »).</param>
public sealed record RoutineRunResult(
    bool Succeeded,
    bool Cancelled,
    bool Started,
    IReadOnlyList<RoutineStepResult> Steps,
    string Message)
{
    /// <summary>Why it did not start, in French.</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    public int SucceededCount => Steps.Count(step => step.State == RoutineStepState.Succeeded);
}

/// <summary>Thread-safe; keep one for the whole app so the « one run per routine » rule holds.</summary>
public sealed class RoutineRunner
{
    private readonly object gate = new();
    private readonly HashSet<string> running = new(StringComparer.Ordinal);
    private readonly Action<string> log;

    /// <param name="log">The app log; receives action ids and states, never arguments.</param>
    public RoutineRunner(Action<string>? log = null) => this.log = log ?? (_ => { });

    public bool IsRunning(string routineId)
    {
        lock (gate) return running.Contains(routineId);
    }

    public async Task<RoutineRunResult> RunAsync(
        Routine routine,
        ActionRegistry registry,
        IProgress<RoutineProgress>? progress,
        Func<ActionDefinition, string, Task<bool>> confirm,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(routine);
        ArgumentNullException.ThrowIfNull(registry);
        var name = routine.Name?.Trim() is { Length: > 0 } given ? given : "sans nom";

        var errors = RoutineValidator.Validate(routine, registry);
        if (errors.Count > 0)
            return new RoutineRunResult(false, false, false, [], $"Routine « {name} » non lancée : {errors[0]}") { Errors = errors };

        // A routine not saved yet (tried from the editor) has no id: it gets its own key.
        var key = string.IsNullOrWhiteSpace(routine.Id) ? Routine.NewId() : routine.Id;
        lock (gate)
        {
            if (!running.Add(key))
            {
                var message = $"La routine « {name} » est déjà en cours.";
                return new RoutineRunResult(false, false, false, [], message) { Errors = [message] };
            }
        }

        try
        {
            // A snapshot: editing the routine while it runs changes nothing in this run.
            var steps = routine.Steps.ToList();
            return await RunStepsAsync(name, steps, registry, progress, confirm, cancellation).ConfigureAwait(false);
        }
        finally
        {
            lock (gate) running.Remove(key);
        }
    }

    private async Task<RoutineRunResult> RunStepsAsync(
        string name,
        IReadOnlyList<RoutineStep> steps,
        ActionRegistry registry,
        IProgress<RoutineProgress>? progress,
        Func<ActionDefinition, string, Task<bool>> confirm,
        CancellationToken cancellation)
    {
        var total = steps.Count;
        var results = new List<RoutineStepResult>(total);
        var labels = steps.Select(step => StepLabel(step, registry)).ToList();
        int? stoppedAt = null;
        var cancelled = false;
        var ignoredFailures = 0;

        for (var index = 0; index < total; index++)
        {
            var step = steps[index];
            var label = labels[index];
            if (cancellation.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            Report(progress, new RoutineProgress(index, total, label, RoutineStepState.Running));
            var stepIndex = index;
            var context = new ActionContext
            {
                Report = line => Report(progress, new RoutineProgress(stepIndex, total, label, RoutineStepState.Running, line ?? "")),
                Log = log,
            };
            var result = await registry.RunAsync(step.ActionId, step.ToArguments(), context, confirm, cancellation).ConfigureAwait(false);

            RoutineStepState state;
            if (result.Succeeded) state = RoutineStepState.Succeeded;
            else if (cancellation.IsCancellationRequested) state = RoutineStepState.Cancelled;
            else state = RoutineStepState.Failed;
            var message = result.Message ?? "";
            results.Add(new RoutineStepResult(index, step.ActionId, label, state, message));
            Report(progress, new RoutineProgress(index, total, label, state, message));
            log($"routine step {index + 1}/{total} {step.ActionId}: {state}");

            if (state == RoutineStepState.Cancelled)
            {
                cancelled = true;
                break;
            }
            if (state == RoutineStepState.Failed)
            {
                if (step.ContinueOnError)
                {
                    ignoredFailures++;
                    continue;
                }
                stoppedAt = index;
                break;
            }
        }

        // The steps that never ran.
        var rest = cancelled ? RoutineStepState.Cancelled : RoutineStepState.Skipped;
        for (var index = results.Count; index < total; index++)
        {
            results.Add(new RoutineStepResult(index, steps[index].ActionId, labels[index], rest, ""));
            Report(progress, new RoutineProgress(index, total, labels[index], rest));
        }

        var done = results.Count(r => r.State == RoutineStepState.Succeeded);
        string summary;
        if (cancelled)
            summary = $"Routine « {name} » annulée : {Steps(done)} sur {total}.";
        else if (stoppedAt is { } failed)
            summary = $"Routine « {name} » arrêtée à l’étape {failed + 1} : {Sentence(results[failed].Message, "l’action a échoué.")}";
        else if (ignoredFailures > 0)
            summary = $"Routine « {name} » terminée : {Steps(done)} sur {total}, {ignoredFailures} en échec ignoré{(ignoredFailures > 1 ? "s" : "")}.";
        else
            summary = $"Routine « {name} » terminée : {Steps(done)} sur {total}.";

        return new RoutineRunResult(!cancelled && stoppedAt is null, cancelled, true, results, summary);
    }

    /// <summary>The step's name for the progress display: the person's label, else the action's description.</summary>
    public static string StepLabel(RoutineStep step, ActionRegistry registry) =>
        step.Label is { Length: > 0 } label ? label : registry.Describe(step.ActionId, step.ToArguments());

    private static string Steps(int count) => count > 1 ? $"{count} étapes" : $"{count} étape";

    private static string Sentence(string message, string fallback)
    {
        var text = message.Trim();
        if (text.Length == 0) return fallback;
        return text.EndsWith('.') || text.EndsWith('…') || text.EndsWith('!') || text.EndsWith('?') ? text : text + ".";
    }

    private void Report(IProgress<RoutineProgress>? progress, RoutineProgress value)
    {
        if (progress is null) return;
        try { progress.Report(value); }
        catch (Exception error) { log($"routine progress failed: {error.GetType().Name}"); }
    }
}
