// Pley Tasks (0.14) in the common action registry (Core/Extensions): the built-in extension « pley.taches », which owns
// the launcher provider « tasks », and three actions that routines and local extensions can chain:
//
//   tasks.add    « Ajouter une tâche »          one quick-add line (« Préparer la réunion demain 9h #travail »)
//   tasks.today  « Annoncer mes tâches du jour » the same sentence as « qu’ai-je à faire aujourd’hui ? », in the bubble
//   tasks.open   « Ouvrir Pley Tasks »          the manager
//
// They run through TaskAssistant: the same rules as the voice (only the connected base, one task at a time). None of them
// completes, postpones or deletes a task: a routine never changes existing tasks without the person.

using OpenClicky.Core.Extensions;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.TaskAssistant;

/// <summary>Where the app's TaskAssistant is found (the notch, the widget and the manager call Focus on it). Null in tests.</summary>
public static class TaskAssistantHub
{
    public static TaskAssistant? Current { get; set; }

    /// <summary>Shows a waiting proposal with « Ajouter » / « Annuler » buttons (TaskRemindersModule); on the UI thread.</summary>
    public static Action<TaskProposal>? ShowProposal { get; set; }
}

public static class TaskActions
{
    public const string ExtensionId = "pley.taches";

    public static ExtensionManifest Manifest { get; } = BuiltInExtensions.Manifest(ExtensionId, "Pley Tasks",
        "Vos tâches Obsidian dans Alt + Espace (« taches »), à la voix et dans les routines. Elles restent dans les fichiers Markdown de votre coffre.", "",
        [ExtensionPermission.TasksRead, ExtensionPermission.TasksWrite, ExtensionPermission.PleyApp, ExtensionPermission.ClipboardWrite],
        new ExtensionCommand("taches", "Tâches", "Tapez « taches », ou « taches » suivi d’une nouvelle tâche", "", ["taches", "todo"]));

    /// <param name="assistant">The app's TaskAssistant, read when an action runs.</param>
    /// <param name="notice">A short sentence in the companion's bubble.</param>
    /// <param name="openManager">Opens the manager; null opens it through <see cref="PleyTasksHub.Window"/>.</param>
    public static IReadOnlyList<ActionDefinition> Actions(Func<TaskAssistant?> assistant, Func<string, Task>? notice, Func<Task>? openManager) =>
    [
        new("tasks.add", "Ajouter une tâche", "Ajoute une tâche à votre base Obsidian, avec sa date, ses #étiquettes et sa !priorité.", "",
            ExtensionPermission.TasksWrite, async (arguments, context, cancellation) =>
            {
                if (assistant() is not { } tasks) return ActionResult.Failed("Pley Tasks n’est pas disponible.");
                context.Report("Ajout de la tâche…");
                var outcome = await tasks.ExecuteAsync(new TaskVoiceCommand.Add(arguments["text"].Trim()), cancellationToken: cancellation).ConfigureAwait(false);
                return outcome.Succeeded ? ActionResult.Ok(outcome.Sentence) : ActionResult.Failed(outcome.Sentence);
            })
        {
            Parameters = [new ActionParameter("text", "Tâche", ActionParameterKind.Text) { MaxLength = 500, Placeholder = "Préparer la réunion demain 9h #travail" }],
            Describe = arguments => $"Ajouter la tâche « {arguments["text"].Trim()} »",
        },
        new("tasks.today", "Annoncer mes tâches du jour", "Affiche dans la bulle les tâches d’aujourd’hui et celles en retard.", "",
            ExtensionPermission.TasksRead, async (_, _, cancellation) =>
            {
                if (assistant() is not { } tasks) return ActionResult.Failed("Pley Tasks n’est pas disponible.");
                var outcome = await tasks.ExecuteAsync(new TaskVoiceCommand.List(TaskListRequest.Today), cancellationToken: cancellation).ConfigureAwait(false);
                if (outcome.Succeeded && notice is not null) await notice(outcome.Sentence).ConfigureAwait(false);
                return outcome.Succeeded ? ActionResult.Ok() : ActionResult.Failed(outcome.Sentence);
            }),
        new("tasks.open", "Ouvrir Pley Tasks", "Ouvre le gestionnaire de tâches.", "",
            ExtensionPermission.PleyApp, async (_, _, _) =>
            {
                if (openManager is not null)
                {
                    await openManager().ConfigureAwait(false);
                    return ActionResult.Ok();
                }
                if (PleyTasksHub.Window is not { } window) return ActionResult.Failed("Pley Tasks n’est pas disponible.");
                window.Show();
                return ActionResult.Ok();
            }),
    ];
}
