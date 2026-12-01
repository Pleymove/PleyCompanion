// A small Markdown reader for what an assistant writes and what people type in a note: a CommonMark subset plus
// GitHub's tables, task lists and struck text. It never throws and never fetches anything: HTML and images stay text.
//
// Choices worth knowing:
// - A single line break inside a paragraph is kept as a line break (a note is typed line by line; « breaks: true »).
// - A bullet or numbered item may start right after a paragraph line, without a blank line (« Étapes :\n1. … »).
// - Indented code (four spaces) is not a code block: assistants use fences, and indentation belongs to nested lists.
// - Task items remember where their « [ ] » sits in the source, so a click can check it in the note's text.

using System.Text;

namespace OpenClicky.Core.Markdown;

public static class MarkdownParser
{
    /// <summary>How deep quotes and lists may nest, and inline runs inside each other; deeper stays text.</summary>
    public const int MaximumDepth = 12;

    /// <summary>Longer text is shown as it is beyond this point, so a huge paste cannot freeze the read view.</summary>
    public const int MaximumCharacters = 200_000;

    private readonly record struct Line(string Text, int Offset);

    private sealed record ListMarker(bool IsOrdered, char Symbol, int Number, int Indent, int ContentIndent, int ContentStart);

    public static MarkdownDocument Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return MarkdownDocument.Empty;
        var source = text.Length > MaximumCharacters ? text[..MaximumCharacters] : text;
        return new MarkdownDocument(ParseBlocks(SplitLines(source), 0));
    }

    /// <summary>
    /// Checks or unchecks the task item whose « [ ] » starts at <paramref name="offset"/>. Returns the text unchanged when
    /// no box is there (the note changed meanwhile).
    /// </summary>
    public static string ToggleTask(string text, int offset)
    {
        if (offset < 0 || offset + 3 > text.Length || text[offset] != '[' || text[offset + 2] != ']') return text;
        var mark = text[offset + 1] switch
        {
            ' ' => 'x',
            'x' or 'X' => ' ',
            _ => '\0',
        };
        if (mark == '\0') return text;
        return text[..(offset + 1)] + mark + text[(offset + 2)..];
    }

    // MARK: - Lines

    private static List<Line> SplitLines(string text)
    {
        var lines = new List<Line>();
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character != '\n' && character != '\r') continue;
            lines.Add(new Line(text[start..index], start));
            if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
            start = index + 1;
        }
        lines.Add(new Line(text[start..], start));
        return lines;
    }

    private static bool IsBlank(string text) => string.IsNullOrWhiteSpace(text);

    /// <summary>The line's indentation in columns (a tab reaches the next multiple of 4).</summary>
    private static int Indentation(string text)
    {
        var columns = 0;
        foreach (var character in text)
        {
            if (character == ' ') columns++;
            else if (character == '\t') columns += 4 - columns % 4;
            else break;
        }
        return columns;
    }

    /// <summary>The line without up to <paramref name="columns"/> columns of indentation, its offset moved along.</summary>
    private static Line Strip(Line line, int columns)
    {
        var index = 0;
        var seen = 0;
        while (index < line.Text.Length && seen < columns)
        {
            var character = line.Text[index];
            if (character == ' ') seen++;
            else if (character == '\t') seen += 4 - seen % 4;
            else break;
            index++;
        }
        return new Line(line.Text[index..], line.Offset + index);
    }

    // MARK: - Blocks

    private static List<MarkdownBlock> ParseBlocks(List<Line> lines, int depth)
    {
        var blocks = new List<MarkdownBlock>();
        var index = 0;
        while (index < lines.Count)
        {
            var line = lines[index];
            if (IsBlank(line.Text)) { index++; continue; }

            if (Fence(line.Text) is { } fence)
            {
                blocks.Add(ReadFence(lines, ref index, fence));
                continue;
            }
            if (Heading(line.Text) is { } heading)
            {
                blocks.Add(new MarkdownHeading(heading.Level, ParseInlines(heading.Content, depth)));
                index++;
                continue;
            }
            if (IsRule(line.Text))
            {
                blocks.Add(MarkdownRule.Instance);
                index++;
                continue;
            }
            if (depth < MaximumDepth && IsQuote(line.Text))
            {
                blocks.Add(ReadQuote(lines, ref index, depth));
                continue;
            }
            if (depth < MaximumDepth && Marker(line.Text) is { } marker)
            {
                blocks.Add(ReadList(lines, ref index, marker, depth));
                continue;
            }
            if (TableAt(lines, index) is { } columns)
            {
                blocks.Add(ReadTable(lines, ref index, columns, depth));
                continue;
            }
            blocks.Add(ReadParagraph(lines, ref index, depth));
        }
        return blocks;
    }

    /// <summary>Whether a line ends a paragraph by starting another block.</summary>
    private static bool StartsBlock(List<Line> lines, int index)
    {
        var text = lines[index].Text;
        return Fence(text) is not null || Heading(text) is not null || IsRule(text) || IsQuote(text)
            || Marker(text) is not null || TableAt(lines, index) is not null;
    }

    private static MarkdownBlock ReadParagraph(List<Line> lines, ref int index, int depth)
    {
        var parts = new List<string>();
        while (index < lines.Count)
        {
            var text = lines[index].Text;
            if (IsBlank(text)) break;
            if (parts.Count > 0)
            {
                // « Titre » over « ===== » or « ----- » is a heading (setext).
                var trimmed = text.Trim();
                if (Indentation(text) < 4 && trimmed.Length > 0 && (trimmed.All(c => c == '=') || trimmed.All(c => c == '-')))
                {
                    index++;
                    return new MarkdownHeading(trimmed[0] == '=' ? 1 : 2, ParseInlines(JoinParagraph(parts), depth));
                }
                if (StartsBlock(lines, index)) break;
            }
            parts.Add(text);
            index++;
        }
        return new MarkdownParagraph(ParseInlines(JoinParagraph(parts), depth));
    }

    /// <summary>The paragraph's lines as one text, each line break kept; a trailing backslash or two spaces are the
    /// Markdown way to ask for one, and are removed.</summary>
    private static string JoinParagraph(List<string> parts)
    {
        var builder = new StringBuilder();
        for (var index = 0; index < parts.Count; index++)
        {
            var part = parts[index].Trim();
            if (index < parts.Count - 1 && part.EndsWith('\\') && !part.EndsWith("\\\\", StringComparison.Ordinal)) part = part[..^1].TrimEnd();
            if (index > 0) builder.Append('\n');
            builder.Append(part);
        }
        return builder.ToString();
    }

    // MARK: Headings and rules

    private static (int Level, string Content)? Heading(string text)
    {
        if (Indentation(text) > 3) return null;
        var trimmed = text.TrimStart();
        var level = 0;
        while (level < trimmed.Length && trimmed[level] == '#') level++;
        if (level is 0 or > 6) return null;
        if (level < trimmed.Length && trimmed[level] != ' ' && trimmed[level] != '\t') return null;
        var content = trimmed[level..].Trim();
        // A closing run of # goes, when a space separates it from the title (« ## Titre ## »).
        var end = content.Length;
        while (end > 0 && content[end - 1] == '#') end--;
        if (end == 0) content = "";
        else if (end < content.Length && (content[end - 1] == ' ' || content[end - 1] == '\t')) content = content[..end].TrimEnd();
        return (level, content);
    }

    private static bool IsRule(string text)
    {
        if (Indentation(text) > 3) return false;
        var trimmed = text.Trim();
        if (trimmed.Length < 3) return false;
        var symbol = trimmed[0];
        if (symbol is not ('-' or '*' or '_')) return false;
        var count = 0;
        foreach (var character in trimmed)
        {
            if (character == symbol) count++;
            else if (character != ' ' && character != '\t') return false;
        }
        return count >= 3;
    }

    // MARK: Code

    private sealed record FenceInfo(char Symbol, int Length, int Indent, string Language);

    private static FenceInfo? Fence(string text)
    {
        var indent = Indentation(text);
        if (indent > 3) return null;
        var trimmed = text.TrimStart();
        if (trimmed.Length < 3 || (trimmed[0] != '`' && trimmed[0] != '~')) return null;
        var symbol = trimmed[0];
        var length = 0;
        while (length < trimmed.Length && trimmed[length] == symbol) length++;
        if (length < 3) return null;
        var info = trimmed[length..].Trim();
        if (symbol == '`' && info.Contains('`')) return null;
        var language = info.Split([' ', '\t'], 2)[0];
        return new FenceInfo(symbol, length, indent, language);
    }

    private static MarkdownBlock ReadFence(List<Line> lines, ref int index, FenceInfo fence)
    {
        index++;
        var code = new List<string>();
        while (index < lines.Count)
        {
            var text = lines[index].Text;
            var trimmed = text.Trim();
            if (Indentation(text) <= 3 && trimmed.Length >= fence.Length && trimmed.All(c => c == fence.Symbol))
            {
                index++;
                break;
            }
            code.Add(Strip(lines[index], fence.Indent).Text);
            index++;
        }
        return new MarkdownCodeBlock(fence.Language, string.Join("\n", code));
    }

    // MARK: Quotes

    private static bool IsQuote(string text) => Indentation(text) <= 3 && text.TrimStart().StartsWith('>');

    private static MarkdownBlock ReadQuote(List<Line> lines, ref int index, int depth)
    {
        var inner = new List<Line>();
        while (index < lines.Count)
        {
            var line = lines[index];
            if (IsQuote(line.Text))
            {
                var stripped = Strip(line, 3);
                var rest = new Line(stripped.Text[1..], stripped.Offset + 1);
                if (rest.Text.StartsWith(' ')) rest = new Line(rest.Text[1..], rest.Offset + 1);
                inner.Add(rest);
                index++;
                continue;
            }
            // A line without « > » still continues the quote's paragraph (lazy continuation).
            if (!IsBlank(line.Text) && inner.Count > 0 && !IsBlank(inner[^1].Text) && !StartsBlock(lines, index))
            {
                inner.Add(line);
                index++;
                continue;
            }
            break;
        }
        return new MarkdownQuote(ParseBlocks(inner, depth + 1));
    }

    // MARK: Lists

    private static ListMarker? Marker(string text)
    {
        var indent = Indentation(text);
        if (indent > 3) return null;
        var position = 0;
        while (position < text.Length && (text[position] == ' ' || text[position] == '\t')) position++;
        if (position >= text.Length) return null;
        bool ordered;
        char symbol;
        var number = 1;
        var markerStart = position;
        if (text[position] is '-' or '*' or '+')
        {
            ordered = false;
            symbol = text[position];
            position++;
        }
        else
        {
            var digits = 0;
            while (position < text.Length && char.IsAsciiDigit(text[position]) && digits < 9) { position++; digits++; }
            if (digits == 0 || position >= text.Length || text[position] is not ('.' or ')')) return null;
            number = int.Parse(text.AsSpan(markerStart, digits));
            ordered = true;
            symbol = text[position];
            position++;
        }
        if (position < text.Length && text[position] != ' ' && text[position] != '\t') return null;
        var markerEnd = indent + (position - markerStart);
        var spaces = 0;
        var contentStart = position;
        while (contentStart < text.Length && text[contentStart] == ' ' && spaces < 5) { contentStart++; spaces++; }
        if (contentStart >= text.Length || IsBlank(text[contentStart..])) return new ListMarker(ordered, symbol, number, indent, markerEnd + 1, text.Length);
        // Five spaces or more after the marker: the content starts after one, the rest is its own indentation.
        if (spaces >= 5) { contentStart = position + 1; spaces = 1; }
        return new ListMarker(ordered, symbol, number, indent, markerEnd + spaces, contentStart);
    }

    private static bool SameList(ListMarker first, ListMarker other) => first.IsOrdered == other.IsOrdered && first.Symbol == other.Symbol;

    private static MarkdownBlock ReadList(List<Line> lines, ref int index, ListMarker first, int depth)
    {
        var items = new List<MarkdownListItem>();
        var marker = first;
        while (true)
        {
            var line = lines[index];
            var content = new Line(line.Text[Math.Min(marker.ContentStart, line.Text.Length)..], line.Offset + Math.Min(marker.ContentStart, line.Text.Length));

            // A task item: « [ ] » or « [x] » right after the marker.
            bool? isChecked = null;
            var checkOffset = -1;
            var task = content.Text;
            if (task.Length >= 3 && task[0] == '[' && task[2] == ']' && task[1] is ' ' or 'x' or 'X'
                && (task.Length == 3 || task[3] == ' ' || task[3] == '\t'))
            {
                isChecked = task[1] != ' ';
                checkOffset = content.Offset;
                var skip = Math.Min(task.Length, 4);
                content = new Line(task[skip..], content.Offset + skip);
            }

            var itemLines = new List<Line> { content };
            index++;
            var lastWasBlank = false;
            ListMarker? next = null;
            while (index < lines.Count)
            {
                var candidate = lines[index];
                if (IsBlank(candidate.Text))
                {
                    itemLines.Add(new Line("", candidate.Offset));
                    lastWasBlank = true;
                    index++;
                    continue;
                }
                var indent = Indentation(candidate.Text);
                if (indent >= marker.ContentIndent)
                {
                    itemLines.Add(Strip(candidate, marker.ContentIndent));
                    lastWasBlank = false;
                    index++;
                    continue;
                }
                if (Marker(candidate.Text) is { } other)
                {
                    // A marker more indented than this one starts a nested list (« 1. Étape » then «   - détail »).
                    if (indent > marker.Indent)
                    {
                        itemLines.Add(Strip(candidate, Math.Min(indent, marker.ContentIndent)));
                        lastWasBlank = false;
                        index++;
                        continue;
                    }
                    if (SameList(first, other)) next = other;
                    break;
                }
                // Lazy continuation: a paragraph line that is not indented still belongs to the item.
                if (!lastWasBlank && !StartsBlock(lines, index))
                {
                    itemLines.Add(new Line(candidate.Text.TrimStart(), candidate.Offset + (candidate.Text.Length - candidate.Text.TrimStart().Length)));
                    index++;
                    continue;
                }
                break;
            }
            while (itemLines.Count > 1 && IsBlank(itemLines[^1].Text)) itemLines.RemoveAt(itemLines.Count - 1);
            items.Add(new MarkdownListItem(ParseBlocks(itemLines, depth + 1), isChecked, checkOffset));
            if (next is null) break;
            marker = next;
        }
        return new MarkdownList(first.IsOrdered, first.IsOrdered ? first.Number : 1, items);
    }

    // MARK: Tables

    /// <summary>The number of columns when a table starts here: a row with « | », then a delimiter row such as
    /// « | --- | :---: | » with as many cells.</summary>
    private static int? TableAt(List<Line> lines, int index)
    {
        if (index + 1 >= lines.Count) return null;
        var header = lines[index].Text;
        if (Indentation(header) > 3 || !header.Contains('|')) return null;
        var delimiter = lines[index + 1].Text;
        if (!delimiter.Contains('-')) return null;
        var alignments = Alignments(delimiter);
        if (alignments is null) return null;
        var cells = SplitCells(header);
        if (cells.Count != alignments.Count) return null;
        // One column needs its pipes, so « a | b » prose followed by « --- » is not taken for a table.
        if (cells.Count == 1 && !header.TrimStart().StartsWith('|')) return null;
        return cells.Count;
    }

    private static List<MarkdownAlignment>? Alignments(string delimiter)
    {
        if (Indentation(delimiter) > 3) return null;
        var cells = SplitCells(delimiter);
        if (cells.Count == 0) return null;
        var alignments = new List<MarkdownAlignment>();
        foreach (var raw in cells)
        {
            var cell = raw.Trim();
            if (cell.Length == 0) return null;
            var left = cell.StartsWith(':');
            var right = cell.EndsWith(':');
            var dashes = cell.Trim(':');
            if (dashes.Length == 0 || dashes.Any(c => c != '-')) return null;
            alignments.Add(left && right ? MarkdownAlignment.Center : left ? MarkdownAlignment.Left : right ? MarkdownAlignment.Right : MarkdownAlignment.None);
        }
        return alignments;
    }

    private static MarkdownBlock ReadTable(List<Line> lines, ref int index, int columns, int depth)
    {
        var alignments = Alignments(lines[index + 1].Text)!;
        var header = Row(lines[index].Text, columns, depth);
        index += 2;
        var rows = new List<IReadOnlyList<IReadOnlyList<MarkdownInline>>>();
        while (index < lines.Count)
        {
            var text = lines[index].Text;
            if (IsBlank(text) || !text.Contains('|')) break;
            if (Fence(text) is not null || Heading(text) is not null || IsQuote(text)) break;
            rows.Add(Row(text, columns, depth));
            index++;
        }
        return new MarkdownTable(alignments, header, rows);
    }

    private static IReadOnlyList<IReadOnlyList<MarkdownInline>> Row(string text, int columns, int depth)
    {
        var cells = SplitCells(text);
        var row = new List<IReadOnlyList<MarkdownInline>>(columns);
        for (var column = 0; column < columns; column++)
            row.Add(column < cells.Count ? ParseInlines(cells[column].Trim(), depth) : Array.Empty<MarkdownInline>());
        return row;
    }

    /// <summary>The cells of a table row: split on « | », except an escaped one (« \| ») or one inside `code`.</summary>
    private static List<string> SplitCells(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith('|')) trimmed = trimmed[1..];
        if (trimmed.EndsWith('|') && !trimmed.EndsWith("\\|", StringComparison.Ordinal)) trimmed = trimmed[..^1];
        var cells = new List<string>();
        var cell = new StringBuilder();
        var inCode = 0;
        for (var index = 0; index < trimmed.Length; index++)
        {
            var character = trimmed[index];
            if (character == '\\' && index + 1 < trimmed.Length && trimmed[index + 1] == '|')
            {
                cell.Append('|');
                index++;
                continue;
            }
            if (character == '`')
            {
                var run = 1;
                while (index + run < trimmed.Length && trimmed[index + run] == '`') run++;
                inCode = inCode == 0 ? run : inCode == run ? 0 : inCode;
                cell.Append('`', run);
                index += run - 1;
                continue;
            }
            if (character == '|' && inCode == 0)
            {
                cells.Add(cell.ToString());
                cell.Clear();
                continue;
            }
            cell.Append(character);
        }
        cells.Add(cell.ToString());
        return cells;
    }

    // MARK: - Inlines

    /// <summary>The runs of one block's text; « \n » is a line break.</summary>
    public static IReadOnlyList<MarkdownInline> ParseInlines(string text, int depth = 0)
    {
        var inlines = new List<MarkdownInline>();
        var pending = new StringBuilder();
        void Flush()
        {
            if (pending.Length == 0) return;
            if (inlines.Count > 0 && inlines[^1] is MarkdownText previous) inlines[^1] = new MarkdownText(previous.Text + pending);
            else inlines.Add(new MarkdownText(pending.ToString()));
            pending.Clear();
        }
        if (depth > MaximumDepth)
        {
            inlines.Add(new MarkdownText(text));
            return inlines;
        }

        var index = 0;
        while (index < text.Length)
        {
            var character = text[index];
            if (character == '\\' && index + 1 < text.Length && !char.IsAsciiLetterOrDigit(text[index + 1]) && !char.IsWhiteSpace(text[index + 1]))
            {
                pending.Append(text[index + 1]);
                index += 2;
                continue;
            }
            if (character == '\n')
            {
                Flush();
                inlines.Add(MarkdownLineBreak.Instance);
                index++;
                continue;
            }
            if (character == '`')
            {
                var run = Run(text, index, '`');
                var close = FindBacktickRun(text, index + run, run);
                if (close >= 0)
                {
                    Flush();
                    var code = text[(index + run)..close].Replace('\n', ' ');
                    if (code.Length >= 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0) code = code[1..^1];
                    inlines.Add(new MarkdownCode(code));
                    index = close + run;
                    continue;
                }
                pending.Append('`', run);
                index += run;
                continue;
            }
            if (character == '!' && index + 1 < text.Length && text[index + 1] == '[' && Link(text, index + 1) is { } image)
            {
                // Images are never loaded: the syntax stays as text, so nothing is fetched.
                pending.Append(text, index, image.End - index);
                index = image.End;
                continue;
            }
            if (character == '[' && Link(text, index) is { } link)
            {
                Flush();
                inlines.Add(new MarkdownLink(ParseInlines(link.Label, depth + 1), link.Url));
                index = link.End;
                continue;
            }
            if (character == '<' && AutoLink(text, index) is { } auto)
            {
                Flush();
                inlines.Add(new MarkdownLink([new MarkdownText(auto.Url)], auto.Url));
                index = auto.End;
                continue;
            }
            if (character is '*' or '_' or '~' && Emphasis(text, index, depth) is { } emphasis)
            {
                Flush();
                inlines.Add(emphasis.Inline);
                index = emphasis.End;
                continue;
            }
            if (character is '*' or '_' or '~')
            {
                var run = Run(text, index, character);
                pending.Append(character, run);
                index += run;
                continue;
            }
            pending.Append(character);
            index++;
        }
        Flush();
        return inlines;
    }

    private static int Run(string text, int index, char character)
    {
        var run = 0;
        while (index + run < text.Length && text[index + run] == character) run++;
        return run;
    }

    /// <summary>Where a run of exactly <paramref name="length"/> backticks starts at or after <paramref name="from"/>, or -1.</summary>
    private static int FindBacktickRun(string text, int from, int length)
    {
        var index = from;
        while (index < text.Length)
        {
            if (text[index] != '`') { index++; continue; }
            var run = Run(text, index, '`');
            if (run == length) return index;
            index += run;
        }
        return -1;
    }

    private static (string Label, string Url, int End)? Link(string text, int start)
    {
        // The label: up to the matching « ] », skipping escapes and code.
        var level = 0;
        var index = start;
        var labelEnd = -1;
        while (index < text.Length)
        {
            var character = text[index];
            if (character == '\\') { index += 2; continue; }
            if (character == '`')
            {
                var run = Run(text, index, '`');
                var close = FindBacktickRun(text, index + run, run);
                index = close >= 0 ? close + run : index + run;
                continue;
            }
            if (character == '[') level++;
            else if (character == ']' && --level == 0) { labelEnd = index; break; }
            index++;
        }
        if (labelEnd < 0 || labelEnd + 1 >= text.Length || text[labelEnd + 1] != '(') return null;

        // The destination: up to the matching « ) », then an optional « "title" » that is dropped.
        var depth = 0;
        index = labelEnd + 1;
        var closeIndex = -1;
        while (index < text.Length)
        {
            var character = text[index];
            if (character == '\\') { index += 2; continue; }
            if (character == '\n') return null;
            if (character == '(') depth++;
            else if (character == ')' && --depth == 0) { closeIndex = index; break; }
            index++;
        }
        if (closeIndex < 0) return null;
        var inside = text[(labelEnd + 2)..closeIndex].Trim();
        string url;
        if (inside.StartsWith('<') && inside.IndexOf('>') is var angle and > 0) url = inside[1..angle];
        else url = inside.Split([' ', '\t'], 2)[0];
        return (text[(start + 1)..labelEnd], url, closeIndex + 1);
    }

    private static (string Url, int End)? AutoLink(string text, int start)
    {
        var close = text.IndexOf('>', start + 1);
        if (close < 0) return null;
        var candidate = text[(start + 1)..close];
        if (candidate.Length == 0 || candidate.Any(c => char.IsWhiteSpace(c) || c == '<')) return null;
        return MarkdownLinks.IsSafeToOpen(candidate) ? (candidate, close + 1) : null;
    }

    private static (MarkdownInline Inline, int End)? Emphasis(string text, int start, int depth)
    {
        var symbol = text[start];
        var run = Run(text, start, symbol);
        var after = start + run;
        // An opener is followed by text, not a space; « _ » inside a word (snake_case) is not one.
        if (after >= text.Length || char.IsWhiteSpace(text[after])) return null;
        if (symbol == '_' && start > 0 && char.IsLetterOrDigit(text[start - 1])) return null;

        if (symbol == '~')
        {
            if (run != 2) return null;
            var closeStrike = FindCloser(text, after, symbol, 2);
            if (closeStrike < 0) return null;
            return (new MarkdownStrike(ParseInlines(text[after..closeStrike], depth + 1)), closeStrike + 2);
        }

        if (run >= 3)
        {
            var closeBoth = FindCloser(text, start + 3, symbol, 3);
            if (closeBoth >= 0)
                return (new MarkdownStrong([new MarkdownEmphasis(ParseInlines(text[(start + 3)..closeBoth], depth + 1))]), closeBoth + 3);
        }
        if (run >= 2)
        {
            var closeStrong = FindCloser(text, start + 2, symbol, 2);
            if (closeStrong >= 0)
                return (new MarkdownStrong(ParseInlines(text[(start + 2)..closeStrong], depth + 1)), closeStrong + 2);
            if (run == 2) return null;
        }
        var closeEmphasis = FindCloser(text, start + 1, symbol, 1);
        if (closeEmphasis < 0) return null;
        return (new MarkdownEmphasis(ParseInlines(text[(start + 1)..closeEmphasis], depth + 1)), closeEmphasis + 1);
    }

    /// <summary>
    /// Where the closing run for an opener of <paramref name="length"/> starts, or -1: a run of the same character, at
    /// least as long, right after text (not a space). A longer run closes with its last characters (« **gras *et
    /// italique*** »). Code spans and escapes are skipped.
    /// </summary>
    private static int FindCloser(string text, int from, char symbol, int length)
    {
        var index = from;
        while (index < text.Length)
        {
            var character = text[index];
            if (character == '\\') { index += 2; continue; }
            if (character == '`')
            {
                var tick = Run(text, index, '`');
                var close = FindBacktickRun(text, index + tick, tick);
                index = close >= 0 ? close + tick : index + tick;
                continue;
            }
            if (character != symbol) { index++; continue; }
            var run = Run(text, index, symbol);
            var follows = index > from && !char.IsWhiteSpace(text[index - 1]);
            var end = index + run;
            var wordAfter = symbol == '_' && end < text.Length && char.IsLetterOrDigit(text[end]);
            if (follows && run >= length && !wordAfter) return end - length;
            index = end;
        }
        return -1;
    }
}
