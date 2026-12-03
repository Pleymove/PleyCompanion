using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.Tests.Speech.Catalog;

public sealed class VoiceCatalogPresentationTests
{
    private const string AppVersion = "0.14.0";
    private static readonly HardwareProfile BigPc = new(64L * 1024 * 1024 * 1024, 16L * 1024 * 1024 * 1024, "GPU");
    private static readonly HardwareProfile SmallPc = new(8L * 1024 * 1024 * 1024, null, null);

    private static IReadOnlyList<VoiceCatalogModel> BuiltIn => VoiceCatalogStore.ParseBuiltIn(VoiceCatalogStore.ReadEmbedded(), AppVersion)!.Models;

    private static IReadOnlyList<VoiceCatalogModel> Handy =>
        HandyCatalog.ToEntries(HandyCatalog.Parse(HandyCatalog.ReadEmbedded())!, HandyCatalog.EmbeddedVersion);

    [Fact]
    public void AMeasuredModelShowsItsPublishedFiguresWithTheirSource()
    {
        var parakeet = BuiltIn.Single(model => model.Id == "parakeet-v3");
        var card = VoiceCatalogPresentation.Describe(parakeet, BigPc, installed: false, AppVersion);

        Assert.Equal(CatalogStatus.Available, card.Status);
        Assert.True(card.CanDownload);
        Assert.StartsWith("Erreur en français : 5,2 % de mots (FLEURS", card.Accuracy);
        Assert.Contains("FLEURS", card.Accuracy);
        Assert.Equal("Usage professionnel autorisé", card.ProfessionalUse);
    }

    [Fact]
    public void NothingPublishedMeansNotEvaluatedNeverAScore()
    {
        var tiny = BuiltIn.Single(model => model.Id == "whisper-tiny");

        Assert.Equal("Précision en français : non évaluée", VoiceCatalogPresentation.AccuracyText(tiny));
        Assert.Equal("Vitesse : non évaluée", VoiceCatalogPresentation.SpeedText(tiny));
    }

    [Fact]
    public void AHandyModelShowsItsFleursErrorAndItsSpeedOnTheBenchmarkMachine()
    {
        var mini = Handy.Single(model => model.Id == "voxtral-mini-4b-realtime-2602-gguf");

        Assert.Matches(@"^Erreur en français : \d+(,\d)? % de mots \(FLEURS fr \(test\)\)$", VoiceCatalogPresentation.AccuracyText(mini));
        Assert.Contains("temps réel (AMD Ryzen 7 PRO 4750U", VoiceCatalogPresentation.SpeedText(mini));
    }

    [Fact]
    public void AModelForAnEngineThisVersionLacksSaysSo()
    {
        var mini = Handy.Single(model => model.Id == "voxtral-mini-4b-realtime-2602-gguf");
        var card = VoiceCatalogPresentation.Describe(mini, BigPc, installed: false, AppVersion);

        if (InferenceEngineRegistry.Find(InferenceEngineRegistry.TranscribeCpp) is null)
        {
            Assert.Equal(CatalogStatus.NeedsEngine, card.Status);
            Assert.Contains("transcribe.cpp", card.StatusText);
            Assert.False(card.CanDownload);
        }
        else
        {
            Assert.NotEqual(CatalogStatus.NeedsEngine, card.Status);
        }
    }

    [Fact]
    public void AModelWithoutAVerifiableFileIsListedWithItsReason()
    {
        var blocked = BuiltIn.Single(model => model.Id == "parakeet-v3") with { Download = null, Blocked = "Source du modèle non vérifiable." };

        var card = VoiceCatalogPresentation.Describe(blocked, BigPc, installed: false, AppVersion);

        Assert.Equal(CatalogStatus.NotDownloadable, card.Status);
        Assert.Equal("Source du modèle non vérifiable.", card.StatusText);
    }

    [Fact]
    public void MemoryIsEstimatedFromTheWeightsAndComparedWithThisPc()
    {
        var plain = VoiceCatalogTests.FilesModel("big-model");
        var model = plain with { Download = plain.Download! with { Files = [plain.Download.Files![0] with { Bytes = 12_000_000_000 }] } };

        Assert.Equal(14_400_000_000, VoiceCatalogPresentation.NeededMemory(model));
        Assert.StartsWith("Mémoire estimée : ", VoiceCatalogPresentation.MemoryText(model, SmallPc));
        var (status, text) = VoiceCatalogPresentation.Status(model, SmallPc, installed: false, AppVersion);
        if (status != CatalogStatus.Available && status != CatalogStatus.TooHeavy) return; // engine of the test entry not runnable here
        Assert.Equal(CatalogStatus.TooHeavy, status);
        Assert.StartsWith("Trop lourd pour ce PC", text);
        Assert.Equal(CatalogStatus.Installed, VoiceCatalogPresentation.Status(model, SmallPc, installed: true, AppVersion).Status);
    }

    [Fact]
    public void SearchAndFiltersNarrowTheCatalog()
    {
        var cards = BuiltIn.Concat(Handy).Select(model => VoiceCatalogPresentation.Describe(model, BigPc, installed: model.Id == "parakeet-ultra", AppVersion)).ToList();

        Assert.Single(cards, card => VoiceCatalogPresentation.Matches(card, null, CatalogFilter.Installed));
        Assert.Contains(cards, card => VoiceCatalogPresentation.Matches(card, "voxtral mini", CatalogFilter.All));
        Assert.DoesNotContain(cards, card => VoiceCatalogPresentation.Matches(card, "voxtral mini", CatalogFilter.All) && !card.Model.Name.Contains("Voxtral", StringComparison.OrdinalIgnoreCase));
        Assert.All(cards.Where(card => VoiceCatalogPresentation.Matches(card, null, CatalogFilter.Experimental)),
            card => Assert.Equal(VoiceModelTier.Experimental, card.Model.Tier));
        Assert.All(cards.Where(card => VoiceCatalogPresentation.Matches(card, null, CatalogFilter.Compatible)), card => Assert.False(card.IsProblem));
        Assert.All(cards.Where(card => VoiceCatalogPresentation.Matches(card, null, CatalogFilter.French)),
            card => Assert.True(card.Model.Languages.Count == 0 || card.Model.Languages.Contains("fr")));
    }

    [Fact]
    public void InstalledComesFirstThenWhatCanRun()
    {
        var cards = BuiltIn.Concat(Handy).Select(model => VoiceCatalogPresentation.Describe(model, BigPc, installed: model.Id == "whisper-tiny", AppVersion));

        var ordered = VoiceCatalogPresentation.Ordered(cards);

        Assert.Equal("whisper-tiny", ordered[0].Model.Id);
        var firstProblem = ordered.ToList().FindIndex(card => card.IsProblem && card.Status != CatalogStatus.TooHeavy);
        if (firstProblem >= 0) Assert.DoesNotContain(ordered.Skip(firstProblem), card => card.Status == CatalogStatus.Available);
    }

    [Fact]
    public void TheHeaderSaysWhenTheCatalogWasLastChecked()
    {
        var now = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

        Assert.StartsWith("Pas encore vérifié", VoiceCatalogPresentation.RefreshText(new VoiceCatalogRefreshState()));
        var text = VoiceCatalogPresentation.RefreshText(new VoiceCatalogRefreshState { LastChecked = now, LastOutcome = VoiceCatalogRefreshOutcome.UpToDate }, now);
        Assert.StartsWith("Vérifié aujourd’hui à ", text);
        Assert.EndsWith("· à jour", text);
        Assert.Contains("hors ligne", VoiceCatalogPresentation.RefreshText(
            new VoiceCatalogRefreshState { LastChecked = now, LastOutcome = VoiceCatalogRefreshOutcome.Unreachable }, now));
    }
}
