// Pley Local : le classement du matériel lu par Windows (cartes graphiques dédiées ou intégrées, threads, lignes affichées).

using OpenClicky.Core.LocalLlm;

namespace OpenClicky.Core.Tests.LocalLlm;

public sealed class LocalHardwareTests
{
    private const long Gb = 1024L * 1024 * 1024;

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4060", 8, "10DE", GpuVendor.Nvidia, false)]
    [InlineData("NVIDIA GeForce MX450", 2, null, GpuVendor.Nvidia, false)]
    [InlineData("AMD Radeon RX 7600", 8, "1002", GpuVendor.Amd, false)]
    [InlineData("AMD Radeon(TM) Graphics", 0.5, "1002", GpuVendor.Amd, true)]
    [InlineData("AMD Radeon 780M Graphics", 4, "1002", GpuVendor.Amd, true)]
    [InlineData("AMD Radeon Pro W7600", 8, "1002", GpuVendor.Amd, false)]
    [InlineData("Intel(R) UHD Graphics 620", 0.125, "8086", GpuVendor.Intel, true)]
    [InlineData("Intel(R) Iris(R) Xe Graphics", 0.125, "8086", GpuVendor.Intel, true)]
    [InlineData("Intel(R) Arc(TM) Graphics", 0.125, "8086", GpuVendor.Intel, true)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", 16, "8086", GpuVendor.Intel, false)]
    [InlineData("Intel(R) Arc(TM) B580 Graphics", 12, "8086", GpuVendor.Intel, false)]
    [InlineData("Qualcomm(R) Adreno(TM) X1-85 GPU", 0, "QCOM", GpuVendor.Qualcomm, true)]
    [InlineData("Microsoft Basic Display Adapter", 0, "1414", GpuVendor.Basic, true)]
    public void EachCardIsClassedByItsMakerAndWhetherItIsDedicated(string name, double gigabytes, string? vendorId, GpuVendor vendor, bool integrated)
    {
        var gpu = new GpuInfo(name, (long)(gigabytes * Gb), vendorId);
        Assert.Equal(vendor, gpu.Vendor);
        Assert.Equal(integrated, gpu.IsIntegrated);
    }

    [Fact]
    public void TheDedicatedCardIsTheLargestRealOneNeverTheBasicAdapter()
    {
        var pc = Pc(gpus:
        [
            new GpuInfo("Intel(R) UHD Graphics 770", 128L * 1024 * 1024, "8086"),
            new GpuInfo("Microsoft Basic Display Adapter", 0, "1414"),
            new GpuInfo("NVIDIA GeForce RTX 3050", 4 * Gb, "10DE"),
            new GpuInfo("NVIDIA GeForce RTX 4070", 12 * Gb, "10DE"),
        ]);
        Assert.Equal("NVIDIA GeForce RTX 4070", pc.DedicatedGpu?.Name);
        Assert.Equal("Intel(R) UHD Graphics 770", pc.IntegratedGpu?.Name);
    }

    [Fact]
    public void AnOfficeLaptopHasNoDedicatedCard()
    {
        var pc = Pc(gpus: [new GpuInfo("Intel(R) Iris(R) Xe Graphics", 128L * 1024 * 1024, "8086")]);
        Assert.Null(pc.DedicatedGpu);
        Assert.Contains(pc.DetectedLines(), line => line.StartsWith("Carte graphique intégrée : Intel(R) Iris(R) Xe Graphics", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(4, 4)]
    [InlineData(8, 4)]
    [InlineData(12, 6)]
    [InlineData(16, 8)]
    [InlineData(32, 8)]
    [InlineData(0, 1)]
    public void ThreadsFollowThePhysicalCoresUpToEight(int logical, int expected) =>
        Assert.Equal(expected, Pc(logical: logical).SuggestedThreads);

    [Fact]
    public void TheDetectedLinesAreInFrenchAndSayWhatIsUnknown()
    {
        var known = Pc(gpus: [new GpuInfo("NVIDIA GeForce RTX 4060", 8 * Gb, "10DE")]).DetectedLines();
        Assert.Equal("Processeur : Intel(R) Core(TM) i5-1235U, 12 cœurs logiques, AVX2", known[0]);
        Assert.Equal("Mémoire vive : 16,0 Go (dont 9,0 Go libres)", known[1]);
        Assert.Equal("Carte graphique : NVIDIA GeForce RTX 4060 (8,0 Go de mémoire vidéo)", known[2]);
        Assert.Equal("Espace libre pour les modèles : 120,0 Go", known[3]);

        var unknown = new LocalHardware(null, CpuArchitecture.Arm64, 8, false, 0, 0, [], 0).DetectedLines();
        Assert.Equal("Processeur : non détecté, 8 cœurs logiques, ARM64", unknown[0]);
        Assert.Equal("Mémoire vive : non détectée", unknown[1]);
        Assert.Equal("Carte graphique : aucune carte utilisable détectée", unknown[2]);
        Assert.Equal("Espace libre : non détecté", unknown[3]);
    }

    [Theory]
    [InlineData("32.0.15.6094", "560.94")]
    [InlineData("32.0.15.8129", "581.29")]
    [InlineData("31.0.15.3640", "536.40")]
    public void TheNvidiaDriverVersionIsReadFromTheWindowsOne(string windows, string nvidia) =>
        Assert.Equal(decimal.Parse(nvidia, System.Globalization.CultureInfo.InvariantCulture), new GpuInfo("NVIDIA GeForce RTX 4090", 16 * Gb, "10DE", windows).NvidiaDriver);

    [Fact]
    public void OnlyANvidiaCardHasANvidiaDriver()
    {
        Assert.Null(new GpuInfo("AMD Radeon RX 7800 XT", 16 * Gb, "1002", "31.0.24027.1012").NvidiaDriver);
        Assert.Null(new GpuInfo("NVIDIA GeForce RTX 4090", 16 * Gb, "10DE", "illisible").NvidiaDriver);
        Assert.Null(new GpuInfo("NVIDIA GeForce RTX 4090", 16 * Gb, "10DE").NvidiaDriver);
    }

    internal static LocalHardware Pc(long ramGb = 16, int logical = 12, IReadOnlyList<GpuInfo>? gpus = null, long freeGb = 120,
                                     CpuArchitecture architecture = CpuArchitecture.X64) =>
        new("Intel(R) Core(TM) i5-1235U", architecture, logical, architecture == CpuArchitecture.X64, ramGb * Gb, 9 * Gb, gpus ?? [], freeGb * Gb);
}
