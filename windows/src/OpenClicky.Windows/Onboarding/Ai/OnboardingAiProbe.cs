// La page IA dans la sonde de la CI (--pley-smoke-onboarding) : aucun réseau, aucune clé, aucun profil touché.
//
// Le fournisseur et les modèles vocaux sont simulés en mémoire. Scénario choisi par PLEY_PROBE_AI :
//   - « aucun » (par défaut) : installation neuve, aucun fournisseur ; démonstrations et choix du fournisseur ;
//   - « verifie » : un fournisseur simulé dont le test a répondu (vision et outils), reconnaissance vocale installée,
//     aucune voix : essai vocal proposé, Estelle proposée ;
//   - « ecrit » : fournisseur vérifié sans vision, aucune reconnaissance vocale : essai écrit seulement.
// Une réponse simulée n’est jamais envoyée à l’essai : la sonde montre l’attente, jamais une réussite inventée.
// Après la capture de l’étape, CaptureStatesAsync capture aussi « avances », « verifie » et « ecrit ».

using OpenClicky.Core.Answers;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Onboarding.Ai;
using OpenClicky.Core.Providers;

namespace OpenClicky.Windows.Onboarding.Ai;

internal static class OnboardingAiProbe
{
    public const string ScenarioVariable = "PLEY_PROBE_AI";

    private static ProbeAi? probe;
    private static OnboardingAiPage? page;

    /// <summary>La page de la sonde, avec le scénario de PLEY_PROBE_AI ; gardée pour faire défiler ses états.</summary>
    public static OnboardingAiPage Page()
    {
        probe = new ProbeAi(Environment.GetEnvironmentVariable(ScenarioVariable));
        page = new OnboardingAiPage(probe);
        return page;
    }

    /// <summary>
    /// Après la capture de l’étape : « Fournisseurs avancés » dépliés, puis fournisseur vérifié avec vision et
    /// reconnaissance vocale (essai vocal, Estelle proposée), puis fournisseur sans vision ni reconnaissance (essai écrit).
    /// Le scénario de départ est rétabli à la fin.
    /// </summary>
    public static async Task CaptureStatesAsync(OnboardingWindow window, Func<string, Task> capture)
    {
        if (probe is null || page is null || window.CurrentStep != OnboardingStep.Ai) return;
        var initial = probe.Scenario;
        try
        {
            probe.Use("aucun");
            window.Render(force: true);
            page.View?.ShowAdvancedForProbe();
            await capture("avances");

            probe.Use("verifie");
            window.Render(force: true);
            await capture("verifie");

            probe.Use("ecrit");
            window.Render(force: true);
            await capture("ecrit");
        }
        finally
        {
            probe.Use(initial);
            window.Render(force: true);
        }
    }

    private sealed class ProbeAi : IOnboardingAi
    {
        private OnboardingAiSpeech speech = new(false, false);

        public ProbeAi(string? scenario) => Use(scenario);

        public string? Scenario { get; private set; }

        public OnboardingAiSetup Setup { get; private set; } = null!;

        /// <summary>Remplace le fournisseur simulé par celui du scénario ; rien n’est écrit hors de la mémoire.</summary>
        public void Use(string? scenario)
        {
            Scenario = scenario;
            var backend = new ProbeBackend();
            speech = new OnboardingAiSpeech(false, false);
            switch (scenario?.Trim().ToLowerInvariant())
            {
                case "verifie":
                    backend.Settings.AnthropicApiKey = "sk-ant-sonde-sans-valeur";
                    backend.Verify(AnswerSource.Anthropic, vision: true);
                    speech = new OnboardingAiSpeech(CanListen: true, CanSpeak: false);
                    break;
                case "ecrit":
                    backend.Settings.MistralApiKey = "mistral-sonde-sans-valeur";
                    backend.Verify(AnswerSource.Mistral, vision: false);
                    break;
            }
            Setup = new OnboardingAiSetup(backend);
        }

        public OnboardingAiSpeech Speech() => speech;

        public IDisposable WatchAssistant(Action<OnboardingAiAnswer> answered, Action<CompanionVoiceState> state) => new Nothing();

        public void OpenUrl(string url) => AppLog.Write("onboarding ai probe: link not opened");

        public void OpenProviderSettings() { }

        private sealed class Nothing : IDisposable
        {
            public void Dispose() { }
        }
    }

    /// <summary>Un fournisseur en mémoire : un test « réussi » seulement pour le scénario qui le demande, jamais par le réseau.</summary>
    private sealed class ProbeBackend : IOnboardingAiBackend
    {
        private readonly Dictionary<string, ProviderCheck> checks = [];

        public OpenClickyShellSettings Settings { get; } = new();

        public void Verify(AnswerSource source, bool vision)
        {
            var credentials = ProviderCredentials.FromSettings(Settings);
            checks[source.Id()] = new ProviderCheck
            {
                SourceId = source.Id(), Model = ProviderPage.EffectiveModel(source, Settings, AnthropicModel()), Works = true, Vision = vision, Streaming = true,
                Tools = true, Seconds = 1.2, Message = "Fonctionne : réponse en 1,2 s.", CheckedAt = DateTimeOffset.Now,
                Fingerprint = ProviderConnectionTest.Fingerprint(source, credentials),
            };
        }

        public OpenClickyShellSettings Shell() => Settings;

        public string AnthropicModel() => "claude-sonnet-4-6";

        public void Update(Action<OpenClickyShellSettings> change) => change(Settings);

        public Task<ProviderCheck> RunCheckAsync(AnswerSource source, string? model, ProviderCredentials credentials, CancellationToken cancellationToken) =>
            Task.FromResult(new ProviderCheck
            {
                SourceId = source.Id(), Model = model, Works = false, CheckedAt = DateTimeOffset.Now,
                Message = "Sonde de la CI : aucun test réseau.", Fingerprint = ProviderConnectionTest.Fingerprint(source, credentials),
            });

        public ProviderCheck? StoredCheck(AnswerSource source) => checks.GetValueOrDefault(source.Id());

        public void SaveCheck(ProviderCheck check) => checks[check.SourceId] = check;

        public Task<IReadOnlyList<string>> ListModelsAsync(string baseUrl, string? key, CancellationToken cancellationToken) =>
            Task.FromException<IReadOnlyList<string>>(new LocalModelsException("sonde de la CI : aucun serveur contacté."));

        public Task<CodexPlanState> ReadChatGptAsync(CancellationToken cancellationToken) => Task.FromResult(CodexPlanState.NotInstalled);

        public Task<CodexSignInOutcome> SignInChatGptAsync(Action<string> openBrowser, CancellationToken cancellationToken) =>
            Task.FromResult(new CodexSignInOutcome(false, "Sonde de la CI : aucune connexion."));
    }
}
