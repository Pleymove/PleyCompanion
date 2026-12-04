// L’essai de dictée de l’accueil (étape « Parlez au lieu de taper », 0.14, mission D) : la personne dicte dans un
// vrai champ de texte de la fenêtre d’accueil, et l’étape reconnaît une vraie dictée.
//
// Les mots arrivent dans le champ par la cible interne de la dictée (Dictation/InAppDictationTarget) : chaque segment
// inséré vient forcément d’une prise du microphone, jamais du clavier. L’essai garde ces segments et compte combien de
// leurs mots sont encore dans le champ, dans l’ordre. Un texte tapé à la main n’est donc jamais compté, et un mot
// dicté puis effacé ne compte plus.
//
// L’objectif de 15 à 20 mots est indicatif : l’essai est réussi dès quelques mots dictés présents dans le champ.

using System.Globalization;
using System.Text;

namespace OpenClicky.Core.Onboarding.Voice;

/// <summary>Où en est l’essai, pour l’affichage.</summary>
public sealed record DictationPracticeProgress(
    int DictatedWords,
    int Takes,
    bool SawProgressiveInsertion,
    bool IsSuccess,
    string Message);

public sealed class DictationPractice
{
    /// <summary>Assez de mots dictés pour valider l’essai (une courte phrase).</summary>
    public const int SuccessWords = 5;
    /// <summary>L’objectif affiché, indicatif.</summary>
    public const int GoalMinWords = 15;
    public const int GoalMaxWords = 20;
    /// <summary>Au-delà, les mots les plus anciens ne comptent plus (le calcul reste borné).</summary>
    public const int MaxTrackedWords = 600;

    private readonly List<string> dictated = [];
    private readonly HashSet<Guid> takes = [];
    private bool sawProgressive;

    /// <summary>Le nombre de prises qui ont inséré au moins un segment.</summary>
    public int Takes => takes.Count;

    /// <summary>Un segment a été inséré par la dictée (pendant la prise si <paramref name="isFinal"/> est faux).</summary>
    public void Inserted(Guid takeId, string text, bool isFinal)
    {
        var words = Words(text);
        if (words.Count == 0) return;
        takes.Add(takeId);
        if (!isFinal) sawProgressive = true;
        dictated.AddRange(words);
        if (dictated.Count > MaxTrackedWords) dictated.RemoveRange(0, dictated.Count - MaxTrackedWords);
    }

    /// <summary>Recommence l’essai (bouton « Effacer »).</summary>
    public void Reset()
    {
        dictated.Clear();
        takes.Clear();
        sawProgressive = false;
    }

    /// <summary>Les mots dictés encore présents dans <paramref name="fieldText"/>, dans l’ordre.</summary>
    public int DictatedWordsIn(string? fieldText)
    {
        if (dictated.Count == 0) return 0;
        var field = Words(fieldText);
        if (field.Count > MaxTrackedWords * 2) field = field.GetRange(field.Count - MaxTrackedWords * 2, MaxTrackedWords * 2);
        return CommonSubsequenceLength(dictated, field);
    }

    public DictationPracticeProgress Evaluate(string? fieldText)
    {
        var words = DictatedWordsIn(fieldText);
        var success = words >= SuccessWords;
        var message = words switch
        {
            0 when takes.Count == 0 => "",
            0 => "Les mots dictés ont été effacés du champ. Dictez à nouveau pour terminer l’essai.",
            < SuccessWords => $"{Count(words)} dicté{(words > 1 ? "s" : "")}. Continuez encore un peu.",
            < GoalMinWords => $"Bravo, la dictée fonctionne : {Count(words)} dicté{(words > 1 ? "s" : "")}. Vous pouvez valider, ou continuer jusqu’à une quinzaine de mots.",
            _ => $"Excellent : {Count(words)} dictés. Vous pouvez valider l’essai.",
        };
        return new(words, takes.Count, sawProgressive, success, message);
    }

    private static string Count(int words) => words == 1 ? "1 mot" : $"{words} mots";

    /// <summary>
    /// Les mots d’un texte, sans casse ni ponctuation, pour comparer ce qui a été dicté et ce qui est dans le champ.
    /// Les apostrophes coupent (« l’eau » donne « l » et « eau ») ; les accents sont gardés.
    /// </summary>
    public static List<string> Words(string? text)
    {
        var words = new List<string>();
        if (string.IsNullOrEmpty(text)) return words;
        var current = new StringBuilder();
        foreach (var character in text.Normalize(NormalizationForm.FormC))
        {
            if (char.IsLetterOrDigit(character)) current.Append(char.ToLower(character, CultureInfo.InvariantCulture));
            else if (current.Length > 0)
            {
                words.Add(current.ToString());
                current.Clear();
            }
        }
        if (current.Length > 0) words.Add(current.ToString());
        return words;
    }

    /// <summary>La plus longue suite de mots commune aux deux listes, dans l’ordre (bornée par MaxTrackedWords).</summary>
    private static int CommonSubsequenceLength(IReadOnlyList<string> first, IReadOnlyList<string> second)
    {
        if (first.Count == 0 || second.Count == 0) return 0;
        var previous = new int[second.Count + 1];
        var current = new int[second.Count + 1];
        for (var i = 1; i <= first.Count; i++)
        {
            for (var j = 1; j <= second.Count; j++)
            {
                current[j] = string.Equals(first[i - 1], second[j - 1], StringComparison.Ordinal)
                    ? previous[j - 1] + 1
                    : Math.Max(previous[j], current[j - 1]);
            }
            (previous, current) = (current, previous);
        }
        return previous[second.Count];
    }

    /// <summary>
    /// Le texte à insérer au curseur pour le premier segment d’une prise : la dictée calcule l’espace de tête sur ce
    /// qu’elle a inséré pendant la prise seulement, donc une prise qui commence juste après un mot du champ a besoin
    /// d’une espace de séparation. Les segments suivants s’insèrent tels quels.
    /// </summary>
    public static string JoinAtCaret(string textBeforeCaret, string segment, bool firstOfTake)
    {
        if (!firstOfTake || segment.Length == 0 || textBeforeCaret.Length == 0) return segment;
        var before = textBeforeCaret[^1];
        var start = segment[0];
        if (char.IsWhiteSpace(before) || char.IsWhiteSpace(start)) return segment;
        // Pas d’espace devant une ponctuation qui se colle au mot précédent, ni après une apostrophe ou une ouverture.
        if (start is ',' or '.' or '…' or ')' or ']' || before is '\'' or '’' or '(' or '[' or '«' or '-') return segment;
        return " " + segment;
    }
}
