// The « Fournisseurs IA » page's own rows (0.15): who answers and who stands in, the providers set up with their real
// test, adding one, and the ChatGPT plan through Codex. The page is SettingsLayout's Account page; the window draws
// these rows in SettingsAccountPage.cs. The local models (models.*) and the voice keys (account.keys) keep their rows.

namespace OpenClicky.Core.Settings;

public sealed partial class SettingsCatalog
{
    public const string ProvidersNoteText =
        "Un fournisseur n’est marqué « Vérifié » qu’après un vrai test avec votre clé ou votre compte : une question avec une image, puis un outil. " +
        "Aucun autre fournisseur n’est utilisé à votre place : seul le secours que vous choisissez peut répondre, quand le principal échoue, et cette page l’indique. " +
        "L’abonnement Claude par Claude Code n’est pas proposé : utilisez une clé API Anthropic.";

    public IReadOnlyList<SettingsItem> ProvidersItems() =>
    [
        new()
        {
            Id = "providers.main", Title = "Fournisseur principal et secours",
            Detail = "Qui répond aux questions, et qui peut prendre le relais s’il échoue. Aucun relais sans votre choix.",
            Keywords = ["fournisseur", "principal", "secours", "relais", "repli", "fallback", "backup", "automatique", "provider", "answers", "qui répond"],
        },
        new()
        {
            Id = "providers.local", Title = "Pley Local",
            Detail = "Un assistant gratuit qui répond sur ce PC : PleyCompanion installe lui-même le moteur et un modèle adapté au matériel.",
            Keywords = ["pley local", "local", "gratuit", "hors ligne", "offline", "llama", "llama.cpp", "qwen", "gemma", "ministral", "modèle local",
                        "installer mon assistant gratuit", "gpu", "carte graphique", "vulkan", "cuda", "mémoire", "sans abonnement", "sans clé"],
        },
        new()
        {
            Id = "providers.list", Title = "Vos fournisseurs",
            Detail = "Chaque fournisseur configuré : son coût, son modèle, son dernier test.",
            Keywords = ["fournisseur", "tester", "test", "vision", "streaming", "outils", "modèle", "anthropic", "claude", "openai", "gemini",
                        "mistral", "openrouter", "groq", "xai", "grok", "ollama", "lm studio", "clé", "api key", "model"],
        },
        new()
        {
            Id = "providers.add", Title = "Ajouter un fournisseur",
            Detail = "Collez la clé API d’un fournisseur facturé à l’usage. Elle est testée aussitôt.",
            Keywords = ["ajouter", "clé", "api key", "add", "anthropic", "openai", "gemini", "mistral", "openrouter", "groq", "xai", "deepseek", "llama"],
        },
        new()
        {
            Id = "providers.note", Chrome = SettingsItemChrome.Footer, Title = "Ce que vérifie un test", Detail = ProvidersNoteText,
            Keywords = ["vérifié", "test", "secours", "claude code"],
        },
        new()
        {
            Id = "providers.codex", Title = "ChatGPT par Codex",
            Detail = "Votre abonnement ChatGPT répond, par Codex et sa connexion officielle.",
            Keywords = ["codex", "chatgpt", "plus", "pro", "abonnement", "subscription", "openai", "connexion", "plan"],
        },
        new()
        {
            Id = "providers.claudeCode", Title = "Abonnement Claude (Claude Code)",
            Detail = "Masqué en attendant une confirmation d’Anthropic.",
            Keywords = ["claude code", "abonnement claude", "pro", "max", "anthropic", "subscription"],
            // Only for an old shell.json that still switches it on: it says why it no longer answers.
            IsRelevant = () => shellSettings().UseClaudeCodePlan == true,
        },
    ];
}
