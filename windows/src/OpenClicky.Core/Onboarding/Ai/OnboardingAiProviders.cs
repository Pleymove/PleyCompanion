// Étape 5 de l’accueil, « Une IA qui vous accompagne » (mission E, 4 décembre 2026) : les fournisseurs que l’accueil
// propose de connecter sans passer par les paramètres.
//
// Trois façons de se connecter, comme sur la page Fournisseurs IA :
// - l’abonnement ChatGPT, par la connexion officielle d’OpenAI dans le navigateur (Codex App Server) ;
// - une clé d’API (Anthropic, OpenRouter, OpenAI, Gemini, Mistral, Groq, xAI), facturée à l’usage par le fournisseur ;
// - un serveur compatible OpenAI dont la personne donne l’adresse : Ollama, LM Studio ou son propre serveur.
// Pierre (4 décembre 2026) : l’accueil met en avant ChatGPT et les fournisseurs API classiques ; Ollama, LM Studio et
// les serveurs personnalisés restent accessibles dans une section « Fournisseurs avancés » repliée, comme sur la page
// Fournisseurs IA. Le LLM local intégré a été retiré (mission A) et Claude Code reste masqué (ProviderCatalog) :
// l’accueil ne les propose jamais.

using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;

namespace OpenClicky.Core.Onboarding.Ai;

/// <summary>Comment une option se connecte.</summary>
public enum OnboardingAiConnection
{
    /// <summary>Connexion ChatGPT officielle, dans le navigateur, par Codex.</summary>
    ChatGptPlan,
    /// <summary>Une clé d’API collée par la personne.</summary>
    ApiKey,
    /// <summary>L’adresse d’un serveur compatible OpenAI, et une clé facultative.</summary>
    Endpoint,
}

/// <summary>Un fournisseur tel que l’accueil le présente.</summary>
/// <param name="Key">La clé enregistrée dans shell.json, pour une option ApiKey ; null sinon.</param>
/// <param name="Pitch">Une phrase : pourquoi le choisir.</param>
/// <param name="Cost">Ce que cela coûte, en clair.</param>
/// <param name="IsAdvanced">Rangé dans « Fournisseurs avancés », replié par défaut.</param>
public sealed record OnboardingAiOption(
    AnswerSource Source,
    OnboardingAiConnection Connection,
    ProviderKey? Key,
    string Title,
    string Pitch,
    string Cost,
    string? SetupUrl,
    bool IsAdvanced = false);

public static class OnboardingAiProviders
{
    /// <summary>Les options, dans l’ordre de l’accueil : l’abonnement d’abord, puis les clés, puis votre serveur.</summary>
    public static IReadOnlyList<OnboardingAiOption> Options { get; } =
    [
        new(AnswerSource.CodexPlan, OnboardingAiConnection.ChatGptPlan, null, "Mon abonnement ChatGPT",
            "Vous avez déjà ChatGPT Plus, Pro ou Team : connectez-le avec la page officielle d’OpenAI, sans clé.",
            "Compris dans votre abonnement, dans ses limites d’utilisation.", ProviderCatalog.CodexInstallUrl),
        Key(AnswerSource.Anthropic, ProviderKey.Anthropic, "Claude (Anthropic)",
            "Très bon en français, voit l’écran et sait utiliser les outils de PleyCompanion."),
        Key(AnswerSource.OpenRouter, ProviderKey.OpenRouter, "OpenRouter",
            "Une seule clé pour Claude, GPT, Gemini, Llama et bien d’autres modèles."),
        Key(AnswerSource.OpenAI, ProviderKey.OpenAI, "OpenAI", "Les modèles GPT avec votre clé de la plateforme OpenAI."),
        Key(AnswerSource.Gemini, ProviderKey.Gemini, "Google Gemini", "Les modèles Gemini avec une clé de Google AI Studio."),
        Key(AnswerSource.Mistral, ProviderKey.Mistral, "Mistral", "Les modèles du français Mistral AI."),
        Key(AnswerSource.Groq, ProviderKey.Groq, "Groq", "Des réponses très rapides sur des modèles ouverts."),
        Key(AnswerSource.Xai, ProviderKey.Xai, "xAI (Grok)", "Les modèles Grok avec votre clé xAI."),
        new(AnswerSource.Ollama, OnboardingAiConnection.Endpoint, null, "Ollama",
            "Des modèles que vous faites tourner vous-même avec Ollama, sur ce PC ou sur votre réseau.",
            "Gratuit : tout reste chez vous. Demande un PC assez puissant.", ProviderCatalog.Descriptor(AnswerSource.Ollama).SetupUrl, IsAdvanced: true),
        new(AnswerSource.LMStudio, OnboardingAiConnection.Endpoint, null, "LM Studio",
            "Le serveur local de LM Studio, avec le modèle que vous y avez chargé.",
            "Gratuit : tout reste chez vous. Demande un PC assez puissant.", ProviderCatalog.Descriptor(AnswerSource.LMStudio).SetupUrl, IsAdvanced: true),
        new(AnswerSource.CustomOpenAI, OnboardingAiConnection.Endpoint, null, "Mon serveur compatible OpenAI",
            "Un service ou un serveur qui parle le format d’OpenAI : donnez son adresse, et sa clé s’il en demande une.",
            "Selon le service : PleyCompanion ne le facture jamais.", null, IsAdvanced: true),
    ];

    private static OnboardingAiOption Key(AnswerSource source, ProviderKey key, string title, string pitch) =>
        new(source, OnboardingAiConnection.ApiKey, key, title, pitch,
            "Facturé à l’usage par le fournisseur, sur votre clé. PleyCompanion ne prend rien.",
            ProviderCatalog.Descriptor(source).SetupUrl);

    /// <summary>Les options à clé, pour le menu « Clé d’API ».</summary>
    public static IReadOnlyList<OnboardingAiOption> KeyOptions { get; } =
        Options.Where(option => option.Connection == OnboardingAiConnection.ApiKey).ToArray();

    /// <summary>Les options de « Fournisseurs avancés » : Ollama, LM Studio et votre serveur.</summary>
    public static IReadOnlyList<OnboardingAiOption> AdvancedOptions { get; } = Options.Where(option => option.IsAdvanced).ToArray();

    public static OnboardingAiOption? For(AnswerSource source) => Options.FirstOrDefault(option => option.Source == source);

    /// <summary>Une option que l’accueil peut proposer : jamais une source retirée.</summary>
    public static bool IsOffered(AnswerSource source) => For(source) is not null && !source.IsRetired();

    /// <summary>
    /// Une clé collée telle quelle : espaces, retours à la ligne et guillemets autour retirés. Null si rien ne reste,
    /// ou si ce qui reste ne peut pas être une clé (espace au milieu, trop court).
    /// </summary>
    public static string? CleanedKey(string? typed)
    {
        var cleaned = typed?.Trim().Trim('"', '\'', '«', '»', ' ').Trim();
        if (string.IsNullOrEmpty(cleaned) || cleaned.Length < 8) return null;
        return cleaned.Any(char.IsWhiteSpace) ? null : cleaned;
    }

    /// <summary>Ce qui manque pour enregistrer une clé, ou null si elle est utilisable.</summary>
    public static string? KeyProblem(string? typed) =>
        string.IsNullOrWhiteSpace(typed) ? "Collez votre clé d’API."
        : CleanedKey(typed) is null ? "Cette clé ne semble pas complète : copiez-la de nouveau depuis le site du fournisseur."
        : null;

    /// <summary>
    /// L’adresse d’un serveur, nettoyée comme sur la page Fournisseurs IA, ou null si ce n’est pas une adresse http(s).
    /// Laissée vide pour Ollama ou LM Studio : leur adresse habituelle sur ce PC.
    /// </summary>
    public static string? CleanedEndpoint(AnswerSource source, string? typed) =>
        ProviderCredentials.BaseUrl(string.IsNullOrWhiteSpace(typed) ? source.DefaultBaseUrl() : typed);
}
