//
//  CompanionManager.Memory.cs
//  PleyCompanion (Pley Memory, 0.14): spoken memory commands and the memories given with each question.
//
//  « Retiens que… », « oublie que… », « qu’est-ce que tu sais sur moi ? » are recognised on this PC (MemoryVoiceCommands)
//  and never sent to an AI provider. The memories that matter, and excerpts of the Obsidian notes that match, are added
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
        try
        {
            var outcome = memory.Execute(command);
            ShowAskCaption(outcome.Sentence, outcome.Succeeded ? 4 : 6);
            if (outcome.ShowWindow)
            {
                try { PleyMemoryHub.Window?.Show(); }
                catch (Exception error) { AppLog.Write($"memory: window failed ({error.GetType().Name})"); }
            }
        }
        catch (Exception error)
        {
            AppLog.Write($"memory: spoken command failed ({error.GetType().Name})");
            ShowAskCaption("La mémoire n’a pas pu être modifiée.", 6);
        }
        Overlay.ScheduleTransientHideIfNeeded();
        return true;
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
