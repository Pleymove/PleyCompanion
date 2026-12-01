// A note's read view (study docs/etudes/notes-markdown.md, Mission 1 of 1 December 2026): the note's Markdown drawn as
// a WPF FlowDocument with a clear hierarchy. Titles are larger and semibold, paragraphs breathe (1.5 line height), lists
// hang their markers, tables get a header row and hairlines, code sits on a soft tint in Cascadia Mono, quotes get a
// violet bar. The note's font, size and text colour apply; the other colours derive from the text colour, so the view
// reads on every background, including none (the window's halo then wraps it like the text box).
//
// Nothing is fetched: images and HTML stay text (Core MarkdownParser). A link opens in the browser only when it is an
// http or https address. A task's box toggles « [ ] » and « [x] » in the note's text through TaskToggled.

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Markdown;
using OpenClicky.Core.Notes;
using OpenClicky.Windows.Theme;
using MdList = OpenClicky.Core.Markdown.MarkdownList;

namespace OpenClicky.Windows.Notes;

internal sealed class NoteMarkdownView : FlowDocumentScrollViewer
{
    private const string TextKey = "Md.Text";
    private const string SecondaryKey = "Md.Secondary";
    private const string TintKey = "Md.Tint";
    private const string HeaderTintKey = "Md.HeaderTint";
    private const string RuleKey = "Md.Rule";
    private const string AccentKey = "Md.Accent";

    private (string Text, string Font, double Size)? shown;
    private (Color Text, Color Accent, bool HighContrast)? shownColors;

    /// <summary>A task's box was clicked: the offset of its « [ ] » in the source text.</summary>
    public event Action<int>? TaskToggled;

    /// <summary>The source text on screen (Windows probe).</summary>
    internal string? ShownText => shown?.Text;

    /// <summary>How many tables, lists, code blocks and headings the view drew (Windows probe).</summary>
    internal IReadOnlyDictionary<string, int> Counts { get; private set; } = new Dictionary<string, int>();

    public NoteMarkdownView()
    {
        IsToolBarVisible = false;
        IsSelectionEnabled = true;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Background = Brushes.Transparent;
        Focusable = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        AutomationProperties.SetName(this, "Texte mis en forme");
        SetColors(Colors.White, Color.FromRgb(0xB3, 0x9D, 0xFF), highContrast: false);
    }

    /// <summary>
    /// The colours, from the note's text colour: secondary text, the tint behind code and table headers, hairlines and
    /// the link colour all follow it, so a dark text over a light page keeps a matching dark accent.
    /// </summary>
    public void SetColors(Color text, Color accent, bool highContrast)
    {
        // Called on every hover of the note: the resources change only with the colours.
        if (shownColors == (text, accent, highContrast)) return;
        shownColors = (text, accent, highContrast);
        if (highContrast)
        {
            Resources[TextKey] = SystemColors.WindowTextBrush;
            Resources[SecondaryKey] = SystemColors.WindowTextBrush;
            Resources[TintKey] = SystemColors.WindowBrush;
            Resources[HeaderTintKey] = SystemColors.WindowBrush;
            Resources[RuleKey] = SystemColors.WindowTextBrush;
            Resources[AccentKey] = SystemColors.HotTrackBrush;
            SelectionBrush = SystemColors.HighlightBrush;
            return;
        }
        var lightText = Luminance(text) > 0.35;
        // Over a light page (dark text) the light violet would vanish: a deeper violet then.
        var link = lightText ? accent : Color.FromRgb(0x5B, 0x3F, 0xD0);
        Resources[TextKey] = Frozen(text);
        Resources[SecondaryKey] = Frozen(Color.FromArgb(0xB8, text.R, text.G, text.B));
        Resources[TintKey] = Frozen(Color.FromArgb(lightText ? (byte)0x1F : (byte)0x14, text.R, text.G, text.B));
        Resources[HeaderTintKey] = Frozen(Color.FromArgb(lightText ? (byte)0x14 : (byte)0x0D, text.R, text.G, text.B));
        Resources[RuleKey] = Frozen(Color.FromArgb(0x38, text.R, text.G, text.B));
        Resources[AccentKey] = Frozen(link);
        SelectionBrush = Frozen(accent);
    }

    /// <summary>Draws <paramref name="text"/> in <paramref name="font"/> at <paramref name="size"/>; nothing when unchanged.</summary>
    public void Show(string text, NoteFonts.Choice font, double size)
    {
        if (shown is { } current && current.Text == text && current.Font == font.Id && current.Size == size) return;
        shown = (text, font.Id, size);
        var started = Stopwatch.GetTimestamp();
        var builder = new Builder(font, size, offset => TaskToggled?.Invoke(offset));
        Document = builder.Build(MarkdownDocument.Parse(text));
        Counts = builder.Counts;
        var milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (milliseconds > 30) AppLog.Write($"notes: read view built in {milliseconds:0} ms ({text.Length} chars)");
    }

    /// <summary>Forgets the drawn text, so the next Show draws again (the colours or the theme changed).</summary>
    public void Invalidate() => shown = null;

    /// <summary>The text with its formatting for the clipboard: dark text on white, whatever the note's look, so it pastes
    /// well into a mail or a document. Returns RTF, or null when WPF could not write it.</summary>
    public static string? RichTextForClipboard(string markdown, NoteFonts.Choice font)
    {
        try
        {
            var viewer = new NoteMarkdownView();
            viewer.SetColors(Color.FromRgb(0x1B, 0x1A, 0x22), Color.FromRgb(0x5B, 0x3F, 0xD0), highContrast: false);
            // Other apps find fonts by name: the embedded Inter is named plainly, and falls back to Segoe UI there.
            var document = new Builder(font, 11, null, forClipboard: true).Build(MarkdownDocument.Parse(markdown));
            viewer.Document = document;
            // The colours are resource references: they resolve once the document is in the viewer's tree.
            document.Foreground = (Brush)viewer.Resources[TextKey];
            var range = new TextRange(document.ContentStart, document.ContentEnd);
            using var stream = new MemoryStream();
            range.Save(stream, DataFormats.Rtf);
            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (Exception error)
        {
            // The plain text is copied anyway: a formatting failure never loses the copy.
            LastRichCopyError = $"{error.GetType().Name}: {error.Message}";
            AppLog.Write($"notes: rich copy failed: {error.GetType().Name}");
            return null;
        }
    }

    /// <summary>Why the last formatted copy failed, for the Windows probe.</summary>
    internal static string? LastRichCopyError { get; private set; }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static double Luminance(Color color) => NoteColors.Luminance($"#{color.R:X2}{color.G:X2}{color.B:X2}");

    // MARK: - Building the document

    private sealed class Builder(NoteFonts.Choice font, double size, Action<int>? toggle, bool forClipboard = false)
    {
        private readonly FontFamily body = forClipboard ? new FontFamily(font.Families) : PleyFonts.Family(font);
        private readonly FontFamily headings = forClipboard ? new FontFamily(font.Families) : PleyFonts.HeadingFamily(font);
        private readonly bool codeFont = font.Id == "code";
        private readonly Dictionary<string, int> counts = new(StringComparer.Ordinal);
        private bool first = true;

        public IReadOnlyDictionary<string, int> Counts => counts;

        public FlowDocument Build(MarkdownDocument markdown)
        {
            var document = new FlowDocument
            {
                FontFamily = body,
                FontSize = size,
                LineHeight = Math.Round(size * 1.5),
                LineStackingStrategy = LineStackingStrategy.MaxHeight,
                PagePadding = new Thickness(14, 6, 14, 14),
                TextAlignment = TextAlignment.Left,
                IsOptimalParagraphEnabled = false,
                IsHyphenationEnabled = false,
                ColumnWidth = double.PositiveInfinity,
            };
            document.SetResourceReference(FlowDocument.ForegroundProperty, TextKey);
            foreach (var block in Blocks(markdown.Blocks, 0)) document.Blocks.Add(block);
            return document;
        }

        private void Count(string kind) => counts[kind] = counts.GetValueOrDefault(kind) + 1;

        private IEnumerable<Block> Blocks(IReadOnlyList<MarkdownBlock> blocks, int listDepth, bool tight = false)
        {
            foreach (var block in blocks)
            {
                var built = block switch
                {
                    MarkdownHeading heading => Heading(heading),
                    MarkdownParagraph paragraph => Paragraph(paragraph.Inlines, tight),
                    MdList list => List(list, listDepth),
                    MarkdownCodeBlock code => Code(code),
                    MarkdownQuote quote => Quote(quote, listDepth),
                    MarkdownRule => Rule(),
                    MarkdownTable table => Table(table),
                    _ => null,
                };
                if (built is null) continue;
                first = false;
                yield return built;
            }
        }

        private Block Heading(MarkdownHeading heading)
        {
            Count("heading");
            var scale = heading.Level switch { 1 => 1.5, 2 => 1.28, 3 => 1.12, _ => 1.0 };
            var fontSize = Math.Round(size * scale);
            var paragraph = new Paragraph
            {
                FontFamily = headings,
                FontSize = fontSize,
                FontWeight = heading.Level <= 3 ? FontWeights.SemiBold : FontWeights.Medium,
                LineHeight = Math.Round(fontSize * 1.25),
                Margin = new Thickness(0, first ? 0 : Math.Round(size * (heading.Level <= 2 ? 1.0 : 0.8)), 0, Math.Round(size * 0.35)),
                KeepWithNext = true,
            };
            if (heading.Level >= 5) paragraph.SetResourceReference(TextElement.ForegroundProperty, SecondaryKey);
            AddInlines(paragraph.Inlines, heading.Inlines);
            return paragraph;
        }

        private Paragraph Paragraph(IReadOnlyList<MarkdownInline> inlines, bool tight)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, Math.Round(size * (tight ? 0.2 : 0.6))) };
            AddInlines(paragraph.Inlines, inlines);
            return paragraph;
        }

        private Block List(MdList list, int depth)
        {
            Count("list");
            var hasTasks = list.Items.Any(item => item.IsChecked is not null);
            var element = new List
            {
                MarkerStyle = hasTasks ? TextMarkerStyle.None
                    : list.IsOrdered ? TextMarkerStyle.Decimal
                    : (depth % 3) switch { 0 => TextMarkerStyle.Disc, 1 => TextMarkerStyle.Circle, _ => TextMarkerStyle.Square },
                StartIndex = Math.Max(1, list.Start),
                MarkerOffset = Math.Round(size * 0.55),
                Padding = new Thickness(hasTasks ? Math.Round(size * 0.2) : Math.Round(size * (list.IsOrdered ? 1.8 : 1.4)), 0, 0, 0),
                Margin = new Thickness(0, 0, 0, Math.Round(size * (depth == 0 ? 0.6 : 0.2))),
            };
            foreach (var item in list.Items)
            {
                var listItem = new ListItem();
                var blocks = Blocks(item.Blocks, depth + 1, tight: true).ToList();
                if (item.IsChecked is { } isChecked)
                {
                    Count("task");
                    var paragraph = blocks.FirstOrDefault() as Paragraph;
                    if (paragraph is null)
                    {
                        paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, Math.Round(size * 0.2)) };
                        blocks.Insert(0, paragraph);
                    }
                    paragraph.Inlines.InsertBefore(paragraph.Inlines.FirstInline ?? AppendEmpty(paragraph), Box(isChecked, item.CheckOffset));
                    if (isChecked) paragraph.SetResourceReference(TextElement.ForegroundProperty, SecondaryKey);
                }
                else if (hasTasks && blocks.FirstOrDefault() is Paragraph plain)
                {
                    plain.Inlines.InsertBefore(plain.Inlines.FirstInline ?? AppendEmpty(plain), new Run("•  "));
                }
                foreach (var block in blocks) listItem.Blocks.Add(block);
                if (listItem.Blocks.Count == 0) listItem.Blocks.Add(new Paragraph());
                element.ListItems.Add(listItem);
            }
            return element;
        }

        private static Inline AppendEmpty(Paragraph paragraph)
        {
            var empty = new Run("");
            paragraph.Inlines.Add(empty);
            return empty;
        }

        /// <summary>A task's box: a Segoe Fluent check box glyph that toggles the source's « [ ] ».</summary>
        private InlineUIContainer Box(bool isChecked, int offset)
        {
            var glyph = new TextBlock
            {
                Text = isChecked ? "" : "",
                FontSize = Math.Round(size * 1.05),
                Margin = new Thickness(0, 0, Math.Round(size * 0.45), 0),
                Cursor = toggle is null || offset < 0 ? null : Cursors.Hand,
                ToolTip = isChecked ? "Décocher" : "Cocher",
            };
            glyph.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
            glyph.SetResourceReference(TextBlock.ForegroundProperty, isChecked ? AccentKey : SecondaryKey);
            AutomationProperties.SetName(glyph, isChecked ? "Tâche faite" : "Tâche à faire");
            if (toggle is not null && offset >= 0)
            {
                glyph.MouseLeftButtonDown += (_, eventArgs) =>
                {
                    eventArgs.Handled = true;
                    toggle(offset);
                };
            }
            return new InlineUIContainer(glyph) { BaselineAlignment = BaselineAlignment.Center };
        }

        private Block Code(MarkdownCodeBlock code)
        {
            Count("code");
            var paragraph = new Paragraph
            {
                FontFamily = PleyFonts.Code,
                FontSize = Math.Round(size * 0.9),
                LineHeight = Math.Round(size * 0.9 * 1.45),
                Padding = new Thickness(Math.Round(size * 0.75), Math.Round(size * 0.5), Math.Round(size * 0.75), Math.Round(size * 0.5)),
                Margin = new Thickness(0, 0, 0, Math.Round(size * 0.6)),
                TextAlignment = TextAlignment.Left,
            };
            paragraph.SetResourceReference(TextElement.BackgroundProperty, TintKey);
            var lines = code.Code.Split('\n');
            for (var index = 0; index < lines.Length; index++)
            {
                if (index > 0) paragraph.Inlines.Add(new LineBreak());
                paragraph.Inlines.Add(new Run(lines[index].Replace("\t", "    ")));
            }
            return paragraph;
        }

        private Block Quote(MarkdownQuote quote, int depth)
        {
            Count("quote");
            var section = new Section
            {
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(Math.Round(size * 0.8), 0, 0, 0),
                Margin = new Thickness(0, 0, 0, Math.Round(size * 0.6)),
            };
            section.SetResourceReference(Block.BorderBrushProperty, AccentKey);
            section.SetResourceReference(TextElement.ForegroundProperty, SecondaryKey);
            foreach (var block in Blocks(quote.Blocks, depth, tight: true)) section.Blocks.Add(block);
            return section;
        }

        private Block Rule()
        {
            var line = new Border { Height = 1, Margin = new Thickness(0, Math.Round(size * 0.3), 0, Math.Round(size * 0.3)) };
            line.SetResourceReference(Border.BackgroundProperty, RuleKey);
            return new BlockUIContainer(line) { Margin = new Thickness(0, 0, 0, Math.Round(size * 0.4)) };
        }

        private Block Table(MarkdownTable table)
        {
            Count("table");
            var element = new Table { CellSpacing = 0, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, Math.Round(size * 0.7)) };
            element.SetResourceReference(Block.BorderBrushProperty, RuleKey);
            // Columns share the width in proportion to their longest cell, within 1 to 4 parts.
            for (var column = 0; column < table.Alignments.Count; column++)
            {
                var longest = new[] { table.Header }.Concat(table.Rows)
                    .Select(row => column < row.Count ? MarkdownDocument.PlainText(row[column]).Length : 0).DefaultIfEmpty(0).Max();
                element.Columns.Add(new TableColumn { Width = new GridLength(Math.Clamp(longest / 12.0, 1, 4), GridUnitType.Star) });
            }
            var group = new TableRowGroup();
            group.Rows.Add(Row(table.Header, table.Alignments, isHeader: true));
            foreach (var row in table.Rows) group.Rows.Add(Row(row, table.Alignments, isHeader: false));
            element.RowGroups.Add(group);
            return element;
        }

        private TableRow Row(IReadOnlyList<IReadOnlyList<MarkdownInline>> cells, IReadOnlyList<MarkdownAlignment> alignments, bool isHeader)
        {
            var row = new TableRow();
            if (isHeader)
            {
                row.FontWeight = FontWeights.SemiBold;
                row.SetResourceReference(TextElement.BackgroundProperty, HeaderTintKey);
            }
            for (var column = 0; column < alignments.Count; column++)
            {
                var paragraph = new Paragraph
                {
                    Margin = new Thickness(0),
                    TextAlignment = alignments[column] switch
                    {
                        MarkdownAlignment.Center => TextAlignment.Center,
                        MarkdownAlignment.Right => TextAlignment.Right,
                        _ => TextAlignment.Left,
                    },
                };
                if (column < cells.Count) AddInlines(paragraph.Inlines, cells[column]);
                var cell = new TableCell(paragraph)
                {
                    Padding = new Thickness(Math.Round(size * 0.55), Math.Round(size * 0.3), Math.Round(size * 0.55), Math.Round(size * 0.3)),
                    BorderThickness = new Thickness(0, 0, column < alignments.Count - 1 ? 1 : 0, 1),
                };
                cell.SetResourceReference(TableCell.BorderBrushProperty, RuleKey);
                row.Cells.Add(cell);
            }
            return row;
        }

        // MARK: Inlines

        private void AddInlines(InlineCollection target, IReadOnlyList<MarkdownInline> inlines)
        {
            foreach (var inline in inlines)
            {
                switch (inline)
                {
                    case MarkdownText text:
                        target.Add(new Run(text.Text));
                        break;
                    case MarkdownLineBreak:
                        target.Add(new LineBreak());
                        break;
                    case MarkdownStrong strong:
                        var bold = new Span { FontWeight = FontWeights.SemiBold };
                        AddInlines(bold.Inlines, strong.Children);
                        target.Add(bold);
                        break;
                    case MarkdownEmphasis emphasis:
                        var italic = new Span { FontStyle = FontStyles.Italic };
                        AddInlines(italic.Inlines, emphasis.Children);
                        target.Add(italic);
                        break;
                    case MarkdownStrike strike:
                        var struck = new Span { TextDecorations = TextDecorations.Strikethrough };
                        struck.SetResourceReference(TextElement.ForegroundProperty, SecondaryKey);
                        AddInlines(struck.Inlines, strike.Children);
                        target.Add(struck);
                        break;
                    case MarkdownCode code:
                        // A thin space on each side gives the tint room around the word.
                        var run = new Run(" " + code.Code + " ")
                        {
                            FontFamily = codeFont ? body : PleyFonts.Code,
                            FontSize = Math.Round(size * 0.9),
                        };
                        run.SetResourceReference(TextElement.BackgroundProperty, TintKey);
                        target.Add(run);
                        break;
                    case MarkdownLink link:
                        target.Add(Link(link));
                        break;
                }
            }
        }

        private Inline Link(MarkdownLink link)
        {
            if (!MarkdownLinks.IsSafeToOpen(link.Url))
            {
                // Not a web address (a file, a script, a custom protocol): shown, never opened.
                var span = new Span { ToolTip = link.Url };
                AddInlines(span.Inlines, link.Children);
                return span;
            }
            var hyperlink = new Hyperlink { ToolTip = link.Url, Cursor = Cursors.Hand };
            hyperlink.SetResourceReference(TextElement.ForegroundProperty, AccentKey);
            AddInlines(hyperlink.Inlines, link.Children);
            var url = link.Url.Trim();
            hyperlink.Click += (_, _) =>
            {
                if (!MarkdownLinks.IsSafeToOpen(url)) return;
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
                catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    AppLog.Write($"notes: link not opened: {error.GetType().Name}");
                }
            };
            return hyperlink;
        }
    }
}
