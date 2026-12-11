//
//  CompanionManager.OnboardingAi.cs
//  PleyCompanion (mission E, 4 December 2026: AI step of the welcome tour)
//
//  The welcome tour's AI trial succeeds only when the assistant really answered a question. Every lane that answers
//  (ask lane, fast voice, agent, drawing) goes through RememberExchange, which raises AssistantAnswered here. Nothing
//  is logged: the question and the answer stay in memory, for whoever listens (the tour's trial while it is shown).
//

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding.Ai;

namespace OpenClicky.Core.Companion;

public sealed partial class CompanionManager
{
    /// <summary>The assistant answered a question (raised on the answering thread). Only a real answer raises it.</summary>
    public event Action<OnboardingAiAnswer>? AssistantAnswered;

    /// <summary>Called by RememberExchange. A listener's failure never breaks the answer.</summary>
    private void NoteAssistantAnswered(string question, string answer)
    {
        if (AssistantAnswered is not { } listeners) return;
        try
        {
            listeners(new OnboardingAiAnswer(lastQuestionWasTyped, question, answer, DateTimeOffset.Now));
        }
        catch (Exception error)
        {
            AppLog.Write($"onboarding ai: answer listener failed ({error.GetType().Name})");
        }
    }
}
