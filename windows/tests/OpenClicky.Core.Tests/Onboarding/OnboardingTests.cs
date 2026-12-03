// L’accueil de PleyCompanion (Mission 6) : parcours modulable, reprise après interruption, profil existant jamais
// relancé par une mise à jour, relance volontaire sans toucher aux réglages, voix française seulement, essai de dictée
// et conseils matériels sans chiffre inventé.

using System.Text.RegularExpressions;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Core.Tests.Onboarding;

public class OnboardingPlanTests
{
    [Fact]
    public void TheDefaultTourIsTheEssentialsBetweenWelcomeAndPrivacy()
    {
        var steps = OnboardingSteps.Plan(OnboardingSteps.DefaultModules);
        Assert.Equal(
            [OnboardingStep.Welcome, OnboardingStep.Provider, OnboardingStep.Hardware, OnboardingStep.VoiceModels, OnboardingStep.Microphone,
             OnboardingStep.Assistant, OnboardingStep.Cursor, OnboardingStep.Launcher, OnboardingStep.Privacy],
            steps);
        Assert.DoesNotContain(OnboardingModule.Raycast, OnboardingSteps.DefaultModules);
        Assert.DoesNotContain(OnboardingModule.Memory, OnboardingSteps.DefaultModules);
        Assert.DoesNotContain(OnboardingModule.Sync, OnboardingSteps.DefaultModules);
    }

    [Fact]
    public void EveryStepOfTheThirteenIsReachableAndInOrder()
    {
        var steps = OnboardingSteps.Plan(Enum.GetValues<OnboardingModule>());
        Assert.Equal(Enum.GetValues<OnboardingStep>(), steps);
        Assert.Equal(13, steps.Count);
    }

    [Fact]
    public void WithNothingTickedOnlyWelcomeAndPrivacyRemain()
    {
        Assert.Equal([OnboardingStep.Welcome, OnboardingStep.Privacy], OnboardingSteps.Plan([]));
        Assert.Equal([OnboardingStep.Welcome, OnboardingStep.Memory, OnboardingStep.Obsidian, OnboardingStep.Privacy],
            OnboardingSteps.Plan([OnboardingModule.Memory, OnboardingModule.Memory]));
    }

    [Fact]
    public void RawValuesRoundTripAndUnknownOnesAreIgnored()
    {
        foreach (var step in Enum.GetValues<OnboardingStep>()) Assert.Equal(step, OnboardingSteps.StepFromRaw(OnboardingSteps.RawValue(step)));
        foreach (var module in Enum.GetValues<OnboardingModule>()) Assert.Equal(module, OnboardingSteps.ModuleFromRaw(OnboardingSteps.RawValue(module)));
        Assert.Null(OnboardingSteps.StepFromRaw("someFutureStep"));
        Assert.Null(OnboardingSteps.ModuleFromRaw(null));
    }
}

public class OnboardingLaunchTests
{
    [Fact]
    public void ANewInstallationStartsTheTourAndAnExistingProfileNeverDoes()
    {
        Assert.Equal(OnboardingLaunch.StartFresh, OnboardingLaunchPolicy.Decide(profileIsNew: true, state: null, isAutomatedRun: false));
        // Une mise à jour : profil existant, aucun état d’accueil (versions précédentes).
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(profileIsNew: false, state: null, isAutomatedRun: false));
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(profileIsNew: true, state: null, isAutomatedRun: true));
    }

    [Fact]
    public void AnInterruptedTourResumesAtMostTwiceThenWaits()
    {
        var interrupted = new OnboardingState { Status = "inProgress", Step = "microphone" };
        Assert.Equal(OnboardingLaunch.Resume, OnboardingLaunchPolicy.Decide(false, interrupted, false));
        Assert.Equal(OnboardingLaunch.Resume, OnboardingLaunchPolicy.Decide(false, interrupted with { Status = "paused", AutomaticResumes = 1 }, false));
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, interrupted with { AutomaticResumes = 2 }, false));
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, interrupted, isAutomatedRun: true));
    }

    [Fact]
    public void AFinishedOrDismissedTourNeverOpensAgainOnItsOwn()
    {
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(true, new OnboardingState { Status = "completed" }, false));
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, new OnboardingState { Status = "dismissed" }, false));
    }
}

public class OnboardingSessionTests
{
    private static (OnboardingStore Store, Preferences Preferences) NewStore()
    {
        var preferences = Preferences.InMemory();
        return (new OnboardingStore(preferences), preferences);
    }

    [Fact]
    public void ANewInstallationWalksThroughToTheEndAndIsRecordedAsCompleted()
    {
        var (store, _) = NewStore();
        var session = OnboardingSession.Start(store, isReplay: false);
        Assert.Equal(OnboardingStep.Welcome, session.Current);
        Assert.Equal("inProgress", store.Load()!.Status);
        while (!session.IsOver) session.Next();
        var saved = store.Load()!;
        Assert.Equal(OnboardingStatus.Completed, saved.StatusValue);
        Assert.Equal("newProfile", saved.Origin);
        Assert.Equal(session.Steps.Count, saved.Done.Length);
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, saved, false));
    }

    [Fact]
    public void ClosingTheAppMidwayResumesAtTheSameStepWithTheSameModules()
    {
        var (store, _) = NewStore();
        var first = OnboardingSession.Start(store, isReplay: false);
        first.ChooseModules([OnboardingModule.Voice, OnboardingModule.Memory]);
        first.Next();            // bienvenue
        first.Next();            // matériel
        first.Skip();            // modèles vocaux passés
        Assert.Equal(OnboardingStep.Microphone, first.Current);

        // L’application se ferme ici : l’état est déjà enregistré.
        var saved = store.Load()!;
        Assert.Equal(OnboardingLaunch.Resume, OnboardingLaunchPolicy.Decide(false, saved, false));
        var resumed = OnboardingSession.Resume(store, saved, automatic: true);
        Assert.Equal(OnboardingStep.Microphone, resumed.Current);
        Assert.Equal([OnboardingModule.Voice, OnboardingModule.Memory], resumed.Modules);
        Assert.True(resumed.WasSkipped(OnboardingStep.VoiceModels));
        Assert.True(resumed.WasDone(OnboardingStep.Hardware));
        Assert.Equal(1, store.Load()!.AutomaticResumes);
    }

    [Fact]
    public void LaterPausesAndTwoAutomaticResumesAreTheLimit()
    {
        var (store, _) = NewStore();
        var session = OnboardingSession.Start(store, isReplay: false);
        session.Later();
        Assert.Equal(OnboardingStatus.Paused, store.Load()!.StatusValue);
        for (var launch = 0; launch < OnboardingLaunchPolicy.MaxAutomaticResumes; launch++)
        {
            var state = store.Load()!;
            Assert.Equal(OnboardingLaunch.Resume, OnboardingLaunchPolicy.Decide(false, state, false));
            OnboardingSession.Resume(store, state, automatic: true).Later();
        }
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, store.Load(), false));
    }

    [Fact]
    public void DismissingStopsEverythingAndAReplayStartsOverWithoutTouchingTheSettings()
    {
        var (store, preferences) = NewStore();
        preferences.Set("dictation.key", "rightShift");
        preferences.Set("pointer.style", "ring");
        var session = OnboardingSession.Start(store, isReplay: false);
        session.Voice = false;
        session.Dismiss();
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, store.Load(), false));

        var replay = OnboardingSession.Start(store, isReplay: true);
        Assert.Equal(OnboardingStep.Welcome, replay.Current);
        Assert.Equal("replay", store.Load()!.Origin);
        Assert.False(replay.Voice);
        Assert.Equal("rightShift", preferences.GetString("dictation.key"));
        Assert.Equal("ring", preferences.GetString("pointer.style"));
    }

    [Fact]
    public void ChangingModulesKeepsTheCurrentStepAndAResumeOfAVanishedStepGoesToTheNextOne()
    {
        var (store, _) = NewStore();
        var resumed = OnboardingSession.Resume(store, new OnboardingState { Step = "obsidian", Modules = ["provider"] }, automatic: false);
        Assert.Equal(OnboardingStep.Privacy, resumed.Current);
        var unknown = OnboardingSession.Resume(store, new OnboardingState { Step = "later", Modules = ["future"] }, automatic: false);
        Assert.Equal(OnboardingStep.Welcome, unknown.Current);
        Assert.Equal(OnboardingSteps.DefaultModules, new OnboardingState { Modules = [] }.ModuleValues);
    }

    [Fact]
    public void AnInterruptedReplayNeverReopensOnItsOwn()
    {
        var (store, _) = NewStore();
        var replay = OnboardingSession.Start(store, isReplay: true);
        replay.Next();
        replay.Later();
        var saved = store.Load();
        Assert.Equal("paused", saved!.Status);
        Assert.Equal("replay", saved.Origin);
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, saved, false));
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(true, saved, false));
    }

    [Fact]
    public void BackAndGoToStayInsideThePlan()
    {
        var (store, _) = NewStore();
        var session = OnboardingSession.Start(store, isReplay: true);
        session.Back();
        Assert.Equal(OnboardingStep.Welcome, session.Current);
        session.GoTo(OnboardingStep.Sync);
        Assert.Equal(OnboardingStep.Welcome, session.Current);
        session.GoTo(OnboardingStep.Launcher);
        Assert.Equal(OnboardingStep.Launcher, session.Current);
        Assert.Equal("Étape 8 sur 9", session.Progress);
        session.Back();
        Assert.Equal(OnboardingStep.Cursor, session.Current);
    }
}

public class OnboardingNarratorTests
{
    private sealed class Player : IAudioPlayer
    {
        public readonly List<byte[]> Played = [];
        public Task PlayToCompletionAsync(byte[] audio, CancellationToken cancellationToken = default) { Played.Add(audio); return Task.CompletedTask; }
        public Task PlayPcm16ToCompletionAsync(byte[] pcm16, int sampleRate, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public bool IsPlaying => false;
        public void StopPlayback() { }
    }

    private sealed class Voices(bool estelle, bool french, bool estelleFails = false) : IOnboardingVoices
    {
        public readonly List<string> Calls = [];
        public bool IsEstelleInstalled => estelle;
        public bool HasFrenchSystemVoice => french;
        public Task<byte[]> EstelleAsync(string text, CancellationToken cancellationToken)
        {
            Calls.Add("estelle");
            return estelleFails ? throw new InvalidOperationException("helper") : Task.FromResult<byte[]>([1]);
        }
        public Task<byte[]> FrenchSystemVoiceAsync(string text, CancellationToken cancellationToken)
        {
            Calls.Add("windows-fr");
            return Task.FromResult<byte[]>([2]);
        }
    }

    [Fact]
    public void EstelleFirstThenAFrenchWindowsVoiceElseTextOnly()
    {
        Assert.Equal(OnboardingVoiceKind.Estelle, OnboardingNarrator.Choose(true, estelleInstalled: true, hasFrenchSystemVoice: true));
        Assert.Equal(OnboardingVoiceKind.FrenchSystemVoice, OnboardingNarrator.Choose(true, estelleInstalled: false, hasFrenchSystemVoice: true));
        Assert.Equal(OnboardingVoiceKind.TextOnly, OnboardingNarrator.Choose(true, estelleInstalled: false, hasFrenchSystemVoice: false));
        Assert.Equal(OnboardingVoiceKind.TextOnly, OnboardingNarrator.Choose(false, estelleInstalled: true, hasFrenchSystemVoice: true));
    }

    [Fact]
    public async Task WithoutAnyFrenchVoiceNothingIsPlayed()
    {
        var player = new Player();
        var voices = new Voices(estelle: false, french: false);
        var said = await new OnboardingNarrator(player, voices).SayAsync("Bienvenue dans PleyCompanion.", voiceWanted: true);
        Assert.Equal(OnboardingVoiceKind.TextOnly, said);
        Assert.Empty(player.Played);
        Assert.Empty(voices.Calls);
    }

    [Fact]
    public async Task EstelleIsUsedWhenInstalledAndAFailureFallsBackToFrenchOnly()
    {
        var player = new Player();
        var estelle = new Voices(estelle: true, french: true);
        Assert.Equal(OnboardingVoiceKind.Estelle, await new OnboardingNarrator(player, estelle).SayAsync("Bonjour.", true));
        Assert.Equal(["estelle"], estelle.Calls);

        var failing = new Voices(estelle: true, french: true, estelleFails: true);
        Assert.Equal(OnboardingVoiceKind.FrenchSystemVoice, await new OnboardingNarrator(player, failing).SayAsync("Bonjour.", true));
        Assert.Equal(["estelle", "windows-fr"], failing.Calls);

        var failingAlone = new Voices(estelle: true, french: false, estelleFails: true);
        Assert.Equal(OnboardingVoiceKind.TextOnly, await new OnboardingNarrator(player, failingAlone).SayAsync("Bonjour.", true));
        Assert.Equal(["estelle"], failingAlone.Calls);
        Assert.Equal(2, player.Played.Count);
    }

    [Fact]
    public async Task VoiceSwitchedOffSaysNothing()
    {
        var player = new Player();
        var voices = new Voices(estelle: true, french: true);
        Assert.Equal(OnboardingVoiceKind.TextOnly, await new OnboardingNarrator(player, voices).SayAsync("Bonjour.", voiceWanted: false));
        Assert.Empty(player.Played);
    }
}

public class OnboardingTextTests
{
    // Mots anglais qui trahiraient un texte non traduit de l’accueil historique d’OpenClicky.
    private static readonly Regex English = new(@"\b(the|your|you|and|with|click|settings|welcome|press|hold|next|skip|later)\b", RegexOptions.IgnoreCase);

    [Theory]
    [InlineData(DictationHotkey.RightControl)]
    [InlineData(DictationHotkey.RightShift)]
    public void EveryPageIsInFrenchAndNamesThePersonsKeys(DictationHotkey key)
    {
        foreach (var step in Enum.GetValues<OnboardingStep>())
        {
            var page = OnboardingTexts.For(step, key);
            var all = string.Join(" ", [page.Title, page.Lead, page.Spoken, .. page.Points, .. page.Shortcuts.Select(shortcut => shortcut.Action)]);
            Assert.False(English.IsMatch(all), $"{step}: {English.Match(all).Value}");
            Assert.DoesNotContain("OpenClicky", all, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Clicky", all, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(page.Spoken));
            Assert.True(page.Spoken.Length < 160, $"{step}: la phrase dite est trop longue");
        }
        var dictateKey = key == DictationHotkey.RightShift ? "Maj droite" : "Ctrl droit";
        Assert.Contains(dictateKey, OnboardingTexts.For(OnboardingStep.Microphone, key).Spoken);
        Assert.Contains(OnboardingTexts.For(OnboardingStep.Privacy, key).Shortcuts, shortcut => shortcut.Keys == dictateKey);
    }

    [Fact]
    public void ModuleTitlesAreFrench()
    {
        foreach (var module in OnboardingSteps.Modules)
        {
            Assert.False(English.IsMatch(module.Title + " " + module.Summary), module.Title);
            Assert.NotEmpty(module.Steps);
        }
    }
}

public class DictationCheckTests
{
    [Fact]
    public void ASentenceSaidLoudEnoughPasses()
    {
        Assert.Equal(DictationCheckResult.Heard, DictationCheck.Evaluate("Bonjour tout le monde", 0.2));
        Assert.Equal(DictationCheckResult.TooShort, DictationCheck.Evaluate("Bonjour", 0.2));
        Assert.Equal(DictationCheckResult.NotHeard, DictationCheck.Evaluate("Bonjour tout le monde", 0.01));
        Assert.Equal(DictationCheckResult.NotHeard, DictationCheck.Evaluate(null, 0));
        Assert.Contains("Micro USB", DictationCheck.Message(DictationCheckResult.NotHeard, null, "Micro USB"));
        Assert.StartsWith("✓", DictationCheck.Message(DictationCheckResult.Heard, "Bonjour tout le monde", "Micro"));
    }
}

public class HardwareAdviceTests
{
    private static OnboardingVoiceModel Model(string id, long bytes, bool avx2, bool installed = false) =>
        new(id, id, OnboardingModelRole.Dictation, "", "", bytes, avx2, installed, false,
            installed ? OnboardingModelPhase.Installed : OnboardingModelPhase.NotInstalled, installed ? 1 : 0, null);

    private static readonly OnboardingVoiceModel[] Recommended = [Model("parakeet-ultra", 487_000_000, false), Model("pocket-estelle", 250_000_000, true)];

    [Fact]
    public void AComfortablePcGetsTheDownloadSizeAndNoWarning()
    {
        var profile = new HardwareProfile(32, "NVIDIA GeForce RTX 4090 Laptop GPU", 16, 400, "C:", 32, true);
        var advice = HardwareAdvice.Advise(profile, Recommended);
        Assert.All(advice, line => Assert.Equal(AdviceLevel.Good, line.Level));
        Assert.Contains(advice, line => line.Text.Contains("Téléchargement prévu : environ 0,7 Go"));
        Assert.Contains(advice, line => line.Text.Contains("compatibilité n’y est pas garantie"));
        Assert.Equal(2, HardwareAdvice.Proposed(profile, Recommended).Count);
        Assert.Contains("Mémoire vive : 32 Go", HardwareAdvice.Detected(profile));
        Assert.Contains("Carte graphique : NVIDIA GeForce RTX 4090 Laptop GPU (16 Go de mémoire vidéo)", HardwareAdvice.Detected(profile));
    }

    [Fact]
    public void NoAvx2DropsEstelleAndSaysWhy()
    {
        var profile = new HardwareProfile(16, null, null, 100, "C:", 4, false);
        Assert.Equal(["parakeet-ultra"], HardwareAdvice.Proposed(profile, Recommended).Select(model => model.Id));
        Assert.Contains(HardwareAdvice.Advise(profile, Recommended), line => line.Level == AdviceLevel.Warning && line.Text.Contains("AVX2"));
        Assert.Contains("Carte graphique : non détectée", HardwareAdvice.Detected(profile));
    }

    [Fact]
    public void ALowDiskBlocksAndInstalledModelsNeedNothing()
    {
        var full = new HardwareProfile(4, null, null, 1.2, "C:", 2, true);
        var advice = HardwareAdvice.Advise(full, Recommended);
        Assert.Contains(advice, line => line.Level == AdviceLevel.Blocking);
        Assert.Contains(advice, line => line.Level == AdviceLevel.Warning && line.Text.Contains("4 Go"));

        var installed = new[] { Model("parakeet-ultra", 487_000_000, false, installed: true), Model("pocket-estelle", 250_000_000, true, installed: true) };
        Assert.Contains(HardwareAdvice.Advise(full, installed), line => line.Text.Contains("rien à télécharger"));
        Assert.DoesNotContain(HardwareAdvice.Advise(full, installed), line => line.Level == AdviceLevel.Blocking);
    }
}

public class OnboardingProvidersTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private static (RouteOnboardingProviders Providers, ProviderCheckStore Store, List<AnswerSource> Ran, string Folder) Make(
        ProviderCredentials credentials, bool works)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"pley-onboarding-providers-{Guid.NewGuid():N}");
        var store = new ProviderCheckStore(Path.Combine(folder, "provider-checks.json"));
        var ran = new List<AnswerSource>();
        var providers = new RouteOnboardingProviders(() => { }, () => "claude-sonnet-4-6", () => new OpenClickyShellSettings(), () => credentials, store,
            (source, model, fingerprint, _, _, _, _) =>
            {
                ran.Add(source);
                return Task.FromResult(new ProviderCheck
                {
                    SourceId = source.Id(), Model = model, Fingerprint = fingerprint, CheckedAt = Noon, Works = works,
                    Message = works ? "Réponse en 1,0 s." : "Clé refusée.",
                });
            });
        return (providers, store, ran, folder);
    }

    private static void Clean(string folder)
    {
        try { Directory.Delete(folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public async Task WithoutAProviderNothingIsTestedNorClaimed()
    {
        var (providers, _, ran, folder) = Make(new ProviderCredentials(null, null, null), works: true);
        try
        {
            Assert.False(providers.Current().IsConfigured);
            Assert.False(providers.CanTest);
            var check = await providers.TestAsync(CancellationToken.None);
            Assert.Equal(OnboardingProviderCheckResult.NotTested, check.Result);
            Assert.Empty(ran);
        }
        finally { Clean(folder); }
    }

    [Fact]
    public async Task AKeyAloneIsNotTestedAndOnlyARealTestSaysItWorks()
    {
        var (providers, store, ran, folder) = Make(new ProviderCredentials(null, "sk-ant-test", null), works: true);
        try
        {
            var before = providers.Current();
            Assert.True(before.IsConfigured);
            Assert.Equal(AnswerSource.Anthropic.BillingLabel(), before.KindLabel);
            Assert.Equal(ProviderPage.NotTestedSentence, before.Status);
            Assert.True(providers.CanTest);

            var check = await providers.TestAsync(CancellationToken.None);
            Assert.Equal(OnboardingProviderCheckResult.Working, check.Result);
            Assert.Equal([AnswerSource.Anthropic], ran);
            Assert.StartsWith("Vérifié", check.Message);
            Assert.StartsWith("Vérifié", providers.Current().Status);
            Assert.NotNull(store.Current(AnswerSource.Anthropic, ProviderConnectionTest.Fingerprint(AnswerSource.Anthropic, new ProviderCredentials(null, "sk-ant-test", null)), "claude-sonnet-4-6"));
        }
        finally { Clean(folder); }
    }

    [Fact]
    public async Task AFailedTestSaysSoAndAnotherKeyIsNotTestedAgain()
    {
        var (providers, store, _, folder) = Make(new ProviderCredentials(null, "sk-ant-old", null), works: false);
        try
        {
            var check = await providers.TestAsync(CancellationToken.None);
            Assert.Equal(OnboardingProviderCheckResult.Failed, check.Result);
            Assert.StartsWith("Échec du test", check.Message);

            var other = new RouteOnboardingProviders(() => { }, () => "claude-sonnet-4-6", () => new OpenClickyShellSettings(),
                () => new ProviderCredentials(null, "sk-ant-new", null), store, (_, _, _, _, _, _, _) => throw new InvalidOperationException());
            Assert.Equal(ProviderPage.NotTestedSentence, other.Current().Status);
        }
        finally { Clean(folder); }
    }

    [Fact]
    public void TheRetiredClaudeCodePlanIsNeverShown()
    {
        var (providers, _, _, folder) = Make(new ProviderCredentials(null, null, null, claudeCodePlanOn: true, preferredAnswerSource: AnswerSource.ClaudeCodePlan), works: true);
        try
        {
            Assert.False(providers.Current().IsConfigured);
            Assert.False(providers.CanTest);
        }
        finally { Clean(folder); }
    }
}
