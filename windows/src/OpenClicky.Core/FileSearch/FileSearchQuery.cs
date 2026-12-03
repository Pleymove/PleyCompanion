// What the person typed in the launcher, read as a file search: the words a file name must contain, and optional
// extension filters (".pdf", "*.pdf" or "ext:pdf"). Everything here is plain text work, safe to run on every keystroke.

using System.Globalization;
using System.Text;

namespace OpenClicky.Core.FileSearch;

/// <summary>A parsed file search: every word must appear in the name; when extensions are given, one of them must match.</summary>
public sealed record FileSearchQuery(IReadOnlyList<string> Terms, IReadOnlyList<string> Extensions)
{
    /// <summary>More words than this are ignored: the index query stays short.</summary>
    public const int MaxTerms = 6;

    /// <summary>A longer word is cut: nobody types a 64-character file name fragment.</summary>
    public const int MaxTermLength = 64;

    /// <summary>The search needs at least this many letters in its words, unless it filters by extension.</summary>
    public const int MinimumLength = 2;

    /// <summary>The query, or null when there is nothing worth searching ("", "a", "   ").</summary>
    public static FileSearchQuery? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var terms = new List<string>();
        var extensions = new List<string>();
        foreach (var raw in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var token = Clean(raw);
            if (token.Length == 0) continue;
            if (Extension(token) is { } extension)
            {
                if (!extensions.Contains(extension, StringComparer.OrdinalIgnoreCase) && extensions.Count < MaxTerms) extensions.Add(extension);
                continue;
            }
            if (terms.Count >= MaxTerms) continue;
            if (token.Length > MaxTermLength) token = token[..MaxTermLength];
            if (!terms.Contains(token, StringComparer.OrdinalIgnoreCase)) terms.Add(token);
        }
        if (terms.Sum(term => term.Length) < MinimumLength && extensions.Count == 0) return null;
        return new FileSearchQuery(terms, extensions);
    }

    /// <summary>True when <paramref name="fileName"/> contains every word (accents and case ignored) and has one of the extensions.</summary>
    public bool Matches(string fileName)
    {
        if (Extensions.Count > 0 && !Extensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase)) return false;
        if (Terms.Count == 0) return true;
        var name = FileSearchText.Fold(fileName);
        foreach (var term in FoldedTerms)
            if (!name.Contains(term, StringComparison.Ordinal)) return false;
        return true;
    }

    private string[]? foldedTerms;

    /// <summary>The words without accents, in capitals, computed once per query (a fallback search checks thousands of names).</summary>
    internal IReadOnlyList<string> FoldedTerms => foldedTerms ??= Terms.Select(FileSearchText.Fold).ToArray();

    /// <summary>".pdf" for ".pdf", "*.pdf", "ext:pdf" or "ext:.PDF"; null for anything else.</summary>
    private static string? Extension(string token)
    {
        string body;
        if (token.StartsWith("ext:", StringComparison.OrdinalIgnoreCase)) body = token[4..].TrimStart('.');
        else if (token.StartsWith("*.", StringComparison.Ordinal)) body = token[2..];
        else if (token.Length > 1 && token[0] == '.' && token.IndexOf('.', 1) < 0) body = token[1..];
        else return null;
        if (body.Length is 0 or > 10 || !body.All(char.IsAsciiLetterOrDigit)) return null;
        return "." + body.ToLowerInvariant();
    }

    /// <summary>Drops control characters; the rest is escaped later by <see cref="FileSearchSql"/>.</summary>
    private static string Clean(string token)
    {
        var builder = new StringBuilder(token.Length);
        foreach (var letter in token)
            if (!char.IsControl(letter)) builder.Append(letter);
        return builder.ToString().Trim();
    }
}

/// <summary>Text helpers shared by the file search.</summary>
public static class FileSearchText
{
    /// <summary>Upper case without accents, so "Écrit" matches "ecrit".</summary>
    public static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var letter in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark) builder.Append(letter);
        return builder.ToString().Normalize(NormalizationForm.FormC).ToUpperInvariant();
    }

    /// <summary>The last part of a Windows path ("b.txt" in "C:\a\b.txt", "a" in "C:\a\"), on every platform.</summary>
    public static string FileName(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var cut = trimmed.LastIndexOfAny(['\\', '/']);
        return cut >= 0 ? trimmed[(cut + 1)..] : trimmed;
    }

    /// <summary>The folder holding a Windows path ("C:\a" for "C:\a\b.txt", "C:\" for "C:\a"), or "" for a root.</summary>
    public static string DirectoryName(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var cut = trimmed.LastIndexOfAny(['\\', '/']);
        if (cut < 0) return "";
        return cut == 2 && trimmed[1] == ':' ? trimmed[..3] : trimmed[..cut];
    }
}
