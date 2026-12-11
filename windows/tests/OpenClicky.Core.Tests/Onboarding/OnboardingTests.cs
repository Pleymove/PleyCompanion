// L’accueil de PleyCompanion : voix française seulement, essai de dictée, conseils matériels sans chiffre inventé et
// test réel du fournisseur. Le parcours, la reprise, les visites et les textes sont dans OnboardingFlowTests.cs.

using System.Text.RegularExpressions;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Core.Tests.Onboarding;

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
