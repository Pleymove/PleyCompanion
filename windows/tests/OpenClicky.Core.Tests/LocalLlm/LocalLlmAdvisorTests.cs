// Pley Local : la configuration recommandée par l’accueil, d’après le matériel et les seules mesures du banc.

using OpenClicky.Core.LocalLlm;
using OpenClicky.Core.Speech.Transcribe;
using static OpenClicky.Core.Tests.LocalLlm.LocalHardwareTests;

namespace OpenClicky.Core.Tests.LocalLlm;

public sealed class LocalLlmAdvisorTests
{
    private const long Gb = 1024L * 1024 * 1024;

    // Trois modèles mesurés et un non mesuré, aux ordres de grandeur réels (Q4_K_M + projecteur).
    private static readonly LocalLlmModel Light = Model("light", 1.4, LocalLlmTier.Light, Measured(french: 8, tools: 6, tokensPerSecond: 22, memoryGb: 2.2));
    private static readonly LocalLlmModel Balanced = Model("balanced", 3.4, LocalLlmTier.Balanced, Measured(french: 10, tools: 8, tokensPerSecond: 9, memoryGb: 4.6));
    private static readonly LocalLlmModel Strong = Model("strong", 6.2, LocalLlmTier.Strong, Measured(french: 11, tools: 9, tokensPerSecond: 4.5, memoryGb: 7.8));
    private static readonly LocalLlmModel Unmeasured = Model("unmeasured", 2.0, LocalLlmTier.Balanced, null);
    private static readonly IReadOnlyList<LocalLlmModel> Catalog = [Light, Balanced, Strong, Unmeasured];

    [Fact]
    public void AnOfficePcWithoutGraphicsCardGetsTheProcessorPackageAndAModelFastEnough()
    {
        var advice = LocalLlmAdvisor.Recommend(Pc(ramGb: 16, logical: 8), Catalog);
        Assert.Equal(LlamaBackend.Cpu, advice.Package.Backend);
        Assert.Equal(CpuArchitecture.X64, advice.Package.Architecture);
        // Le modèle « le plus juste » génère 4,5 jetons/s sur 4 threads : trop lent pour une conversation.
        Assert.Equal("balanced", advice.Model?.Id);
        Assert.Equal(GpuOffload.None, advice.Offload);
        Assert.Equal(4, advice.Threads);
        Assert.True(advice.CanInstall);
    }

    [Fact]
    public void TheStrongestLevelNeedsTwentyFourGigabytesOnTheProcessor()
    {
        // Mesures réelles du banc : 8 jetons/s, assez pour le seuil, mais trop lent sur l’écran pour un PC de 16 Go.
        var fastStrong = Model("strong", 6.6, LocalLlmTier.Strong, Measured(french: 10, tools: 10, tokensPerSecond: 8, memoryGb: 9.1));
        IReadOnlyList<LocalLlmModel> catalog = [Light, Balanced, fastStrong];

        Assert.Equal("balanced", LocalLlmAdvisor.Recommend(Pc(ramGb: 16, logical: 8), catalog).Model?.Id);
        Assert.Equal("strong", LocalLlmAdvisor.Recommend(Pc(ramGb: 32, logical: 8), catalog).Model?.Id);
        // Avec une carte graphique assez grande, la règle de la mémoire vive ne s’applique pas.
        Assert.Equal("strong", LocalLlmAdvisor.Recommend(Pc(ramGb: 16, gpus: [new GpuInfo("NVIDIA GeForce RTX 4070", 12 * Gb, "10DE")]), catalog).Model?.Id);
    }

    [Fact]
    public void EightGigabytesOfMemoryGetTheLightModel()
    {
        var advice = LocalLlmAdvisor.Recommend(Pc(ramGb: 8, logical: 8), Catalog);
        Assert.Equal("light", advice.Model?.Id);
        Assert.True(advice.CanInstall);
    }

    [Fact]
    public void ADedicatedCardWithEnoughMemoryGetsVulkanAndTheStrongestModelThatFits()
    {
        var advice = LocalLlmAdvisor.Recommend(Pc(gpus: [new GpuInfo("NVIDIA GeForce RTX 4060", 8 * Gb, "10DE")]), Catalog);
        Assert.Equal(LlamaBackend.Vulkan, advice.Package.Backend);
        Assert.Equal(GpuOffload.Auto, advice.Offload);
        Assert.Equal("balanced", advice.Model?.Id); // 7,8 Go ne tiennent pas dans 8 Go moins 1 Go pour l’affichage
        Assert.Contains(advice.Lines, line => line.Text.Contains("NVIDIA GeForce RTX 4060", StringComparison.Ordinal) && line.Text.Contains("Vulkan", StringComparison.Ordinal));
    }

    [Fact]
    public void ASmallCardIsLeftAsideForTheProcessor()
    {
        var advice = LocalLlmAdvisor.Recommend(Pc(gpus: [new GpuInfo("NVIDIA GeForce MX450", 2 * Gb, "10DE")]), Catalog);
        Assert.Equal(LlamaBackend.Cpu, advice.Package.Backend);
        Assert.Equal(GpuOffload.None, advice.Offload);
        Assert.Contains(advice.Lines, line => line.Text.Contains("trop peu de mémoire vidéo", StringComparison.Ordinal));
    }

    [Fact]
    public void AnArmPcGetsTheArmProcessorPackageEvenWithItsIntegratedGpu()
    {
        var advice = LocalLlmAdvisor.Recommend(Pc(architecture: CpuArchitecture.Arm64, gpus: [new GpuInfo("Qualcomm(R) Adreno(TM) X1-85 GPU", 0, "QCOM")]), Catalog);
        Assert.Equal(LlamaBackend.Cpu, advice.Package.Backend);
        Assert.Equal(CpuArchitecture.Arm64, advice.Package.Architecture);
    }

    [Fact]
    public void AnUnmeasuredModelIsNeverRecommended()
    {
        var advice = LocalLlmAdvisor.Recommend(Pc(ramGb: 64, logical: 16), [Unmeasured]);
        Assert.Null(advice.Model);
        Assert.False(advice.CanInstall);
        Assert.Contains(advice.Lines, line => line.Level == AdviceLevel.Blocking);
    }

    [Fact]
    public void FourGigabytesOfMemoryAreNotEnoughAndSaySo()
    {
        var advice = LocalLlmAdvisor.Recommend(Pc(ramGb: 4), Catalog);
        Assert.Null(advice.Model);
        Assert.False(advice.CanInstall);
        Assert.Contains(advice.Lines, line => line.Level == AdviceLevel.Blocking && line.Text.Contains("4,0 Go", StringComparison.Ordinal));
    }

    [Fact]
    public void ASlowPcStillGetsTheLightestModelWithAWarning()
    {
        var slowCatalog = new[] { Model("slow", 1.4, LocalLlmTier.Light, Measured(french: 8, tools: 6, tokensPerSecond: 5, memoryGb: 2.2)) };
        var advice = LocalLlmAdvisor.Recommend(Pc(ramGb: 8, logical: 4), slowCatalog);
        Assert.Equal("slow", advice.Model?.Id);
        Assert.Contains(advice.Lines, line => line.Level == AdviceLevel.Warning);
        Assert.True(advice.CanInstall);
    }

    [Fact]
    public void AFullDiskBlocksTheInstallation()
    {
        var advice = LocalLlmAdvisor.Recommend(Pc(freeGb: 3), Catalog);
        Assert.False(advice.CanInstall);
        Assert.Contains(advice.Lines, line => line.Level == AdviceLevel.Blocking && line.Text.StartsWith("Espace disque insuffisant", StringComparison.Ordinal));
    }

    [Fact]
    public void TheSpeedOnThisPcIsCappedBothWays()
    {
        Assert.Equal(9 * 0.5, LocalLlmAdvisor.SpeedOnThisPc(Balanced, 1));
        Assert.Equal(9, LocalLlmAdvisor.SpeedOnThisPc(Balanced, 4));
        Assert.Equal(9 * 1.5, LocalLlmAdvisor.SpeedOnThisPc(Balanced, 8));
        Assert.Equal(0, LocalLlmAdvisor.SpeedOnThisPc(Unmeasured, 8));
    }

    [Fact]
    public void AnUnmeasuredModelSaysSoOnItsCard()
    {
        Assert.Equal(["Non évalué par le banc Pley Local."], LocalLlmCatalog.MeasureLines(Unmeasured));
        var lines = LocalLlmCatalog.MeasureLines(Balanced);
        Assert.StartsWith("Français : 10/12 · actions rapides : 8/10", lines[0], StringComparison.Ordinal);
        Assert.Contains("9 jetons par seconde", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void RunningMemoryIsMeasuredOrEstimatedFromTheFiles()
    {
        Assert.Equal((long)(4.6 * Gb), Balanced.RunningBytes);
        var estimated = (long)(Unmeasured.DownloadBytes * 1.25) + 512L * 1024 * 1024;
        Assert.Equal(estimated, Unmeasured.RunningBytes);
    }

    internal static LocalLlmModel Model(string id, double gigabytes, LocalLlmTier tier, LocalLlmMeasures? measures) => new(
        id, id, "Test", 4,
        new GgufFile("test/" + id, new string('a', 40), id + "-Q4_K_M.gguf", new string('b', 64), (long)(gigabytes * 0.8 * Gb), "Q4_K_M"),
        new GgufFile("test/" + id, new string('a', 40), "mmproj-" + id + ".gguf", new string('c', 64), (long)(gigabytes * 0.2 * Gb), "F16"),
        "Apache 2.0", false, true, tier, measures, "Modèle de test.");

    private static LocalLlmMeasures Measured(int french, int tools, double tokensPerSecond, double memoryGb) =>
        new(french, tools, 6, 2, tokensPerSecond, 2.5, 8, (long)(memoryGb * Gb), "test");
}
