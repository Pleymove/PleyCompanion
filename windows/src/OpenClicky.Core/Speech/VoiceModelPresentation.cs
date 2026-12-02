using System.Globalization;

namespace OpenClicky.Core.Speech;

/// <summary>The French wording of the voice model manager (Reconnaissance vocale, Synthèse vocale), kept here so it is tested.</summary>
public static class VoiceModelPresentation
{
    public const int ScoreSteps = 5;

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>The first bar: accuracy for a recognition model, naturalness for a voice.</summary>
    public static string QualityLabel(bool recognition) => recognition ? "Précision" : "Naturel";

    public static string SpeedLabel => "Vitesse";

    /// <summary>A score clamped to the bar's steps (0 when the catalog gives none).</summary>
    public static int Steps(int score) => Math.Clamp(score, 0, ScoreSteps);

    /// <summary>"Précision 4 sur 5", for screen readers.</summary>
    public static string ScoreDescription(string label, int score) => $"{label} {Steps(score)} sur {ScoreSteps}";

    /// <summary>"Téléchargement · 46 % sur 465 Mio" while a model downloads.</summary>
    public static string DownloadProgress(double fraction, string size)
    {
        var percent = (int)Math.Floor(Math.Clamp(double.IsNaN(fraction) ? 0 : fraction, 0, 1) * 100);
        var total = string.IsNullOrWhiteSpace(size) ? "" : " sur " + LowerFirst(size.Trim());
        return $"Téléchargement · {percent.ToString(French)} %{total}";
    }

    /// <summary>The badge beside a model's name, in order of importance.</summary>
    public static IReadOnlyList<string> Badges(VoiceModelInfo model, bool installed, string? activeLabel)
    {
        var badges = new List<string>();
        if (activeLabel is { Length: > 0 }) badges.Add(activeLabel);
        else if (installed) badges.Add("Installé");
        if (model.IsRecommended) badges.Add("Recommandé");
        return badges;
    }

    /// <summary>Under an installed recognition model that does not hear the assistant's or the dictation's language.</summary>
    public static string LanguageMismatch(VoiceModelInfo model) =>
        $"Ce modèle n’entend pas la langue choisie pour l’assistant ou la dictée. Langues prises en charge : {LowerFirst(model.Languages)}.";

    /// <summary>"Licence CC BY 4.0", the fact beside the languages and the size; null when the catalog gives none.</summary>
    public static string? LicenseFact(VoiceModelInfo model) =>
        model.License is { Name.Length: > 0 } license ? $"Licence {license.Name}" : null;

    /// <summary>The line under the facts when the licence restricts commercial use; null when it does not.</summary>
    public static string? LicenseNote(VoiceModelInfo model) => model.License switch
    {
        { CommercialUse: ModelCommercialUse.NonCommercial, Note: { Length: > 0 } note } => $"Usage non commercial uniquement : {note}.",
        { CommercialUse: ModelCommercialUse.NonCommercial } => "Usage non commercial uniquement.",
        { CommercialUse: ModelCommercialUse.Unclear, Note: { Length: > 0 } note } => $"Usage commercial à vérifier : voix {note}.",
        { CommercialUse: ModelCommercialUse.Unclear } => "Usage commercial à vérifier.",
        _ => null,
    };

    /// <summary>The question asked before a model is removed from this PC.</summary>
    public static string RemovalQuestion(VoiceModelInfo model) =>
        $"Supprimer {model.Name} de ce PC ? Il faudra le télécharger de nouveau ({LowerFirst(model.Size)}) pour l’utiliser.";

    private static string LowerFirst(string text) =>
        text.Length > 1 && char.IsUpper(text[0]) && char.IsLower(text[1]) ? char.ToLower(text[0], French) + text[1..] : text;
}
