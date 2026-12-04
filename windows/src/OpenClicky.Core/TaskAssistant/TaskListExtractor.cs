// « Transforme ta réponse en tâches »: the items of the lists in an answer (« - … », « 1. … », « - [ ] … », « • … »),
// read on this PC. Headings, plain paragraphs, code and tables are not tasks. Markdown marks are taken off (« **Réserver**
// le train » → « Réserver le train »); an item that already is a finished checkbox (« - [x] ») is skipped. When the
// answer holds no list at all, its sentences are not guessed into tasks: nothing is proposed.

using System.Text.RegularExpressions;

namespace OpenClicky.Core.TaskAssistant;

public static partial class TaskListExtractor
{
    /// <summary>At most this many tasks from one answer: a long list is cut and the proposal says so.</summary>
    public const int MaximumItems = 20;

    [GeneratedRegex(@"^(?<indent>[ \t]*)(?:[-*+•–]|\d{1,3}[.)])\s+(?:\[(?<box>[ xX/\-])\]\s+)?(?<text>.+)$")]
    private static partial Regex ItemPattern();

    [GeneratedRegex(@"\*\*|__|(?<![\p{L}\d])[*_](?=\S)|(?<=\S)[*_](?![\p{L}\d])|`|~~")]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"\[(?<label>[^\]]+)\]\([^)]*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"\[\[(?:[^\]|]+\|)?(?<label>[^\]]+)\]\]")]
    private static partial Regex WikiLink();

    /// <summary>The list items of <paramref name="markdown"/>, cleaned, in order, without duplicates.</summary>
    public static IReadOnlyList<string> Items(string? markdown)
    {
        var items = new List<string>();
        if (string.IsNullOrWhiteSpace(markdown)) return items;
        var inCode = false;
        foreach (var rawLine in markdown.Replace("\r", "").Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) { inCode = !inCode; continue; }
            if (inCode) continue;
            if (ItemPattern().Match(line) is not { Success: true } item) continue;
            if (item.Groups["box"].Value is "x" or "X" or "-") continue;
            var text = Clean(item.Groups["text"].Value);
            if (text.Length < 2 || text.Length > 300) continue;
            if (items.Contains(text, StringComparer.OrdinalIgnoreCase)) continue;
            items.Add(text);
            if (items.Count == MaximumItems + 1) break;
        }
        return items;
    }

    /// <summary>« **Réserver** le [train](https://…) : avant 18 h. » → « Réserver le train : avant 18 h ».</summary>
    public static string Clean(string text)
    {
        var clean = WikiLink().Replace(text, "${label}");
        clean = Link().Replace(clean, "${label}");
        clean = Emphasis().Replace(clean, "");
        clean = clean.Trim().TrimEnd('.', ';').Trim();
        return TaskVoiceCommands.Capitalize(clean);
    }
}
