// L’étape « Parlez au lieu de taper » de l’accueil (0.14, mission D) : vraie dictée reconnue (jamais un texte tapé),
// débit et temps restant du téléchargement, choix du modèle selon ce qui est installé et le matériel, sans changement
// silencieux ni exercice dont les prérequis manquent.

using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Onboarding.Voice;
using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.Tests.Onboarding;

public class DictationPracticeTests
{
    private static readonly Guid Take = Guid.NewGuid();

    [Fact]
    public void TypedTextIsNeverADictation()
    {
        var practice = new DictationPractice();
        var progress = practice.Evaluate("Je tape ce texte au clavier, il ne compte pas du tout.");
        Assert.Equal(0, progress.DictatedWords);
        Assert.False(progress.IsSuccess);
        Assert.Equal("", progress.Message);
    }

    [Fact]
    public void DictatedWordsInTheFieldValidateTheTrial()
    {
        var practice = new DictationPractice();
        practice.Inserted(Take, "Bonjour, je dicte", isFinal: false);
        practice.Inserted(Take, " ma première phrase", isFinal: false);
        practice.Inserted(Take, " avec PleyCompanion.", isFinal: true);
        var progress = practice.Evaluate("Bonjour, je dicte ma première phrase avec PleyCompanion.");
        Assert.Equal(8, progress.DictatedWords);
        Assert.True(progress.IsSuccess);
        Assert.True(progress.SawProgressiveInsertion);
        Assert.Equal(1, progress.Takes);
        Assert.Contains("8 mots", progress.Message);
    }

    [Fact]
    public void AFinalOnlyInsertionStillCountsButIsNotProgressive()
    {
        var practice = new DictationPractice();
        practice.Inserted(Take, "Une phrase dictée avec Parakeet en entier.", isFinal: true);
        var progress = practice.Evaluate("Une phrase dictée avec Parakeet en entier.");
        Assert.True(progress.IsSuccess);
        Assert.False(progress.SawProgressiveInsertion);
    }

    [Fact]
    public void DeletedWordsNoLongerCountAndTypedWordsAroundThemAreIgnored()
    {
        var practice = new DictationPractice();
        practice.Inserted(Take, "un deux trois quatre cinq six", isFinal: true);
        Assert.Equal(6, practice.DictatedWordsIn("Tapé : un deux trois quatre cinq six, tapé encore"));
        var progress = practice.Evaluate("un deux");
        Assert.Equal(2, progress.DictatedWords);
        Assert.False(progress.IsSuccess);
        Assert.Equal(0, practice.Evaluate("").DictatedWords);
        Assert.Contains("effacés", practice.Evaluate("").Message);
    }

    [Fact]
    public void CaseAccentsAndApostrophesMatchTheFieldAsWritten()
    {
        Assert.Equal(["l", "été", "à", "paris", "c", "est", "génial", "2026"], DictationPractice.Words("L’été à Paris, c'est génial ! 2026"));
        var practice = new DictationPractice();
        practice.Inserted(Take, "L’été à Paris, c’est génial", isFinal: true);
        Assert.Equal(7, practice.DictatedWordsIn("l’été à paris c’est GÉNIAL"));
    }

    [Fact]
    public void ResetStartsTheTrialAgain()
    {
        var practice = new DictationPractice();
        practice.Inserted(Take, "un deux trois quatre cinq", isFinal: true);
        practice.Reset();
        Assert.Equal(0, practice.Takes);
        Assert.False(practice.Evaluate("un deux trois quatre cinq").IsSuccess);
    }

    [Fact]
    public void TrackingStaysBounded()
    {
        var practice = new DictationPractice();
        var text = string.Join(' ', Enumerable.Range(0, 2000).Select(i => "mot" + i));
        practice.Inserted(Take, text, isFinal: true);
        Assert.Equal(DictationPractice.MaxTrackedWords, practice.DictatedWordsIn(text));
    }

    [Theory]
    [InlineData("Bonjour", "je dicte", true, " je dicte")]
    [InlineData("Bonjour ", "je dicte", true, "je dicte")]
    [InlineData("", "je dicte", true, "je dicte")]
    [InlineData("Bonjour", ", je dicte", true, ", je dicte")]
    [InlineData("l’", "eau", true, "eau")]
    [InlineData("Bonjour", " je dicte", true, " je dicte")]
    [InlineData("Bonjour", "je dicte", false, "je dicte")]
    public void OnlyTheFirstSegmentOfATakeGetsASeparatingSpace(string before, string segment, bool first, string expected) =>
        Assert.Equal(expected, DictationPractice.JoinAtCaret(before, segment, first));
}

public class DownloadMeterTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RateAndRemainingTimeComeFromTheLastSeconds()
    {
        var meter = new DownloadMeter();
        meter.Sample(Start, 0);
        Assert.Null(meter.BytesPerSecond);
        for (var second = 1; second <= 10; second++) meter.Sample(Start.AddSeconds(second), second * 10_000_000L);
        Assert.Equal(10_000_000, meter.BytesPerSecond!.Value, 3);
        Assert.Equal(TimeSpan.FromSeconds(183), meter.Remaining(1_930_000_000L)!.Value);
        Assert.Equal("100 Mo sur 1,93 Go · 10,0 Mo/s · environ 4 min restantes", meter.Describe(1_930_000_000L));
    }

    [Fact]
    public void AResumeStartsTheMeasureAgain()
    {
        var meter = new DownloadMeter();
        meter.Sample(Start, 500_000_000);
        meter.Sample(Start.AddSeconds(5), 600_000_000);
        Assert.NotNull(meter.BytesPerSecond);
        meter.Sample(Start.AddSeconds(6), 100_000_000);
        Assert.Null(meter.BytesPerSecond);
        Assert.StartsWith("100 Mo sur", meter.Describe(2_830_493_984));
    }

    [Theory]
    [InlineData(2_830_493_984L, "2,83 Go")]
    [InlineData(487_000_000L, "487 Mo")]
    [InlineData(14_302_261_728L, "14,3 Go")]
    public void SizesReadLikeTheCatalog(long bytes, string expected) => Assert.Equal(expected, DownloadMeter.Size(bytes));

    [Fact]
    public void DurationsAreShortAndFrench()
    {
        Assert.Equal("moins d’une minute restante", DownloadMeter.Duration(TimeSpan.FromSeconds(30)));
        Assert.Equal("environ 2 min restantes", DownloadMeter.Duration(TimeSpan.FromSeconds(61)));
        Assert.Equal("environ 1 h 05 restantes", DownloadMeter.Duration(TimeSpan.FromMinutes(65)));
        Assert.Equal("850 ko/s", DownloadMeter.Rate(850_000));
    }
}

public class VoiceStepPlanTests
{
    private static OnboardingVoiceModel Voxtral(OnboardingModelPhase phase = OnboardingModelPhase.NotInstalled, bool selected = false, string? error = null) =>
        new("voxtral-mini-4b-realtime-2602-gguf--q4-k-m", "Voxtral Mini 4B Realtime · Q4_K_M", OnboardingModelRole.Dictation, "", "2,83 Go",
            2_830_493_984, false, phase == OnboardingModelPhase.Installed, selected, phase, phase == OnboardingModelPhase.Installed ? 1 : 0.4, error, IsStreaming: true);

    private static readonly OnboardingVoiceModel Parakeet =
        new("parakeet-ultra", "Parakeet Ultra", OnboardingModelRole.Dictation, "", "487 Mo", 487_000_000, false, false, false,
            OnboardingModelPhase.NotInstalled, 0, null);

    private static readonly CurrentDictation Nothing = new(null, "Moonshine (anglais)", IsLocal: true, IsReady: true, HearsFrench: false, IsStreaming: false);
    private static readonly VoiceHardwareAdvice Fine = new(VoiceHardwareVerdict.Comfortable, true, "Votre PC convient : sur le GPU.");

    [Fact]
    public void AFreshInstallIsOfferedVoxtralAndNoTrialYet()
    {
        var plan = VoiceStepPlanner.Decide(Voxtral(), Parakeet, Nothing, Fine);
        Assert.Equal(VoiceStepStage.Offer, plan.Stage);
        Assert.Equal("voxtral-mini-4b-realtime-2602-gguf--q4-k-m", plan.Model!.Id);
        Assert.Null(plan.Alternative);
        Assert.True(plan.CanDownload);
        Assert.False(plan.CanPractice);
        Assert.Contains("2,83 Go", plan.Detail);
        Assert.Contains("Votre PC convient", plan.Detail);
    }

    private static readonly OnboardingVoiceModel InstalledParakeet = Parakeet with { IsInstalled = true, Phase = OnboardingModelPhase.Installed, Progress = 1 };

    [Fact]
    public void AnInstalledLighterModelIsOfferedForUseNotDownloadedAgain()
    {
        // Revue Codex (PR 86) : PC trop juste, Parakeet déjà installé mais Moonshine choisi.
        var weak = new VoiceHardwareAdvice(VoiceHardwareVerdict.Insufficient, true, "Pas de carte graphique compatible.");
        var plan = VoiceStepPlanner.Decide(Voxtral(), InstalledParakeet, Nothing, weak);
        Assert.Equal(VoiceStepStage.Ready, plan.Stage);
        Assert.Equal("parakeet-ultra", plan.Model!.Id);
        Assert.True(plan.Model.IsInstalled);
        Assert.False(plan.CanPractice);
        Assert.False(plan.SuggestRecommended);
        Assert.Contains("sans rien télécharger", plan.Detail);
    }

    [Fact]
    public void AnInstalledLighterModelStillLetsAFitPcAddVoxtral()
    {
        var plan = VoiceStepPlanner.Decide(Voxtral(), InstalledParakeet, Nothing, Fine);
        Assert.Equal(VoiceStepStage.Ready, plan.Stage);
        Assert.Equal("parakeet-ultra", plan.Model!.Id);
        Assert.True(plan.SuggestRecommended);
    }

    [Fact]
    public void AnInstalledVoxtralSkipsTheDownload()
    {
        var current = new CurrentDictation("voxtral-mini-4b-realtime-2602-gguf--q4-k-m", "Voxtral", true, true, true, true);
        var plan = VoiceStepPlanner.Decide(Voxtral(OnboardingModelPhase.Installed, selected: true), Parakeet, current, Fine);
        Assert.Equal(VoiceStepStage.Ready, plan.Stage);
        Assert.Null(plan.Model);
        Assert.True(plan.CanPractice);
    }

    [Fact]
    public void AnotherInstalledFrenchModelIsKeptAndVoxtralOnlySuggested()
    {
        var current = new CurrentDictation("parakeet-ultra", "Parakeet Ultra", true, true, true, false);
        var plan = VoiceStepPlanner.Decide(Voxtral(), Parakeet, current, Fine);
        Assert.Equal(VoiceStepStage.Ready, plan.Stage);
        Assert.True(plan.CanPractice);
        Assert.True(plan.SuggestRecommended);
        Assert.Contains("rien à télécharger", plan.Detail);
    }

    [Fact]
    public void AnInstalledButUnusedVoxtralIsNeverSwitchedSilently()
    {
        var current = new CurrentDictation("parakeet-ultra", "Parakeet Ultra", true, true, true, false);
        var plan = VoiceStepPlanner.Decide(Voxtral(OnboardingModelPhase.Installed), Parakeet, current, Fine);
        Assert.Equal(VoiceStepStage.Ready, plan.Stage);
        Assert.NotNull(plan.Model);
        Assert.Contains("garder votre choix", plan.Detail);
    }

    [Fact]
    public void AWeakPcIsToldWhyAndOfferedTheLighterModel()
    {
        var weak = new VoiceHardwareAdvice(VoiceHardwareVerdict.Insufficient, true, "Mémoire insuffisante : environ 3,9 Go nécessaires, 4,0 Go de mémoire vive.");
        var plan = VoiceStepPlanner.Decide(Voxtral(), Parakeet, Nothing, weak);
        Assert.Equal(VoiceStepStage.TooWeak, plan.Stage);
        Assert.Equal("parakeet-ultra", plan.Alternative!.Id);
        Assert.NotNull(plan.Model);
        Assert.Contains("Le choix vous appartient", plan.Detail);
        Assert.False(plan.CanPractice);
    }

    [Fact]
    public void ATightPcGetsTheLighterModelAsAnOption()
    {
        var tight = new VoiceHardwareAdvice(VoiceHardwareVerdict.Tight, true, "Sur le processeur, le temps réel n’est pas garanti.");
        var plan = VoiceStepPlanner.Decide(Voxtral(), Parakeet, Nothing, tight);
        Assert.Equal(VoiceStepStage.Offer, plan.Stage);
        Assert.Equal("parakeet-ultra", plan.Alternative!.Id);
    }

    [Fact]
    public void AFullDiskDisablesTheDownloadAndSaysWhy()
    {
        var full = new VoiceHardwareAdvice(VoiceHardwareVerdict.Comfortable, false, "Sur le GPU.");
        var plan = VoiceStepPlanner.Decide(Voxtral(), Parakeet, Nothing, full);
        Assert.False(plan.CanDownload);
        Assert.Contains("Espace disque insuffisant", plan.Detail);
    }

    [Fact]
    public void ARunningDownloadIsShownWhateverElseIsInstalled()
    {
        var current = new CurrentDictation("parakeet-ultra", "Parakeet Ultra", true, true, true, false);
        var plan = VoiceStepPlanner.Decide(Voxtral(OnboardingModelPhase.Downloading), Parakeet, current, Fine);
        Assert.Equal(VoiceStepStage.Downloading, plan.Stage);
        Assert.True(plan.CanPractice);
        Assert.Equal(VoiceStepStage.Installing, VoiceStepPlanner.Decide(Voxtral(OnboardingModelPhase.Unpacking), Parakeet, Nothing, Fine).Stage);
    }

    [Fact]
    public void AFailedDownloadSaysItWillResume()
    {
        var plan = VoiceStepPlanner.Decide(Voxtral(OnboardingModelPhase.Failed, error: "Connexion perdue."), Parakeet, Nothing, Fine);
        Assert.Equal(VoiceStepStage.Failed, plan.Stage);
        Assert.Contains("Connexion perdue. Vérifiez", plan.Detail);
        Assert.Contains("reprendra", plan.Detail);
    }

    [Fact]
    public void WithoutVoxtralInTheCatalogTheLighterModelIsOffered()
    {
        var plan = VoiceStepPlanner.Decide(null, Parakeet, Nothing, null);
        Assert.Equal(VoiceStepStage.Offer, plan.Stage);
        Assert.Equal("parakeet-ultra", plan.Model!.Id);
    }

    [Fact]
    public void AnOnlineServiceThatIsNotVerifiedIsNoTrial()
    {
        var online = new CurrentDictation(null, "AssemblyAI", IsLocal: false, IsReady: false, HearsFrench: true, IsStreaming: false);
        var plan = VoiceStepPlanner.Decide(Voxtral(), Parakeet, online, Fine);
        Assert.Equal(VoiceStepStage.Offer, plan.Stage);
        Assert.False(plan.CanPractice);
    }
}

public class VoiceHardwareTests
{
    private static readonly TranscribeCppSpec Q4 = TranscribeCppModels.VoxtralMiniQ4;

    [Fact]
    public void ADedicatedGpuWithRoomIsComfortable()
    {
        var pc = new HardwareSnapshot(32L << 30, "NVIDIA GeForce RTX 4070", 12L << 30, false, 200_000_000_000);
        var advice = VoiceHardware.Advise(Q4, pc, 0, engineKnown: true);
        Assert.Equal(VoiceHardwareVerdict.Comfortable, advice.Verdict);
        Assert.True(advice.DiskIsEnough);
        Assert.StartsWith("Votre PC convient", advice.Summary);
    }

    [Fact]
    public void TooLittleMemoryIsInsufficient()
    {
        var pc = new HardwareSnapshot(6L << 30, null, 0, false, 200_000_000_000);
        Assert.Equal(VoiceHardwareVerdict.Insufficient, VoiceHardware.Advise(Q4, pc, 0, engineKnown: true).Verdict);
        Assert.Equal(VoiceHardwareVerdict.Insufficient, VoiceHardware.Advise(Q4, pc, 0, engineKnown: false).Verdict);
    }

    [Fact]
    public void WithoutTheEngineDevicesAProcessorFitIsNotCalledTight()
    {
        var pc = new HardwareSnapshot(32L << 30, null, 0, false, 200_000_000_000);
        Assert.Equal(VoiceHardwareVerdict.Tight, VoiceHardware.Advise(Q4, pc, 0, engineKnown: true).Verdict);
        var unknown = VoiceHardware.Advise(Q4, pc, 0, engineKnown: false);
        Assert.Equal(VoiceHardwareVerdict.Unknown, unknown.Verdict);
        Assert.Contains("estimation", unknown.Summary);
    }

    [Fact]
    public void APartialDownloadLowersTheSpaceNeeded()
    {
        var pc = new HardwareSnapshot(32L << 30, "GPU", 12L << 30, false, 1_500_000_000);
        Assert.False(VoiceHardware.Advise(Q4, pc, 0, engineKnown: true).DiskIsEnough);
        Assert.True(VoiceHardware.Advise(Q4, pc, Q4.File.Bytes - 100_000_000, engineKnown: true).DiskIsEnough);
    }
}
