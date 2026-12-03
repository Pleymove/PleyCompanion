// What the model page says about a catalog entry, kept out of WPF so it can be tested: its real status on this PC
// (ready, needs an engine this version lacks, too heavy, not downloadable…), its measured facts with their source
// (never a made-up score: « Non évalué » when nothing is published), the memory it needs against this PC's, its
// licence and professional use, and the search and filters of the full catalog.

using System.Globalization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Speech.Catalog;

/// <summary>This PC's memory, read without Win32 in Core; the graphics memory comes from the Windows side.</summary>
public sealed record HardwareProfile(long TotalMemoryBytes, long? VideoMemoryBytes, string? GraphicsName)
{
    /// <summary>Set by the Windows app (graphics adapter memory and name); null where unknown.</summary>
    public static Func<(long? Bytes, string? Name)>? VideoProbe { get; set; }

    private static HardwareProfile? cached;

    /// <summary>Read once: total memory from the runtime, graphics memory from <see cref="VideoProbe"/>.</summary>
    public static HardwareProfile Current => cached ??= Read();

    private static HardwareProfile Read()
    {
        long? video = null;
        string? name = null;
        try
        {
            if (VideoProbe?.Invoke() is { } probe) (video, name) = probe;
        }
        catch (Exception error) { AppLog.Write($"hardware: graphics memory unknown ({error.GetType().Name})"); }
        return new(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, video is > 0 ? video : null, name);
    }
}

public enum CatalogStatus
{
    /// <summary>Downloadable and runnable here.</summary>
    Available,
    Installed,
    /// <summary>Listed for its engine, which this version does not have yet.</summary>
    NeedsEngine,
    /// <summary>Needs a newer PleyCompanion.</summary>
    NeedsUpdate,
    /// <summary>The engine exists but refuses this model (family, format…).</summary>
    Unsupported,
    /// <summary>The source gives no file that can be checked.</summary>
    NotDownloadable,
    /// <summary>More memory than this PC has.</summary>
    TooHeavy,
}

public enum CatalogFilter
{
    All,
    Compatible,
    French,
    Installed,
    Experimental,
}

/// <summary>One entry as the page shows it.</summary>
public sealed record CatalogCard(VoiceCatalogModel Model, CatalogStatus Status, string StatusText, string Accuracy, string Speed,
    string Size, string? Memory, string License, string ProfessionalUse)
{
    public bool CanDownload => Status == CatalogStatus.Available;
    public bool IsProblem => Status is not (CatalogStatus.Available or CatalogStatus.Installed);

    /// <summary>The short tag beside the name.</summary>
    public string Tag => Status switch
    {
        CatalogStatus.Installed => "Installé",
        CatalogStatus.Available => "Compatible",
        CatalogStatus.NeedsEngine => "Moteur à venir",
        CatalogStatus.NeedsUpdate => "Mise à jour requise",
        CatalogStatus.TooHeavy => "Trop lourd pour ce PC",
        CatalogStatus.NotDownloadable => "Non téléchargeable",
        _ => "Non pris en charge",
    };

    /// <summary>Asks before downloading: an experimental model, or one over 10 GB (never fetched without a yes).</summary>
    public bool NeedsConfirmation => Model.Tier == VoiceModelTier.Experimental || CatalogBindings.DownloadBytes(Model) > 10_000_000_000;
}

public static class VoiceCatalogPresentation
{
    /// <summary>Memory needed to run a weights file, estimated: the weights plus a fifth (activations, cache).</summary>
    public const double MemoryOverhead = 1.2;

    /// <summary>A model is « too heavy » when it would take more than this share of the PC's memory.</summary>
    public const double MemoryShare = 0.8;

    public static string FilterLabel(CatalogFilter filter) => filter switch
    {
        CatalogFilter.Compatible => "Compatibles",
        CatalogFilter.French => "Français",
        CatalogFilter.Installed => "Installés",
        CatalogFilter.Experimental => "Expérimentaux",
        _ => "Tous",
    };

    public static CatalogCard Describe(VoiceCatalogModel model, HardwareProfile hardware, bool installed, string appVersion)
    {
        var (status, text) = Status(model, hardware, installed, appVersion);
        return new CatalogCard(model, status, text, AccuracyText(model), SpeedText(model), SizeOf(model), MemoryText(model, hardware),
            LicenseText(model.License), ProfessionalUseText(model.License));
    }

    public static (CatalogStatus Status, string Text) Status(VoiceCatalogModel model, HardwareProfile hardware, bool installed, string appVersion)
    {
        if (installed) return (CatalogStatus.Installed, "Installé");
        if (model.Download is null)
            return (CatalogStatus.NotDownloadable, model.Blocked ?? "Pas de fichier vérifiable publié.");
        var support = InferenceEngineRegistry.Check(model, appVersion);
        switch (support.Support)
        {
            case EngineSupport.UnknownEngine: return (CatalogStatus.NeedsEngine, support.Reason ?? "Moteur pas encore intégré.");
            case EngineSupport.EngineTooOld: return (CatalogStatus.NeedsUpdate, support.Reason ?? "Nécessite une version plus récente de PleyCompanion.");
            case EngineSupport.Rejected:
            case EngineSupport.Unavailable: return (CatalogStatus.Unsupported, support.Reason ?? "Non pris en charge sur ce PC.");
        }
        if (NeededMemory(model) is { } needed && hardware.TotalMemoryBytes > 0 && needed > hardware.TotalMemoryBytes * MemoryShare)
            return (CatalogStatus.TooHeavy, $"Trop lourd pour ce PC : environ {SizeText.Format(needed)} de mémoire, {SizeText.Format(hardware.TotalMemoryBytes)} installés.");
        return (CatalogStatus.Available, "Compatible avec ce PC");
    }

    /// <summary>
    /// The memory a model needs: the published figure when there is one (ramMb), else its weights plus a fifth for the
    /// downloaded files (an estimate, said as such). Null for an archive whose unpacked size is not known.
    /// </summary>
    public static long? NeededMemory(VoiceCatalogModel model)
    {
        if (model.Hardware.RamMb is > 0 and var ram) return ram * 1024L * 1024;
        if (model.Download?.Files is { Count: > 0 } files) return (long)(files.Sum(file => file.Bytes) * MemoryOverhead);
        return null;
    }

    public static string? MemoryText(VoiceCatalogModel model, HardwareProfile hardware)
    {
        if (NeededMemory(model) is not { } needed) return null;
        var estimate = model.Hardware.RamMb is > 0 ? "" : "estimée ";
        var text = $"Mémoire {estimate}: {SizeText.Format(needed)}";
        if (hardware.VideoMemoryBytes is { } video && model.Hardware.Gpu is { Count: > 0 })
            text += needed <= video ? " · tient dans la carte graphique" : " · dépasse la carte graphique, tourne sur le processeur";
        return text;
    }

    public static string SizeOf(VoiceCatalogModel model) =>
        model.Download?.InstalledBytes is > 0 and var installed ? SizeText.Format(installed)
        : CatalogBindings.DownloadBytes(model) is > 0 and var bytes ? SizeText.Format(bytes)
        : "Taille inconnue";

    /// <summary>« Erreur en français : 5,2 % (FLEURS fr (test)) » or « Précision en français : non évaluée ».</summary>
    public static string AccuracyText(VoiceCatalogModel model, string language = "fr")
    {
        if (model.Kind == VoiceModelKind.Tts)
        {
            var mos = model.Benchmarks.FirstOrDefault(b => b.Metric == VoiceModelBenchmark.Metrics.Mos);
            if (mos is not null) return $"Naturel : {Number(mos.Value, 2)} / 5 (MOS{Origin(mos)})";
            var roundTrip = model.Benchmarks.FirstOrDefault(b => b.Metric == VoiceModelBenchmark.Metrics.RoundTripWer && (b.Language ?? language) == language);
            return roundTrip is not null
                ? $"Intelligibilité : {Number(roundTrip.Value, 1)} % de mots mal reconnus{Origin(roundTrip)}"
                : "Naturel : non évalué";
        }
        var error = VoiceRecommendations.FrenchError(model, language);
        if (error is null) return language == "fr" ? "Précision en français : non évaluée" : "Précision : non évaluée";
        var metric = error.Metric == VoiceModelBenchmark.Metrics.Cer ? "caractères" : "mots";
        return $"Erreur en français : {Number(error.Value, 1)} % de {metric} ({error.Dataset ?? "jeu non précisé"})";
    }

    /// <summary>« 12 × temps réel sur CPU (AMD Ryzen 7 PRO 4750U) », the first sound for a voice, or « Vitesse : non évaluée ».</summary>
    public static string SpeedText(VoiceCatalogModel model)
    {
        if (model.Kind == VoiceModelKind.Tts
            && model.Benchmarks.FirstOrDefault(b => b.Metric == VoiceModelBenchmark.Metrics.FirstAudioMs) is { } first)
            return $"Premier son en {Number(first.Value, 0)} ms{Origin(first)}";
        var cpu = VoiceRecommendations.Speed(model, gpu: false);
        var gpu = VoiceRecommendations.Speed(model, gpu: true);
        var measured = cpu ?? gpu ?? model.Benchmarks.FirstOrDefault(b => b.Metric == VoiceModelBenchmark.Metrics.Rtf);
        if (measured is not { Value: > 0 }) return "Vitesse : non évaluée";
        var factor = 1 / measured.Value;
        var where = measured.Hardware ?? "matériel non précisé";
        var text = $"{Number(factor, factor < 10 ? 1 : 0)} × temps réel ({where})";
        if (cpu is not null && gpu is { Value: > 0 } && measured == cpu) text += $" · {Number(1 / gpu.Value, 0)} × avec la carte graphique";
        return text;
    }

    public static string LicenseText(VoiceModelLicense license) => $"Licence {license.Name}";

    public static string ProfessionalUseText(VoiceModelLicense license) => license.CommercialUse switch
    {
        CommercialUse.Allowed => "Usage professionnel autorisé",
        CommercialUse.Forbidden => "Usage professionnel interdit",
        _ => "Usage professionnel à vérifier",
    };

    /// <summary>Search over the name, publisher, detail, engine, languages and licence; then the chosen filter.</summary>
    public static bool Matches(CatalogCard card, string? query, CatalogFilter filter, string language = "fr")
    {
        var model = card.Model;
        var keep = filter switch
        {
            CatalogFilter.Compatible => !card.IsProblem,
            CatalogFilter.French => model.Languages.Count == 0 || model.Languages.Contains(language),
            CatalogFilter.Installed => card.Status == CatalogStatus.Installed,
            CatalogFilter.Experimental => model.Tier == VoiceModelTier.Experimental,
            _ => true,
        };
        if (!keep || string.IsNullOrWhiteSpace(query)) return keep;
        var haystack = string.Join(' ', model.Name, model.Publisher, model.Detail, model.Engine, model.LanguagesLabel, model.License.Name,
            string.Join(' ', model.Languages), model.Id);
        return query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => haystack.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>The page's order: installed, then runnable (recommended first, then by measured French error), then the rest.</summary>
    public static IReadOnlyList<CatalogCard> Ordered(IEnumerable<CatalogCard> cards) =>
        cards.OrderBy(card => card.Status switch
            {
                CatalogStatus.Installed => 0,
                CatalogStatus.Available => 1,
                CatalogStatus.TooHeavy => 2,
                CatalogStatus.NeedsEngine or CatalogStatus.NeedsUpdate => 3,
                _ => 4,
            })
            .ThenBy(card => card.Model.Tier switch
            {
                VoiceModelTier.Recommended => 0,
                VoiceModelTier.Catalog => 1,
                VoiceModelTier.Restricted => 2,
                _ => 3,
            })
            .ThenBy(card => card.Model.Rank ?? int.MaxValue)
            .ThenBy(card => VoiceRecommendations.FrenchError(card.Model)?.Value ?? double.MaxValue)
            .ThenBy(card => card.Model.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>« Vérifié le 3 décembre à 10:42 · à jour », for the page's header; « Jamais vérifié » before the first check.</summary>
    public static string RefreshText(VoiceCatalogRefreshState state, DateTimeOffset? now = null)
    {
        if (state.LastChecked is not { } checkedAt) return "Pas encore vérifié en ligne : catalogue fourni avec l’application.";
        var local = checkedAt.ToLocalTime();
        var french = CultureInfo.GetCultureInfo("fr-FR");
        var when = (now ?? DateTimeOffset.Now).ToLocalTime().Date == local.Date
            ? $"aujourd’hui à {local.ToString("HH:mm", french)}"
            : $"le {local.ToString("d MMMM 'à' HH:mm", french)}";
        var outcome = state.LastOutcome switch
        {
            VoiceCatalogRefreshOutcome.Updated => "nouveaux modèles reçus",
            VoiceCatalogRefreshOutcome.UpToDate => "à jour",
            VoiceCatalogRefreshOutcome.Unreachable => "hors ligne, catalogue en cache utilisé",
            VoiceCatalogRefreshOutcome.Rejected => "source refusée (vérification échouée), catalogue précédent conservé",
            _ => "",
        };
        return outcome.Length == 0 ? $"Vérifié {when}" : $"Vérifié {when} · {outcome}";
    }

    private static string Origin(VoiceModelBenchmark benchmark) =>
        benchmark.Hardware is { Length: > 0 } hardware ? $", {hardware}" : benchmark.Dataset is { Length: > 0 } dataset ? $", {dataset}" : "";

    private static string Number(double value, int decimals) =>
        Math.Round(value, decimals).ToString(decimals == 0 ? "0" : "0." + new string('#', decimals), CultureInfo.GetCultureInfo("fr-FR"));
}
