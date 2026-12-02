// Screen region selection (0.14), the text: the OCR's lines put back in reading order, paragraphs kept where the
// gaps are, words cut by a hyphen at the end of a line joined again; a title for the note made from it; the file
// name of a saved capture; and the questions the AI actions ask about the zone, in French.

using System.Globalization;
using System.Text;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.ScreenRegion;

public static class RegionText
{
    /// <summary>A gap above a line taller than this many line heights starts a new paragraph.</summary>
    public const double ParagraphGap = 0.9;

    /// <summary>Lines whose middles are closer than this share a row (two columns of a table).</summary>
    private const double SameRowTolerance = 0.5;

    /// <summary>
    /// The text of the OCR lines, top to bottom and left to right, one line per OCR line, a blank line between
    /// paragraphs. A word cut by a hyphen at the end of a line, with the next line starting in lowercase, is joined
    /// again (« exem- / ple » → « exemple »). Empty when there is no text.
    /// </summary>
    public static string Compose(IReadOnlyList<RecognizedTextLine> lines)
    {
        var kept = lines.Where(line => !string.IsNullOrWhiteSpace(line.Text)).ToList();
        if (kept.Count == 0) return "";
        // Rows first (lines whose middles are close), each row left to right.
        var ordered = kept
            .OrderBy(line => line.Box.Y + line.Box.Height / 2)
            .ToList();
        var rows = new List<List<RecognizedTextLine>>();
        foreach (var line in ordered)
        {
            var middle = line.Box.Y + line.Box.Height / 2;
            var row = rows.LastOrDefault();
            if (row is not null)
            {
                var rowMiddle = row.Average(other => other.Box.Y + other.Box.Height / 2);
                var rowHeight = row.Average(other => other.Box.Height);
                if (Math.Abs(middle - rowMiddle) <= rowHeight * SameRowTolerance)
                {
                    row.Add(line);
                    continue;
                }
            }
            rows.Add([line]);
        }

        var builder = new StringBuilder();
        double? previousBottom = null;
        foreach (var row in rows)
        {
            var cells = row.OrderBy(line => line.Box.X).ToList();
            var top = cells.Min(line => line.Box.Y);
            var height = cells.Average(line => line.Box.Height);
            var text = string.Join("    ", cells.Select(line => line.Text.Trim()));
            if (previousBottom is { } bottom && builder.Length > 0)
            {
                var newParagraph = top - bottom > height * ParagraphGap;
                if (newParagraph) builder.Append("\n\n");
                else if (EndsWithCutWord(builder) && StartsLowercase(text)) builder.Length -= 1;
                else builder.Append('\n');
            }
            builder.Append(text);
            previousBottom = cells.Max(line => line.Box.Y + line.Box.Height);
        }
        return builder.ToString().Trim();
    }

    private static bool EndsWithCutWord(StringBuilder builder) =>
        builder.Length >= 2 && builder[^1] == '-' && char.IsLetter(builder[^2]);

    private static bool StartsLowercase(string text) => text.Length > 0 && char.IsLower(text[0]);

    /// <summary>How much the OCR enlarges a crop: small zones more (captions are ~11 px tall), never past 4.</summary>
    public static double OcrUpscale(int width, int height)
    {
        var longest = Math.Max(width, height);
        if (longest <= 0) return 2;
        if (longest < 400) return 3;
        if (longest < 1600) return 2;
        return 1.5;
    }

    /// <summary>« 3 lignes copiées. »</summary>
    public static string CopiedSentence(string text)
    {
        var lineCount = text.Split('\n').Count(line => line.Trim().Length > 0);
        return lineCount <= 1 ? "Texte copié." : $"{lineCount} lignes copiées.";
    }

    public const string NoTextSentence = "Je n'ai trouvé aucun texte dans cette zone.";
    public const string OcrFailedSentence = "La lecture du texte a échoué.";

    /// <summary>The note's title: its first line, cut at a word under 60 characters, or « Zone de l'écran · date ».</summary>
    public static string NoteTitle(string text, DateTimeOffset now)
    {
        var first = text.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? "";
        if (first.Length == 0) return $"Zone de l'écran · {now.ToString("d MMM HH:mm", Culture)}";
        if (first.Length <= 60) return first;
        var cut = first[..60];
        var space = cut.LastIndexOf(' ');
        return (space >= 20 ? cut[..space] : cut).TrimEnd(' ', ',', ';', ':', '-') + "…";
    }

    /// <summary>The temporary answer window's title for the extracted text.</summary>
    public const string ExtractedTitle = "Texte de la zone";

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("fr-FR");
}

/// <summary>Where a saved capture goes and how it is named.</summary>
public static class RegionCaptureFiles
{
    /// <summary>The folder under the person's Pictures folder.</summary>
    public const string FolderName = "PleyCompanion";

    /// <summary>« Capture 2026-12-02 à 07.12.45.png », with « (2) », « (3) »… when that name is taken.</summary>
    public static string FileName(DateTimeOffset now, Func<string, bool> exists)
    {
        var stem = $"Capture {now:yyyy-MM-dd} à {now:HH.mm.ss}";
        var name = stem + ".png";
        for (var copy = 2; exists(name) && copy < 1000; copy++) name = $"{stem} ({copy}).png";
        return name;
    }

    /// <summary>« Capture enregistrée dans Images › PleyCompanion. »</summary>
    public const string SavedSentence = "Capture enregistrée dans Images › PleyCompanion.";
    public const string FailedSentence = "La capture n'a pas pu être enregistrée.";
}

/// <summary>The questions the AI actions ask about the selected zone (the ask lane adds the screenshot and a close-up).</summary>
public static class RegionPrompts
{
    /// <summary>The question for an AI action, or null for an action that stays on this PC.</summary>
    public static string? Question(RegionActionKind kind) => kind switch
    {
        RegionActionKind.Explain =>
            "Explique-moi ce qu'il y a dans la zone que je viens de sélectionner à l'écran : ce que c'est, à quoi ça sert et ce qui est important. Réponds en français.",
        RegionActionKind.Translate =>
            "Traduis le texte de la zone que je viens de sélectionner à l'écran : en français s'il est dans une autre langue, en anglais s'il est déjà en français. "
            + "Donne seulement la traduction, par écrit avec show_written_answer, en gardant les paragraphes et les listes. Ne pointe rien.",
        RegionActionKind.Summarize =>
            "Résume le contenu de la zone que je viens de sélectionner à l'écran en trois à six points courts, en français, par écrit avec show_written_answer. Ne pointe rien.",
        RegionActionKind.ExplainChart =>
            "La zone que je viens de sélectionner à l'écran contient un graphique ou un tableau. Explique-le en français : ce qu'il mesure, ses axes ou ses colonnes, "
            + "les valeurs importantes, les tendances et ce qu'il faut en retenir. Réponds par écrit avec show_written_answer, et dis l'essentiel en une phrase.",
        RegionActionKind.Annotate =>
            "Annote la zone que je viens de sélectionner à l'écran : montre et nomme ses éléments importants directement sur l'écran, un par un, en français. "
            + "Ne clique sur rien.",
        _ => null,
    };
}
