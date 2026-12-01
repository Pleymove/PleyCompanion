using OpenClicky.Core.Markdown;
using Xunit;

namespace OpenClicky.Core.Tests.Markdown;

public sealed class MarkdownParserTests
{
    /// <summary>A compact picture of the document, so each test reads as what it expects.</summary>
    private static string Describe(string text) => Describe(MarkdownDocument.Parse(text).Blocks);

    private static string Describe(IEnumerable<MarkdownBlock> blocks) => string.Join(" ", blocks.Select(Describe));

    private static string Describe(MarkdownBlock block) => block switch
    {
        MarkdownHeading heading => $"H{heading.Level}({Inline(heading.Inlines)})",
        MarkdownParagraph paragraph => $"P({Inline(paragraph.Inlines)})",
        MarkdownList list => (list.IsOrdered ? $"OL{list.Start}[" : "UL[") + string.Join(" | ", list.Items.Select(Item)) + "]",
        MarkdownCodeBlock code => $"CODE<{code.Language}>({code.Code})",
        MarkdownQuote quote => $"Q({Describe(quote.Blocks)})",
        MarkdownRule => "HR",
        MarkdownTable table => "T(" + string.Join(",", table.Alignments.Select(a => a.ToString()[0]))
            + ";" + string.Join(",", table.Header.Select(Inline))
            + string.Concat(table.Rows.Select(row => ";" + string.Join(",", row.Select(Inline)))) + ")",
        _ => "?",
    };

    private static string Item(MarkdownListItem item) =>
        (item.IsChecked switch { true => "[x]", false => "[ ]", null => "" }) + Describe(item.Blocks);

    private static string Inline(IEnumerable<MarkdownInline> inlines) => string.Concat(inlines.Select(inline => inline switch
    {
        MarkdownText text => text.Text,
        MarkdownStrong strong => $"<b>{Inline(strong.Children)}</b>",
        MarkdownEmphasis emphasis => $"<i>{Inline(emphasis.Children)}</i>",
        MarkdownStrike strike => $"<s>{Inline(strike.Children)}</s>",
        MarkdownCode code => $"<c>{code.Code}</c>",
        MarkdownLink link => $"<a {link.Url}>{Inline(link.Children)}</a>",
        MarkdownLineBreak => "<br>",
        _ => "?",
    }));

    [Fact]
    public void EmptyTextIsAnEmptyDocument()
    {
        Assert.Empty(MarkdownDocument.Parse(null).Blocks);
        Assert.Empty(MarkdownDocument.Parse("   \n\n ").Blocks);
    }

    [Fact]
    public void PlainSentencesStayOneParagraphWithTheirLineBreaks()
    {
        Assert.Equal("P(Bonjour.<br>Deuxième ligne.) P(Autre paragraphe.)", Describe("Bonjour.\nDeuxième ligne.\n\nAutre paragraphe."));
    }

    [Fact]
    public void WindowsLineEndingsAreLineBreaks()
    {
        Assert.Equal("P(a<br>b) P(c)", Describe("a\r\nb\r\n\r\nc"));
    }

    [Fact]
    public void HeadingsFromOneToSixAndTheirClosingHashes()
    {
        Assert.Equal("H1(Titre) H2(Sous-titre) H6(Petit)", Describe("# Titre\n## Sous-titre ##\n###### Petit"));
        Assert.Equal("P(#hashtag)", Describe("#hashtag"));
        Assert.Equal("H3(C#)", Describe("### C#"));
    }

    [Fact]
    public void SetextHeadings()
    {
        Assert.Equal("H1(Titre) H2(Partie)", Describe("Titre\n=====\n\nPartie\n------"));
    }

    [Fact]
    public void BoldItalicStruckAndCode()
    {
        Assert.Equal("P(<b>gras</b>, <i>italique</i>, <s>barré</s> et <c>code</c>)", Describe("**gras**, *italique*, ~~barré~~ et `code`"));
        Assert.Equal("P(<b>gras</b> <i>it</i>)", Describe("__gras__ _it_"));
        Assert.Equal("P(<b><i>les deux</i></b>)", Describe("***les deux***"));
        Assert.Equal("P(<b>gras <i>et italique</i></b>)", Describe("**gras *et italique***"));
    }

    [Fact]
    public void LoneSymbolsStayText()
    {
        Assert.Equal("P(2 * 3 = 6, a ** b, snake_case_name, ~tilde)", Describe("2 * 3 = 6, a ** b, snake_case_name, ~tilde"));
        Assert.Equal("P(**pas fermé)", Describe("**pas fermé"));
    }

    [Fact]
    public void BackslashEscapesAndCodeKeepsItsSymbols()
    {
        Assert.Equal("P(*pas italique*)", Describe("\\*pas italique\\*"));
        Assert.Equal("P(<c>**x** _y_</c>)", Describe("`**x** _y_`"));
        Assert.Equal("P(<c>a ` b</c>)", Describe("`` a ` b ``"));
    }

    [Fact]
    public void LinksKeepTheirAddressAndOnlyWebAddressesOpen()
    {
        Assert.Equal("P(Voir <a https://example.org/a_(b)>la <b>page</b></a>.)", Describe("Voir [la **page**](https://example.org/a_(b) \"titre\")."));
        Assert.Equal("P(<a https://example.org>https://example.org</a>)", Describe("<https://example.org>"));
        Assert.True(MarkdownLinks.IsSafeToOpen("https://example.org/x"));
        Assert.True(MarkdownLinks.IsSafeToOpen("http://example.org"));
        Assert.False(MarkdownLinks.IsSafeToOpen("file:///C:/Windows/system32/calc.exe"));
        Assert.False(MarkdownLinks.IsSafeToOpen("javascript:alert(1)"));
        Assert.False(MarkdownLinks.IsSafeToOpen("ms-settings:privacy"));
        Assert.False(MarkdownLinks.IsSafeToOpen("/relative/path"));
    }

    [Fact]
    public void HtmlAndImagesStayText()
    {
        Assert.Equal("P(<script>alert(1)</script>)", Describe("<script>alert(1)</script>"));
        Assert.Equal("P(![photo](https://example.org/p.png))", Describe("![photo](https://example.org/p.png)"));
    }

    [Fact]
    public void BulletAndNumberedLists()
    {
        Assert.Equal("UL[P(un) | P(deux) | P(trois)]", Describe("- un\n- deux\n- trois"));
        Assert.Equal("OL3[P(trois) | P(quatre)]", Describe("3. trois\n4. quatre"));
        Assert.Equal("OL1[P(a) | P(b)]", Describe("1) a\n2) b"));
    }

    [Fact]
    public void AListMayFollowAParagraphLineDirectly()
    {
        Assert.Equal("P(Étapes :) OL1[P(Ouvrir) | P(Cliquer)]", Describe("Étapes :\n1. Ouvrir\n2. Cliquer"));
        Assert.Equal("P(Courses :) UL[P(pain) | P(œufs)]", Describe("Courses :\n- pain\n- œufs"));
    }

    [Fact]
    public void NestedListsAndContinuationLines()
    {
        Assert.Equal("UL[P(un) UL[P(un.a) | P(un.b)] | P(deux)]", Describe("- un\n  - un.a\n  - un.b\n- deux"));
        // Numbered items indented by two: the detail still belongs to its step.
        Assert.Equal("OL1[P(Étape) UL[P(détail)] | P(Suite)]", Describe("1. Étape\n  - détail\n2. Suite"));
        Assert.Equal("UL[P(un<br>suite) | P(deux)]", Describe("- un\nsuite\n- deux"));
    }

    [Fact]
    public void LooseListItemsAndParagraphsInsideAnItem()
    {
        Assert.Equal("UL[P(un) P(détail) | P(deux)]", Describe("- un\n\n  détail\n\n- deux"));
        Assert.Equal("UL[P(un)] P(Fin.)", Describe("- un\n\nFin."));
    }

    [Fact]
    public void DifferentBulletsStartANewList()
    {
        Assert.Equal("UL[P(a)] UL[P(b)]", Describe("- a\n* b"));
    }

    [Fact]
    public void TaskItemsKnowWhereTheirBoxIs()
    {
        const string text = "- [ ] pain\n- [x] lait\n- [] pas une case";
        Assert.Equal("UL[[ ]P(pain) | [x]P(lait) | P([] pas une case)]", Describe(text));
        var list = (MarkdownList)MarkdownDocument.Parse(text).Blocks[0];
        Assert.Equal(text.IndexOf("[ ]", StringComparison.Ordinal), list.Items[0].CheckOffset);
        Assert.Equal(text.IndexOf("[x]", StringComparison.Ordinal), list.Items[1].CheckOffset);
        Assert.Equal(-1, list.Items[2].CheckOffset);
    }

    [Fact]
    public void ATaskInANestedItemOrAQuoteKeepsItsSourceOffset()
    {
        const string text = "> - un\n>   - [ ] sous-tâche";
        var quote = (MarkdownQuote)MarkdownDocument.Parse(text).Blocks[0];
        var outer = (MarkdownList)quote.Blocks[0];
        var inner = (MarkdownList)outer.Items[0].Blocks[1];
        Assert.Equal(text.IndexOf("[ ]", StringComparison.Ordinal), inner.Items[0].CheckOffset);
    }

    [Fact]
    public void ToggleTaskChecksAndUnchecksOnlyABox()
    {
        const string text = "- [ ] pain\r\n- [X] lait";
        var first = text.IndexOf("[ ]", StringComparison.Ordinal);
        var second = text.IndexOf("[X]", StringComparison.Ordinal);
        Assert.Equal("- [x] pain\r\n- [X] lait", MarkdownParser.ToggleTask(text, first));
        Assert.Equal("- [ ] pain\r\n- [ ] lait", MarkdownParser.ToggleTask(text, second));
        Assert.Equal(text, MarkdownParser.ToggleTask(text, 0));
        Assert.Equal(text, MarkdownParser.ToggleTask(text, text.Length - 1));
        Assert.Equal(text, MarkdownParser.ToggleTask(text, -4));
    }

    [Fact]
    public void FencedCodeKeepsItsTextAndLanguage()
    {
        Assert.Equal("CODE<powershell>(Get-Process\n  | Sort CPU)", Describe("```powershell\nGet-Process\n  | Sort CPU\n```"));
        Assert.Equal("CODE<>(# pas un titre\n- pas une liste)", Describe("~~~\n# pas un titre\n- pas une liste\n~~~"));
        Assert.Equal("CODE<>(jamais fermé)", Describe("```\njamais fermé"));
        Assert.Equal("P(Avant :) CODE<js>(x) P(Après)", Describe("Avant :\n```js\nx\n```\nAprès"));
    }

    [Fact]
    public void QuotesAndRules()
    {
        Assert.Equal("Q(P(cité<br>suite)) HR P(après)", Describe("> cité\n> suite\n\n---\n\naprès"));
        Assert.Equal("Q(P(un<br>paresseux))", Describe("> un\nparesseux"));
        Assert.Equal("HR HR", Describe("***\n\n_ _ _"));
    }

    [Fact]
    public void TablesWithAlignmentEscapedPipesAndMissingCells()
    {
        const string text = "| Nom | Prix | Stock |\n|:---|---:|:---:|\n| **Pain** | 1,20 € | oui |\n| a \\| b | `x|y` |";
        Assert.Equal("T(L,R,C;Nom,Prix,Stock;<b>Pain</b>,1,20 €,oui;a | b,<c>x|y</c>,)", Describe(text));
    }

    [Fact]
    public void TablesWithoutOuterPipesAndTheirEnd()
    {
        Assert.Equal("T(N,N;a,b;1,2) P(fin)", Describe("a | b\n--|--\n1 | 2\n\nfin"));
        Assert.Equal("P(pas | un tableau<br>texte)", Describe("pas | un tableau\ntexte"));
    }

    [Fact]
    public void HasStructureIsForHeadingsListsTablesCodeAndQuotes()
    {
        Assert.False(MarkdownDocument.Parse("Une phrase.\nUne autre, **importante**.").HasStructure);
        Assert.False(MarkdownDocument.Parse("- un seul point").HasStructure);
        Assert.True(MarkdownDocument.Parse("- un\n- deux").HasStructure);
        Assert.True(MarkdownDocument.Parse("## Titre\ntexte").HasStructure);
        Assert.True(MarkdownDocument.Parse("| a | b |\n|---|---|\n| 1 | 2 |").HasStructure);
        Assert.True(MarkdownDocument.Parse("```\nx\n```").HasStructure);
    }

    [Fact]
    public void PlainTextDropsTheSyntax()
    {
        const string text = "# Titre\n\nDu **gras** et un [lien](https://example.org).\n\n- [ ] pain\n- [x] lait\n\n1. un\n2. deux\n\n| a | b |\n|---|---|\n| 1 | 2 |";
        Assert.Equal("Titre\nDu gras et un lien.\n• ☐ pain\n• ☑ lait\n1. un\n2. deux\na\tb\n1\t2", MarkdownDocument.Parse(text).ToPlainText());
    }

    [Fact]
    public void DeepNestingNeverThrows()
    {
        var quotes = new string('>', 200) + " fond";
        var stars = string.Concat(Enumerable.Repeat("*a ", 300)) + string.Concat(Enumerable.Repeat("b* ", 300));
        var brackets = new string('[', 2_000) + "x" + new string(']', 2_000) + "(https://example.org)";
        Assert.NotEmpty(MarkdownDocument.Parse(quotes).Blocks);
        Assert.NotEmpty(MarkdownDocument.Parse(stars).Blocks);
        Assert.NotEmpty(MarkdownDocument.Parse(brackets).Blocks);
    }

    [Fact]
    public void AnAssistantAnswerRendersAsExpected()
    {
        const string answer = """
            ## Installer Python

            Voici les **3 étapes** :

            1. Télécharger l’installateur sur [python.org](https://www.python.org/downloads/).
            2. Cocher *Add python.exe to PATH*.
            3. Vérifier :
               ```
               python --version
               ```

            > Astuce : redémarrez le terminal.
            """;
        Assert.Equal(
            "H2(Installer Python) P(Voici les <b>3 étapes</b> :) "
            + "OL1[P(Télécharger l’installateur sur <a https://www.python.org/downloads/>python.org</a>.) | P(Cocher <i>Add python.exe to PATH</i>.) | P(Vérifier :) CODE<>(python --version)] "
            + "Q(P(Astuce : redémarrez le terminal.))",
            Describe(answer));
    }
    [Fact]
    public void AWholeAnswerCopiesAsCleanText()
    {
        const string answer = """
        ## Installer Python

        Voici les **3 étapes**, à suivre dans l’ordre :

        1. Télécharger l’installateur sur [python.org](https://www.python.org/downloads/).
        2. Cocher *Add python.exe to PATH*, puis cliquer sur **Install Now**.
        3. Vérifier dans un terminal :
           ```powershell
           python --version
           ```

        ### Versions

        | Version | Sortie | Support |
        |:---|:---:|---:|
        | 3.13 | 2024 | 2029 |
        | 3.12 | 2023 | 2028 |

        ### À faire

        - [ ] Télécharger l’installateur
        - [ ] Créer un environnement avec `python -m venv .venv`

        > Astuce : redémarrez le terminal après l’installation.
        """;
        var plain = MarkdownDocument.Parse(answer).ToPlainText();
        Assert.StartsWith("Installer Python", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("**", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("##", plain, StringComparison.Ordinal);
        Assert.Contains("python --version", plain, StringComparison.Ordinal);
    }
}
