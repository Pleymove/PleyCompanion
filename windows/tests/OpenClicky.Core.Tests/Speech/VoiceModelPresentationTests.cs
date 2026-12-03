using OpenClicky.Core.Speech;
using Xunit;

namespace OpenClicky.Core.Tests.Speech;

public sealed class VoiceModelPresentationTests
{
    [Fact]
    public void ThePreferredFrenchSetupIsTheRecommendedOne()
    {
        var recommended = VoiceModelCatalog.Recognition.Select(model => model.Info)
            .Append(VoiceModelCatalog.Moonshine)
            .Concat(VoiceModelCatalog.Synthesis.Select(model => model.Info))
            .Where(model => model.IsRecommended)
            .Select(model => model.Id);
        Assert.Equal(["parakeet-ultra", "pocket-estelle"], recommended);
    }

    [Fact]
    public void EveryModelHasBothScoresOnTheBar()
    {
        // The transcribe.cpp models (Voxtral) show no 1-to-5 bars: their cards give only published figures (Mission 2).
        var models = VoiceModelCatalog.Recognition.Where(model => model.Engine != LocalSttEngine.TranscribeCpp).Select(model => model.Info)
            .Append(VoiceModelCatalog.Moonshine)
            .Concat(VoiceModelCatalog.Synthesis.Select(model => model.Info));
        Assert.All(models, model =>
        {
            Assert.InRange(model.Quality, 1, VoiceModelPresentation.ScoreSteps);
            Assert.InRange(model.Speed, 1, VoiceModelPresentation.ScoreSteps);
        });
        Assert.True(VoiceModelCatalog.ParakeetUltra.Info.Quality > VoiceModelCatalog.ParakeetV3.Info.Quality);
        Assert.All(VoiceModelCatalog.Recognition.Where(model => model.Engine == LocalSttEngine.TranscribeCpp), model =>
        {
            Assert.Equal(0, model.Info.Quality);
            Assert.Equal(0, model.Info.Speed);
        });
    }

    [Theory]
    [InlineData(0.0, "465 Mio", "Téléchargement · 0 % sur 465 Mio")]
    [InlineData(0.468, "465 Mio", "Téléchargement · 46 % sur 465 Mio")]
    [InlineData(1.4, "67 Mo", "Téléchargement · 100 % sur 67 Mo")]
    [InlineData(double.NaN, "350 Mo", "Téléchargement · 0 % sur 350 Mo")]
    [InlineData(0.5, "Environ 250 Mo", "Téléchargement · 50 % sur environ 250 Mo")]
    [InlineData(0.25, "", "Téléchargement · 25 %")]
    public void DownloadProgressReadsInFrench(double fraction, string size, string expected) =>
        Assert.Equal(expected, VoiceModelPresentation.DownloadProgress(fraction, size));

    [Fact]
    public void BadgesPutTheActiveRoleFirst()
    {
        var ultra = VoiceModelCatalog.ParakeetUltra.Info;
        Assert.Equal(["Actif · dictée", "Recommandé"], VoiceModelPresentation.Badges(ultra, installed: true, "Actif · dictée"));
        Assert.Equal(["Installé", "Recommandé"], VoiceModelPresentation.Badges(ultra, installed: true, null));
        Assert.Equal(["Recommandé"], VoiceModelPresentation.Badges(ultra, installed: false, null));
        Assert.Empty(VoiceModelPresentation.Badges(VoiceModelCatalog.ParakeetV3.Info, installed: false, null));
    }

    [Fact]
    public void ScoresAreClampedAndSpokenOutOfFive()
    {
        Assert.Equal(5, VoiceModelPresentation.Steps(9));
        Assert.Equal(0, VoiceModelPresentation.Steps(-1));
        Assert.Equal("Précision 4 sur 5", VoiceModelPresentation.ScoreDescription(VoiceModelPresentation.QualityLabel(true), 4));
        Assert.Equal("Naturel", VoiceModelPresentation.QualityLabel(false));
    }

    [Fact]
    public void RemovalAsksWithTheSizeToDownloadAgain() =>
        Assert.Equal("Supprimer Pocket TTS · Estelle de ce PC ? Il faudra le télécharger de nouveau (environ 250 Mo) pour l’utiliser.",
            VoiceModelPresentation.RemovalQuestion(VoiceModelCatalog.Pocket.Info));
}
