//
//  CompanionManager.Memory.cs
//  PleyCompanion (Pley Memory, 0.14): spoken memory commands and the memories given with each question.
//
//  « Retiens que… », « oublie que… », « qu’est-ce que tu sais sur moi ? » are recognised on this PC (MemoryVoiceCommands)
//  and never sent to an AI provider, on every voice lane that transcribes here (Ctrl + Win, hands-free, a region of the
//  screen): the result is shown and, when the question was spoken, said in this PC's voice. The fast voice hears the
//  audio itself, so it gets the pley_memory tool (MemoryVoiceTool), which runs the same commands with the same rules. The memories that matter, and excerpts of the Obsidian notes that match, are added
//  to the instructions of a question only when the person switched Pley Memory and its use in answers on
//  (PleyMemoryService.PromptLines). Without Pley Memory (tests, tools) nothing changes.
//

using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyMemory;

namespace OpenClicky.Core.Companion;

public sealed partial class CompanionManager
{
    /// <summary>Runs a spoken memory command. False when the transcript is not one (it is then a question as usual).</summary>
    private bool TryMemoryCommand(string transcript)
    {
        if (PleyMemoryHub.Current is not { } memory || MemoryVoiceCommands.Parse(transcript) is not { } command) return false;
        AppLog.Write($"memory: spoken command {command.GetType().Name}");
        TurnLatency.Cancel();
        string sentence;
        try
        {
            var outcome = memory.Execute(command);
            sentence = outcome.Sentence;
            ShowAskCaption(outcome.Sentence, outcome.Succeeded ? 4 : 6);
            if (outcome.ShowWindow) ShowMemoryWindow();
        }
        catch (Exception error)
        {
            AppLog.Write($"memory: spoken command failed ({error.GetType().Name})");
            sentence = "La mémoire n’a pas pu être modifiée.";
            ShowAskCaption(sentence, 6);
        }
        // Spoken, it is answered aloud like any question (hands-free listens again once the voice ends); typed, it is only shown.
        if (!lastQuestionWasTyped) SpeakWithSystemVoice(sentence);
        else VoiceState = CompanionVoiceState.Idle;
        Overlay.ScheduleTransientHideIfNeeded();
        return true;
    }

    private static void ShowMemoryWindow()
    {
        try { PleyMemoryHub.Window?.Show(); }
        catch (Exception error) { AppLog.Write($"memory: window failed ({error.GetType().Name})"); }
    }

    /// <summary>The fast voice's memory tool, offered whenever Pley Memory is part of the app (off, it says so).</summary>
    private static IReadOnlyList<System.Text.Json.Nodes.JsonObject> MemoryToolDefinitions() =>
        PleyMemoryHub.Current is null ? [] : [MemoryVoiceTool.Definition()];

    /// <summary>Runs a pley_memory call from the fast voice; null for any other tool. Quick: called on the receive loop.</summary>
    private string? TryMemoryTool(string toolName, System.Text.Json.Nodes.JsonObject arguments)
    {
        if (toolName != MemoryVoiceTool.Name) return null;
        if (PleyMemoryHub.Current is not { } memory) return MemoryVoiceTool.NotACommand;
        if (MemoryVoiceTool.Command(arguments) is not { } command)
        {
            AppLog.Write("memory: fast voice tool without a command");
            return MemoryVoiceTool.NotACommand;
        }
        AppLog.Write($"memory: fast voice command {command.GetType().Name}");
        try
        {
            var outcome = memory.Execute(command);
            services.MainThread.Post(() =>
            {
                ShowAskCaption(outcome.Sentence, outcome.Succeeded ? 4 : 6);
                if (outcome.ShowWindow) ShowMemoryWindow();
                Overlay.ScheduleTransientHideIfNeeded();
            });
            return MemoryVoiceTool.Output(outcome);
        }
        catch (Exception error)
        {
            AppLog.Write($"memory: fast voice command failed ({error.GetType().Name})");
            return MemoryVoiceTool.Output(new MemoryCommandOutcome("La mémoire n’a pas pu être modifiée.", false));
        }
    }

    /// <summary>The memory lines for a question's instructions ("" without Pley Memory, or when it is off).</summary>
    private static string MemoryPromptLines(string? question)
    {
        if (PleyMemoryHub.Current is not { } memory) return "";
        try { return memory.PromptLines(question); }
        catch (Exception error)
        {
            AppLog.Write($"memory: prompt lines failed ({error.GetType().Name})");
            return "";
        }
    }
}
