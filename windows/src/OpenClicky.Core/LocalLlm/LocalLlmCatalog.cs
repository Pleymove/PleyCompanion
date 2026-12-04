// Pley Local : le catalogue des LLM locaux, sur le principe du catalogue vocal. Chaque modèle est un fichier GGUF épinglé
// à un commit Hugging Face avec sa taille et son SHA-256, plus son projecteur d’images quand il voit l’écran. Les notes
// affichées sont celles que le banc Pley Local a réellement mesurées (docs/etudes/pley-local.md), jamais des chiffres
// d’éditeur présentés comme les nôtres ; un modèle non mesuré l’est dit et n’est jamais recommandé automatiquement.

using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.LocalLlm;

/// <summary>Ce que le banc a mesuré pour un modèle (runner GitHub windows-2025, 4 processeurs, sans GPU).</summary>
/// <param name="French">Questions en français réussies (sur 12).</param>
/// <param name="Tools">Actions rapides réelles réussies (sur 10), avec le prompt local compact.</param>
/// <param name="Pointing">Éléments d’écran montrés correctement (sur 9), texte visible recalé par l’OCR compris.</param>
/// <param name="Reading">Informations lues sur une capture (sur 3).</param>
/// <param name="GenerationTokensPerSecond">Débit de génération, 4 threads.</param>
/// <param name="FirstAnswerSeconds">Temps moyen d’une réponse en français, prompt en cache.</param>
/// <param name="ScreenAnswerSeconds">Temps moyen d’une réponse sur une capture d’écran.</param>
/// <param name="PeakMemoryBytes">Mémoire de pointe du serveur pendant le banc.</param>
public sealed record LocalLlmMeasures(
    int French,
    int Tools,
    int? Pointing,
    int? Reading,
    double GenerationTokensPerSecond,
    double FirstAnswerSeconds,
    double? ScreenAnswerSeconds,
    long PeakMemoryBytes,
    string Source);

/// <summary>La place d’un modèle dans les recommandations.</summary>
public enum LocalLlmTier
{
    /// <summary>Pour les PC modestes : 8 Go de mémoire vive, sans carte graphique.</summary>
    Light,
    /// <summary>Le meilleur compromis mesuré pour un PC de bureau courant.</summary>
    Balanced,
    /// <summary>Plus juste, plus lent : 16 Go et plus, ou une carte graphique.</summary>
    Strong,
    /// <summary>Proposé, jamais recommandé (mesures moins bonnes, licence restreinte ou modèle non mesuré).</summary>
    Optional,
}

public sealed record LocalLlmModel(
    string Id,
    string DisplayName,
    string Publisher,
    double BillionParameters,
    GgufFile Weights,
    GgufFile? Projector,
    string License,
    bool LicenseRestricted,
    bool CallsTools,
    LocalLlmTier Tier,
    LocalLlmMeasures? Measures,
    string Summary)
{
    public bool SeesImages => Projector is not null;

    public long DownloadBytes => Weights.Bytes + (Projector?.Bytes ?? 0);

    /// <summary>
    /// La mémoire à prévoir pendant qu’il répond : les poids, le projecteur, le contexte et les tampons. Mesurée par le
    /// banc quand elle l’a été, sinon estimée (poids + projecteur + 25 % + 0,5 Go), et montrée comme une estimation.
    /// </summary>
    public long RunningBytes => Measures?.PeakMemoryBytes is > 0 and var measured
        ? measured
        : (long)(DownloadBytes * 1.25) + 512L * 1024 * 1024;

    /// <summary>Le dossier du modèle, un par modèle : deux dépôts peuvent nommer pareil leur projecteur.</summary>
    public string FolderIn(string modelsFolder) => Path.Combine(modelsFolder, "llm-" + Id);

    public bool IsInstalledIn(string modelsFolder) =>
        GgufDownload.IsInstalledIn(Weights, FolderIn(modelsFolder)) && (Projector is null || GgufDownload.IsInstalledIn(Projector, FolderIn(modelsFolder)));

    public string WeightsPath(string modelsFolder) => GgufDownload.TargetPath(Weights, FolderIn(modelsFolder));

    public string? ProjectorPath(string modelsFolder) => Projector is null ? null : GgufDownload.TargetPath(Projector, FolderIn(modelsFolder));
}

public static class LocalLlmCatalog
{
    /// <summary>Les modèles proposés, du plus léger au plus lourd.</summary>
    public static IReadOnlyList<LocalLlmModel> Models => LocalLlmPins.Models.OrderBy(model => model.DownloadBytes).ToList();

    public static LocalLlmModel? Find(string? id) => LocalLlmPins.Models.FirstOrDefault(model => model.Id == id);

    /// <summary>Le libellé de la carte : « Recommandé », « Léger »… et ce qui a été mesuré.</summary>
    public static string TierLabel(LocalLlmTier tier) => tier switch
    {
        LocalLlmTier.Light => "Léger",
        LocalLlmTier.Balanced => "Équilibré",
        LocalLlmTier.Strong => "Le plus juste",
        _ => "Facultatif",
    };

    /// <summary>Les lignes « mesuré » de la carte, ou la mention qu’il ne l’a pas été.</summary>
    public static IReadOnlyList<string> MeasureLines(LocalLlmModel model)
    {
        if (model.Measures is not { } measures) return ["Non évalué par le banc Pley Local."];
        var lines = new List<string>
        {
            $"Français : {measures.French}/12 · actions rapides : {measures.Tools}/10"
                + (measures.Pointing is { } pointing ? $" · éléments montrés : {pointing}/9" : "")
                + (measures.Reading is { } reading ? $" · lecture d’écran : {reading}/3" : ""),
            $"Sur un processeur à 4 cœurs sans carte graphique : {measures.GenerationTokensPerSecond.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))} jetons par seconde, réponse en {Seconds(measures.FirstAnswerSeconds)}"
                + (measures.ScreenAnswerSeconds is { } screen ? $", réponse sur l’écran en {Seconds(screen)}" : ""),
            $"Mémoire utilisée : {LocalHardware.Gigabytes(measures.PeakMemoryBytes)} ({measures.Source})",
        };
        return lines;
    }

    private static string Seconds(double seconds) =>
        seconds < 10 ? $"{seconds.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))} s" : $"{Math.Round(seconds):0} s";
}
