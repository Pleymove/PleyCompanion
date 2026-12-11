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
                if (credentials.Key(source) is not { } key || model is null) throw Missing(source, "ajoutez sa clé dans Paramètres › Fournisseurs IA.");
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
            case AnswerSource.PleyLocal:
                // The engine and the model PleyCompanion installed, started on demand on 127.0.0.1 (LocalLlm).
                if (LocalLlm.PleyLocalRuntime.Supervisor is not { } supervisor || !credentials.PleyLocalReady)
                    throw Missing(source, "installez votre assistant gratuit dans Paramètres › Fournisseurs IA.");
                return new LocalLlm.PleyLocalAnswerProvider(supervisor);
            case AnswerSource.Gemini:
                if (credentials.GeminiKey is not { } geminiKey || model is null) throw Missing(source, "ajoutez sa clé dans Paramètres › Fournisseurs IA.");
                return new GeminiAnswerProvider(geminiKey, model);
            case AnswerSource.ClaudeCodePlan:
                // Retired in 0.15: Anthropic's terms do not let a third-party app route its requests through a Claude
                // plan (ProviderCatalog.ClaudeCodeRetiredNote). The router never picks it; this says why if anything asks.
                throw Missing(source, ProviderCatalog.ClaudeCodeRetiredNote);
            case AnswerSource.CodexPlan:
                var codexPath = await (locateCodex ?? PlanCLIs.CodexPathAsync)().ConfigureAwait(false);
                if (codexPath is null) throw Missing(source, "Codex n’est pas installé sur ce PC.");
                // Codex App Server (streamed, signed-in state checked); `codex exec` only for a Codex too old to have it,
                // and only when `codex login status` says ChatGPT (an API key would bill by use).
                return new CodexAppServerAnswerProvider(CodexAppServerSessions.ForExecutable(codexPath, AppVersion), model,
                    legacyProvider: async legacyCancellation =>
                    {
                        var signIn = await PlanCLIs.CodexSignInAsync(codexPath, cancellationToken: legacyCancellation).ConfigureAwait(false);
                        return signIn switch
                        {
                            CodexSignIn.ChatGpt => new CodexAnswerProvider(codexPath, model),
                            CodexSignIn.SignedOut => throw Missing(source, CodexAppServerAnswerProvider.SignedOutSentence),
                            _ => throw Missing(source, CodexAppServerAnswerProvider.ApiKeySentence),
                        };
                    });
            default:
                // ClaudeAPI answers these itself (Anthropic, the account); the router never hands them over.
                throw Missing(source, "cette source répond par l’ancien serveur OpenClicky, que PleyCompanion n’utilise pas.");
        }
    }

    /// <summary>This app's version, sent to Codex App Server as the client's (`clientInfo.version`).</summary>
    public static string AppVersion =>
        typeof(AnswerProviderFactory).Assembly.GetName().Version is { } version ? $"{version.Major}.{version.Minor}.{version.Build}" : "0.0.0";

    private static AnswerProviderException Missing(AnswerSource source, string sentence) => new(source, 0, sentence);
}
