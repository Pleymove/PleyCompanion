// Ports the AnswerSource enum of AnswerProvider.swift: the services that can answer a question,
// as the router and Settings name them. It lives here because ProviderRouter decides on it; the
// providers themselves (OpenClicky.Core.Answers) use this type.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Providers;

public enum AnswerSource
{
    Anthropic,
    OpenAI,
    OpenRouter,
    Gemini,
    Groq,
    Mistral,
    Xai,
    /// <summary>Models on this PC or the person's own server (OpenAI-compatible, no key needed): Ollama, LM Studio,
    /// and any other endpoint the person sets up.</summary>
    Ollama,
    [RawValue("lmStudio")] LMStudio,
    [RawValue("customOpenAI")] CustomOpenAI,
    /// <summary>Pley Local, the assistant PleyCompanion ran itself with llama.cpp (0.14.0-beta.6 only), retired on 4 December
    /// 2026. Kept so that a shell.json naming it reads as « retired, choose another », never as automatic (PleyLocalRetirement).</summary>
    [RawValue("pleyLocal")] PleyLocal,
    ClaudeCodePlan,
    CodexPlan,
    OpenClickyAccount,
}

public static class AnswerSources
{
    public static IReadOnlyList<AnswerSource> AllCases { get; } = Enum.GetValues<AnswerSource>();

    /// <summary>shell.json's `answerSource` value: "anthropic", "openAI", … "openClickyAccount".</summary>
    public static string Id(this AnswerSource source) => source.RawValue();

    /// <summary>Swift's `AnswerSource(rawValue:)`.</summary>
    public static AnswerSource? FromRawValue(string? raw) => RawValues.FromRawValue<AnswerSource>(raw);

    /// <summary>The few words the island shows next to "speaking".</summary>
    public static string ShortName(this AnswerSource source) => source switch
    {
        AnswerSource.Anthropic => "Claude",
        AnswerSource.OpenAI => "OpenAI",
        AnswerSource.OpenRouter => "OpenRouter",
        AnswerSource.Gemini => "Gemini",
        AnswerSource.Groq => "Groq",
        AnswerSource.Mistral => "Mistral",
        AnswerSource.Xai => "Grok",
        AnswerSource.Ollama => "Ollama",
        AnswerSource.LMStudio => "LM Studio",
        AnswerSource.CustomOpenAI => "votre serveur",
        AnswerSource.PleyLocal => "Pley Local",
        AnswerSource.ClaudeCodePlan => "Claude Code",
        AnswerSource.CodexPlan => "Codex",
        AnswerSource.OpenClickyAccount => "crédits gratuits",
        _ => source.ToString(),
    };

    public static string DisplayName(this AnswerSource source) => source switch
    {
        AnswerSource.Anthropic => "Claude (clé Anthropic)",
        AnswerSource.OpenAI => "OpenAI",
        AnswerSource.OpenRouter => "OpenRouter",
        AnswerSource.Gemini => "Google Gemini",
        AnswerSource.Groq => "Groq",
        AnswerSource.Mistral => "Mistral",
        AnswerSource.Xai => "xAI (Grok)",
        AnswerSource.Ollama => "Ollama (sur ce PC)",
        AnswerSource.LMStudio => "LM Studio (sur ce PC)",
        AnswerSource.CustomOpenAI => "Votre serveur compatible OpenAI",
        AnswerSource.PleyLocal => "Pley Local",
        AnswerSource.ClaudeCodePlan => "Claude Code (votre abonnement Claude)",
        AnswerSource.CodexPlan => "Codex (votre abonnement ChatGPT)",
        AnswerSource.OpenClickyAccount => "Crédits gratuits d’OpenClicky",
        _ => source.ToString(),
    };

    /// <summary>The model asked when shell.json's `answerModels` names none. Each one sees images.</summary>
    public static string? DefaultModel(this AnswerSource source) => source switch
    {
        AnswerSource.Anthropic => null, // ClaudeAPI's own model (Settings → Clicky → Model)
        AnswerSource.OpenAI => "gpt-4.1",
        AnswerSource.OpenRouter => "anthropic/claude-sonnet-4.6",
        AnswerSource.Gemini => "gemini-3.8-flash",
        AnswerSource.Groq => "meta-llama/llama-4-scout-17b-16e-instruct",
        AnswerSource.Mistral => "mistral-medium-latest",
        AnswerSource.Xai => "grok-4",
        _ => null, // the CLI's or backend's own; a local source's is the first model it serves (LocalModels)
    };

    /// <summary>Sources reached at a URL the person sets (no fixed vendor host), answering in OpenAI's format.</summary>
    public static bool IsSelfHosted(this AnswerSource source) =>
        source is AnswerSource.Ollama or AnswerSource.LMStudio or AnswerSource.CustomOpenAI;

    /// <summary>Where a self-hosted source listens when the person turns it on without changing the address.</summary>
    public static string? DefaultBaseUrl(this AnswerSource source) => source switch
    {
        AnswerSource.Ollama => "http://localhost:11434",
        AnswerSource.LMStudio => "http://localhost:1234",
        _ => null,
    };

    /// <summary>The OpenAI-compatible chat completions endpoint, for the sources that speak it.</summary>
    public static Uri? ChatCompletionsUrl(this AnswerSource source) => source switch
    {
        AnswerSource.OpenAI => new Uri("https://api.openai.com/v1/chat/completions"),
        AnswerSource.OpenRouter => new Uri("https://openrouter.ai/api/v1/chat/completions"),
        AnswerSource.Groq => new Uri("https://api.groq.com/openai/v1/chat/completions"),
        AnswerSource.Mistral => new Uri("https://api.mistral.ai/v1/chat/completions"),
        AnswerSource.Xai => new Uri("https://api.x.ai/v1/chat/completions"),
        _ => null,
    };
}
