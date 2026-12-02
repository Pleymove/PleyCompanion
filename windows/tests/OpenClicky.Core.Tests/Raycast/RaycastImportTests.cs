using System.Text;
using OpenClicky.Core.Quicklinks;
using OpenClicky.Core.Raycast;
using OpenClicky.Core.Snippets;
using Xunit;

namespace OpenClicky.Core.Tests.Raycast;

public class RaycastPlaceholderTests
{
    [Fact]
    public void PlaceholdersAreFoundWithTheirAttributesAndModifiers()
    {
        var found = RaycastPlaceholders.Find("""Le {date format="yyyy-MM-dd" offset=+2d} puis {clipboard | uppercase | trim} et { cursor }""");
        Assert.Equal(3, found.Count);
        Assert.Equal("date", found[0].Name);
        Assert.Equal("yyyy-MM-dd", found[0].Attribute("format"));
        Assert.Equal("+2d", found[0].Attribute("offset"));
        Assert.Equal(["uppercase", "trim"], found[1].Modifiers);
        Assert.True(found[2].IsBare);
    }

    [Fact]
    public void QuotedValuesKeepEscapedQuotes() =>
        Assert.Equal("dit \"oui\"", RaycastPlaceholders.Find("""{argument name="q" default="dit \"oui\""}""")[0].Attribute("default"));

    [Fact]
    public void BracesThatAreNotPlaceholdersAreIgnored() =>
        Assert.Empty(RaycastPlaceholders.Find("function() { return 1; } {} {1} {\"json\": true}"));

    [Fact]
    public void SnippetDatesClipboardAndUuidKeepWorking()
    {
        var conversion = RaycastPlaceholders.ConvertSnippetText("{date} {time} {datetime} {day} {clipboard} {uuid}");
        Assert.Equal("{date} {time} {datetime} {day} {clipboard} {uuid}", conversion.Text);
        Assert.Empty(conversion.Notes);
    }

    [Fact]
    public void DateFormatsAndClipboardHistoryAreSimplifiedWithANote()
    {
        var conversion = RaycastPlaceholders.ConvertSnippetText("""{date format="EEEE d MMMM"} {clipboard offset=2}""");
        Assert.Equal("{date} {clipboard}", conversion.Text);
        Assert.Equal(2, conversion.Notes.Count);
        Assert.Contains("format", conversion.Notes[0]);
        Assert.Contains("dernier texte copié", conversion.Notes[1]);
    }

    [Fact]
    public void CursorIsRemovedWithANote()
    {
        var conversion = RaycastPlaceholders.ConvertSnippetText("Bonjour {cursor},\nMerci");
        Assert.Equal("Bonjour ,\nMerci", conversion.Text);
        Assert.Contains("{cursor}", Assert.Single(conversion.Notes));
    }

    [Fact]
    public void UnsupportedPlaceholdersStayAsWrittenWithANote()
    {
        var conversion = RaycastPlaceholders.ConvertSnippetText("""Salut {argument name="prénom"} : {selection} {selection}""");
        Assert.Equal("""Salut {argument name="prénom"} : {selection} {selection}""", conversion.Text);
        Assert.Equal(2, conversion.Notes.Count); // one note per distinct placeholder
    }

    [Fact]
    public void FrenchOnlyNamesAreEscapedSoRaycastTextIsUnchanged()
    {
        var conversion = RaycastPlaceholders.ConvertSnippetText("RDV à {heure} le {jour}");
        Assert.Equal("RDV à {{heure}} le {{jour}}", conversion.Text);
        var now = new DateTimeOffset(2026, 12, 1, 8, 5, 0, TimeSpan.FromHours(1));
        Assert.Equal("RDV à {heure} le {jour}", SnippetText.ExpandPlaceholders(conversion.Text, now));
    }

    [Fact]
    public void IncludedSnippetsAreInlinedAndLoopsStop()
    {
        var texts = new Dictionary<string, string>
        {
            ["Signature"] = "Camille {cursor}",
            ["Boucle"] = """A {snippet name="Boucle"}""",
        };
        var conversion = RaycastPlaceholders.ConvertSnippetText("""Merci,\n{snippet name="Signature"}""", name => texts.GetValueOrDefault(name));
        Assert.Equal("Merci,\\nCamille ", conversion.Text);

        var loop = RaycastPlaceholders.ConvertSnippetText("""{snippet name="Boucle"}""", name => texts.GetValueOrDefault(name));
        Assert.Equal("""A {snippet name="Boucle"}""", loop.Text);
        Assert.Contains(loop.Notes, note => note.Contains("introuvable"));
    }

    [Fact]
    public void MultiplyingInclusionsStopEarlyInsteadOfBuildingAHugeText()
    {
        // Revue Codex : A cites B 100 times, B cites C 100 times, C holds 100 000 characters (a billion in all).
        var texts = new Dictionary<string, string>
        {
            ["A"] = string.Concat(Enumerable.Repeat("""{snippet name="B"}""", 100)),
            ["B"] = string.Concat(Enumerable.Repeat("""{snippet name="C"}""", 100)),
            ["C"] = new string('c', SnippetRules.MaxContentLength),
        };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var conversion = RaycastPlaceholders.ConvertSnippetText(texts["A"], name => texts.GetValueOrDefault(name));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Equal(texts["A"], conversion.Text);
        Assert.Contains("trop long", Assert.Single(conversion.Notes));
    }

    [Fact]
    public void InclusionsWithinTheLimitAreStillInlined()
    {
        var texts = new Dictionary<string, string> { ["B"] = "bb" };
        var conversion = RaycastPlaceholders.ConvertSnippetText("""a{snippet name="B"}{snippet name="B"}a""", name => texts.GetValueOrDefault(name), maxLength: 6);
        Assert.Equal("abbbba", conversion.Text);
        Assert.Empty(conversion.Notes);
        texts["B"] = new string('b', 50);
        var tooLong = RaycastPlaceholders.ConvertSnippetText("""a{snippet name="B"}{snippet name="B"}a""", name => texts.GetValueOrDefault(name), maxLength: 60);
        Assert.Equal("""a{snippet name="B"}{snippet name="B"}a""", tooLong.Text);
        Assert.Contains("trop long", Assert.Single(tooLong.Notes));
    }

    [Theory]
    [InlineData("https://duckduckgo.com/?q={argument}", "https://duckduckgo.com/?q={query}")]
    [InlineData("""https://google.com/search?q={argument name="query" default="météo"}""", "https://google.com/search?q={query}")]
    [InlineData("https://www.youtube.com/results?search_query={Query}", "https://www.youtube.com/results?search_query={query}")]
    [InlineData("""https://www.deepl.com/translator#fr/en/{argument name="texte" | raw}""", "https://www.deepl.com/translator#fr/en/{query}")]
    [InlineData("""https://a.fr/{argument name="q"}/{argument name="q"}""", "https://a.fr/{query}/{query}")]
    [InlineData("https://exemple.fr/sans variable", "https://exemple.fr/sans%20variable")]
    public void QuicklinkArgumentsBecomeQuery(string link, string expected)
    {
        var conversion = RaycastPlaceholders.ConvertQuicklinkLink(link);
        Assert.Null(conversion.Error);
        Assert.Equal(expected, conversion.Url);
    }

    [Fact]
    public void ClipboardInALinkBecomesTheTypedTextWithANote()
    {
        var conversion = RaycastPlaceholders.ConvertQuicklinkLink("https://translate.google.com/?text={clipboard}");
        Assert.Equal("https://translate.google.com/?text={query}", conversion.Url);
        Assert.Single(conversion.Notes);
    }

    [Theory]
    [InlineData("~/Downloads", "http ou https")]
    [InlineData("shortcuts://run-shortcut?Name={Test}", "http ou https")]
    [InlineData("file:///C:/Users", "http ou https")]
    [InlineData("""https://a.fr/{argument name="de"}/{argument name="vers"}""", "plusieurs textes")]
    [InlineData("https://a.fr/{date}", "n’est pas prise en charge")]
    public void LinksPleyCannotOpenAreRefused(string link, string reason) =>
        Assert.Contains(reason, RaycastPlaceholders.ConvertQuicklinkLink(link).Error);
}

public class RaycastFileTests
{
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    // The example of Raycast's manual (Import Quicklinks), with generic data.
    private const string RaycastQuicklinks = """
        [
          { "link": "https://duckduckgo.com/?q={argument}", "name": "Search DuckDuckGo" },
          { "openWith": "Finder", "iconName": "folder-16", "link": "~/Downloads", "name": "Downloads" },
          { "openWith": "Music", "link": "https://music.apple.com/gb/station/hits/ra.1", "name": "Hits Radio" },
          { "link": "shortcuts://run-shortcut?Name={Test}", "name": "Run Apple Shortcut" }
        ]
        """;

    private const string RaycastSnippets = """
        [
          { "name": "Email perso", "text": "camille@exemple.fr", "keyword": "@@" },
          { "name": "Adresse", "text": "1 rue de l’Exemple, Paris" },
          { "name": "Relance", "text": "Bonjour {cursor},\nle {date format=\"dd/MM\"}, {snippet name=\"Adresse\"}", "keyword": "!relance" }
        ]
        """;

    [Fact]
    public void KindsAreRecognisedFromTheContent()
    {
        Assert.Equal(ImportFileKind.Quicklinks, RaycastImport.Detect(Utf8(RaycastQuicklinks)));
        Assert.Equal(ImportFileKind.Snippets, RaycastImport.Detect(Utf8(RaycastSnippets)));
        Assert.Equal(ImportFileKind.Snippets, RaycastImport.Detect(Utf8("""{"format":"pleycompanion-snippets","version":1,"snippets":[]}""")));
        Assert.Equal(ImportFileKind.Quicklinks, RaycastImport.Detect(Utf8("""{"version":1,"links":[]}""")));
        Assert.Equal(ImportFileKind.Unknown, RaycastImport.Detect(Utf8("""[{"titre":"x"}]""")));
        Assert.Equal(ImportFileKind.Unknown, RaycastImport.Detect(Utf8("bonjour")));
        var encrypted = new byte[256];
        new Random(4).NextBytes(encrypted);
        encrypted[0] = 0x1F;
        Assert.Equal(ImportFileKind.Encrypted, RaycastImport.Detect(encrypted));
    }

    [Fact]
    public void RaycastSnippetsAreConvertedWithNotes()
    {
        var file = SnippetExchange.Parse(Utf8(RaycastSnippets));
        Assert.Null(file.Error);
        Assert.Equal(3, file.Drafts.Count);
        Assert.Equal("@@", file.Drafts[0].Abbreviation);
        Assert.Equal("Bonjour ,\nle {date}, 1 rue de l’Exemple, Paris", file.Drafts[2].Content);
        Assert.Equal("!relance", file.Drafts[2].Abbreviation);
        Assert.Equal(2, file.Notes.Count);
        Assert.All(file.Notes, note => Assert.StartsWith("« Relance » : ", note));
    }

    [Fact]
    public void PleyCompanionSnippetsAreNotConverted()
    {
        var file = SnippetExchange.Parse(Utf8("""[{"title":"t","content":"{cursor} {heure}"}]"""));
        Assert.Equal("{cursor} {heure}", file.Drafts.Single().Content);
        Assert.Empty(file.Notes);
    }

    [Fact]
    public void EachWindowPointsToTheOtherForTheWrongFile()
    {
        Assert.Equal(RaycastImport.QuicklinksInSnippetsMessage, SnippetExchange.Parse(Utf8(RaycastQuicklinks)).Error);
        Assert.Equal(RaycastImport.SnippetsInQuicklinksMessage, QuicklinkExchange.Parse(Utf8(RaycastSnippets)).Error);
        var encrypted = new byte[300];
        new Random(7).NextBytes(encrypted);
        encrypted[0] = 0x8B;
        Assert.Equal(RaycastImport.EncryptedMessage, SnippetExchange.Parse(encrypted).Error);
        Assert.Equal(RaycastImport.EncryptedMessage, QuicklinkExchange.Parse(encrypted).Error);
    }

    [Fact]
    public void RaycastQuicklinksKeepOnlyWebAddresses()
    {
        var file = QuicklinkExchange.Parse(Utf8(RaycastQuicklinks));
        Assert.Null(file.Error);
        Assert.Equal(2, file.Drafts.Count);
        Assert.Equal(new QuicklinkDraft("Search DuckDuckGo", "https://duckduckgo.com/?q={query}"), file.Drafts[0]);
        Assert.Equal("Hits Radio", file.Drafts[1].Name);
        Assert.Equal(2, file.Skipped.Count);
        Assert.StartsWith("Downloads : ", file.Skipped[0]);
        Assert.Contains(file.Notes, note => note.Contains("navigateur par défaut"));
    }

    [Fact]
    public void PleyCompanionQuicklinksFilesAreReadToo()
    {
        var file = QuicklinkExchange.Parse(Utf8("""
            {"version":1,"links":[{"id":"x","name":"Docs","url":"https://learn.microsoft.com/search/?terms={query}","keywords":["doc","ms"],"icon":"code","favorite":true}]}
            """));
        Assert.Null(file.Error);
        Assert.Equal(new QuicklinkDraft("Docs", "https://learn.microsoft.com/search/?terms={query}", "doc, ms", "code", true), file.Drafts.Single());
    }

    [Theory]
    [InlineData("pas du json", "pas un fichier JSON valide")]
    [InlineData("""[{"titre":"x"}]""", "pas de liens rapides reconnus")]
    [InlineData("""{"version":9,"links":[{"name":"a","url":"https://a.fr"}]}""", "version plus récente")]
    public void BadQuicklinkFilesAreExplained(string json, string message) =>
        Assert.Contains(message, QuicklinkExchange.Parse(Utf8(json)).Error);

    [Fact]
    public void LongNamesAreShortened() =>
        Assert.Equal(QuicklinkDraft.MaxNameLength, QuicklinkExchange.Parse(Utf8($$"""[{"name":"{{new string('a', 200)}}","link":"https://a.fr"}]""")).Drafts.Single().Name.Length);
}

public sealed class QuicklinkImportTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"quicklinks-import-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private QuicklinkStore NewStore() => new(Path.Combine(directory, "quicklinks.json"), seedDefaults: false);

    [Fact]
    public void ImportAddsNewLinksOnceAndSkipsDuplicatesAndInvalidOnes()
    {
        var store = NewStore();
        store.Add(new QuicklinkDraft("Mon DuckDuckGo", "https://duckduckgo.com/?q={query}", "dd"));
        var changes = 0;
        store.Changed += () => changes++;

        var report = store.Import([
            new QuicklinkDraft("Search DuckDuckGo", "https://DuckDuckGo.com/?q={query}"),
            new QuicklinkDraft("Wiki", "https://fr.wikipedia.org/wiki/{query}"),
            new QuicklinkDraft("Wiki encore", "https://fr.wikipedia.org/wiki/{query}"),
            new QuicklinkDraft("", "https://sans-nom.fr"),
        ]);

        Assert.Equal(1, report.Added);
        Assert.Equal(2, report.Duplicates);
        Assert.StartsWith("https://sans-nom.fr : ", Assert.Single(report.Rejected));
        Assert.Equal("1 lien ajouté, 2 déjà présents, 1 lien ignoré.", report.Summary);
        Assert.Equal(1, changes);
        // The existing link is untouched, and everything is on disk.
        var reloaded = NewStore();
        Assert.Equal(["Mon DuckDuckGo", "Wiki"], reloaded.Links.Select(link => link.Name));
        Assert.Equal(["dd"], reloaded.Links[0].Keywords);
        Assert.Equal("search", reloaded.Links[1].Icon);
    }

    [Fact]
    public void ImportStopsAtTheLimit()
    {
        var store = NewStore();
        var drafts = Enumerable.Range(0, QuicklinkStore.MaxLinks + 2).Select(i => new QuicklinkDraft($"Lien {i}", $"https://exemple.fr/{i}")).ToList();
        var report = store.Import(drafts);
        Assert.Equal(QuicklinkStore.MaxLinks, report.Added);
        Assert.Equal(2, report.Rejected.Count);
        Assert.Equal(QuicklinkStore.MaxLinks, store.Links.Count);
    }

    [Fact]
    public void ARealisticRaycastExportImportsWholeAndTwiceWithoutDuplicates()
    {
        // Shaped like a real Raycast export (anonymised): "icon" instead of "iconName", the same link twice
        // under two names, a long address carrying another address, two searches with {argument}.
        var longAddress = "https://connexion.exemple.fr/sso/login?service=" + Uri.EscapeDataString("https://app.exemple.fr/tableau?" + new string('x', 380)) + "&retour=https://app.exemple.fr/";
        var entries = new List<string>
        {
            """{"name":"Messagerie","link":"https://mail.exemple.fr/","icon":"default"}""",
            """{"name":"Messagerie (bis)","link":"https://mail.exemple.fr/","icon":"link"}""",
            """{"name":"Recherche interne","link":"https://intranet.exemple.fr/recherche?q={argument}","icon":"default"}""",
            """{"name":"Dictionnaire","link":"https://dico.exemple.fr/mot/{argument}","icon":"link"}""",
            $$"""{"name":"Tableau de bord","link":"{{longAddress}}","icon":"default"}""",
        };
        entries.AddRange(Enumerable.Range(1, 60).Select(i => $$"""{"name":"Outil {{i}}","link":"https://outil{{i}}.exemple.fr/accueil","icon":"default"}"""));
        var bytes = Encoding.UTF8.GetBytes("[" + string.Join(",", entries) + "]");

        var file = QuicklinkExchange.Parse(bytes);
        Assert.Null(file.Error);
        Assert.Empty(file.Skipped);
        Assert.Equal(65, file.Drafts.Count);

        var store = NewStore();
        var report = store.Import(file.Drafts);
        Assert.Equal(64, report.Added);
        Assert.Equal(1, report.Duplicates);
        Assert.Empty(report.Rejected);
        Assert.Equal(2, store.Links.Count(link => link.TakesQuery));
        Assert.All(store.Links, link => Assert.NotNull(QuicklinkUrl.Resolve(link.Url, "essai")));
        Assert.Equal("https://dico.exemple.fr/mot/bonjour%20%C3%A0%20tous",
            QuicklinkUrl.Resolve(store.Links.Single(link => link.Name == "Dictionnaire").Url, "bonjour à tous")!.AbsoluteUri);

        Assert.Equal(0, store.Import(QuicklinkExchange.Parse(bytes).Drafts).Added);
        Assert.Equal(64, NewStore().Links.Count);
    }

    [Fact]
    public void AnImportedRaycastSearchIsFoundByItsName()
    {
        var store = NewStore();
        store.Import(QuicklinkExchange.Parse(Encoding.UTF8.GetBytes("""[{"link":"https://duckduckgo.com/?q={argument name=\"query\"}","name":"DuckDuckGo"}]""")).Drafts);
        var match = QuicklinkSearch.Find(store.Links, "duckduckgo chats de bureau").First();
        Assert.Equal("chats de bureau", match.Argument);
        Assert.Equal("https://duckduckgo.com/?q=chats%20de%20bureau", QuicklinkUrl.Resolve(match.Link.Url, match.Argument)!.AbsoluteUri);
    }
}

public class SnippetClipboardPlaceholderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 5, 0, TimeSpan.FromHours(1));

    [Fact]
    public void ClipboardIsReadOnceAndOnlyWhenNeeded()
    {
        var reads = 0;
        string? Read() { reads++; return "copié"; }
        Assert.Equal("a copié b copié", SnippetText.ExpandPlaceholders("a {presse-papiers} b {clipboard}", Now, Read));
        Assert.Equal(1, reads);
        Assert.Equal("rien", SnippetText.ExpandPlaceholders("rien", Now, Read));
        Assert.Equal(1, reads);
    }

    [Fact]
    public void NoClipboardOrAFailingReadGivesNothing()
    {
        Assert.Equal("[]", SnippetText.ExpandPlaceholders("[{clipboard}]", Now));
        Assert.Equal("[]", SnippetText.ExpandPlaceholders("[{clipboard}]", Now, () => throw new InvalidOperationException()));
        Assert.Equal("{clipboard}", SnippetText.ExpandPlaceholders("{{clipboard}}", Now, () => "x"));
    }

    [Fact]
    public void UuidGivesANewIdentifierEachTime()
    {
        var text = SnippetText.ExpandPlaceholders("{uuid} {uuid}", Now);
        var parts = text.Split(' ');
        Assert.True(Guid.TryParse(parts[0], out _));
        Assert.NotEqual(parts[0], parts[1]);
    }
}
