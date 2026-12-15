//
//  CompanionManager.PleyLocal.cs
//  PleyCompanion (Pley Local): the ask lane when the free assistant on this PC answers.
//
//  A small model on the processor is not Claude: the Pley Local bench (docs/etudes/pley-local.md) measured what it needs.
//  It gets the compact prompt (the same for every question, so llama-server keeps it in cache), one screenshot (the
//  cursor's, or the marked one) with the list of the elements that Windows accessibility and the OCR read on it, and the
//  instructions that change from one question to the next (memories, text to rewrite, screen withheld) inside the
//  question. While the person speaks, the server starts and reads the prompt and the tools once (PleyLocalWarmup).
//

using OpenClicky.Core.Actions;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.LocalLlm;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Providers;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.Companion;

public sealed partial class CompanionManager
{
    /// <summary>What the ask lane sends to the local model instead of the cloud request.</summary>
    private sealed record LocalAskRequest(IReadOnlyList<(byte[] Data, string Label)> Images, string SystemPrompt, string UserPrompt);

    /// <summary>
    /// Called when the talk key goes down: when Pley Local answers, its server starts (if it was asleep) and reads the
    /// prompt and the tools while the person speaks. Nothing they say or show is sent.
    /// </summary>
    private void PrepareLocalAnswer()
    {
        try
        {
            if (PleyLocalRuntime.Supervisor is not { } supervisor) return;
            var route = ProviderRouter.Route(ProviderCapability.Claude, ProviderRouter.CurrentCredentials());
            if (!LocalAskTurn.AnswersLocally(route.AnsweringSource)) return;
            var offersQuickActions = AskLanePrompts.OffersQuickActionsToAskLane(agentLaneRuns: false, route.AnsweringSource);
            var tools = AskLanePrompts.AskTools(offersQuickActions, hasWritingTarget: false, DesktopAction.AnthropicToolDefinitions())
                .Concat(WrittenAnswerToolDefinitions())
                .Concat(TaskAnthropicToolDefinitions())
                .Select(ClaudeAPI.AnswerTool)
                .OfType<AnswerRequest.Tool>();
            _ = PleyLocalWarmup.PrepareAsync(supervisor, new AnswerRequest([], LocalAskTurn.SystemPrompt, [], "", tools), log: AppLog.Write);
        }
        catch (Exception error)
        {
            AppLog.Write($"pley local: preparation skipped ({error.GetType().Name})");
        }
    }

    /// <summary>
    /// The local model's request: the compact prompt, one screenshot with its element list (read within
    /// LocalAskTurn.ElementsBudget, else sent without it), and this question's own instructions inside the question.
    /// </summary>
    private async Task<LocalAskRequest> LocalAskRequestAsync(string askUserPrompt, string memoryPromptLines, bool hasWritingTarget,
                                                             ScreenWithheldReason? screenWithheld, CompanionScreenCapture? capture,
                                                             bool spoken, CancellationToken cancellationToken)
    {
        var instructions = string.Concat(
            spoken || hasWritingTarget ? "" : LocalAskTurn.WrittenAnswerInstruction,
            hasWritingTarget ? WriteInPlace.PromptInstruction : "",
            screenWithheld is { } reason ? NoScreenPromptLines(reason) : "",
            memoryPromptLines);
        if (capture is null || screenWithheld is not null)
            return new LocalAskRequest([], LocalAskTurn.SystemPrompt, LocalAskTurn.UserPrompt(askUserPrompt, null, instructions));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var textRecognizer = services.TextRecognizer;
        var focusedElements = services.FocusedElements;
        var elements = await LocalAskTurn.ReadElementsAsync(
            token => ScreenElementFinder.ReadControlsAsync(focusedElements, capture, token),
            token => ScreenElementFinder.ReadTextAsync(textRecognizer, capture, token),
            capture.ScreenshotWidthInPixels, capture.ScreenshotHeightInPixels, cancellationToken: cancellationToken);
        // Counts only: the element names are screen content and never go to the log.
        AppLog.Write($"pley local: screen elements {(elements is null ? "none" : elements.Count(character => character == '\n') + " listed")} in {watch.Elapsed.TotalSeconds:0.0} s");
        return new LocalAskRequest([ImageLabeledWithItsPixelSize(capture)], LocalAskTurn.SystemPrompt,
            LocalAskTurn.UserPrompt(askUserPrompt, elements, instructions));
    }
}
