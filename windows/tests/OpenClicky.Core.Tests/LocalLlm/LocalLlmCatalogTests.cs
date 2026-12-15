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
        foreach (var file in new[] { model.Weights, model.Projector }.Concat(model.ExtraParts).OfType<GgufFile>())
        {
            Assert.Null(GgufDownload.Refusal(file));
            Assert.Matches("^[0-9a-f]{40}$", file.Revision);
            Assert.Matches("^[0-9a-f]{64}$", file.Sha256);
            Assert.True(file.Bytes > 100_000_000);
            Assert.StartsWith("https://huggingface.co/", file.Url.AbsoluteUri, StringComparison.Ordinal);
        }
        if (model.Experimental)
        {
            // Expérimental : ce qui a été mesuré et ce qui reste à mesurer est dit, jamais un chiffre inventé.
            Assert.Equal(LocalLlmTier.Pro, model.Tier);
            Assert.NotEmpty(model.Notes);
            Assert.Equal(model.Notes, LocalLlmCatalog.MeasureLines(model));
            Assert.False(model.LicenseRestricted);
            return;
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
    public void Qwen4ComesInTwoPartsFromItsQuantizationFolder()
    {
        var full = LocalLlmCatalog.Find("qwen4-35b-a3b-q4km")!;
        var compact = LocalLlmCatalog.Find("qwen4-35b-a3b-iq2xxs")!;
        Assert.Equal("https://huggingface.co/unsloth/Qwen4-35B-A3B-GGUF/resolve/3260a77d6f04ad2a5b227b1915b6a1d148140fad/UD-Q4_K_M/Qwen4-35B-A3B-UD-Q4_K_M-00001-of-00002.gguf",
            full.Weights.Url.AbsoluteUri);
        // llama.cpp charge la 2e partie seule quand elle est à côté de la 1re, sous le même nom.
        Assert.Equal(full.Weights.FileName.Replace("00001-of", "00002-of", StringComparison.Ordinal), Assert.Single(full.ExtraParts).FileName);
        Assert.Equal(compact.Weights.FileName.Replace("00001-of", "00002-of", StringComparison.Ordinal), Assert.Single(compact.ExtraParts).FileName);
        Assert.Equal(full.Weights.Bytes + full.ExtraParts[0].Bytes + full.Projector!.Bytes, full.DownloadBytes);
        Assert.True(full.MixtureOfExperts && compact.MixtureOfExperts);
        Assert.Contains("per_layer_token_embd=CPU", full.ServerArguments);
        Assert.Equal("off", full.ServerArguments[full.ServerArguments.ToList().IndexOf("--reasoning") + 1]);
    }

    [Fact]
    public void ANvidiaCardGetsQwen4WithCudaTheProProfile()
    {
        // Portable RTX 4090 (16 Go) et 32 Go : Qwen4 complet, experts en mémoire vive, environ 9 Go de cache sur la carte.
        var laptop = LocalLlmAdvisor.Recommend(Pc(ramGb: 32, gpus: [new GpuInfo("NVIDIA GeForce RTX 4090 Laptop GPU", 16 * Gb, "10DE", "32.0.15.6094")]));
        Assert.Equal("qwen4-35b-a3b-q4km", laptop.Model?.Id);
        Assert.Equal("cuda-12.4-x64", laptop.Package.Id);
        Assert.Equal(16 * 1024 - LocalLlmAdvisor.ExpertCacheReserveMib, laptop.MoeCacheMib);
        Assert.Equal(32768, laptop.ContextTokens);
        Assert.True(laptop.CanInstall);
        // Seulement 16 Go de mémoire vive : la version compacte, entièrement sur la carte.
        var compact = LocalLlmAdvisor.Recommend(Pc(ramGb: 16, gpus: [new GpuInfo("NVIDIA GeForce RTX 4080", 16 * Gb, "10DE")]));
        Assert.Equal("qwen4-35b-a3b-iq2xxs", compact.Model?.Id);
        Assert.Null(compact.MoeCacheMib);
        // RTX 50 avec un pilote récent : CUDA 13.5.
        Assert.Equal("cuda-13.5-x64", LocalLlmAdvisor.Recommend(Pc(ramGb: 64, gpus: [new GpuInfo("NVIDIA GeForce RTX 5080", 16 * Gb, "10DE", "32.0.15.8129")])).Package.Id);
        Assert.Equal("cuda-12.4-x64", LocalLlmAdvisor.Recommend(Pc(ramGb: 64, gpus: [new GpuInfo("NVIDIA GeForce RTX 5080", 16 * Gb, "10DE", "32.0.15.6094")])).Package.Id);
        // 8 Go de mémoire vidéo : trop peu pour un cache utile, llama.cpp place lui-même.
        var small = LocalLlmAdvisor.Recommend(Pc(ramGb: 32, gpus: [new GpuInfo("NVIDIA GeForce RTX 4060", 8 * Gb, "10DE")]));
        Assert.Equal("qwen4-35b-a3b-q4km", small.Model?.Id);
        Assert.Null(small.MoeCacheMib);
        // Un pilote ancien est signalé.
        Assert.Contains(LocalLlmAdvisor.Recommend(Pc(ramGb: 32, gpus: [new GpuInfo("NVIDIA GeForce RTX 3080", 10 * Gb, "10DE", "31.0.15.3640")])).Lines,
            line => line.Level == AdviceLevel.Warning && line.Text.Contains("pilote NVIDIA (536.40)", StringComparison.Ordinal));
        // Une carte AMD ne reçoit jamais le profil Pro.
        Assert.NotEqual(LocalLlmTier.Pro, LocalLlmAdvisor.Recommend(Pc(ramGb: 32, gpus: [new GpuInfo("AMD Radeon RX 7900 XTX", 24 * Gb, "1002")])).Model?.Tier);
    }

    [Fact]
    public void ImagesAreCappedLikeOnTheBench() => Assert.Equal(384, LocalLlmSettings.ImageMaxTokens);
}
