// The small part of YAML that Obsidian writes: note properties (front matter) and « .base » files. Maps, lists (block
// and « [a, b] »), « {a: b} », quoted and plain scalars, comments, « | » and « > » blocks. Anchors, tags and other
// advanced YAML are not read: a value PleyCompanion can't read is kept as raw text and never rewritten.
//
// Reading gives Dictionary<string, object?> (keys case-sensitive, in file order), List<object?> and string (scalars
// stay text: « 2026-12-05 », « true » and « 3 » are interpreted by whoever reads them).

using System.Globalization;
using System.Text;

namespace OpenClicky.Core.PleyTasks;

/// <summary>A YAML text PleyCompanion could not read; the message is for the log only (never the text).</summary>
public sealed class MiniYamlException(string message) : Exception(message);

public static class MiniYaml
{
    public const int MaximumDepth = 32;

    /// <summary>Reads a document. Throws <see cref="MiniYamlException"/> when it is not the YAML Obsidian writes.</summary>
    public static object? Parse(string text)
    {
        var lines = Prepare(text);
        var index = 0;
        var value = ParseBlock(lines, ref index, -1, 0);
        SkipBlank(lines, ref index);
        if (index < lines.Count) throw new MiniYamlException($"unexpected content at line {lines[index].Number}");
        return value;
    }

    /// <summary>Reads a document, null when it can't be read.</summary>
    public static object? TryParse(string text)
    {
        try { return Parse(text); }
        catch (MiniYamlException) { return null; }
    }

    private sealed record Line(int Number, int Indent, string Content);

    private static List<Line> Prepare(string text)
    {
        var result = new List<Line>();
        var raw = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < raw.Length; i++)
        {
            var line = raw[i];
            if (line.Contains('\t') && line.TrimStart(' ').StartsWith('\t')) throw new MiniYamlException($"tab indentation at line {i + 1}");
            var indent = line.Length - line.TrimStart(' ').Length;
            result.Add(new Line(i + 1, indent, line[indent..].TrimEnd()));
        }
        return result;
    }

    private static bool IsBlank(Line line) => line.Content.Length == 0 || line.Content.StartsWith('#');

    private static void SkipBlank(List<Line> lines, ref int index)
    {
        while (index < lines.Count && IsBlank(lines[index])) index++;
    }

    private static object? ParseBlock(List<Line> lines, ref int index, int parentIndent, int depth)
    {
        if (depth > MaximumDepth) throw new MiniYamlException("too deep");
        SkipBlank(lines, ref index);
        if (index >= lines.Count) return null;
        var first = lines[index];
        if (first.Indent <= parentIndent) return null;
        if (first.Content.StartsWith("- ") || first.Content == "-") return ParseSequence(lines, ref index, first.Indent, depth);
        if (FindKeyColon(first.Content) >= 0) return ParseMap(lines, ref index, first.Indent, depth);
        // A lone scalar (the whole document, or a value on the next line).
        index++;
        return Scalar(first.Content);
    }

    private static List<object?> ParseSequence(List<Line> lines, ref int index, int indent, int depth)
    {
        var list = new List<object?>();
        while (true)
        {
            SkipBlank(lines, ref index);
            if (index >= lines.Count) break;
            var line = lines[index];
            if (line.Indent != indent || !(line.Content.StartsWith("- ") || line.Content == "-")) break;
            var rest = line.Content == "-" ? "" : line.Content[2..].TrimStart();
            if (rest.Length == 0)
            {
                index++;
                list.Add(ParseBlock(lines, ref index, indent, depth + 1));
                continue;
            }
            var itemIndent = indent + (line.Content.Length - rest.Length);
            if (!IsFlowOrQuoted(rest) && FindKeyColon(rest) >= 0)
            {
                // « - key: value » then more keys at the item's indent: a map inside the list.
                lines[index] = new Line(line.Number, itemIndent, rest);
                list.Add(ParseMap(lines, ref index, itemIndent, depth + 1));
                continue;
            }
            index++;
            list.Add(InlineValue(rest, lines, ref index, indent, depth));
        }
        return list;
    }

    private static Dictionary<string, object?> ParseMap(List<Line> lines, ref int index, int indent, int depth)
    {
        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        while (true)
        {
            SkipBlank(lines, ref index);
            if (index >= lines.Count) break;
            var line = lines[index];
            if (line.Indent != indent) break;
            if (line.Content.StartsWith("- ") || line.Content == "-") break;
            var colon = FindKeyColon(line.Content);
            if (colon < 0) throw new MiniYamlException($"expected a key at line {line.Number}");
            var key = Unquote(line.Content[..colon].Trim());
            var rest = StripComment(line.Content[(colon + 1)..]).Trim();
            index++;
            object? value;
            if (rest.Length == 0)
            {
                SkipBlank(lines, ref index);
                // A list may sit at the key's own indent (« tags:\n- a »).
                if (index < lines.Count && lines[index].Indent == indent && (lines[index].Content.StartsWith("- ") || lines[index].Content == "-"))
                    value = ParseSequence(lines, ref index, indent, depth + 1);
                else if (index < lines.Count && lines[index].Indent > indent)
                    value = ParseBlock(lines, ref index, indent, depth + 1);
                else value = null;
            }
            else value = InlineValue(rest, lines, ref index, indent, depth);
            map[key] = value;
        }
        return map;
    }

    private static object? InlineValue(string rest, List<Line> lines, ref int index, int indent, int depth)
    {
        if (rest is "|" or "|-" or "|+" or ">" or ">-" or ">+")
        {
            var builder = new StringBuilder();
            var blockIndent = -1;
            while (index < lines.Count && (lines[index].Content.Length == 0 || lines[index].Indent > indent))
            {
                var line = lines[index];
                if (blockIndent < 0 && line.Content.Length > 0) blockIndent = line.Indent;
                if (builder.Length > 0) builder.Append(rest.StartsWith('>') ? ' ' : '\n');
                builder.Append(line.Content.Length == 0 ? "" : new string(' ', Math.Max(0, line.Indent - blockIndent)) + line.Content);
                index++;
            }
            return builder.ToString().TrimEnd();
        }
        if (rest.StartsWith('[') || rest.StartsWith('{'))
        {
            // A flow collection may continue on the next lines.
            var text = rest;
            while (!Balanced(text) && index < lines.Count)
            {
                text += " " + lines[index].Content;
                index++;
            }
            var position = 0;
            var value = ParseFlow(text, ref position, depth + 1);
            if (StripComment(text[position..]).Trim().Length > 0) throw new MiniYamlException("text after a flow collection");
            return value;
        }
        return Scalar(rest);
    }

    private static bool Balanced(string text)
    {
        var depth = 0;
        char? quote = null;
        foreach (var character in text)
        {
            if (quote is { } open) { if (character == open) quote = null; continue; }
            if (character is '"' or '\'') quote = character;
            else if (character is '[' or '{') depth++;
            else if (character is ']' or '}') depth--;
        }
        return depth <= 0;
    }

    private static object? ParseFlow(string text, ref int position, int depth)
    {
        if (depth > MaximumDepth) throw new MiniYamlException("too deep");
        SkipSpaces(text, ref position);
        if (position >= text.Length) throw new MiniYamlException("unfinished flow collection");
        var open = text[position];
        if (open == '[')
        {
            position++;
            var list = new List<object?>();
            while (true)
            {
                SkipSpaces(text, ref position);
                if (position >= text.Length) throw new MiniYamlException("unfinished list");
                if (text[position] == ']') { position++; return list; }
                list.Add(ParseFlowItem(text, ref position, depth));
                SeparatorOrEnd(text, ref position, ']');
            }
        }
        if (open == '{')
        {
            position++;
            var map = new Dictionary<string, object?>(StringComparer.Ordinal);
            while (true)
            {
                SkipSpaces(text, ref position);
                if (position >= text.Length) throw new MiniYamlException("unfinished map");
                if (text[position] == '}') { position++; return map; }
                var key = ParseFlowScalar(text, ref position, stopAtColon: true);
                SkipSpaces(text, ref position);
                object? value = null;
                if (position < text.Length && text[position] == ':')
                {
                    position++;
                    value = ParseFlowItem(text, ref position, depth);
                }
                map[key ?? ""] = value;
                SeparatorOrEnd(text, ref position, '}');
            }
        }
        return ParseFlowScalar(text, ref position, stopAtColon: false);
    }

    /// <summary>After an item: a comma (consumed) or the expected closer (left for the loop). Anything else, such as
    /// « [a} », is refused, so every turn of the loop moves forward.</summary>
    private static void SeparatorOrEnd(string text, ref int position, char closer)
    {
        SkipSpaces(text, ref position);
        if (position >= text.Length) throw new MiniYamlException("unfinished flow collection");
        if (text[position] == ',') { position++; return; }
        if (text[position] != closer) throw new MiniYamlException("unexpected character in flow collection");
    }

    private static object? ParseFlowItem(string text, ref int position, int depth)
    {
        SkipSpaces(text, ref position);
        if (position < text.Length && text[position] is '[' or '{') return ParseFlow(text, ref position, depth + 1);
        return ParseFlowScalar(text, ref position, stopAtColon: false);
    }

    private static string? ParseFlowScalar(string text, ref int position, bool stopAtColon)
    {
        SkipSpaces(text, ref position);
        if (position < text.Length && text[position] is '"' or '\'')
        {
            var end = QuotedEnd(text, position);
            var quoted = text[position..(end + 1)];
            position = end + 1;
            return Unquote(quoted);
        }
        var start = position;
        while (position < text.Length)
        {
            var character = text[position];
            if (character is ',' or ']' or '}') break;
            if (stopAtColon && character == ':' && (position + 1 >= text.Length || text[position + 1] == ' ')) break;
            position++;
        }
        var raw = text[start..position].Trim();
        return raw.Length == 0 ? null : NullOrText(raw);
    }

    private static void SkipSpaces(string text, ref int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
    }

    private static int QuotedEnd(string text, int start)
    {
        var quote = text[start];
        for (var i = start + 1; i < text.Length; i++)
        {
            if (quote == '"' && text[i] == '\\') { i++; continue; }
            if (text[i] == quote)
            {
                if (quote == '\'' && i + 1 < text.Length && text[i + 1] == '\'') { i++; continue; }
                return i;
            }
        }
        throw new MiniYamlException("unfinished quoted text");
    }

    private static bool IsFlowOrQuoted(string text) => text.StartsWith('"') || text.StartsWith('\'') || text.StartsWith('[') || text.StartsWith('{');

    /// <summary>The colon that ends a map key (« key: »), or -1. Ignores colons inside quotes and « http:// ».</summary>
    internal static int FindKeyColon(string content)
    {
        if (content.StartsWith('"') || content.StartsWith('\''))
        {
            int end;
            try { end = QuotedEnd(content, 0); }
            catch (MiniYamlException) { return -1; }
            var after = end + 1;
            while (after < content.Length && content[after] == ' ') after++;
            return after < content.Length && content[after] == ':' && (after + 1 == content.Length || content[after + 1] == ' ') ? after : -1;
        }
        if (content.StartsWith('[') || content.StartsWith('{') || content.StartsWith('#')) return -1;
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] == '#' && i > 0 && content[i - 1] == ' ') return -1;
            if (content[i] == ':' && (i + 1 == content.Length || content[i + 1] == ' ')) return i;
        }
        return -1;
    }

    private static string StripComment(string text)
    {
        char? quote = null;
        for (var i = 0; i < text.Length; i++)
        {
            var character = text[i];
            if (quote is { } open) { if (character == open) quote = null; continue; }
            if (character is '"' or '\'' && (i == 0 || text[i - 1] is ' ' or '[' or '{' or ',' or ':')) quote = character;
            else if (character == '#' && (i == 0 || text[i - 1] == ' ')) return text[..i];
        }
        return text;
    }

    private static string? Scalar(string content)
    {
        var text = StripComment(content).Trim();
        if (text.StartsWith('"') || text.StartsWith('\''))
        {
            var end = QuotedEnd(text, 0);
            if (text[(end + 1)..].Trim().Length > 0) throw new MiniYamlException("text after a quoted value");
            return Unquote(text[..(end + 1)]);
        }
        return NullOrText(text);
    }

    private static string? NullOrText(string text) => text is "" or "~" or "null" or "Null" or "NULL" ? null : text;

    /// <summary>The text of a quoted YAML scalar (or the text itself when it isn't quoted).</summary>
    public static string Unquote(string text)
    {
        if (text.Length >= 2 && text[0] == '\'' && text[^1] == '\'') return text[1..^1].Replace("''", "'");
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            var builder = new StringBuilder();
            for (var i = 1; i < text.Length - 1; i++)
            {
                var character = text[i];
                if (character != '\\' || i + 1 >= text.Length - 1) { builder.Append(character); continue; }
                var next = text[++i];
                switch (next)
                {
                    case 'n': builder.Append('\n'); break;
                    case 't': builder.Append('\t'); break;
                    case 'r': builder.Append('\r'); break;
                    case '"': builder.Append('"'); break;
                    case '\\': builder.Append('\\'); break;
                    case '/': builder.Append('/'); break;
                    case 'u' when i + 4 < text.Length - 1 && int.TryParse(text.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code):
                        builder.Append((char)code);
                        i += 4;
                        break;
                    default: builder.Append('\\').Append(next); break;
                }
            }
            return builder.ToString();
        }
        return text;
    }

    /// <summary>A scalar written so YAML reads it back as the same text: plain when safe, else double-quoted.</summary>
    public static string Quote(string value)
    {
        var plainSafe = value.Length > 0
            && value.Trim() == value
            && !value.Contains(": ") && !value.Contains(" #") && !value.EndsWith(':')
            && value.IndexOfAny(['\n', '\r', '\t', '"', '\'', '{', '}', '[', ']', ',', '&', '*', '!', '|', '>', '%', '@', '`']) < 0
            && !value.StartsWith('-') && !value.StartsWith('?') && !value.StartsWith('#')
            && value is not ("true" or "false" or "yes" or "no" or "null" or "~" or "on" or "off")
            && !IsTimeLike(value);
        if (plainSafe) return value;
        var builder = new StringBuilder("\"");
        foreach (var character in value)
        {
            builder.Append(character switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ when char.IsControl(character) => $"\\u{(int)character:x4}",
                _ => character.ToString(),
            });
        }
        return builder.Append('"').ToString();
    }

    // « 14:00 » would be read as a sexagesimal number by some YAML readers: always quoted.
    private static bool IsTimeLike(string value) => value.Length is >= 4 and <= 8 && value.Contains(':') && value.All(c => char.IsDigit(c) || c == ':');
}
