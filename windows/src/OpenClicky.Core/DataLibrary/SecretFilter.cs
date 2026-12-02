//
//  SecretFilter.cs
//  PleyCompanion (Mes données)
//
//  What never leaves in a backup and never comes back from one: API keys, tokens, passwords and credentials. A
//  setting is left out when its name says it holds one (« anthropicApiKey », « refreshToken », « amazonPollyCredentials »)
//  or when its value looks like one (« sk-ant-… », « AIza… », « ghp_… », a JWT, a private key). The same test runs on
//  import, so a backup edited by hand can't plant a key either.
//
//  Content (a note, a snippet) is the person's own text: it is exported, but one whose text looks like a key is
//  flagged in the export's summary, and left out unless the person chose to include it.
//

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.DataLibrary;

public static partial class SecretFilter
{
    /// <summary>Whether a setting's name says it holds a secret: its words (split at dots, dashes, underscores and
    /// capitals) hold « token », « secret », « password », « credential(s) », « cookie », « bearer », « authorization »,
    /// or « key » after an API or a provider's name (« anthropicApiKey », « sarvamKey »). A key of the keyboard
    /// (« dictation.key », « keyboard.dictationKey ») and « maxTokens » are not secrets.</summary>
    public static bool IsSecretName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        var words = NameWords().Matches(name).Select(match => match.Value.ToLowerInvariant()).ToList();
        for (var i = 0; i < words.Count; i++)
        {
            if (SecretWords.Contains(words[i])) return true;
            if (words[i] == "key" && i > 0 && KeyOwners.Contains(words[i - 1])) return true;
            if (words[i] == "id" && i > 0 && words[i - 1] == "session") return true;
            if (words[i] is "apikey" or "privatekey" or "accesskey" or "secretkey") return true;
        }
        return false;
    }

    private static readonly HashSet<string> SecretWords = new(StringComparer.Ordinal)
    {
        "token", "secret", "secrets", "password", "passwords", "passwd", "pwd", "passphrase", "credential", "credentials",
        "cookie", "cookies", "bearer", "authorization", "authorisation", "apikey",
    };

    /// <summary>Words that make the « key » after them a secret.</summary>
    private static readonly HashSet<string> KeyOwners = new(StringComparer.Ordinal)
    {
        "api", "access", "secret", "private", "client", "consumer", "signing", "encryption", "license", "licence",
        "ai", "openai", "anthropic", "sarvam", "gemini", "groq", "mistral", "xai", "openrouter", "elevenlabs", "cloud", "composio", "deepl",
    };

    // "anthropicApiKey" → anthropic, Api, Key; "customOpenAIKey" → custom, Open, AI, Key; "account.backendToken" → account, backend, Token.
    [GeneratedRegex(@"[A-Z]{2,}(?=[A-Z][a-z]|\b|[^A-Za-z]|$)|[A-Z]?[a-z]+|[A-Z]+|[0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NameWords();

    /// <summary>Whether a text holds something shaped like a key, a token or a private key.</summary>
    public static bool LooksLikeSecret(string? text) => !string.IsNullOrEmpty(text) && SecretValue().IsMatch(text);

    /// <summary>Whether a JSON value, or anything inside it, looks like a secret (by a property name or a value).</summary>
    public static bool ContainsSecret(JsonNode? node, int depth = 0)
    {
        if (node is null || depth > 32) return false;
        switch (node)
        {
            case JsonValue value:
                return value.TryGetValue<string>(out var text) && LooksLikeSecret(text);
            case JsonArray array:
                return array.Any(item => ContainsSecret(item, depth + 1));
            case JsonObject obj:
                foreach (var (name, child) in obj)
                {
                    if (IsSecretName(name) && child is not null && !IsEmptyValue(child)) return true;
                    if (ContainsSecret(child, depth + 1)) return true;
                }
                return false;
            default:
                return false;
        }
    }

    private static bool IsEmptyValue(JsonNode node) =>
        node is JsonValue value && (value.TryGetValue<string>(out var text) ? string.IsNullOrEmpty(text) : value.TryGetValue<bool>(out _));

    // Values: the shapes of the providers' keys PleyCompanion knows (OpenAI, Anthropic, OpenRouter, Google, Groq, xAI,
    // Mistral-like 32-char keys are not guessed), GitHub, Slack, AWS, Composio, JWTs and PEM private keys.
    [GeneratedRegex(@"(\bsk-(ant-|proj-|or-)?[A-Za-z0-9_\-]{16,}|\bAIza[0-9A-Za-z_\-]{30,}|\bgsk_[A-Za-z0-9]{20,}|\bxai-[A-Za-z0-9]{20,}|\bgh[pousr]_[A-Za-z0-9]{30,}|\bgithub_pat_[A-Za-z0-9_]{30,}|\bxox[abprs]-[A-Za-z0-9\-]{10,}|\bAKIA[0-9A-Z]{16}\b|\bck_[A-Za-z0-9]{16,}|\beyJ[A-Za-z0-9_\-]{10,}\.eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}|-----BEGIN [A-Z ]*PRIVATE KEY-----)",
        RegexOptions.CultureInvariant)]
    private static partial Regex SecretValue();
}
