// Étape 5 de l’accueil : connecter un fournisseur IA sans quitter l’accueil, avec le même test réel que la page
// Fournisseurs IA (ProviderConnectionTest à travers ClaudeAPI, résultat gardé dans ProviderCheckStore).
//
// Règles :
// - jamais « Connecté » sans une vraie requête de validation qui a répondu (ProviderCheck.Works) ;
// - une clé ou une adresse est d’abord TESTÉE, puis enregistrée seulement si le test réussit : une clé fausse ne
//   devient jamais le fournisseur qui répond (le mode automatique la prendrait sinon), et une clé déjà enregistrée
//   n’est jamais remplacée par une clé qui ne marche pas ;
// - le fournisseur validé dans l’accueil devient le fournisseur principal, puisque la personne vient de le choisir ;
//   son secours, s’il en avait un identique, est retiré (jamais le principal en secours) ;
// - aucun secours n’est utilisé pendant le test : seule la source testée répond.
// Les clés ne sont jamais écrites dans le journal ; le test garde seulement leur empreinte.

using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;

namespace OpenClicky.Core.Onboarding.Ai;

/// <summary>Ce dont la connexion a besoin du reste de l’application ; une implémentation réelle, une de test.</summary>
public interface IOnboardingAiBackend
{
    OpenClickyShellSettings Shell();

    /// <summary>Le modèle Claude choisi (Paramètres), demandé à une clé Anthropic.</summary>
    string AnthropicModel();

    /// <summary>Écrit shell.json, puis prévient le reste de l’application (paramètres ouverts, compagnon).</summary>
    void Update(Action<OpenClickyShellSettings> change);

    /// <summary>Le test réel d’une source avec ces identifiants (deux petites questions), hors du fil de l’interface.</summary>
    /// <param name="model">Le modèle demandé ; null pour celui de la source.</param>
    Task<ProviderCheck> RunCheckAsync(AnswerSource source, string? model, ProviderCredentials credentials, CancellationToken cancellationToken);

    ProviderCheck? StoredCheck(AnswerSource source);

    void SaveCheck(ProviderCheck check);

    /// <summary>Les modèles servis à cette adresse ; lève LocalModelsException avec une phrase lisible.</summary>
    Task<IReadOnlyList<string>> ListModelsAsync(string baseUrl, string? key, CancellationToken cancellationToken);

    Task<CodexPlanState> ReadChatGptAsync(CancellationToken cancellationToken);

    Task<CodexSignInOutcome> SignInChatGptAsync(Action<string> openBrowser, CancellationToken cancellationToken);
}

/// <summary>Le fournisseur qui répond maintenant, tel que l’étape le montre.</summary>
/// <param name="Verified">Son dernier test réel valable (même clé, même modèle) a répondu.</param>
/// <param name="Check">Ce test, s’il est valable ; null sinon.</param>
public sealed record OnboardingAiCurrent(AnswerSource? Source, string Name, string Billing, bool Verified, ProviderCheck? Check, string Sentence)
{
    public static OnboardingAiCurrent None { get; } = new(null, "Aucun fournisseur connecté", "", false, null,
        "Les fonctions IA seront disponibles dès qu’un fournisseur sera connecté. Tout le reste fonctionne déjà sans.");
}

/// <summary>Le résultat d’une tentative de connexion.</summary>
public sealed record OnboardingAiConnectResult(bool Connected, string Sentence, ProviderCheck? Check)
{
    public static OnboardingAiConnectResult Refused(string sentence) => new(false, sentence, null);
}

public sealed class OnboardingAiSetup(IOnboardingAiBackend backend)
{
    public IOnboardingAiBackend Backend { get; } = backend;

    private ProviderCredentials Credentials() => ProviderCredentials.FromSettings(Backend.Shell());

    /// <summary>La source qui répondrait maintenant, ou null (aucune ; le compte OpenClicky et une source retirée ne comptent pas).</summary>
    public AnswerSource? Answering() => RouteOnboardingProviders.Answering(Credentials());

    /// <summary>Le fournisseur qui répond et son état, d’après son dernier test réel valable.</summary>
    public OnboardingAiCurrent Current()
    {
        var credentials = Credentials();
        if (RouteOnboardingProviders.Answering(credentials) is not { } source) return OnboardingAiCurrent.None;
        var shell = Backend.Shell();
        var model = ProviderPage.EffectiveModel(source, shell, Backend.AnthropicModel());
        var fingerprint = ProviderConnectionTest.Fingerprint(source, credentials);
        var stored = Backend.StoredCheck(source);
        var status = ProviderPage.Status(stored, fingerprint, model);
        var valid = status.State == ProviderCheckState.Works ? stored : null;
        var sentence = status.State switch
        {
            ProviderCheckState.Works => $"Connexion vérifiée {ProviderPage.When(stored!.CheckedAt)} par une vraie question.",
            ProviderCheckState.Failed => status.Sentence,
            _ => "Configuré, mais pas encore vérifié : testez la connexion pour l’utiliser dans l’accueil.",
        };
        return new(source, OnboardingAiProviders.For(source)?.Title ?? source.DisplayName(), source.BillingLabel(), valid is not null, valid, sentence);
    }

    /// <summary>Retest du fournisseur qui répond (bouton « Tester à nouveau »).</summary>
    public async Task<OnboardingAiConnectResult> RetestAsync(CancellationToken cancellationToken)
    {
        var credentials = Credentials();
        if (RouteOnboardingProviders.Answering(credentials) is not { } source)
            return OnboardingAiConnectResult.Refused("Aucun fournisseur n’est connecté : rien à tester.");
        var model = ProviderPage.EffectiveModel(source, Backend.Shell(), Backend.AnthropicModel());
        var check = await TestAsync(source, model, credentials, cancellationToken).ConfigureAwait(false);
        return Result(source, check);
    }

    /// <summary>Teste la clé collée ; elle n’est enregistrée (et ce fournisseur choisi) que si elle répond.</summary>
    public async Task<OnboardingAiConnectResult> ConnectKeyAsync(OnboardingAiOption option, string? typed, CancellationToken cancellationToken)
    {
        if (option.Connection != OnboardingAiConnection.ApiKey || option.Key is not { } providerKey)
            return OnboardingAiConnectResult.Refused("Ce fournisseur ne se connecte pas avec une clé.");
        if (OnboardingAiProviders.KeyProblem(typed) is { } problem) return OnboardingAiConnectResult.Refused(problem);
        var key = OnboardingAiProviders.CleanedKey(typed)!;

        var trial = Backend.Shell().Clone();
        providerKey.Store(trial, key);
        var credentials = ProviderCredentials.FromSettings(trial);
        var model = ProviderPage.EffectiveModel(option.Source, trial, Backend.AnthropicModel());
        var check = await TestAsync(option.Source, model, credentials, cancellationToken).ConfigureAwait(false);
        if (check.Works)
        {
            Backend.Update(shell =>
            {
                providerKey.Store(shell, key);
                MakeMain(shell, option.Source);
            });
        }
        return Result(option.Source, check, savedWhat: "La clé n’a pas été enregistrée.");
    }

    /// <summary>
    /// Se connecte à un serveur compatible OpenAI (Ollama, LM Studio ou le vôtre) : liste ses modèles, en choisit un
    /// (celui déjà choisi s’il est encore servi, sinon le premier qui voit les images), le teste, et n’enregistre
    /// l’adresse, la clé et le modèle que si le test répond.
    /// </summary>
    public async Task<OnboardingAiConnectResult> ConnectEndpointAsync(OnboardingAiOption option, string? typedUrl, string? typedKey,
                                                                      CancellationToken cancellationToken)
    {
        if (option.Connection != OnboardingAiConnection.Endpoint)
            return OnboardingAiConnectResult.Refused("Ce fournisseur ne se connecte pas avec une adresse.");
        if (OnboardingAiProviders.CleanedEndpoint(option.Source, typedUrl) is not { } baseUrl)
            return OnboardingAiConnectResult.Refused("Ce n’est pas une adresse http:// ou https://.");
        var key = option.Source == AnswerSource.CustomOpenAI && !string.IsNullOrWhiteSpace(typedKey) ? typedKey.Trim() : null;

        IReadOnlyList<string> served;
        try { served = await Backend.ListModelsAsync(baseUrl, key, cancellationToken).ConfigureAwait(false); }
        catch (LocalModelsException failure) { return OnboardingAiConnectResult.Refused(Capitalized(failure.Message)); }
        if (served.Count == 0) return OnboardingAiConnectResult.Refused($"{baseUrl} répond, mais ne propose aucun modèle.");

        var trial = Backend.Shell().Clone();
        SetUrl(trial, option.Source, baseUrl);
        if (option.Source == AnswerSource.CustomOpenAI) trial.CustomOpenAIKey = key;
        var previous = ProviderPage.PickedModel(option.Source, trial);
        var model = previous is not null && served.Contains(previous) ? previous : LocalModels.DefaultModel(served)!;
        var credentials = ProviderCredentials.FromSettings(trial);
        var check = await TestAsync(option.Source, model, credentials, cancellationToken).ConfigureAwait(false);
        if (check.Works)
        {
            Backend.Update(shell =>
            {
                SetUrl(shell, option.Source, baseUrl);
                if (option.Source == AnswerSource.CustomOpenAI) shell.CustomOpenAIKey = key;
                ProviderPage.StoreModel(shell, option.Source, model);
                MakeMain(shell, option.Source);
            });
        }
        return Result(option.Source, check, savedWhat: "L’adresse n’a pas été enregistrée.");
    }

    /// <summary>L’état de Codex (installé, connecté à ChatGPT), lu sans rien changer.</summary>
    public Task<CodexPlanState> ReadChatGptAsync(CancellationToken cancellationToken) => Backend.ReadChatGptAsync(cancellationToken);

    /// <summary>La connexion officielle d’OpenAI dans le navigateur ; Codex garde la connexion, jamais PleyCompanion.</summary>
    public Task<CodexSignInOutcome> SignInChatGptAsync(Action<string> openBrowser, CancellationToken cancellationToken) =>
        Backend.SignInChatGptAsync(openBrowser, cancellationToken);

    /// <summary>Teste l’abonnement ChatGPT connecté ; il n’est activé (et choisi) que si le test répond.</summary>
    public async Task<OnboardingAiConnectResult> ConnectChatGptAsync(CancellationToken cancellationToken)
    {
        var trial = Backend.Shell().Clone();
        trial.UseCodexPlan = true;
        var credentials = ProviderCredentials.FromSettings(trial);
        var model = ProviderPage.EffectiveModel(AnswerSource.CodexPlan, trial, Backend.AnthropicModel());
        var check = await TestAsync(AnswerSource.CodexPlan, model, credentials, cancellationToken).ConfigureAwait(false);
        if (check.Works)
        {
            Backend.Update(shell =>
            {
                shell.UseCodexPlan = true;
                MakeMain(shell, AnswerSource.CodexPlan);
            });
        }
        return Result(AnswerSource.CodexPlan, check, savedWhat: "L’abonnement n’a pas été activé.");
    }

    private async Task<ProviderCheck> TestAsync(AnswerSource source, string? model, ProviderCredentials credentials, CancellationToken cancellationToken)
    {
        var check = await Backend.RunCheckAsync(source, model, credentials, cancellationToken).ConfigureAwait(false);
        Backend.SaveCheck(check);
        AppLog.Write($"onboarding ai: tested {source.Id()} works={check.Works} vision={check.Vision} tools={check.Tools}");
        return check;
    }

    private static OnboardingAiConnectResult Result(AnswerSource source, ProviderCheck check, string? savedWhat = null)
    {
        var name = OnboardingAiProviders.For(source)?.Title ?? source.DisplayName();
        if (check.Works) return new(true, $"{name} est connecté : une vraie question a reçu sa réponse. {check.Message}", check);
        var failure = $"{name} n’a pas répondu au test : {check.Message}";
        return new(false, savedWhat is null ? failure : $"{failure} {savedWhat}", check);
    }

    /// <summary>La source validée devient le fournisseur principal ; elle ne reste jamais son propre secours.</summary>
    public static void MakeMain(OpenClickyShellSettings shell, AnswerSource source)
    {
        shell.AnswerSource = source.Id();
        if (shell.AnswerFallbackSource == source.Id()) shell.AnswerFallbackSource = null;
    }

    private static void SetUrl(OpenClickyShellSettings shell, AnswerSource source, string url)
    {
        switch (source)
        {
            case AnswerSource.Ollama: shell.OllamaUrl = url; break;
            case AnswerSource.LMStudio: shell.LMStudioUrl = url; break;
            case AnswerSource.CustomOpenAI: shell.CustomOpenAIUrl = url; break;
        }
    }

    private static string Capitalized(string sentence) => sentence.Length == 0 ? sentence : char.ToUpperInvariant(sentence[0]) + sentence[1..];
}

/// <summary>L’implémentation réelle : shell.json, ProviderConnectionTest, ProviderCheckStore.Live, LocalModels et CodexPlan.Live.</summary>
public sealed class LiveOnboardingAiBackend(Func<string> anthropicModel, Action noteChanged) : IOnboardingAiBackend
{
    public OpenClickyShellSettings Shell() => OpenClickyConfiguration.Settings;

    public string AnthropicModel() => anthropicModel();

    public void Update(Action<OpenClickyShellSettings> change)
    {
        OpenClickyConfiguration.Update(change);
        noteChanged();
    }

    public Task<ProviderCheck> RunCheckAsync(AnswerSource source, string? model, ProviderCredentials credentials, CancellationToken cancellationToken)
    {
        var shell = OpenClickyConfiguration.Settings;
        var overrides = shell.AnswerModels is { } models ? new Dictionary<string, string>(models) : new Dictionary<string, string>();
        if (model is not null && source != AnswerSource.Anthropic) overrides[source.Id()] = model;
        var fingerprint = ProviderConnectionTest.Fingerprint(source, credentials);
        return Task.Run(() => ProviderConnectionTest.RunAsync(source, model, fingerprint,
            ProviderConnectionTest.ThroughClaudeAPI(source, credentials, anthropicModel(), overrides), cancellationToken), cancellationToken);
    }

    public ProviderCheck? StoredCheck(AnswerSource source) =>
        ProviderCheckStore.Live.All().TryGetValue(source.Id(), out var check) ? check : null;

    public void SaveCheck(ProviderCheck check) => ProviderCheckStore.Live.Save(check);

    public Task<IReadOnlyList<string>> ListModelsAsync(string baseUrl, string? key, CancellationToken cancellationToken) =>
        LocalModels.ListAsync(baseUrl, key, cancellationToken: cancellationToken);

    public Task<CodexPlanState> ReadChatGptAsync(CancellationToken cancellationToken) =>
        Task.Run(() => CodexPlan.Live.ReadAsync(cancellationToken), cancellationToken);

    public Task<CodexSignInOutcome> SignInChatGptAsync(Action<string> openBrowser, CancellationToken cancellationToken) =>
        Task.Run(() => CodexPlan.Live.SignInAsync(openBrowser, cancellationToken), cancellationToken);
}
