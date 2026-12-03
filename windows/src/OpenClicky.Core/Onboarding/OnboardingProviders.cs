// L’étape « Fournisseur IA » de l’accueil : qui répond aux questions, comment il est facturé (abonnement existant,
// API facturée à l’usage, modèle local, votre serveur), et un test de connexion réel. Jamais « Connecté » parce qu’une
// clé existe ou qu’un programme est installé : seul un test réussi, avec la même clé et le même modèle, le dit.
//
// Le test est celui de la page Fournisseurs IA (ProviderConnectionTest, ProviderCheckStore) : il interroge le fournisseur
// choisi et lui seul (aucun secours, surtout pas payant), seulement quand la personne appuie sur « Tester la
// connexion ». L’accueil ne liste aucun fournisseur : il montre celui qui répond et renvoie à la page pour en changer.
// Claude Code (retiré des versions distribuées) n’y apparaît donc jamais.

using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Onboarding;

/// <param name="KindLabel">« Abonnement existant », « API facturée à l’usage », « Modèle local gratuit » ou « Votre serveur ».</param>
/// <param name="Status">« Non testé… », « Vérifié le … » ou l’échec du dernier test valable (ProviderPage.Status).</param>
public sealed record OnboardingProviderSummary(string Name, string KindLabel, bool IsConfigured, string Status)
{
    public static OnboardingProviderSummary None { get; } = new("Aucun fournisseur choisi", "Aucun fournisseur", false, "");
}

public enum OnboardingProviderCheckResult
{
    /// <summary>Une vraie requête a reçu une réponse.</summary>
    Working,
    Failed,
    /// <summary>Aucun test n’a pu être fait (aucun fournisseur choisi) : rien n’est affirmé.</summary>
    NotTested,
}

public sealed record OnboardingProviderCheck(OnboardingProviderCheckResult Result, string Message);

public interface IOnboardingProviders
{
    OnboardingProviderSummary Current();

    /// <summary>Le test peut-il envoyer une vraie requête (un fournisseur répond-il) ?</summary>
    bool CanTest { get; }

    Task<OnboardingProviderCheck> TestAsync(CancellationToken cancellationToken);

    /// <summary>Ouvre la page des fournisseurs pour en ajouter ou en choisir un.</summary>
    void OpenProviderSettings();
}

/// <summary>Le fournisseur qui répond maintenant, avec le test réel de la page Fournisseurs IA.</summary>
public sealed class RouteOnboardingProviders : IOnboardingProviders
{
    /// <summary>Lance le test réel d’une source (par défaut ProviderConnectionTest à travers ClaudeAPI).</summary>
    public delegate Task<ProviderCheck> RunCheck(AnswerSource source, string? model, string? fingerprint, ProviderCredentials credentials,
                                                 string anthropicModel, OpenClickyShellSettings shell, CancellationToken cancellationToken);

    private readonly Action openProviderSettings;
    private readonly Func<string> anthropicModel;
    private readonly Func<OpenClickyShellSettings> shell;
    private readonly Func<ProviderCredentials> credentials;
    private readonly ProviderCheckStore store;
    private readonly RunCheck run;

    public RouteOnboardingProviders(Action openProviderSettings, Func<string> anthropicModel, Func<OpenClickyShellSettings>? shell = null,
                                    Func<ProviderCredentials>? credentials = null, ProviderCheckStore? store = null, RunCheck? run = null)
    {
        this.openProviderSettings = openProviderSettings;
        this.anthropicModel = anthropicModel;
        this.shell = shell ?? (() => OpenClickyConfiguration.Settings);
        this.credentials = credentials ?? ProviderCredentials.Current;
        this.store = store ?? ProviderCheckStore.Live;
        this.run = run ?? RunThroughClaudeAPI;
    }

    /// <summary>La source qui répondrait maintenant, sans rien envoyer. Le compte OpenClicky et les sources retirées ne comptent pas.</summary>
    public static AnswerSource? Answering(ProviderCredentials credentials) =>
        ProviderRouter.Route(ProviderCapability.Claude, credentials).AnsweringSource is { } source
            && source != AnswerSource.OpenClickyAccount && !source.IsRetired() ? source : null;

    public OnboardingProviderSummary Current()
    {
        var now = credentials();
        if (Answering(now) is not { } source) return OnboardingProviderSummary.None;
        var model = ProviderPage.EffectiveModel(source, shell(), anthropicModel());
        var fingerprint = ProviderConnectionTest.Fingerprint(source, now);
        var status = ProviderPage.Status(store.Current(source, fingerprint, model), fingerprint, model);
        return new(source.DisplayName(), source.BillingLabel(), true, status.Sentence);
    }

    public bool CanTest => Answering(credentials()) is not null;

    public async Task<OnboardingProviderCheck> TestAsync(CancellationToken cancellationToken)
    {
        var now = credentials();
        if (Answering(now) is not { } source)
            return new(OnboardingProviderCheckResult.NotTested, "Aucun fournisseur choisi : rien à tester. Choisissez-en un dans Paramètres › Fournisseurs IA.");
        var settings = shell();
        var anthropic = anthropicModel();
        var model = ProviderPage.EffectiveModel(source, settings, anthropic);
        var fingerprint = ProviderConnectionTest.Fingerprint(source, now);
        var check = await run(source, model, fingerprint, now, anthropic, settings, cancellationToken).ConfigureAwait(false);
        await Task.Run(() => store.Save(check), CancellationToken.None).ConfigureAwait(false);
        AppLog.Write($"onboarding: provider tested {source.Id()} works={check.Works}");
        var status = ProviderPage.Status(check, fingerprint, model);
        var message = status.Capabilities is { Length: > 0 } capabilities ? $"{status.Sentence} {capabilities}" : status.Sentence;
        return new(check.Works ? OnboardingProviderCheckResult.Working : OnboardingProviderCheckResult.Failed, message);
    }

    public void OpenProviderSettings() => openProviderSettings();

    private static Task<ProviderCheck> RunThroughClaudeAPI(AnswerSource source, string? model, string? fingerprint, ProviderCredentials credentials,
                                                          string anthropicModel, OpenClickyShellSettings shell, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, string> overrides = shell.AnswerModels is { } models ? new Dictionary<string, string>(models) : new Dictionary<string, string>();
        return Task.Run(() => ProviderConnectionTest.RunAsync(source, model, fingerprint,
            ProviderConnectionTest.ThroughClaudeAPI(source, credentials, anthropicModel, overrides), cancellationToken), cancellationToken);
    }
}
