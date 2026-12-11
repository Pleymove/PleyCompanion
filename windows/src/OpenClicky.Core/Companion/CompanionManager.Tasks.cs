//
//  CompanionManager.Tasks.cs
//  PleyCompanion (Pley Tasks, 0.14): spoken and typed task commands, the pley_tasks tool and the tasks given with a
//  question about the day.
//
//  « Ajoute une tâche… », « qu’ai-je à faire aujourd’hui ? », « termine cette tâche », « reporte-la à demain »,
//  « rappelle-moi de… », « transforme ta réponse en tâches » are recognised on this PC (TaskVoiceCommands) and never
//  sent to an AI provider, on every voice lane that transcribes here and in the typed assistant. The fast voice and
//  Claude's answers get the pley_tasks tool (TaskAssistantTool), which runs the same changes with the same rules: one
//  change at once, several only after the person's « oui ». A question about tasks or the day gets the tasks due soon as
//  data (TaskPrompt), only while a base is connected. Without Pley Tasks (tests, tools) nothing changes.
//

using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskAssistant;

namespace OpenClicky.Core.Companion;

public sealed partial class CompanionManager
{
    /// <summary>The longest the fast voice waits for a task change before answering that it is under way.</summary>
    private static readonly TimeSpan TaskToolPatience = TimeSpan.FromSeconds(4);

    /// <summary>Runs a spoken or typed task command. False when the transcript is not one (it is then a question as usual).</summary>
    private bool TryTaskCommand(string transcript)
    {
        if (TaskAssistantHub.Current is not { } tasks) return false;
        if (TaskVoiceCommands.Parse(transcript, DateTime.Now) is not { } command || !tasks.Claims(command)) return false;
        AppLog.Write($"tasks: spoken command {command.GetType().Name}");
        TurnLatency.Cancel();
        var typed = lastQuestionWasTyped;
        VoiceState = CompanionVoiceState.Processing;
        var lastAnswer = lastAnswerForNotes?.Answer;
        _ = RunTaskCommandAsync(tasks, command, lastAnswer, typed);
        return true;
    }

    private async Task RunTaskCommandAsync(TaskAssistant.TaskAssistant tasks, TaskVoiceCommand command, string? lastAnswer, bool typed)
    {
        TaskCommandOutcome outcome;
        try { outcome = await tasks.ExecuteAsync(command, lastAnswer).ConfigureAwait(false); }
        catch (Exception error)
        {
            AppLog.Write($"tasks: spoken command failed ({error.GetType().Name})");
            outcome = new TaskCommandOutcome("Les tâches n’ont pas pu être modifiées.", false);
        }
        services.MainThread.Post(() => PresentTaskOutcome(outcome, typed));
    }

    /// <summary>Shows (and, for a spoken question, says) a task outcome; opens the window it asks for. On the UI thread.</summary>
    private void PresentTaskOutcome(TaskCommandOutcome outcome, bool typed)
    {
        ShowAskCaption(outcome.Sentence, outcome.Proposal is not null ? 10 : outcome.Succeeded ? 5 : 7);
        try
        {
            if (outcome.Proposal is { } proposal) TaskAssistantHub.ShowProposal?.Invoke(proposal);
            if (PleyTasksHub.Window is { } window)
            {
                switch (outcome.Open)
                {
                    case TaskWindowRequest.Manager: window.Show(); break;
                    case TaskWindowRequest.ConnectBase: window.ShowConnectBase(); break;
                    case TaskWindowRequest.Task when outcome.TaskId is { } id: window.ShowTask(id); break;
                }
            }
        }
        catch (Exception error) { AppLog.Write($"tasks: window failed ({error.GetType().Name})"); }
        // Spoken, it is answered aloud like any question (hands-free listens again once the voice ends); typed, it is only shown.
        if (!typed) SpeakWithSystemVoice(outcome.Sentence);
        else VoiceState = CompanionVoiceState.Idle;
        Overlay.ScheduleTransientHideIfNeeded();
    }

    /// <summary>pley_tasks for the fast voice, while a base is connected.</summary>
    private static IReadOnlyList<System.Text.Json.Nodes.JsonObject> TaskToolDefinitions() =>
        TaskAssistantHub.Current?.Snapshot is { Connection.IsConnected: true } ? [TaskAssistantTool.Definition()] : [];

    /// <summary>pley_tasks for Claude's answers, while a base is connected.</summary>
    private static IReadOnlyList<System.Text.Json.Nodes.JsonObject> TaskAnthropicToolDefinitions() =>
        TaskAssistantHub.Current?.Snapshot is { Connection.IsConnected: true } ? [TaskAssistantTool.AnthropicDefinition()] : [];

    /// <summary>Runs a pley_tasks call from the fast voice; null for any other tool. Answers within a few seconds.</summary>
    private async Task<string?> TryTaskToolAsync(string toolName, System.Text.Json.Nodes.JsonObject arguments)
    {
        if (toolName != TaskAssistantTool.Name) return null;
        if (TaskAssistantHub.Current is not { } tasks) return TaskAssistantTool.NotACommand;
        AppLog.Write("tasks: fast voice tool");
        var running = RunTaskToolAsync(tasks, arguments);
        if (await Task.WhenAny(running, Task.Delay(TaskToolPatience)).ConfigureAwait(false) != running)
        {
            _ = running.ContinueWith(done => { if (done.IsCompletedSuccessfully) services.MainThread.Post(() => ShowAskCaption(done.Result.Sentence, 5)); },
                TaskScheduler.Default);
            return "The change is still being written to the user's vault. Say only that it is under way.";
        }
        var outcome = await running.ConfigureAwait(false);
        services.MainThread.Post(() =>
        {
            ShowAskCaption(outcome.Sentence, outcome.Proposal is not null ? 10 : 5);
            if (outcome.Proposal is { } proposal) TaskAssistantHub.ShowProposal?.Invoke(proposal);
            Overlay.ScheduleTransientHideIfNeeded();
        });
        return TaskAssistantTool.Output(outcome);
    }

    /// <summary>Runs a pley_tasks call from Claude's answer: the sentence it returns is said after the answer.</summary>
    private async Task<string> RunTaskToolForAskLaneAsync(IReadOnlyDictionary<string, string> arguments)
    {
        if (TaskAssistantHub.Current is not { } tasks) return "";
        AppLog.Write("tasks: ask lane tool");
        var outcome = await RunTaskToolAsync(tasks, TaskAssistantTool.Arguments(arguments)).ConfigureAwait(false);
        if (outcome.Proposal is { } proposal) services.MainThread.Post(() => TaskAssistantHub.ShowProposal?.Invoke(proposal));
        return outcome.Sentence == TaskAssistantTool.NotACommand ? "" : outcome.Sentence;
    }

    private async Task<TaskCommandOutcome> RunTaskToolAsync(TaskAssistant.TaskAssistant tasks, System.Text.Json.Nodes.JsonObject arguments)
    {
        try { return await TaskAssistantTool.RunAsync(tasks, arguments, DateTimeOffset.Now, lastAnswerForNotes?.Answer).ConfigureAwait(false); }
        catch (Exception error)
        {
            AppLog.Write($"tasks: tool failed ({error.GetType().Name})");
            return new TaskCommandOutcome("Les tâches n’ont pas pu être modifiées.", false);
        }
    }

    /// <summary>The tasks for a question about them or the day ("" otherwise, without a base, or when sharing is off).</summary>
    private string TaskPromptLines(string question)
    {
        if (TaskAssistantHub.Current?.Snapshot is not { } snapshot || !TaskPrompt.IsShared(preferences)) return "";
        try { return TaskPrompt.Lines(snapshot, question, DateTime.Now); }
        catch (Exception error)
        {
            AppLog.Write($"tasks: prompt lines failed ({error.GetType().Name})");
            return "";
        }
    }
}
