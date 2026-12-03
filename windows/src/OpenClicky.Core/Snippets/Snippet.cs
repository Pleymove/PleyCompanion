//
//  Snippet.cs
//  PleyCompanion (Extraits de texte, inspirés des Snippets de Raycast)
//
//  One saved piece of text: a title, the text itself (multi-line), search keywords, an optional
//  category, a favourite flag and an optional abbreviation that can be expanded as you type (off by
//  default, see SnippetExpansion.cs). The rules that turn what the person typed in the editor into a
//  valid snippet live here too, with their messages in French.
//

using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace OpenClicky.Core.Snippets;

/// <summary>A saved snippet as it is stored in snippets.json (immutable: edit through <see cref="SnippetStore"/>).</summary>
public sealed record Snippet
{
    [JsonPropertyName("id")] public Guid Id { get; init; }
    [JsonPropertyName("title")] public string Title { get; init; } = "";
    [JsonPropertyName("content")] public string Content { get; init; } = "";
    [JsonPropertyName("keywords")] public IReadOnlyList<string> Keywords { get; init; } = [];
    /// <summary>Typed in any app, replaced by <see cref="Content"/> when expansion is on. Null when there is none.</summary>
    [JsonPropertyName("abbreviation")] public string? Abbreviation { get; init; }
    [JsonPropertyName("category")] public string? Category { get; init; }
    [JsonPropertyName("favorite")] public bool IsFavorite { get; init; }
    [JsonPropertyName("createdAt")] public DateTimeOffset CreatedAt { get; init; }
    [JsonPropertyName("updatedAt")] public DateTimeOffset UpdatedAt { get; init; }
    [JsonPropertyName("lastUsedAt")] public DateTimeOffset? LastUsedAt { get; init; }
    [JsonPropertyName("useCount")] public int UseCount { get; init; }

    /// <summary>The first non-blank line of the text, spaces collapsed, at most <paramref name="maximum"/> characters.</summary>
    public string Preview(int maximum = 90) => SnippetRules.FirstLine(Content, maximum);
}

/// <summary>What the editor (or an import, or a voice command) asks to save. Validated by <see cref="SnippetRules.Validate"/>.</summary>
public sealed record SnippetDraft(
    string Title,
    string Content,
    IReadOnlyList<string>? Keywords = null,
    string? Abbreviation = null,
    string? Category = null,
    bool IsFavorite = false);

/// <summary>A draft that passed validation (cleaned up), or the reasons it did not, in French.</summary>
public sealed record SnippetValidation(SnippetDraft? Cleaned, IReadOnlyList<string> Errors)
{
    public bool IsValid => Cleaned is not null && Errors.Count == 0;
}

public static class SnippetRules
{
    public const int MaxTitleLength = 120;
    public const int MaxContentLength = 100_000;
    public const int MaxKeywords = 20;
    public const int MaxKeywordLength = 40;
    public const int MaxCategoryLength = 40;
    public const int MinAbbreviationLength = 2;
    public const int MaxAbbreviationLength = 32;

    /// <summary>
    /// Checks and cleans a draft against the other snippets (<paramref name="others"/> excludes the one being edited).
    /// The title falls back to the text's first line; keywords are trimmed and de-duplicated; a blank category or
    /// abbreviation becomes null. Abbreviations must be unique, ignoring case, and none may start another one:
    /// expansion fires as soon as an abbreviation is typed, so the longer one could never be reached.
    /// </summary>
    public static SnippetValidation Validate(SnippetDraft draft, IEnumerable<Snippet> others)
    {
        var errors = new List<string>();
        var content = draft.Content ?? "";
        if (content.Trim().Length == 0) errors.Add("Le contenu de l’extrait est vide.");
        if (content.Length > MaxContentLength) errors.Add("Le contenu dépasse 100 000 caractères.");

        var title = CollapseSpaces(draft.Title ?? "");
        if (title.Length == 0) title = FirstLine(content, MaxTitleLength);
        if (title.Length == 0) title = "Extrait sans titre";
        if (title.Length > MaxTitleLength) errors.Add($"Le titre dépasse {MaxTitleLength} caractères.");

        var keywords = CleanKeywords(draft.Keywords ?? []);
        if (keywords.Count > MaxKeywords) errors.Add($"Pas plus de {MaxKeywords} mots-clés.");
        if (keywords.Any(keyword => keyword.Length > MaxKeywordLength)) errors.Add($"Un mot-clé dépasse {MaxKeywordLength} caractères.");

        var category = CollapseSpaces(draft.Category ?? "");
        if (category.Length > MaxCategoryLength) errors.Add($"La catégorie dépasse {MaxCategoryLength} caractères.");

        var abbreviation = (draft.Abbreviation ?? "").Trim();
        if (abbreviation.Length > 0)
        {
            if (abbreviation.Length < MinAbbreviationLength || abbreviation.Length > MaxAbbreviationLength)
                errors.Add($"L’abréviation doit faire entre {MinAbbreviationLength} et {MaxAbbreviationLength} caractères.");
            if (abbreviation.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
                errors.Add("L’abréviation ne peut contenir ni espace ni retour à la ligne.");
            foreach (var other in others)
            {
                if (other.Abbreviation is not { Length: > 0 } taken) continue;
                if (string.Equals(taken, abbreviation, StringComparison.OrdinalIgnoreCase))
                    errors.Add($"L’abréviation « {abbreviation} » est déjà utilisée par « {other.Title} ».");
                else if (taken.StartsWith(abbreviation, StringComparison.OrdinalIgnoreCase))
                    errors.Add($"« {abbreviation} » est le début de l’abréviation « {taken} » (« {other.Title} ») : la plus longue ne pourrait jamais se déclencher.");
                else if (abbreviation.StartsWith(taken, StringComparison.OrdinalIgnoreCase))
                    errors.Add($"« {abbreviation} » commence par l’abréviation « {taken} » (« {other.Title} ») : elle ne pourrait jamais se déclencher.");
            }
        }

        if (errors.Count > 0) return new SnippetValidation(null, errors);
        return new SnippetValidation(
            new SnippetDraft(title, content, keywords, abbreviation.Length == 0 ? null : abbreviation,
                category.Length == 0 ? null : category, draft.IsFavorite),
            []);
    }

    /// <summary>"facture, client ; relance" → ["facture", "client", "relance"] (commas, semicolons or line breaks).</summary>
    public static IReadOnlyList<string> ParseKeywords(string? text) =>
        CleanKeywords((text ?? "").Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries));

    public static string FormatKeywords(IEnumerable<string> keywords) => string.Join(", ", keywords);

    private static List<string> CleanKeywords(IEnumerable<string> keywords)
    {
        var kept = new List<string>();
        foreach (var raw in keywords)
        {
            var keyword = CollapseSpaces(raw ?? "");
            if (keyword.Length == 0 || kept.Contains(keyword, StringComparer.OrdinalIgnoreCase)) continue;
            kept.Add(keyword);
        }
        return kept;
    }

    /// <summary>The first non-blank line, spaces collapsed, cut to <paramref name="maximum"/> characters (with "…").</summary>
    public static string FirstLine(string text, int maximum)
    {
        var line = (text ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(CollapseSpaces).FirstOrDefault(part => part.Length > 0) ?? "";
        if (line.Length <= maximum) return line;
        var cut = new StringInfo(line).SubstringByTextElements(0, Math.Min(new StringInfo(line).LengthInTextElements, maximum - 1));
        return cut.TrimEnd() + "…";
    }

    internal static string CollapseSpaces(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Upper case without accents ("Élève" → "ELEVE"), so French searches match with or without them.</summary>
    public static string Fold(string text)
    {
        var decomposed = (text ?? "").Normalize(NormalizationForm.FormD);
        var folded = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            folded.Append(character switch { 'œ' => "oe", 'Œ' => "OE", 'æ' => "ae", 'Æ' => "AE", _ => character.ToString() });
        }
        return folded.ToString().Normalize(NormalizationForm.FormC).ToUpperInvariant();
    }
}
