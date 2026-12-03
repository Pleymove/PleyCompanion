// Where a transcribe.cpp model would run on a given PC, and how the card says it: estimates, never a guarantee.

using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.Tests.Speech.Transcribe;

public class HardwareFitTests
{
    private const long GiB = 1L << 30;

    private static HardwareSnapshot Pc(long ram, string? gpu, long vram, bool integrated = false, long disk = 500 * GiB) =>
        new(ram, gpu, vram, integrated, disk);

    [Fact]
    public void VoxtralRealtimeFitsComfortablyOnASixteenGigabyteLaptopGpu()
    {
        var fit = HardwareFit.Assess(TranscribeCppModels.VoxtralMiniQ5, Pc(32 * GiB, "NVIDIA GeForce RTX 4090 Laptop GPU", 16 * GiB));
        Assert.Equal(HardwarePlacement.Gpu, fit.Placement);
        Assert.Equal(HardwareVerdict.Comfortable, fit.Verdict);
        Assert.Contains("estimation", fit.Summary);
        Assert.Contains("16,0 Go", fit.Summary);
    }

    [Fact]
    public void VoxtralSmallIsNeverPromisedOnASixteenGigabyteGpu()
    {
        // 14.3 GB of weights plus the decoder cache and buffers: too tight for 16 GB beside the display.
        var fit = HardwareFit.Assess(TranscribeCppModels.VoxtralSmallQ4, Pc(32 * GiB, "NVIDIA GeForce RTX 4090 Laptop GPU", 16 * GiB));
        Assert.NotEqual(HardwarePlacement.Gpu, fit.Placement);
        Assert.Contains("Trop juste pour les 16,0 Go du GPU", fit.Summary);
        Assert.Equal(HardwarePlacement.Cpu, fit.Placement);
        Assert.Equal(HardwareVerdict.Tight, fit.Verdict);
        Assert.Contains("lente", fit.Summary);
    }

    [Fact]
    public void AModelLargerThanTheWholeGpuSaysSo()
    {
        var fit = HardwareFit.Assess(TranscribeCppModels.VoxtralSmallQ4, Pc(64 * GiB, "GPU 8 Go", 8 * GiB));
        Assert.Contains("Trop grand pour les 8,0 Go du GPU", fit.Summary);
        Assert.Equal(HardwarePlacement.Cpu, fit.Placement);
    }

    [Fact]
    public void ATwentyFourGigabyteGpuTakesVoxtralSmall()
    {
        var fit = HardwareFit.Assess(TranscribeCppModels.VoxtralSmallQ4, Pc(64 * GiB, "NVIDIA GeForce RTX 4090", 24 * GiB));
        Assert.Equal(HardwarePlacement.Gpu, fit.Placement);
    }

    [Fact]
    public void OnTheProcessorTheRealtimeModelIsOnlyTightAndSaysRealTimeIsNotGuaranteed()
    {
        var fit = HardwareFit.Assess(TranscribeCppModels.VoxtralMiniQ5, Pc(16 * GiB, null, 0));
        Assert.Equal(HardwarePlacement.Cpu, fit.Placement);
        Assert.Equal(HardwareVerdict.Tight, fit.Verdict);
        Assert.Contains("le temps réel n’est pas garanti", fit.Summary);
    }

    [Fact]
    public void AnIntegratedGpuIsNotCountedOn()
    {
        var fit = HardwareFit.Assess(TranscribeCppModels.VoxtralMiniQ5, Pc(16 * GiB, "Intel Iris Xe", 8 * GiB, integrated: true));
        Assert.Equal(HardwarePlacement.Cpu, fit.Placement);
        Assert.Contains("GPU intégré", fit.Summary);
    }

    [Fact]
    public void TooLittleMemoryAnywhereIsInsufficient()
    {
        var fit = HardwareFit.Assess(TranscribeCppModels.VoxtralSmallQ4, Pc(16 * GiB, null, 0));
        Assert.Equal(HardwarePlacement.None, fit.Placement);
        Assert.Equal(HardwareVerdict.Insufficient, fit.Verdict);
        Assert.Contains("Mémoire insuffisante", fit.Summary);
    }

    [Fact]
    public void AnUnknownPcIsUnknownNotInsufficient()
    {
        var fit = HardwareFit.Assess(TranscribeCppModels.VoxtralMiniQ5, Pc(0, null, 0));
        Assert.Equal(HardwareVerdict.Unknown, fit.Verdict);
    }

    [Fact]
    public void TheDiskCheckCountsWhatIsAlreadyDownloaded()
    {
        var model = TranscribeCppModels.VoxtralSmallQ4;
        var free = model.File.Bytes / 2 + GgufDownload.SpareSpaceBytes + 1;
        Assert.False(HardwareFit.Assess(model, Pc(64 * GiB, null, 0, disk: free)).DiskIsEnough);
        Assert.True(HardwareFit.Assess(model, Pc(64 * GiB, null, 0, disk: free), alreadyDownloadedBytes: model.File.Bytes / 2).DiskIsEnough);
    }

    [Fact]
    public void TheBestGpuIsTheDedicatedOne()
    {
        TranscribeCppDevice[] devices =
        [
            new("CPU", "AMD Ryzen 9", "cpu", false, false, 64 * GiB, 40 * GiB),
            new("Vulkan0", "Intel UHD", "vulkan", true, true, 32 * GiB, 30 * GiB),
            new("Vulkan1", "NVIDIA GeForce RTX 4090 Laptop GPU", "vulkan", true, false, 16 * GiB, 15 * GiB),
        ];
        var pc = HardwareSnapshot.From(64 * GiB, devices, 100 * GiB);
        Assert.Equal("NVIDIA GeForce RTX 4090 Laptop GPU", pc.GpuName);
        Assert.Equal(16 * GiB, pc.GpuMemoryBytes);
        Assert.False(pc.GpuIsIntegrated);
        Assert.Null(HardwareSnapshot.From(64 * GiB, [devices[0]], 0).GpuName);
    }

    [Fact]
    public void ACatalogFileGetsThePinnedSpecWhenItIsTheSameFile()
    {
        var pinned = TranscribeCppModels.VoxtralSmallQ4;
        var fromCatalog = pinned.File with { Revision = new string('b', 40) };
        var spec = TranscribeCppModels.SpecFor("voxtral", fromCatalog, streaming: false);
        Assert.Equal(pinned.WorkingBytes, spec.WorkingBytes);
        Assert.Equal(fromCatalog, spec.File);
        Assert.True(spec.IsExperimental);
        Assert.Equal(TranscribeCppModels.SmallContextTokens, spec.ContextTokens);
    }

    [Fact]
    public void AnUnknownCatalogFileGetsAnEstimate()
    {
        var file = new GgufFile("handy-computer/Qwen3-ASR-1.7B-gguf", new string('c', 40), "Qwen3-ASR-1.7B-Q8_0.gguf", new string('d', 64), 5_000_000_000, "Q8_0");
        var spec = TranscribeCppModels.SpecFor("qwen3_asr", file, streaming: false);
        Assert.Equal(TranscribeCppMode.Offline, spec.Mode);
        Assert.Equal(file.Bytes * 15 / 100, spec.WorkingBytes);
        Assert.False(spec.IsExperimental);
        Assert.Empty(spec.Scores);
        Assert.Equal(TranscribeCppMode.Streaming, TranscribeCppModels.SpecFor("voxtral_realtime", file, streaming: true).Mode);
    }

    [Fact]
    public void MemoryReadsInTheUnitsWindowsShows() => Assert.Equal("3,1 Go", HardwareFit.Gigabytes(3_281_439_008));
}
