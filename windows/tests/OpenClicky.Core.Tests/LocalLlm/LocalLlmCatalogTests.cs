// Pley Local : le catalogue réel, rempli avec les mesures du banc. Chaque modèle est épinglé et vérifiable, mesuré, et le
// conseiller choisit avec lui ce que l’étude recommande pour les PC types.

using OpenClicky.Core.LocalLlm;
using OpenClicky.Core.Speech.Transcribe;
using static OpenClicky.Core.Tests.LocalLlm.LocalHardwareTests;

namespace OpenClicky.Core.Tests.LocalLlm;

public sealed class LocalLlmCatalogTests
{
    private const long Gb = 1024L * 1024 * 1024;

    public static TheoryData<string> PinnedModels()
    {
        var data = new TheoryData<string>();
        foreach (var model in LocalLlmCatalog.Models) data.Add(model.Id);
        return data;
    }

    [Theory]
    [MemberData(nameof(PinnedModels))]
    public void EveryModelIsPinnedToACommitWithItsChecksumAndMeasured(string id)
    {
        var model = LocalLlmCatalog.Find(id)!;
        foreach (var file in new[] { model.Weights, model.Projector }.OfType<GgufFile>())
        {
            Assert.Null(GgufDownload.Refusal(file));
            Assert.Matches("^[0-9a-f]{40}$", file.Revision);
            Assert.Matches("^[0-9a-f]{64}$", file.Sha256);
            Assert.True(file.Bytes > 100_000_000);
            Assert.StartsWith("https://huggingface.co/", file.Url.AbsoluteUri, StringComparison.Ordinal);
        }
        var measures = Assert.IsType<LocalLlmMeasures>(model.Measures);
        Assert.InRange(measures.French, 0, 12);
        Assert.InRange(measures.Tools, 0, 10);
        Assert.True(measures.PeakMemoryBytes > 1 * Gb);
        Assert.False(model.LicenseRestricted);
        Assert.Equal(model.SeesImages, measures.Reading is not null);
    }

    [Fact]
    public void EachRecommendedLevelHasOneModelThatSeesTheScreen()
    {
        foreach (var tier in new[] { LocalLlmTier.Light, LocalLlmTier.Balanced, LocalLlmTier.Strong })
        {
            var model = Assert.Single(LocalLlmCatalog.Models, model => model.Tier == tier);
            Assert.True(model.SeesImages);
        }
        Assert.Equal(LocalLlmCatalog.Models.Select(model => model.Id).Distinct().Count(), LocalLlmCatalog.Models.Count);
    }

    [Fact]
    public void TheAdvisorPicksWhatTheStudyRecommendsForTypicalPcs()
    {
        Assert.Equal("qwen3.5-4b", LocalLlmAdvisor.Recommend(Pc(ramGb: 16, logical: 8)).Model?.Id);
        Assert.Equal("gemma-4-e2b", LocalLlmAdvisor.Recommend(Pc(ramGb: 8, logical: 8)).Model?.Id);
        Assert.Equal("qwen3.5-9b", LocalLlmAdvisor.Recommend(Pc(ramGb: 32, logical: 16)).Model?.Id);
        // 8 Go de mémoire vidéo moins 1 Go pour l’affichage : Qwen3.5 9B (près de 9 Go) ne tient pas.
        Assert.Equal("qwen3.5-4b", LocalLlmAdvisor.Recommend(Pc(gpus: [new GpuInfo("NVIDIA GeForce RTX 4060", 8 * Gb, "10DE")])).Model?.Id);
        Assert.Equal("qwen3.5-9b", LocalLlmAdvisor.Recommend(Pc(gpus: [new GpuInfo("NVIDIA GeForce RTX 4070", 12 * Gb, "10DE")])).Model?.Id);
    }

    [Fact]
    public void ImagesAreCappedLikeOnTheBench() => Assert.Equal(384, LocalLlmSettings.ImageMaxTokens);
}
