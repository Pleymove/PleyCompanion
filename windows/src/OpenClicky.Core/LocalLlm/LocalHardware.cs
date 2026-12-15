// Pley Local : ce que ce PC offre pour faire tourner un LLM local (processeur, mémoire vive, cartes graphiques, disque).
// La lecture elle-même est faite par l’application Windows (registre, GlobalMemoryStatusEx, instructions du processeur) ;
// ce fichier ne fait que classer ce qui a été lu. Rien n’est deviné au-delà : une valeur illisible reste inconnue.

using System.Globalization;

namespace OpenClicky.Core.LocalLlm;

/// <summary>Le fabricant d’une carte graphique, d’après son identifiant PCI ou, à défaut, son nom.</summary>
public enum GpuVendor
{
    Unknown,
    Nvidia,
    Amd,
    Intel,
    Qualcomm,
    /// <summary>Carte d’affichage de base de Windows ou carte virtuelle : jamais utilisée pour calculer.</summary>
    Basic,
}

/// <summary>L’architecture du processeur, qui décide du paquet llama.cpp.</summary>
public enum CpuArchitecture
{
    X64,
    Arm64,
    Other,
}

/// <summary>Une carte graphique lue dans le registre.</summary>
/// <param name="DedicatedBytes">Sa mémoire dédiée (0 : inconnue). Une carte intégrée n’annonce souvent que quelques centaines de Mo.</param>
/// <param name="PciVendorId">« 10DE », « 1002 », « 8086 »… quand le pilote le donne.</param>
/// <param name="DriverVersion">La version Windows du pilote (« 32.0.15.6094 »), quand elle a pu être lue.</param>
public sealed record GpuInfo(string Name, long DedicatedBytes, string? PciVendorId = null, string? DriverVersion = null)
{
    public GpuVendor Vendor => LocalHardware.VendorOf(Name, PciVendorId);

    /// <summary>
    /// La version NVIDIA du pilote (« 560.94 » pour « 32.0.15.6094 » : les cinq derniers chiffres des deux derniers
    /// nombres), null pour une autre carte ou une version illisible.
    /// </summary>
    public decimal? NvidiaDriver
    {
        get
        {
            if (Vendor != GpuVendor.Nvidia || DriverVersion?.Split('.') is not { Length: 4 } parts) return null;
            var digits = parts[2] + parts[3].PadLeft(4, '0');
            if (digits.Length < 5 || !digits.All(char.IsAsciiDigit)) return null;
            return decimal.Parse(digits[^5..], CultureInfo.InvariantCulture) / 100m;
        }
    }

    /// <summary>
    /// Intégrée au processeur : elle partage la mémoire vive et calcule bien plus lentement qu’une carte dédiée. Une carte
    /// Intel Arc dédiée, une carte NVIDIA ou une Radeon RX annonçant au moins 2 Go ne le sont pas.
    /// </summary>
    public bool IsIntegrated => LocalHardware.LooksIntegrated(this);
}

/// <summary>Le matériel de ce PC tel qu’il a été lu ; 0 ou null quand une valeur n’a pas pu l’être.</summary>
public sealed record LocalHardware(
    string? CpuName,
    CpuArchitecture Architecture,
    int LogicalProcessors,
    bool HasAvx2,
    long RamBytes,
    long AvailableRamBytes,
    IReadOnlyList<GpuInfo> Gpus,
    long FreeDiskBytes)
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>La meilleure carte dédiée (la plus grande mémoire), null quand il n’y en a pas.</summary>
    public GpuInfo? DedicatedGpu => Gpus.Where(gpu => !gpu.IsIntegrated && gpu.Vendor is not GpuVendor.Basic and not GpuVendor.Unknown)
        .OrderByDescending(gpu => gpu.DedicatedBytes).FirstOrDefault();

    /// <summary>La carte intégrée, null quand il n’y en a pas.</summary>
    public GpuInfo? IntegratedGpu => Gpus.FirstOrDefault(gpu => gpu.IsIntegrated);

    /// <summary>Les threads à donner à llama.cpp : les cœurs physiques sont environ la moitié des cœurs logiques, et
    /// au-delà de 8 le gain est faible sur un PC de bureau qui fait autre chose en même temps.</summary>
    public int SuggestedThreads => ThreadsFor(LogicalProcessors);

    /// <summary>Le même choix d’après le seul nombre de cœurs logiques (avant que le matériel soit lu).</summary>
    public static int ThreadsFor(int logicalProcessors) => Math.Clamp(logicalProcessors <= 4 ? logicalProcessors : logicalProcessors / 2, 1, 8);

    public static GpuVendor VendorOf(string name, string? pciVendorId)
    {
        switch (pciVendorId?.Trim().ToUpperInvariant())
        {
            case "10DE": return GpuVendor.Nvidia;
            case "1002": case "1022": return GpuVendor.Amd;
            case "8086": return GpuVendor.Intel;
            case "5143": case "QCOM": return GpuVendor.Qualcomm;
            case "1414": return GpuVendor.Basic;
        }
        var lower = name.ToLowerInvariant();
        if (lower.Contains("nvidia") || lower.Contains("geforce") || lower.Contains("quadro") || lower.Contains("rtx ")) return GpuVendor.Nvidia;
        if (lower.Contains("radeon") || lower.Contains("amd")) return GpuVendor.Amd;
        if (lower.Contains("intel")) return GpuVendor.Intel;
        if (lower.Contains("adreno") || lower.Contains("qualcomm") || lower.Contains("snapdragon")) return GpuVendor.Qualcomm;
        if (lower.Contains("microsoft basic") || lower.Contains("affichage de base") || lower.Contains("hyper-v") || lower.Contains("remote display")
            || lower.Contains("vmware") || lower.Contains("virtualbox") || lower.Contains("parsec") || lower.Contains("citrix")) return GpuVendor.Basic;
        return GpuVendor.Unknown;
    }

    internal static bool LooksIntegrated(GpuInfo gpu)
    {
        var lower = gpu.Name.ToLowerInvariant();
        switch (gpu.Vendor)
        {
            case GpuVendor.Qualcomm:
                return true;
            case GpuVendor.Intel:
                // Arc A/B dédiées (A380, A770, B580…) ; les Arc intégrées (« Intel(R) Arc(TM) Graphics ») n’ont pas de numéro.
                return !(lower.Contains("arc") && System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b[ab]\d{3}"));
            case GpuVendor.Amd:
                // « AMD Radeon(TM) Graphics », « Radeon 780M », « Vega 8 Graphics » : intégrées ; les RX et les Pro W sont dédiées.
                var namedDedicated = (lower.Contains("rx ") && !lower.Contains("vega")) || lower.Contains("pro w") || lower.Contains("radeon vii");
                if (namedDedicated) return false;
                return gpu.DedicatedBytes < 2L * 1024 * 1024 * 1024 || System.Text.RegularExpressions.Regex.IsMatch(lower, @"\b\d{3}m\b|vega|radeon\(tm\) graphics|radeon graphics");
            case GpuVendor.Nvidia:
                return false;
            default:
                return gpu.DedicatedBytes < 2L * 1024 * 1024 * 1024;
        }
    }

    /// <summary>« 15,8 Go » : la mémoire comme le Gestionnaire des tâches l’affiche (1 Go = 1024³ octets).</summary>
    public static string Gigabytes(long bytes) => (bytes / 1_073_741_824.0).ToString("0.0", French) + " Go";

    /// <summary>Les lignes « détecté » montrées à la personne, dans l’ordre.</summary>
    public IReadOnlyList<string> DetectedLines()
    {
        var lines = new List<string>
        {
            $"Processeur : {(string.IsNullOrWhiteSpace(CpuName) ? "non détecté" : CpuName!.Trim())}, {LogicalProcessors} cœurs logiques"
                + (Architecture == CpuArchitecture.Arm64 ? ", ARM64" : HasAvx2 ? ", AVX2" : ", sans AVX2"),
            RamBytes > 0 ? $"Mémoire vive : {Gigabytes(RamBytes)}" + (AvailableRamBytes > 0 ? $" (dont {Gigabytes(AvailableRamBytes)} libres)" : "") : "Mémoire vive : non détectée",
        };
        if (DedicatedGpu is { } dedicated)
            lines.Add($"Carte graphique : {dedicated.Name}" + (dedicated.DedicatedBytes > 0 ? $" ({Gigabytes(dedicated.DedicatedBytes)} de mémoire vidéo)" : ""));
        else if (IntegratedGpu is { } integrated)
            lines.Add($"Carte graphique intégrée : {integrated.Name} (partage la mémoire vive)");
        else
            lines.Add("Carte graphique : aucune carte utilisable détectée");
        lines.Add(FreeDiskBytes > 0 ? $"Espace libre pour les modèles : {Gigabytes(FreeDiskBytes)}" : "Espace libre : non détecté");
        return lines;
    }
}
