// L’étape « Microphone et dictée » de l’accueil : un vrai essai. La personne maintient la touche de dictée et dit une
// phrase ; l’étape regarde le niveau du microphone pendant la prise et le texte reconnu, et dit ce qui ne va pas.
// Mêmes seuils que la visite historique (FirstRunTourController.VoiceLevel).

using OpenClicky.Core.Companion;

namespace OpenClicky.Core.Onboarding;

public enum DictationCheckResult
{
    /// <summary>Une phrase d’au moins deux mots, dite assez fort.</summary>
    Heard,
    /// <summary>Le micro a entendu une voix, mais un seul mot a été reconnu.</summary>
    TooShort,
    /// <summary>Rien d’audible : le plus souvent le mauvais microphone.</summary>
    NotHeard,
}

public static class DictationCheck
{
    public static DictationCheckResult Evaluate(string? text, double loudestLevel)
    {
        var words = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (loudestLevel < FirstRunTourController.VoiceLevel) return DictationCheckResult.NotHeard;
        return words >= 2 ? DictationCheckResult.Heard : DictationCheckResult.TooShort;
    }

    public static string Message(DictationCheckResult result, string? text, string microphoneName) => result switch
    {
        DictationCheckResult.Heard => $"✓ Entendu : « {Shorten(text)} ». La dictée fonctionne.",
        DictationCheckResult.TooShort => $"Je n’ai compris que « {Shorten(text)} ». Dites une phrase entière.",
        _ => $"Je ne vous entends pas avec {microphoneName}. Choisissez le microphone que vous utilisez, puis réessayez.",
    };

    private static string Shorten(string? text)
    {
        var trimmed = (text ?? "").Trim();
        return trimmed.Length > 80 ? trimmed[..80] + "…" : trimmed;
    }
}
