// Pley Local : la configuration locale recommandée pour ce PC (moteur, modèle, contexte, threads, GPU), avec ses raisons
// en français. Seuls les modèles mesurés par le banc sont recommandés ; un modèle non mesuré peut être choisi à la main.
// La règle est volontairement simple et lisible :
// - profil Pro, expérimental (11 décembre 2026) : carte NVIDIA avec assez de mémoire vidéo et de mémoire vive, paquet
//   CUDA et Qwen4 35B-A3B (non mesuré en version complète : c’est ce que la bêta doit dire) ;
// - carte graphique dédiée (NVIDIA, AMD, Intel Arc) avec assez de mémoire vidéo : paquet Vulkan, modèle le plus juste
//   qui tient dans la mémoire vidéo ;
// - sinon le processeur : le modèle le plus juste qui tient dans la mémoire vive en laissant 4 Go à Windows et aux
//   applications, et qui reste assez rapide pour une conversation sur ce nombre de cœurs. Le niveau « le plus juste »
//   n’est proposé sur le processeur qu’à partir de 24 Go : le banc l’a mesuré à environ 8 jetons/s et 50 s par question
//   sur l’écran, trop lent pour un PC de bureau courant.

namespace OpenClicky.Core.LocalLlm;

public enum AdviceLevel
{
    Good,
    Warning,
    Blocking,
}

public sealed record AdviceLine(AdviceLevel Level, string Text);

/// <summary>Ce que l’accueil propose d’installer.</summary>
public sealed record LocalLlmRecommendation(
    LlamaCppPackage Package,
    LocalLlmModel? Model,
    int ContextTokens,
    int Threads,
    GpuOffload Offload,
    IReadOnlyList<AdviceLine> Lines,
    int? MoeCacheMib = null)
{
    public bool CanInstall => Model is not null && Lines.All(line => line.Level != AdviceLevel.Blocking);

    /// <summary>Ce qui sera téléchargé : le moteur et le modèle (les voix sont comptées à part).</summary>
    public long DownloadBytes => Package.DownloadBytes + (Model?.DownloadBytes ?? 0);
}

public static class LocalLlmAdvisor
{
    /// <summary>Laissés à Windows et aux applications ouvertes.</summary>
    public const long RamReserveBytes = 4L * 1024 * 1024 * 1024;

    /// <summary>Laissés à l’affichage sur la carte graphique.</summary>
    public const long VramReserveBytes = 1L * 1024 * 1024 * 1024;

    /// <summary>Sous cette mémoire vidéo, la carte n’aide pas assez pour justifier le paquet Vulkan.</summary>
    public const long MinimumUsefulVramBytes = 4L * 1024 * 1024 * 1024;

    /// <summary>Contexte par défaut : prompt système, actions rapides, une capture et quelques échanges.</summary>
    public const int DefaultContextTokens = 16384;

    /// <summary>Sur le processeur, la génération doit rester à ce débit au moins pour une réponse parlée confortable.</summary>
    public const double MinimumComfortableTokensPerSecond = 6;

    /// <summary>Sur le processeur seul, le niveau « le plus juste » demande au moins cette mémoire vive.</summary>
    public const long StrongOnProcessorMinimumRamBytes = 24L * 1024 * 1024 * 1024;

    /// <summary>Le nombre de cœurs du banc (runner windows-2025) auquel les débits mesurés se rapportent.</summary>
    public const int BenchThreads = 4;

    /// <summary>Profil Pro : la mémoire vive à partir de laquelle Qwen4 complet est conseillé (une barrette de « 32 Go »).</summary>
    public const long ProFullMinimumRamBytes = 30L * 1024 * 1024 * 1024;

    /// <summary>Profil Pro compact : la mémoire vive minimale (la table engram est lue à la demande, le reste est sur la carte).</summary>
    public const long ProCompactMinimumRamBytes = 15L * 1024 * 1024 * 1024;

    /// <summary>
    /// Ce que la carte garde hors du cache d’experts : l’affichage, les couches communes du modèle, le contexte, le
    /// projecteur d’images et les voix locales. 16 Go de mémoire vidéo laissent ainsi environ 9 Go de cache, le réglage
    /// du rapport du 10 décembre 2026.
    /// </summary>
    public const int ExpertCacheReserveMib = 7400;

    /// <summary>Le pilote NVIDIA conseillé pour CUDA 12.4.</summary>
    public const decimal MinimumNvidiaDriver = 551.61m;

    /// <summary>Le pilote NVIDIA demandé par CUDA 13.</summary>
    public const decimal Cuda13NvidiaDriver = 580m;

    /// <summary>
    /// Le cache d’experts à donner à un modèle MoE sur ce PC, en Mo, quand il ne tient pas entier dans la mémoire vidéo
    /// d’une carte NVIDIA. Null : placement automatique de llama.cpp (le modèle tient, la carte est trop petite, ou ce
    /// n’est pas une carte NVIDIA).
    /// </summary>
    public static int? ExpertCacheMib(LocalLlmModel model, LocalHardware? pc)
    {
        if (!model.MixtureOfExperts || pc?.DedicatedGpu is not { Vendor: GpuVendor.Nvidia, DedicatedBytes: > 0 } gpu) return null;
        if (model.RunningBytes + VramReserveBytes <= gpu.DedicatedBytes) return null;
        var cache = gpu.DedicatedBytes / (1024 * 1024) - ExpertCacheReserveMib;
        return cache >= 1024 ? (int)Math.Min(cache, 262_144) : null;
    }

    /// <summary>
    /// Le paquet CUDA de cette carte : CUDA 13.5 pour une RTX 50 avec un pilote 580 ou plus récent, sinon CUDA 12.4.
    /// </summary>
    public static LlamaCppPackage? CudaPackage(GpuInfo gpu)
    {
        var blackwell = System.Text.RegularExpressions.Regex.IsMatch(gpu.Name, @"RTX\s*(PRO\s*)?50\d0|RTX\s*PRO\s*\d{4}\s*Blackwell", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var id = blackwell && gpu.NvidiaDriver >= Cuda13NvidiaDriver ? "cuda-13.5-x64" : "cuda-12.4-x64";
        return LlamaCppRelease.Find(id);
    }

    public static LocalLlmRecommendation Recommend(LocalHardware pc, IReadOnlyList<LocalLlmModel>? catalog = null)
    {
        if (RecommendPro(pc, catalog ?? LocalLlmCatalog.Models) is { } pro) return pro;
        var models = (catalog ?? LocalLlmCatalog.Models).Where(model => model.Tier != LocalLlmTier.Optional && model.Measures is not null).ToList();
        var lines = new List<AdviceLine>();
        var threads = pc.SuggestedThreads;
        var gpu = pc.Architecture == CpuArchitecture.X64 ? pc.DedicatedGpu : null;
        var useGpu = gpu is not null && gpu.DedicatedBytes >= MinimumUsefulVramBytes;
        var package = useGpu
            ? LlamaCppRelease.Packages.FirstOrDefault(candidate => candidate.Backend == LlamaBackend.Vulkan && candidate.Architecture == CpuArchitecture.X64)
              ?? LlamaCppRelease.ProcessorPackage(pc.Architecture)
            : LlamaCppRelease.ProcessorPackage(pc.Architecture);
        if (package.Backend != LlamaBackend.Vulkan) useGpu = false;

        LocalLlmModel? choice;
        if (useGpu)
        {
            var room = gpu!.DedicatedBytes - VramReserveBytes;
            choice = Strongest(models.Where(model => model.RunningBytes <= room));
            lines.Add(new(AdviceLevel.Good, $"Votre carte graphique {gpu.Name} fera les calculs (Vulkan) : les réponses seront nettement plus rapides qu’avec le processeur seul."));
            if (choice is null)
            {
                // La carte est trop petite pour tous les modèles : le processeur reste possible.
                useGpu = false;
                package = LlamaCppRelease.ProcessorPackage(pc.Architecture);
                lines.Clear();
            }
        }
        else
        {
            choice = null;
        }

        if (!useGpu)
        {
            var ramRoom = pc.RamBytes > 0 ? pc.RamBytes - RamReserveBytes : 0;
            var fitting = models.Where(model => model.RunningBytes <= ramRoom && SpeedOnThisPc(model, threads) >= MinimumComfortableTokensPerSecond
                && (model.Tier != LocalLlmTier.Strong || pc.RamBytes >= StrongOnProcessorMinimumRamBytes));
            choice = Strongest(fitting)
                // Rien d’assez rapide : le plus léger qui tient, avec un avertissement.
                ?? models.Where(model => model.RunningBytes <= ramRoom).OrderBy(model => model.RunningBytes).FirstOrDefault();
            lines.Add(new(AdviceLevel.Good, pc.Architecture == CpuArchitecture.Arm64
                ? "Le processeur ARM de ce PC fera les calculs, sans carte graphique."
                : gpu is not null
                    ? $"La carte {gpu.Name} a trop peu de mémoire vidéo pour aider : le processeur fera les calculs."
                    : "Aucune carte graphique dédiée : le processeur fera les calculs, c’est prévu pour."));
            if (choice is not null && SpeedOnThisPc(choice, threads) < MinimumComfortableTokensPerSecond)
                lines.Add(new(AdviceLevel.Warning, "Ce PC est juste pour un assistant local : les réponses prendront plusieurs secondes."));
        }

        if (choice is null)
        {
            lines.Add(new(AdviceLevel.Blocking, pc.RamBytes > 0
                ? $"Avec {LocalHardware.Gigabytes(pc.RamBytes)} de mémoire vive, aucun modèle local ne peut tourner confortablement. Un fournisseur en ligne reste possible dans Paramètres › Fournisseurs IA."
                : "La mémoire de ce PC n’a pas pu être lue : choisissez un modèle à la main dans Paramètres › Fournisseurs IA."));
            return new(package, null, DefaultContextTokens, threads, GpuOffload.None, lines);
        }

        lines.Add(new(AdviceLevel.Good, $"Modèle conseillé : {choice.DisplayName} ({LocalLlmCatalog.TierLabel(choice.Tier).ToLowerInvariant()}), environ {LocalHardware.Gigabytes(choice.RunningBytes)} de mémoire pendant qu’il répond, libérée après {LlamaServerSupervisor.DefaultIdleTimeout.TotalMinutes:0} minutes sans question."));
        if (!choice.SeesImages)
            lines.Add(new(AdviceLevel.Warning, "Ce modèle ne voit pas les images : il s’appuie sur le texte de l’écran lu par Windows (OCR et accessibilité)."));

        var download = package.DownloadBytes + choice.DownloadBytes;
        if (pc.FreeDiskBytes > 0 && pc.FreeDiskBytes < download + 2L * 1024 * 1024 * 1024)
            lines.Add(new(AdviceLevel.Blocking, $"Espace disque insuffisant : prévoyez environ {LocalHardware.Gigabytes(download + 2L * 1024 * 1024 * 1024)} libres. Vous pouvez changer le dossier des modèles dans Paramètres › Modèles vocaux."));
        else
            lines.Add(new(AdviceLevel.Good, $"Téléchargement : environ {LocalHardware.Gigabytes(download)} une seule fois (moteur et modèle). Ensuite tout fonctionne sans Internet."));

        return new(package, choice, DefaultContextTokens, threads, useGpu ? GpuOffload.Auto : GpuOffload.None, lines);
    }

    /// <summary>
    /// Profil Pro, expérimental (11 décembre 2026) : une carte NVIDIA, le paquet CUDA et Qwen4 35B-A3B. Complet (experts
    /// en mémoire vive, cache sur la carte) à partir de 8 Go de mémoire vidéo et 32 Go de mémoire vive ; compact (tout sur
    /// la carte) à partir de 14 Go de mémoire vidéo et 16 Go de mémoire vive. Null : ce PC suit les profils d’origine.
    /// </summary>
    private static LocalLlmRecommendation? RecommendPro(LocalHardware pc, IReadOnlyList<LocalLlmModel> catalog)
    {
        if (pc.Architecture != CpuArchitecture.X64 || pc.DedicatedGpu is not { Vendor: GpuVendor.Nvidia } gpu) return null;
        if (CudaPackage(gpu) is not { } package) return null;
        var pro = catalog.Where(model => model.Tier == LocalLlmTier.Pro && model.RecommendedVramBytes > 0).ToList();
        // Le plus complet d’abord. Un modèle qui ne tient pas sur la carte garde ses experts en mémoire vive : il lui faut 32 Go.
        var choice = pro.OrderByDescending(model => model.DownloadBytes).FirstOrDefault(model => gpu.DedicatedBytes >= model.RecommendedVramBytes
            && pc.RamBytes >= (model.RunningBytes + VramReserveBytes <= gpu.DedicatedBytes ? ProCompactMinimumRamBytes : ProFullMinimumRamBytes));
        if (choice is null) return null;

        var cache = ExpertCacheMib(choice, pc);
        var lines = new List<AdviceLine>
        {
            new(AdviceLevel.Good, $"Votre carte {gpu.Name} ({LocalHardware.Gigabytes(gpu.DedicatedBytes)}) fera les calculs avec CUDA, le moteur NVIDIA de llama.cpp."),
            new(AdviceLevel.Good, $"Profil Pro, expérimental : {choice.DisplayName}. Qwen4 a obtenu le meilleur score du banc Pley Local (51 réussites sur 56 en version compacte)."),
            new(AdviceLevel.Good, cache is { } mib
                ? $"Ses experts restent en mémoire vive ({LocalHardware.Gigabytes(pc.RamBytes)} sur ce PC) ; un cache de {LocalHardware.Gigabytes(mib * 1024L * 1024)} garde les plus utilisés sur la carte."
                : "Il tient sur la carte graphique ; llama.cpp place lui-même ce qui tient dans la mémoire vidéo."),
            new(AdviceLevel.Warning, "Expérimental : vitesse et réglages sont à confirmer sur ce PC. Branchez le chargeur : sur batterie, la carte ralentit fortement."),
        };
        if (gpu.NvidiaDriver is { } driver && driver < MinimumNvidiaDriver)
            lines.Add(new(AdviceLevel.Warning, $"Le pilote NVIDIA ({driver.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}) est ancien : mettez-le à jour (551.61 ou plus récent), sinon le processeur prendra le relais."));
        var download = package.DownloadBytes + choice.DownloadBytes;
        if (pc.FreeDiskBytes > 0 && pc.FreeDiskBytes < download + 2L * 1024 * 1024 * 1024)
            lines.Add(new(AdviceLevel.Blocking, $"Espace disque insuffisant : prévoyez environ {LocalHardware.Gigabytes(download + 2L * 1024 * 1024 * 1024)} libres, sur un SSD. Vous pouvez changer le dossier des modèles dans Paramètres › Modèles vocaux."));
        else
            lines.Add(new(AdviceLevel.Good, $"Téléchargement : environ {LocalHardware.Gigabytes(download)} une seule fois (moteur CUDA et modèle). Ensuite tout fonctionne sans Internet."));
        return new(package, choice, choice.DefaultContextTokens ?? DefaultContextTokens, pc.SuggestedThreads, GpuOffload.Auto, lines, cache);
    }

    /// <summary>Le plus juste d’abord (Strong, puis Balanced, puis Light), à niveau égal le mieux noté.</summary>
    private static LocalLlmModel? Strongest(IEnumerable<LocalLlmModel> models) =>
        models.OrderBy(model => model.Tier switch { LocalLlmTier.Strong => 0, LocalLlmTier.Balanced => 1, _ => 2 })
            .ThenByDescending(model => Score(model))
            .FirstOrDefault();

    private static int Score(LocalLlmModel model) =>
        model.Measures is { } measures ? measures.French + measures.Tools + (measures.Pointing ?? 0) + (measures.Reading ?? 0) : 0;

    /// <summary>
    /// Le débit attendu sur ce PC, extrapolé du banc : la génération sur processeur suit à peu près le nombre de cœurs
    /// jusqu’à la limite de la mémoire, d’où un gain plafonné à 1,5×. C’est une estimation, jamais affichée comme mesure.
    /// </summary>
    public static double SpeedOnThisPc(LocalLlmModel model, int threads)
    {
        if (model.Measures is not { } measures) return 0;
        var factor = Math.Clamp(threads / (double)BenchThreads, 0.5, 1.5);
        return measures.GenerationTokensPerSecond * factor;
    }
}
