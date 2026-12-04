// Revue Codex de la PR 84 (Mission G) : l’accueil d’une installation neuve compte comme en cours avant d’avoir enregistré
// son état, et la fin du téléchargement ou de la suppression d’un modèle de reconnaissance prévient les suggestions.

using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Setup;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Setup;

public sealed class SetupReviewTests
{
    [Fact]
    public void ANewProfileCountsAsOnboardingBeforeTheTourSavesItsState()
    {
        // Les deux secondes avant l’ouverture de l’accueil : aucun état enregistré, mais l’accueil va s’ouvrir.
        Assert.True(SetupSuggestionRules.OnboardingInProgress(startedWithNewProfile: true, state: null, isAutomatedRun: false));
        // Une mise à jour (profil existant sans état d’accueil) : rien ne s’ouvrira.
        Assert.False(SetupSuggestionRules.OnboardingInProgress(startedWithNewProfile: false, state: null, isAutomatedRun: false));
        // Un accueil interrompu qui reprendra seul.
        Assert.True(SetupSuggestionRules.OnboardingInProgress(false, new OnboardingState { Status = "paused" }, false));
        // Terminé, masqué, relancé par la personne ou exécution automatisée : ne compte pas.
        Assert.False(SetupSuggestionRules.OnboardingInProgress(true, new OnboardingState { Status = "completed" }, false));
        Assert.False(SetupSuggestionRules.OnboardingInProgress(true, new OnboardingState { Status = "dismissed" }, false));
        Assert.False(SetupSuggestionRules.OnboardingInProgress(false, new OnboardingState { Origin = OnboardingLaunchPolicy.ReplayOrigin }, false));
        Assert.False(SetupSuggestionRules.OnboardingInProgress(true, null, isAutomatedRun: true));
    }

    [Fact]
    public void NothingIsNotedDuringTheFirstSecondsOfANewProfile()
    {
        var inProgress = SetupSuggestionRules.OnboardingInProgress(true, null, false);
        var state = SetupSuggestionRules.Observe(SetupSuggestionState.Empty, SetupCapabilities.None, inProgress);
        Assert.Empty(state.SeenMissing);
        // Le fournisseur configuré pendant l’accueil ne propose donc jamais de visite ensuite.
        var cards = SetupSuggestionRules.Cards(state, SetupCapabilities.None with { HasAiProvider = true }, _ => true);
        Assert.DoesNotContain(cards, card => card.Feature == SetupFeature.AiProvider);
    }

    private sealed class ImmediateMainThread : IMainThread
    {
        public bool IsMainThread => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> function) => Task.FromResult(function());
        public Task InvokeAsync(Func<Task> function) => function();
    }

    private sealed class NoProcesses : IProcessRunner
    {
        public string? ResolveExecutable(string command) => command;
        public IRunningProcess Start(ProcessLaunchRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProcessRunResult> RunAsync(ProcessLaunchRequest request, string? standardInput = null, TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task AFinishedDownloadTellsTheSuggestionsOnce()
    {
        var installed = false;
        var package = new VoiceModelPackage("SetupReviewTest-" + Guid.NewGuid().ToString("N"), "model",
            new ModelDownload(new Uri("https://example.invalid/model.tar.bz2"), new string('0', 64), 1), _ => installed)
        {
            InstallOverride = (_, progress, _) =>
            {
                progress(0.5);
                progress(1);
                installed = true;
                return Task.CompletedTask;
            },
        };
        var model = VoiceModelRuntime.WatchInstall(new LocalSpeechVoice(VoiceModelCatalog.Kokoro with { Package = package },
            new NoProcesses(), "PleyCompanion.exe", new ImmediateMainThread()));
        var heard = 0;
        void Listen(DownloadableVoiceModel changed) { if (ReferenceEquals(changed, model)) Interlocked.Increment(ref heard); }
        VoiceModelRuntime.RecognitionInstallChanged += Listen;
        try
        {
            model.Download();
            for (var attempt = 0; attempt < 400 && model.State is not ModelInstallState.InstalledState; attempt++) await Task.Delay(10);
            Assert.IsType<ModelInstallState.InstalledState>(model.State);
            // Téléchargement et décompression ne comptent pas : seule l’installation terminée prévient.
            Assert.Equal(1, Volatile.Read(ref heard));
        }
        finally
        {
            VoiceModelRuntime.RecognitionInstallChanged -= Listen;
        }
    }
}
