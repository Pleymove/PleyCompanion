// The light formatting bar of Pley Notes (night mission of 1 December 2026): each button writes the Markdown signs into
// the raw text, so the note stays plain text that any app can read. Pure text in, text and selection out, tested in Core.

namespace OpenClicky.Core.Markdown;

/// <summary>The text after a formatting change, and what to select in it.</summary>
public readonly record struct MarkdownEdit(string Text, int SelectionStart, int SelectionLength);

public enum MarkdownLineStyle
{
    Heading,
    Bullet,
    Numbered,
    Task,
    Quote,
}

public static class MarkdownEditing
{
    /// <summary>
    /// Bold (« ** »), italic (« * »), strike (« ~~ ») or code (« ` ») around the selection, or removed when the selection is
    /// already wrapped. With nothing selected, the word around the caret is used; with no word, the signs are inserted and
    /// the caret goes between them.
    /// </summary>
    public static MarkdownEdit ToggleInline(string text, int start, int length, string marker)
    {
        (start, length) = Clamp(text, start, length);
        if (length == 0) (start, length) = WordAt(text, start);
        var selected = text.Substring(start, length);
        // Already wrapped, outside the selection or inside it: unwrap.
        if (start >= marker.Length && start + length + marker.Length <= text.Length
            && text.AsSpan(start - marker.Length, marker.Length).SequenceEqual(marker)
            && text.AsSpan(start + length, marker.Length).SequenceEqual(marker)
            && !(marker == "*" && IsBoldEdge(text, start - marker.Length - 1, start + length)))
        {
            var unwrapped = text.Remove(start + length, marker.Length).Remove(start - marker.Length, marker.Length);
            return new MarkdownEdit(unwrapped, start - marker.Length, length);
        }
        if (selected.Length >= 2 * marker.Length && selected.StartsWith(marker, StringComparison.Ordinal) && selected.EndsWith(marker, StringComparison.Ordinal)
            && !(marker == "*" && selected.StartsWith("**", StringComparison.Ordinal)))
        {
            var inner = selected[marker.Length..^marker.Length];
            return new MarkdownEdit(text.Remove(start, length).Insert(start, inner), start, inner.Length);
        }
        // Spaces at the edges stay outside the signs (« **mot** », not « **mot ** »).
        var leading = selected.Length - selected.TrimStart().Length;
        var trailing = selected.Length - selected.TrimEnd().Length;
        if (leading + trailing >= selected.Length) { leading = 0; trailing = 0; }
        var core = selected[leading..(selected.Length - trailing)];
        var wrapped = marker + core + marker;
        var result = text.Remove(start + leading, core.Length).Insert(start + leading, wrapped);
        return new MarkdownEdit(result, start + leading + marker.Length, core.Length);
    }

    /// <summary>
    /// A heading, a list, a task list or a quote for every line the selection touches, or back to plain lines when they
    /// all have it already. A list replaces another kind of list (a bullet becomes a task).
    /// </summary>
    public static MarkdownEdit ToggleLines(string text, int start, int length, MarkdownLineStyle style)
    {
        (start, length) = Clamp(text, start, length);
        var firstLine = text.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
        if (start == 0) firstLine = 0;
        var endIndex = start + length;
        if (length > 0 && endIndex > 0 && text[endIndex - 1] == '\n') endIndex--;
        var lastLineEnd = text.IndexOf('\n', endIndex);
        if (lastLineEnd < 0) lastLineEnd = text.Length;
        var lines = text[firstLine..lastLineEnd].Split('\n');
        var allHave = lines.Where(line => line.Trim().Length > 0).DefaultIfEmpty("").All(line => Prefix(line, style).Length > 0 && Kind(line) == style);
        var number = 1;
        var changed = lines.Select(line =>
        {
            var indent = line.Length - line.TrimStart().Length;
            var body = line[indent..];
            var existing = PrefixOfAnyKind(body);
            var bare = body[existing.Length..];
            if (allHave) return line[..indent] + bare;
            if (line.Trim().Length == 0 && lines.Length > 1) return line;
            var prefix = style switch
            {
                MarkdownLineStyle.Heading => "## ",
                MarkdownLineStyle.Bullet => "- ",
                MarkdownLineStyle.Numbered => $"{number++}. ",
                MarkdownLineStyle.Task => "- [ ] ",
                _ => "> ",
            };
            return line[..indent] + prefix + bare;
        }).ToArray();
        var replacement = string.Join('\n', changed);
        var result = text[..firstLine] + replacement + text[lastLineEnd..];
        // A single empty line: the caret after the new signs, ready to type.
        if (length == 0 && lines.Length == 1)
        {
            var caret = start + replacement.Length - lines[0].Length;
            caret = Math.Clamp(caret, firstLine, firstLine + replacement.Length);
            return new MarkdownEdit(result, caret, 0);
        }
        return new MarkdownEdit(result, firstLine, replacement.Length);
    }

    /// <summary>« - [ ] » becomes « - [x] » (and back) on the caret's line; a line without a box gets one.</summary>
    public static MarkdownEdit ToggleTaskAt(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var lineEnd = text.IndexOf('\n', caret);
        if (lineEnd < 0) lineEnd = text.Length;
        var line = text[lineStart..lineEnd];
        var indent = line.Length - line.TrimStart().Length;
        var body = line[indent..];
        foreach (var bullet in new[] { "- ", "* ", "+ " })
        {
            if (!body.StartsWith(bullet, StringComparison.Ordinal)) continue;
            var rest = body[bullet.Length..];
            string? toggled = rest.StartsWith("[ ] ", StringComparison.Ordinal) || rest == "[ ]" ? "[x]" + rest[3..]
                : rest.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase) || rest.Equals("[x]", StringComparison.OrdinalIgnoreCase) ? "[ ]" + rest[3..]
                : null;
            if (toggled is null) break;
            var newLine = line[..indent] + bullet + toggled;
            return new MarkdownEdit(text[..lineStart] + newLine + text[lineEnd..], caret, 0);
        }
        return ToggleLines(text, caret, 0, MarkdownLineStyle.Task);
    }

    /// <summary>A link around the selection: « [texte](https://) », with the address part selected to type it.</summary>
    public static MarkdownEdit InsertLink(string text, int start, int length)
    {
        (start, length) = Clamp(text, start, length);
        var label = text.Substring(start, length);
        if (label.Length == 0) label = "lien";
        const string address = "https://";
        var link = $"[{label}]({address})";
        var result = text.Remove(start, length).Insert(start, link);
        return new MarkdownEdit(result, start + label.Length + 3, address.Length);
    }

    /// <summary>
    /// Enter at the end of a list item continues the list (« - », « 1. » numbered on, « - [ ] »); Enter on an empty item
    /// ends the list. Null when the caret's line is not a list item: the editor inserts its normal line break.
    /// </summary>
    public static MarkdownEdit? ContinueList(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var line = text[lineStart..caret];
        if (text.IndexOf('\n', caret) is var lineEnd && lineEnd != caret && caret != text.Length && text[caret..(lineEnd < 0 ? text.Length : lineEnd)].Trim().Length > 0)
            return null; // In the middle of a line: a plain break.
        var indent = line.Length - line.TrimStart().Length;
        var body = line[indent..];
        var prefix = PrefixOfAnyKind(body);
        if (prefix.Length == 0 || Kind(body) is MarkdownLineStyle.Heading) return null;
        if (body[prefix.Length..].Trim().Length == 0)
        {
            // An empty item: the list ends here.
            var cleared = text.Remove(lineStart, caret - lineStart);
            return new MarkdownEdit(cleared, lineStart, 0);
        }
        var next = Kind(body) switch
        {
            MarkdownLineStyle.Numbered => $"{NumberOf(body) + 1}. ",
            MarkdownLineStyle.Task => prefix[..2] + "[ ] ",
            _ => prefix,
        };
        var insertion = "\n" + line[..indent] + next;
        return new MarkdownEdit(text.Insert(caret, insertion), caret + insertion.Length, 0);
    }

    private static string Prefix(string line, MarkdownLineStyle style) => Kind(line.TrimStart()) == style ? PrefixOfAnyKind(line.TrimStart()) : "";

    private static MarkdownLineStyle? Kind(string line)
    {
        var body = line.TrimStart();
        if (body.StartsWith('#'))
        {
            var hashes = body.TakeWhile(c => c == '#').Count();
            return hashes <= 6 && (body.Length == hashes || body[hashes] == ' ') ? MarkdownLineStyle.Heading : null;
        }
        if (body.StartsWith("> ", StringComparison.Ordinal) || body == ">") return MarkdownLineStyle.Quote;
        if (body.Length >= 2 && body[0] is '-' or '*' or '+' && body[1] == ' ')
            return body.Length >= 5 && body[2] == '[' && body[3] is ' ' or 'x' or 'X' && body[4] == ']' ? MarkdownLineStyle.Task : MarkdownLineStyle.Bullet;
        return NumberOf(body) > 0 ? MarkdownLineStyle.Numbered : null;
    }

    private static int NumberOf(string body)
    {
        var digits = body.TakeWhile(char.IsDigit).Count();
        if (digits is 0 or > 9 || body.Length < digits + 2 || body[digits] is not ('.' or ')') || body[digits + 1] != ' ') return 0;
        return int.Parse(body[..digits], System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string PrefixOfAnyKind(string body)
    {
        switch (Kind(body))
        {
            case MarkdownLineStyle.Heading:
                var hashes = body.TakeWhile(c => c == '#').Count();
                return body.Length > hashes ? body[..(hashes + 1)] : body;
            case MarkdownLineStyle.Quote:
                return body.Length > 1 ? body[..2] : body;
            case MarkdownLineStyle.Task:
                return body.Length > 5 && body[5] == ' ' ? body[..6] : body[..5];
            case MarkdownLineStyle.Bullet:
                return body[..2];
            case MarkdownLineStyle.Numbered:
                var digits = body.TakeWhile(char.IsDigit).Count();
                return body[..(digits + 2)];
            default:
                return "";
        }
    }

    /// <summary>True when one more « * » sits just outside the single « * » delimiters (before the opening one at
    /// <paramref name="before"/>, or after the closing one at <paramref name="after"/>): the text is bold, not italic.</summary>
    private static bool IsBoldEdge(string text, int before, int after) =>
        (before >= 0 && text[before] == '*') || (after + 1 < text.Length && text[after + 1] == '*');

    private static (int Start, int Length) Clamp(string text, int start, int length)
    {
        start = Math.Clamp(start, 0, text.Length);
        length = Math.Clamp(length, 0, text.Length - start);
        return (start, length);
    }

    private static (int Start, int Length) WordAt(string text, int caret)
    {
        var from = caret;
        while (from > 0 && IsWordCharacter(text[from - 1])) from--;
        var to = caret;
        while (to < text.Length && IsWordCharacter(text[to])) to++;
        return (from, to - from);
    }

    private static bool IsWordCharacter(char c) => char.IsLetterOrDigit(c) || c is '\'' or '’' or '-' or '_';
}
