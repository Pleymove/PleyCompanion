// Markdown as blocks and inline runs, for the assistant's written answers and Pley Notes' read view
// (study docs/etudes/notes-markdown.md). A small model, enough for what an assistant writes: headings, paragraphs,
// bold, italic, struck text, inline code, links, bullet, numbered and task lists, tables, code blocks, quotes and
// rules. HTML and images are never interpreted: they stay text, so rendering never fetches anything.

using System.Text;

namespace OpenClicky.Core.Markdown;

/// <summary>A run of text inside a block.</summary>
public abstract record MarkdownInline;

public sealed record MarkdownText(string Text) : MarkdownInline;

public sealed record MarkdownStrong(IReadOnlyList<MarkdownInline> Children) : MarkdownInline;

public sealed record MarkdownEmphasis(IReadOnlyList<MarkdownInline> Children) : MarkdownInline;

public sealed record MarkdownStrike(IReadOnlyList<MarkdownInline> Children) : MarkdownInline;

public sealed record MarkdownCode(string Code) : MarkdownInline;

/// <summary>A link. <see cref="Url"/> is kept as written; <see cref="MarkdownLinks.IsSafeToOpen"/> says if it may be opened.</summary>
public sealed record MarkdownLink(IReadOnlyList<MarkdownInline> Children, string Url) : MarkdownInline;

public sealed record MarkdownLineBreak : MarkdownInline
{
    public static MarkdownLineBreak Instance { get; } = new();
}

/// <summary>A block of the document.</summary>
public abstract record MarkdownBlock;

/// <summary>A heading, level 1 to 6.</summary>
public sealed record MarkdownHeading(int Level, IReadOnlyList<MarkdownInline> Inlines) : MarkdownBlock;

public sealed record MarkdownParagraph(IReadOnlyList<MarkdownInline> Inlines) : MarkdownBlock;

/// <summary>A list item. <see cref="IsChecked"/> is set for a task item (« - [ ] » or « - [x] »).</summary>
/// <param name="CheckOffset">For a task item, where its « [ ] » or « [x] » starts in the source text; -1 otherwise.</param>
public sealed record MarkdownListItem(IReadOnlyList<MarkdownBlock> Blocks, bool? IsChecked = null, int CheckOffset = -1);

/// <summary>A bullet list, or a numbered one starting at <see cref="Start"/>.</summary>
public sealed record MarkdownList(bool IsOrdered, int Start, IReadOnlyList<MarkdownListItem> Items) : MarkdownBlock;

public sealed record MarkdownCodeBlock(string Language, string Code) : MarkdownBlock;

public sealed record MarkdownQuote(IReadOnlyList<MarkdownBlock> Blocks) : MarkdownBlock;

public sealed record MarkdownRule : MarkdownBlock
{
    public static MarkdownRule Instance { get; } = new();
}

public enum MarkdownAlignment
{
    None,
    Left,
    Center,
    Right,
}

/// <summary>A table: a header row and body rows, every row with as many cells as <see cref="Alignments"/>.</summary>
public sealed record MarkdownTable(
    IReadOnlyList<MarkdownAlignment> Alignments,
    IReadOnlyList<IReadOnlyList<MarkdownInline>> Header,
    IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownInline>>> Rows) : MarkdownBlock;

/// <summary>A parsed document.</summary>
public sealed record MarkdownDocument(IReadOnlyList<MarkdownBlock> Blocks)
{
    public static MarkdownDocument Empty { get; } = new([]);

    public static MarkdownDocument Parse(string? text) => MarkdownParser.Parse(text);

    /// <summary>
    /// True when the text is more than plain sentences: a heading, a list of two items or more, a table, a code block
    /// or a quote. Such an answer is meant to be read, so it gets a floating window even when it is short.
    /// </summary>
    public bool HasStructure => Blocks.Any(block => block switch
    {
        MarkdownHeading or MarkdownTable or MarkdownCodeBlock or MarkdownQuote => true,
        MarkdownList list => list.Items.Count >= 2,
        _ => false,
    });

    /// <summary>The text without its syntax, for copying « sans mise en forme » and for reading aloud.</summary>
    public string ToPlainText()
    {
        var builder = new StringBuilder();
        AppendBlocks(builder, Blocks, "");
        return builder.ToString().TrimEnd();
    }

    /// <summary>The inline runs as plain text.</summary>
    public static string PlainText(IEnumerable<MarkdownInline> inlines)
    {
        var builder = new StringBuilder();
        AppendInlines(builder, inlines);
        return builder.ToString();
    }

    private static void AppendBlocks(StringBuilder builder, IReadOnlyList<MarkdownBlock> blocks, string indent)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case MarkdownHeading heading:
                    AppendLine(builder, indent, PlainText(heading.Inlines));
                    break;
                case MarkdownParagraph paragraph:
                    foreach (var line in PlainText(paragraph.Inlines).Split('\n')) AppendLine(builder, indent, line);
                    break;
                case MarkdownList list:
                    for (var index = 0; index < list.Items.Count; index++)
                    {
                        var item = list.Items[index];
                        // A task's box stands for its bullet (« ☐ pain », not « • ☐ pain »).
                        var marker = item.IsChecked is { } isChecked ? (isChecked ? "☑ " : "☐ ")
                            : list.IsOrdered ? $"{list.Start + index}. " : "• ";
                        var inner = new StringBuilder();
                        AppendBlocks(inner, item.Blocks, "");
                        var lines = inner.ToString().TrimEnd().Split('\n');
                        var hanging = new string(' ', marker.Length);
                        for (var line = 0; line < lines.Length; line++)
                            AppendLine(builder, indent, (line == 0 ? marker : hanging) + lines[line]);
                    }
                    break;
                case MarkdownCodeBlock code:
                    foreach (var line in code.Code.Split('\n')) AppendLine(builder, indent, line);
                    break;
                case MarkdownQuote quote:
                    AppendBlocks(builder, quote.Blocks, indent + "  ");
                    break;
                case MarkdownRule:
                    AppendLine(builder, indent, "—");
                    break;
                case MarkdownTable table:
                    AppendLine(builder, indent, string.Join("\t", table.Header.Select(PlainText)));
                    foreach (var row in table.Rows) AppendLine(builder, indent, string.Join("\t", row.Select(PlainText)));
                    break;
            }
        }
    }

    private static void AppendLine(StringBuilder builder, string indent, string line) => builder.Append(indent).Append(line.TrimEnd()).Append('\n');

    private static void AppendInlines(StringBuilder builder, IEnumerable<MarkdownInline> inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case MarkdownText text: builder.Append(text.Text); break;
                case MarkdownCode code: builder.Append(code.Code); break;
                case MarkdownLineBreak: builder.Append('\n'); break;
                case MarkdownStrong strong: AppendInlines(builder, strong.Children); break;
                case MarkdownEmphasis emphasis: AppendInlines(builder, emphasis.Children); break;
                case MarkdownStrike strike: AppendInlines(builder, strike.Children); break;
                case MarkdownLink link: AppendInlines(builder, link.Children); break;
            }
        }
    }
}

/// <summary>Which links a click may open.</summary>
public static class MarkdownLinks
{
    /// <summary>Only absolute http and https addresses: never a file, a script, a custom protocol or a relative path.</summary>
    public static bool IsSafeToOpen(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && !string.IsNullOrEmpty(uri.Host);
}
