// What each answer source is, for the « Fournisseurs IA » page and the router: how it is paid for (a plan the person
// already has, an API billed by use, a model on this PC, their own server), how it signs in, what it can do, and
// whether PleyCompanion may offer it at all.
//
// The capabilities here are what the integration is built to do. Whether a given key, account and model really
// does it is only known after a real test (ProviderConnectionTest), whose result the page shows next to these.

namespace OpenClicky.Core.Providers;

/// <summary>How a source is paid for.</summary>
public enum ProviderBilling
{
    /// <summary>A plan the person already pays for elsewhere (ChatGPT through Codex).</summary>
    Subscription,
    /// <summary>An API billed by use on the person's own key.</summary>
    PayPerUse,
    /// <summary>A model on this PC (Ollama, LM Studio): free, offline.</summary>
    Local,
    /// <summary>The person's own server, OpenAI-compatible: billed by whoever runs it, if anyone.</summary>
    SelfHosted,
}

/// <summary>Whether PleyCompanion offers a source.</summary>
public enum ProviderAvailability
{
    Available,
    /// <summary>Offered, never picked automatically, with a warning.</summary>
    Experimental,
    /// <summary>No longer offered: it never answers, and an old setting that asked for it is ignored with a notice.</summary>
    Retired,
}

/// <summary>How the integration carries a capability.</summary>
public enum CapabilitySupport
{
    /// <summary>The vendor's own mechanism (streamed deltas, function calls, image input).</summary>
    Native,
    /// <summary>Done another way: quick actions asked for as [ACTION: …] lines (PlanToolProtocol).</summary>
    Emulated,
    /// <summary>Depends on the model picked (a local model may not see images or take tools).</summary>
    DependsOnModel,
    None,
}

public sealed record ProviderDescriptor(
    AnswerSource Source,
    ProviderBilling Billing,
    ProviderAvailability Availability,
    /// <summary>How the person signs in, in a few words.</summary>
    string Authentication,
    CapabilitySupport Vision,
    CapabilitySupport Streaming,
    CapabilitySupport Tools,
    /// <summary>Where to get a key, the app, or the instructions.</summary>
    string? SetupUrl,
    /// <summary>Why it is experimental or retired; null when it is simply available.</summary>
    string? AvailabilityNote = null);

public static class ProviderCatalog
{
    /// <summary>
    /// Why the Claude Code plan is retired (3 December 2026). Anthropic's Claude Code legal and compliance page:
    /// "Anthropic does not permit third-party developers to offer Claude.ai login into their own applications, or to
    /// route requests through Free, Pro, Max, or Ultra plan credentials on behalf of their users." and "Developers
    /// building products or services that interact with Claude's capabilities, including those using the Agent SDK,
    /// should use API key authentication". PleyCompanion is shared with other people, so it uses Claude through the
    /// Anthropic API only.
    /// </summary>
    public const string ClaudeCodeRetiredNote =
        "Retiré : les conditions d’Anthropic n’autorisent pas une application tierce à faire passer ses requêtes par un abonnement Claude (Pro, Max). Utilisez une clé API Anthropic.";

    public const string AnthropicKeyUrl = "https://console.anthropic.com/settings/keys";
    public const string CodexInstallUrl = "https://developers.openai.com/codex/cli";

    public static ProviderDescriptor Descriptor(AnswerSource source) => source switch
    {
        AnswerSource.Anthropic => new(source, ProviderBilling.PayPerUse, ProviderAvailability.Available, "Clé API Anthropic",
            CapabilitySupport.Native, CapabilitySupport.Native, CapabilitySupport.Native, AnthropicKeyUrl),
        AnswerSource.OpenAI => new(source, ProviderBilling.PayPerUse, ProviderAvailability.Available, "Clé API OpenAI",
            CapabilitySupport.Native, CapabilitySupport.Native, CapabilitySupport.Native, "https://platform.openai.com/api-keys"),
        AnswerSource.OpenRouter => new(source, ProviderBilling.PayPerUse, ProviderAvailability.Available, "Clé API OpenRouter",
            CapabilitySupport.DependsOnModel, CapabilitySupport.Native, CapabilitySupport.DependsOnModel, "https://openrouter.ai/keys"),
        AnswerSource.Gemini => new(source, ProviderBilling.PayPerUse, ProviderAvailability.Available, "Clé API Google AI Studio",
            CapabilitySupport.Native, CapabilitySupport.Native, CapabilitySupport.Native, "https://aistudio.google.com/apikey"),
        AnswerSource.Groq => new(source, ProviderBilling.PayPerUse, ProviderAvailability.Available, "Clé API Groq",
            CapabilitySupport.DependsOnModel, CapabilitySupport.Native, CapabilitySupport.DependsOnModel, "https://console.groq.com/keys"),
        AnswerSource.Mistral => new(source, ProviderBilling.PayPerUse, ProviderAvailability.Available, "Clé API Mistral",
            CapabilitySupport.DependsOnModel, CapabilitySupport.Native, CapabilitySupport.Native, "https://console.mistral.ai/api-keys"),
        AnswerSource.Xai => new(source, ProviderBilling.PayPerUse, ProviderAvailability.Available, "Clé API xAI",
            CapabilitySupport.DependsOnModel, CapabilitySupport.Native, CapabilitySupport.Native, "https://console.x.ai"),
        AnswerSource.Ollama => new(source, ProviderBilling.Local, ProviderAvailability.Available, "Aucune (sur ce PC)",
            CapabilitySupport.DependsOnModel, CapabilitySupport.Native, CapabilitySupport.DependsOnModel, "https://ollama.com/download"),
        AnswerSource.LMStudio => new(source, ProviderBilling.Local, ProviderAvailability.Available, "Aucune (sur ce PC)",
            CapabilitySupport.DependsOnModel, CapabilitySupport.Native, CapabilitySupport.DependsOnModel, "https://lmstudio.ai"),
        AnswerSource.CustomOpenAI => new(source, ProviderBilling.SelfHosted, ProviderAvailability.Available, "Adresse du serveur, clé facultative",
            CapabilitySupport.DependsOnModel, CapabilitySupport.Native, CapabilitySupport.DependsOnModel, null),
        AnswerSource.CodexPlan => new(source, ProviderBilling.Subscription, ProviderAvailability.Available, "Connexion ChatGPT officielle, par Codex",
            CapabilitySupport.Native, CapabilitySupport.Native, CapabilitySupport.Emulated, CodexInstallUrl),
        AnswerSource.ClaudeCodePlan => new(source, ProviderBilling.Subscription, ProviderAvailability.Retired, "Abonnement Claude par Claude Code",
            CapabilitySupport.Native, CapabilitySupport.Native, CapabilitySupport.Emulated, AnthropicKeyUrl, ClaudeCodeRetiredNote),
        // The old OpenClicky credits: only reachable when a build turns hosted accounts on (OpenClickyConfiguration.
        // HostedAccountsEnabled, off in PleyCompanion), so it is never offered on the page.
        _ => new(source, ProviderBilling.PayPerUse, ProviderAvailability.Available, "Compte OpenClicky (service hérité)",
            CapabilitySupport.Native, CapabilitySupport.Native, CapabilitySupport.Native, null,
            "Service hérité d’OpenClicky, désactivé dans PleyCompanion."),
    };

    public static bool IsRetired(this AnswerSource source) => Descriptor(source).Availability == ProviderAvailability.Retired;

    /// <summary>The sources the « Fournisseurs IA » page offers, in the order it lists them.</summary>
    public static IReadOnlyList<AnswerSource> Offered { get; } =
    [
        AnswerSource.Anthropic, AnswerSource.OpenAI, AnswerSource.Gemini, AnswerSource.Mistral, AnswerSource.OpenRouter,
        AnswerSource.Groq, AnswerSource.Xai, AnswerSource.CodexPlan, AnswerSource.Ollama, AnswerSource.LMStudio, AnswerSource.CustomOpenAI,
    ];

    /// <summary>The badge next to a source: what using it costs.</summary>
    public static string BillingLabel(ProviderBilling billing) => billing switch
    {
        ProviderBilling.Subscription => "Abonnement existant",
        ProviderBilling.PayPerUse => "API facturée à l’usage",
        ProviderBilling.Local => "Modèle local gratuit",
        _ => "Votre serveur",
    };

    public static string BillingLabel(this AnswerSource source) => BillingLabel(Descriptor(source).Billing);

    /// <summary>Whether using this source can cost money per question (an API key billed by use, or a server of unknown billing).</summary>
    public static bool MayBillPerUse(this AnswerSource source) => Descriptor(source).Billing is ProviderBilling.PayPerUse or ProviderBilling.SelfHosted;

    public static string SupportLabel(CapabilitySupport support) => support switch
    {
        CapabilitySupport.Native => "oui",
        CapabilitySupport.Emulated => "oui, par actions rapides",
        CapabilitySupport.DependsOnModel => "selon le modèle",
        _ => "non",
    };
}
