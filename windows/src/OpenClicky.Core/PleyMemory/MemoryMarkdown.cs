// The memory as an Obsidian note (« Pley Memory.md »): a front matter, a heading per kind and a line per memory, each
// carrying its identity in an HTML comment Obsidian doesn't show (« - Je préfère le thé. <!-- pley:3f2a… --> »). Read
// back, a line with a known identity updates that memory, a line without one is a new memory; a line taken out of the
// file is not deleted here (deleting is done in Pley Memory, so a file cut short never wipes the memory).

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.PleyMemory;

/// <summary>One line of the memory file.</summary>
/// <param name="Id">The memory's identity when the line carries one.</param>
public sealed record MemoryLine(string? Id, string Text, MemoryKind Kind);

public static partial class MemoryMarkdown
{
    public const int MaximumLines = MemoryStore.MaximumFacts * 2;

    private static readonly MemoryKind[] Order = [MemoryKind.Fact, MemoryKind.Preference, MemoryKind.Context];

    public static string Heading(MemoryKind kind) => kind switch
    {
        MemoryKind.Preference => "Préférences",
        MemoryKind.Context => "Contexte",
        _ => "À propos de moi",
    };

    public static string Render(IReadOnlyList<MemoryFact> facts, DateTimeOffset now)
    {
        var builder = new StringBuilder();
        builder.Append("---\n");
        builder.Append("source: PleyCompanion\n");
        builder.Append("updated: ").Append(now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)).Append('\n');
        builder.Append("tags: [pley-memory]\n");
        builder.Append("---\n\n");
        builder.Append("# Pley Memory\n\n");
        builder.Append("Ce que PleyCompanion retient pour vous. Vous pouvez ajouter ou modifier des lignes ici : elles reviennent dans Pley Memory. ");
        builder.Append("Pour supprimer un souvenir, utilisez Pley Memory.\n");
        foreach (var kind in Order)
        {
            var ofKind = facts.Where(fact => fact.Kind == kind).OrderBy(fact => fact.CreatedAt).ThenBy(fact => fact.Id, StringComparer.Ordinal).ToList();
            if (ofKind.Count == 0) continue;
            builder.Append("\n## ").Append(Heading(kind)).Append("\n\n");
            foreach (var fact in ofKind)
                builder.Append("- ").Append(EscapeLine(fact.Text)).Append(" <!-- pley:").Append(fact.Id).Append(" -->\n");
        }
        return builder.ToString();
    }

    public static IReadOnlyList<MemoryLine> Parse(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return [];
        var (_, body) = ObsidianVault.SplitFrontMatter(markdown);
        var kind = MemoryKind.Fact;
        var lines = new List<MemoryLine>();
        foreach (var rawLine in body.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r').Trim();
            if (line.StartsWith('#'))
            {
                kind = KindOfHeading(line.TrimStart('#').Trim());
                continue;
            }
            if (BulletPattern().Match(line) is not { Success: true } bullet) continue;
            var content = bullet.Groups["text"].Value;
            string? id = null;
            if (IdPattern().Match(content) is { Success: true } idMatch)
            {
                id = idMatch.Groups["id"].Value;
                content = IdPattern().Replace(content, "");
            }
            // A task list's box (« - [ ] … ») is not part of the memory.
            content = TaskBoxPattern().Replace(content, "");
            var text = MemoryText.Clean(content);
            if (text.Length == 0) continue;
            lines.Add(new MemoryLine(id, text, kind));
            if (lines.Count >= MaximumLines) break;
        }
        return lines;
    }

    private static MemoryKind KindOfHeading(string heading)
    {
        var folded = Notes.NoteSearch.Fold(heading);
        if (folded.StartsWith("prefer", StringComparison.Ordinal)) return MemoryKind.Preference;
        if (folded.StartsWith("contexte", StringComparison.Ordinal) || folded.StartsWith("context", StringComparison.Ordinal)) return MemoryKind.Context;
        return MemoryKind.Fact;
    }

    /// <summary>A memory's text as written on its line, and as read back from it.</summary>
    public static string LineText(string text) => EscapeLine(text);

    /// <summary>A memory stays on its line: no line break can start a heading or a new bullet.</summary>
    private static string EscapeLine(string text) => MemoryText.Clean(text).Replace("<!--", "<!- -").Replace("-->", "- ->");

    [GeneratedRegex(@"^[-*+]\s+(?<text>.+)$")]
    private static partial Regex BulletPattern();

    [GeneratedRegex(@"\s*<!--\s*pley:(?<id>[A-Za-z0-9_-]{1,64})\s*-->\s*")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^\[[ xX]\]\s*")]
    private static partial Regex TaskBoxPattern();
}
