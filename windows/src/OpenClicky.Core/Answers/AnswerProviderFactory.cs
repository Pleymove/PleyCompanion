// Port of macos/OpenClicky/OpenClicky/AnswerProviderFactory.swift
//
// The provider for a source ProviderRouter picked: the key it needs from the credentials, the
// model (shell.json `answerModels`, else the source's default), and for the two plans the CLI's
// path on this PC.

using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Answers;

public static class AnswerProviderFactory
{
    /// <param name="locateClaudeCode">Finds `claude` (PlanCLIs.ClaudeCodePathAsync by default).</param>
    /// <param name="locateCodex">Finds `codex` (PlanCLIs.CodexPathAsync by default).</param>
    public static async Task<IAnswerProvider> MakeAsync(AnswerSource source, ProviderCredentials credentials,
                                                        IReadOnlyDictionary<string, string> modelOverrides,
                                                        Func<Task<string?>>? locateClaudeCode = null,
                                                        Func<Task<string?>>? locateCodex = null,
                                                        CancellationToken cancellationToken = default)
    {
        var model = modelOverrides.TryGetValue(source.Id(), out var overriddenModel) && !string.IsNullOrEmpty(overriddenModel)
            ? overriddenModel
            : source.DefaultModel();
        switch (source)
        {
            case AnswerSource.OpenAI or AnswerSource.OpenRouter or AnswerSource.Groq or AnswerSource.Mistral or AnswerSource.Xai:
                if (credentials.Key(source) is not { } key || model is null) throw Missing(source, "ajoutez sa clé dans Paramètres › Clés API.");
                return new OpenAIChatAnswerProvider(source, key, model);
            case AnswerSource.Ollama or AnswerSource.LMStudio or AnswerSource.CustomOpenAI:
            {
                if (credentials.SelfHostedUrl(source) is not { } baseUrl) throw Missing(source, "activez-le dans les paramètres des modèles locaux.");
                var apiKey = credentials.Key(source) ?? "";
                // No model picked: the first one it serves that sees images (a question carries a screenshot).
                if (model is null)
                {
                    try
                    {
                        model = LocalModels.DefaultModel(await LocalModels.ListAsync(baseUrl, apiKey, cancellationToken: cancellationToken).ConfigureAwait(false));
                    }
                    catch (LocalModelsException unreachable)
                    {
                        throw Missing(source, unreachable.Message);
                    }
                }
                return new OpenAIChatAnswerProvider(source, apiKey, model!, chatCompletionsUrl: new Uri($"{baseUrl}/v1/chat/completions"));
            }
            case AnswerSource.Gemini:
                if (credentials.GeminiKey is not { } geminiKey || model is null) throw Missing(source, "ajoutez sa clé dans Paramètres › Clés API.");
                return new GeminiAnswerProvider(geminiKey, model);
            case AnswerSource.ClaudeCodePlan:
                var claudePath = await (locateClaudeCode ?? (() => PlanCLIs.ClaudeCodePathAsync(cancellationToken: cancellationToken)))().ConfigureAwait(false);
                if (claudePath is null) throw Missing(source, "l’application Claude Code (claude) n’est pas installée sur ce PC.");
                return new ClaudeCodeAnswerProvider(claudePath, model);
            case AnswerSource.CodexPlan:
                var codexPath = await (locateCodex ?? PlanCLIs.CodexPathAsync)().ConfigureAwait(false);
                if (codexPath is null) throw Missing(source, "Codex n’est pas installé sur ce PC.");
                return new CodexAnswerProvider(codexPath, model);
            default:
                // ClaudeAPI answers these itself (Anthropic, the account); the router never hands them over.
                throw Missing(source, "cette source répond par l’ancien serveur OpenClicky, que PleyCompanion n’utilise pas.");
        }
    }

    private static AnswerProviderException Missing(AnswerSource source, string sentence) => new(source, 0, sentence);
}
