// Whether this PC can run a transcribe.cpp model, and where (0.14, Mission 2). The engine places the whole model on one
// device (transcribe.cpp 0.5.2 has no partial GPU/CPU offload): on a GPU the weights, the decoder cache and the buffers
// must all fit in its memory; on the processor they live in RAM (the weights memory-mapped from the file). The figures
// are estimates from the file size and the architecture, shown as such, never as a guarantee.

namespace OpenClicky.Core.Speech.Transcribe;

/// <summary>Where the model would run.</summary>
public enum HardwarePlacement
{
    /// <summary>On the GPU (Vulkan).</summary>
    Gpu,
    /// <summary>On the processor.</summary>
    Cpu,
    /// <summary>Not enough memory anywhere.</summary>
    None,
}

/// <summary>How comfortably it fits.</summary>
public enum HardwareVerdict
{
    /// <summary>Fits with room to spare.</summary>
    Comfortable,
    /// <summary>Fits, but with little margin: other programs may push it out, or it may run slowly.</summary>
    Tight,
    /// <summary>Does not fit.</summary>
    Insufficient,
    /// <summary>This PC's memory is unknown (the engine has not reported its devices yet).</summary>
    Unknown,
}

/// <summary>What this PC offers: system RAM, the best GPU and the free disk space.</summary>
/// <param name="GpuName">The GPU's description, null when the engine registered none.</param>
/// <param name="GpuMemoryBytes">Its memory (0: unknown or none).</param>
/// <param name="GpuIsIntegrated">An integrated GPU shares system RAM and is far slower than a dedicated one.</param>
public sealed record HardwareSnapshot(long RamBytes, string? GpuName, long GpuMemoryBytes, bool GpuIsIntegrated, long FreeDiskBytes)
{
    /// <summary>The best GPU among the engine's devices: a dedicated one first, then the most memory.</summary>
    public static HardwareSnapshot From(long ramBytes, IReadOnlyList<TranscribeCppDevice>? devices, long freeDiskBytes)
    {
        var gpu = devices?.Where(device => device.IsGpu)
            .OrderBy(device => device.IsIntegrated)
            .ThenByDescending(device => device.MemoryTotal)
            .FirstOrDefault();
        return new(ramBytes, gpu?.Description, gpu?.MemoryTotal ?? 0, gpu?.IsIntegrated ?? false, freeDiskBytes);
    }
}

/// <summary>The assessment shown on the model card.</summary>
public sealed record HardwareAssessment(HardwarePlacement Placement, HardwareVerdict Verdict, bool DiskIsEnough, string Summary);

public static class HardwareFit
{
    /// <summary>Kept free on the GPU for the display and other programs.</summary>
    public const long GpuReserveBytes = 1_000_000_000;

    /// <summary>Kept free in RAM for Windows and the other programs.</summary>
    public const long RamReserveBytes = 4_000_000_000;

    /// <summary>Above this share of the available memory a fit is only « Tight ».</summary>
    private const double ComfortableShare = 0.8;

    public static HardwareAssessment Assess(TranscribeCppSpec model, HardwareSnapshot pc, long alreadyDownloadedBytes = 0)
    {
        var diskIsEnough = pc.FreeDiskBytes <= 0
            || pc.FreeDiskBytes >= GgufDownload.RequiredFreeSpace(model.File, alreadyDownloadedBytes);
        var need = model.RunningBytes;
        var needText = Gigabytes(need);

        var gpuRoom = pc.GpuMemoryBytes > 0 && !pc.GpuIsIntegrated ? pc.GpuMemoryBytes - GpuReserveBytes : 0;
        var ramRoom = pc.RamBytes > 0 ? pc.RamBytes - RamReserveBytes : 0;

        if (gpuRoom > 0 && need <= gpuRoom)
        {
            var verdict = need <= gpuRoom * ComfortableShare ? HardwareVerdict.Comfortable : HardwareVerdict.Tight;
            var summary = verdict == HardwareVerdict.Comfortable
                ? $"Sur le GPU {pc.GpuName} : environ {needText} de mémoire vidéo sur {Gigabytes(pc.GpuMemoryBytes)} (estimation)."
                : $"Sur le GPU {pc.GpuName} : environ {needText} de mémoire vidéo sur {Gigabytes(pc.GpuMemoryBytes)}, peu de marge (estimation).";
            return new(HardwarePlacement.Gpu, verdict, diskIsEnough, summary);
        }

        var gpuNote = gpuRoom > 0
            ? need <= pc.GpuMemoryBytes
                // Weights and cache alone would fit, but not with the display and the other programs beside them.
                ? $"Trop juste pour les {Gigabytes(pc.GpuMemoryBytes)} du GPU {pc.GpuName} : environ {needText} nécessaires (estimation), sans marge pour l’affichage. "
                : $"Trop grand pour les {Gigabytes(pc.GpuMemoryBytes)} du GPU {pc.GpuName} : environ {needText} nécessaires (estimation). "
            : pc.GpuIsIntegrated && pc.GpuName is not null
                ? $"Le GPU intégré {pc.GpuName} n’est pas pris en compte. "
                : "";
        if (ramRoom > 0 && need <= ramRoom)
        {
            var slow = model.Mode == TranscribeCppMode.Streaming
                ? "Sur le processeur, le temps réel n’est pas garanti."
                : "Sur le processeur, la transcription sera lente.";
            // On the processor it fits, but is never comfortable: these models are GPU-class.
            return new(HardwarePlacement.Cpu, HardwareVerdict.Tight, diskIsEnough,
                $"{gpuNote}{slow} Environ {needText} de mémoire vive sur {Gigabytes(pc.RamBytes)}.");
        }
        if (pc.RamBytes <= 0 && pc.GpuMemoryBytes <= 0)
            return new(HardwarePlacement.None, HardwareVerdict.Unknown, diskIsEnough,
                $"Mémoire nécessaire : environ {needText} (estimation).");
        return new(HardwarePlacement.None, HardwareVerdict.Insufficient, diskIsEnough,
            $"{gpuNote}Mémoire insuffisante : environ {needText} nécessaires, {Gigabytes(pc.RamBytes)} de mémoire vive.");
    }

    /// <summary>
    /// « 15,5 Go »: memory in the units Windows shows (1 Go = 1024³ bytes), so that a 16 GB card reads « 16,0 Go » as in
    /// the Task Manager. Download sizes on the cards are Hugging Face's decimal figures.
    /// </summary>
    public static string Gigabytes(long bytes) =>
        (bytes / 1_073_741_824.0).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " Go";
}
