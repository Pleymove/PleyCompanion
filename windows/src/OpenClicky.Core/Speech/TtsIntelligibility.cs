// How well a voice is understood: its sentence re-transcribed by a recogniser, compared word by word with the text it
// was given (word error rate). Used by the voice comparison of the CI (TtsComparisonProbe) and the catalog's
// "roundTripWer" measure. It says nothing about how natural a voice sounds.

using System.Globalization;
using System.Text;

namespace OpenClicky.Core.Speech;

public static class TtsIntelligibility
{
    /// <summary>Lower-case words, apostrophes kept, hyphens and other punctuation as spaces ("t’explique" = "t'explique").</summary>
    public static IReadOnlyList<string> Words(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.ToLower(CultureInfo.GetCultureInfo("fr-FR")))
        {
            if (c is '’' or '\'') builder.Append('\'');
            else if (char.IsLetterOrDigit(c)) builder.Append(c);
            else builder.Append(' ');
        }
        return builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Word error rate: (substitutions + deletions + insertions) ÷ words of <paramref name="reference"/>, 0 when identical.</summary>
    public static double WordErrorRate(string reference, string heard)
    {
        var expected = Words(reference);
        var actual = Words(heard);
        if (expected.Count == 0) return actual.Count == 0 ? 0 : 1;
        var previous = new int[actual.Count + 1];
        var current = new int[actual.Count + 1];
        for (var j = 0; j <= actual.Count; j++) previous[j] = j;
        for (var i = 1; i <= expected.Count; i++)
        {
            current[0] = i;
            for (var j = 1; j <= actual.Count; j++)
            {
                var substitution = previous[j - 1] + (string.Equals(expected[i - 1], actual[j - 1], StringComparison.Ordinal) ? 0 : 1);
                current[j] = Math.Min(substitution, Math.Min(previous[j] + 1, current[j - 1] + 1));
            }
            (previous, current) = (current, previous);
        }
        return previous[actual.Count] / (double)expected.Count;
    }

    /// <summary>The five French sentences the voices are measured on (docs/etudes/synthese-vocale.md), and whether each
    /// counts for the intelligibility average: the one with figures is written differently by every recogniser.</summary>
    public static IReadOnlyList<(string Name, string Text, bool CountsForWer)> FrenchSentences { get; } =
    [
        ("courte", "D’accord, je regarde ça tout de suite.", true),
        ("moyenne", "Le bouton Paramètres se trouve en haut à droite de la fenêtre, juste à côté de ton nom. Clique dessus pour ouvrir le menu.", true),
        ("chiffres", "Ton rendez-vous du 12 mars 2026 à 14 h 30 coûte 89,50 € ; l’adresse est 3 rue de la Paix, Paris 2e.", false),
        ("question", "Tu veux que je t’explique comment fonctionne le moteur électrique, ou préfères-tu un schéma rapide ?", true),
        ("longue", "Ensuite, choisis l’onglet Voix, puis active l’option qui te convient. Les changements sont enregistrés tout de suite, tu n’as pas besoin de redémarrer l’application. Si tu veux revenir en arrière, il suffit de désactiver la même option au même endroit, et tout redevient comme avant.", true),
    ];
}
