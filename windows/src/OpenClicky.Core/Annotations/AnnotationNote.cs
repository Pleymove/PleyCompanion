// Annotation contextuelle : l'explication annotée enregistrée dans Pley Notes (AnswerNotes.Current?.Keep), en texte :
// la question, les phrases dites, puis les éléments annotés. Aucune image de l'écran n'y est mise. Pur et testé.

using System.Text;
using OpenClicky.Core.Plugins.DrawStage;

namespace OpenClicky.Core.Annotations;

public static class AnnotationNote
{
    public const int LongestTitle = 60;

    /// <summary>Le titre de la note : la question, raccourcie.</summary>
    public static string Title(string question)
    {
        var title = question.Trim().TrimEnd('?', '.', '!', ' ');
        if (title.Length == 0) return "Explication annotée";
        if (title.Length > LongestTitle) title = title[..(LongestTitle - 1)].TrimEnd() + "…";
        return char.ToUpperInvariant(title[0]) + title[1..];
    }

    /// <summary>Le texte de la note.</summary>
    public static string Text(string question, IReadOnlyList<string> spokenLines, IReadOnlyList<AnnotatedItem> items, DateTimeOffset when)
    {
        var text = new StringBuilder();
        text.Append("Question : ").Append(question.Trim()).Append('\n');
        text.Append(when.ToLocalTime().ToString("d MMMM yyyy, HH 'h' mm", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))).Append("\n\n");
        foreach (var line in spokenLines.Where(line => line.Trim().Length > 0)) text.Append(line.Trim()).Append('\n');
        var shown = items.Where(item => item.Text.Trim().Length > 0).DistinctBy(item => (item.Text, item.Kind)).ToList();
        if (shown.Count > 0)
        {
            text.Append("\nÉléments annotés\n");
            for (var index = 0; index < shown.Count; index++)
                text.Append(index + 1).Append(". « ").Append(shown[index].Text.Trim()).Append(" » (").Append(KindInFrench(shown[index].Kind)).Append(")\n");
        }
        return text.ToString().TrimEnd() + "\n";
    }

    /// <summary>Ce qui a été tracé, en mots.</summary>
    public static string KindInFrench(string kind) => kind switch
    {
        "underline" => "souligné",
        "circle" => "entouré",
        "highlight" => "surligné",
        "arrow" => "flèche",
        "note" => "légende",
        "badge" => "numéroté",
        "zone" => "zone approximative",
        _ => "annoté",
    };

    /// <summary>« Enregistre l'explication », « garde ça en note », « mets-le dans mes notes » : enregistrer l'explication
    /// annotée affichée dans Pley Notes.</summary>
    public static bool IsNoteRequest(string request)
    {
        var text = DrawStageFrench.Words(request);
        var count = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (count is 0 or > 10) return false;
        // « Note ça » est une demande ; « une note de bas de page », un mot : « note » ne compte qu'en tête de phrase.
        var saves = ContainsAny(text, " enregistre ", " enregistrer ", " enregistrez ", " garde ", " garder ", " gardez ", " sauvegarde ",
            " mets ", " mettre ", " ajoute ", " noter ", " save ", " keep ") || text.StartsWith(" note ", StringComparison.Ordinal);
        var notes = ContainsAny(text, " note ", " notes ", " explication ", " explications ", " pley notes ");
        return saves && notes;
    }

    private static bool ContainsAny(string text, params string[] parts) => parts.Any(part => text.Contains(part, StringComparison.Ordinal));
}
