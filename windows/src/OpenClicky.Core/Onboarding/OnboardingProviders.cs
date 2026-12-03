// L’étape « Fournisseur IA » de l’accueil : qui répond aux questions, de quel type il est (abonnement existant,
// API facturée à l’usage, modèle local), et un test de connexion réel. Jamais « Connecté » parce qu’une clé existe
// ou qu’un programme est installé : seul un test réussi le dit.
//
// L’interface isole l’accueil de la page Fournisseurs IA (fil « Fiabiliser les fournisseurs IA ») : elle fournira
// son propre test réel. L’implémentation par défaut lit le choix actuel (ProviderRouter) et ne prétend rien tester.

using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Onboarding;

public enum OnboardingProviderKind
{
    None,
    /// <summary>Un abonnement que la personne a déjà (Claude, ChatGPT).</summary>
    Subscription,
    /// <summary>Une clé d’API facturée à l’usage.</summary>
    PayPerUse,
    /// <summary>Un modèle sur ce PC ou sur un serveur de la personne (Ollama, LM Studio, point d’accès personnalisé).</summary>
    Local,
}

public sealed record OnboardingProviderSummary(string Name, OnboardingProviderKind Kind, bool IsConfigured)
{
    public string KindLabel => Kind switch
    {
        OnboardingProviderKind.Subscription => "Abonnement existant",
        OnboardingProviderKind.PayPerUse => "API facturée à l’usage",
        OnboardingProviderKind.Local => "Modèle local",
        _ => "Aucun fournisseur",
    };
}

public enum OnboardingProviderCheckResult
{
    /// <summary>Une vraie requête a reçu une réponse.</summary>
    Working,
    Failed,
    /// <summary>Aucun test réel n’est disponible dans cette version : rien n’est affirmé.</summary>
    NotTested,
}

public sealed record OnboardingProviderCheck(OnboardingProviderCheckResult Result, string Message);

public interface IOnboardingProviders
{
    OnboardingProviderSummary Current();

    /// <summary>Le test peut-il envoyer une vraie requête ?</summary>
    bool CanTest { get; }

    Task<OnboardingProviderCheck> TestAsync(CancellationToken cancellationToken);

    /// <summary>Ouvre la page des fournisseurs pour en ajouter ou en choisir un.</summary>
    void OpenProviderSettings();
}

public static class OnboardingProviderKinds
{
    public static OnboardingProviderKind For(AnswerSource source) => source switch
    {
        AnswerSource.ClaudeCodePlan or AnswerSource.CodexPlan => OnboardingProviderKind.Subscription,
        AnswerSource.Ollama or AnswerSource.LMStudio or AnswerSource.CustomOpenAI => OnboardingProviderKind.Local,
        AnswerSource.OpenClickyAccount => OnboardingProviderKind.None,
        _ => OnboardingProviderKind.PayPerUse,
    };

    /// <summary>Le fournisseur qui répondrait maintenant, d’après les réglages (sans rien envoyer).</summary>
    public static OnboardingProviderSummary FromRoute(ProviderRoute route)
    {
        // Le compte OpenClicky n’existe pas dans PleyCompanion : il ne compte pas comme fournisseur.
        if (route.AnsweringSource is not { } source || source == AnswerSource.OpenClickyAccount)
            return new("Aucun fournisseur choisi", OnboardingProviderKind.None, false);
        return new(source.DisplayName(), For(source), true);
    }
}

/// <summary>L’implémentation de départ : le choix actuel, sans test réel (le résultat le dit).</summary>
public sealed class RouteOnboardingProviders(Action openProviderSettings) : IOnboardingProviders
{
    public OnboardingProviderSummary Current() => OnboardingProviderKinds.FromRoute(ProviderRouter.Current(ProviderCapability.Claude));

    public bool CanTest => false;

    public Task<OnboardingProviderCheck> TestAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new OnboardingProviderCheck(OnboardingProviderCheckResult.NotTested,
            "Test non réalisé : le test de connexion se fait dans Paramètres › Fournisseurs IA. Posez ensuite une question à l’assistant pour vérifier."));

    public void OpenProviderSettings() => openProviderSettings();
}
