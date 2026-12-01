using System.Text;
using OpenClicky.Core.Snippets;
using Xunit;

namespace OpenClicky.Core.Tests.Snippets;

public class SnippetRulesTests
{
    private static Snippet Existing(string title, string? abbreviation) =>
        new() { Id = Guid.NewGuid(), Title = title, Content = "x", Abbreviation = abbreviation };

    [Fact]
    public void EmptyContentIsRefused()
    {
        var validation = SnippetRules.Validate(new SnippetDraft("Titre", " \n\t "), []);
        Assert.False(validation.IsValid);
        Assert.Contains("Le contenu de l’extrait est vide.", validation.Errors);
    }

    [Fact]
    public void TheTitleFallsBackToTheFirstLine()
    {
        var cleaned = SnippetRules.Validate(new SnippetDraft("  ", "\n\n  Bonjour   Madame,\nla suite"), []).Cleaned!;
        Assert.Equal("Bonjour Madame,", cleaned.Title);
        Assert.Equal("\n\n  Bonjour   Madame,\nla suite", cleaned.Content);
    }

    [Fact]
    public void KeywordsCategoryAndAbbreviationAreCleaned()
    {
        var cleaned = SnippetRules.Validate(new SnippetDraft("T", "x", [" mail ", "Mail", "", "fin"], "  ;sig ", "  "), []).Cleaned!;
        Assert.Equal(["mail", "fin"], cleaned.Keywords);
        Assert.Equal(";sig", cleaned.Abbreviation);
        Assert.Null(cleaned.Category);
        Assert.Null(SnippetRules.Validate(new SnippetDraft("T", "x", Abbreviation: " "), []).Cleaned!.Abbreviation);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("deux mots")]
    [InlineData("ligne\nsuivante")]
    public void MalformedAbbreviationsAreRefused(string abbreviation) =>
        Assert.False(SnippetRules.Validate(new SnippetDraft("T", "x", Abbreviation: abbreviation), []).IsValid);

    [Theory]
    [InlineData(";SIG", "déjà utilisée")]
    [InlineData(";si", "est le début")]
    [InlineData(";sign", "commence par")]
    public void AbbreviationsMustNotCollide(string abbreviation, string reason)
    {
        var validation = SnippetRules.Validate(new SnippetDraft("T", "x", Abbreviation: abbreviation), [Existing("Signature", ";sig")]);
        Assert.False(validation.IsValid);
        Assert.Contains(reason, validation.Errors.Single());
    }

    [Fact]
    public void KeywordsParseFromOneLine() =>
        Assert.Equal(["facture", "client", "relance"], SnippetRules.ParseKeywords("facture, client ; relance,,"));

    [Fact]
    public void FirstLineIsCut() => Assert.Equal("abcd…", SnippetRules.FirstLine("abcdefgh", 5));

    [Theory]
    [InlineData("Élève", "ELEVE")]
    [InlineData("cœur", "COEUR")]
    [InlineData("Ça va", "CA VA")]
    public void FoldIgnoresAccentsAndCase(string text, string folded) => Assert.Equal(folded, SnippetRules.Fold(text));
}

public class SnippetSearchTests
{
    private static Snippet Make(string title, string content = "texte", string? abbreviation = null, string? category = null,
                                bool favorite = false, int uses = 0, params string[] keywords) =>
        new()
        {
            Id = Guid.NewGuid(), Title = title, Content = content, Abbreviation = abbreviation, Category = category,
            IsFavorite = favorite, UseCount = uses, Keywords = keywords,
            LastUsedAt = uses > 0 ? DateTimeOffset.Now : null,
        };

    [Fact]
    public void AnExactAbbreviationComesFirst()
    {
        var results = SnippetSearch.Search([Make("Sigma"), Make("Signature", abbreviation: "sig")], "sig");
        Assert.Equal("Signature", results[0].Snippet.Title);
        Assert.Equal(100, results[0].Score);
    }

    [Fact]
    public void AccentsDoNotMatter()
    {
        Assert.Single(SnippetSearch.Search([Make("Réponse élève")], "reponse eleve"));
        Assert.Single(SnippetSearch.Search([Make("Reponse")], "réponse"));
    }

    [Fact]
    public void KeywordsCategoryAndTextAreSearched()
    {
        var snippets = new[]
        {
            Make("A", keywords: "facture"),
            Make("B", category: "Comptabilité"),
            Make("C", content: "Merci pour votre règlement rapide"),
            Make("D"),
        };
        Assert.Equal("A", SnippetSearch.Search(snippets, "factu").Single().Snippet.Title);
        Assert.Equal("B", SnippetSearch.Search(snippets, "comptabilite").Single().Snippet.Title);
        Assert.Equal("C", SnippetSearch.Search(snippets, "reglement").Single().Snippet.Title);
        Assert.Empty(SnippetSearch.Search(snippets, "zz"));
    }

    [Fact]
    public void TitleBeatsText()
    {
        var results = SnippetSearch.Search([Make("Autre", content: "adresse postale"), Make("Adresse")], "adresse");
        Assert.Equal("Adresse", results[0].Snippet.Title);
        Assert.True(results[0].Score > results[1].Score);
    }

    [Fact]
    public void FavoritesAndUseBreakTies()
    {
        var results = SnippetSearch.Search([Make("Relance un"), Make("Relance deux", favorite: true), Make("Relance trois", uses: 20)], "relance");
        Assert.Equal(["Relance deux", "Relance trois", "Relance un"], results.Select(match => match.Snippet.Title));
    }

    [Fact]
    public void AnEmptyQueryShowsFavoritesThenRecentOnly()
    {
        var results = SnippetSearch.Search([Make("Jamais"), Make("Récent", uses: 1), Make("Favori", favorite: true)], "");
        Assert.Equal(["Favori", "Récent"], results.Select(match => match.Snippet.Title));
        Assert.All(results, match => Assert.InRange(match.Score, 1, 10));
    }

    [Fact]
    public void CategoryAndFavoriteFilters()
    {
        var snippets = new[] { Make("Note un", category: "Travail", favorite: true), Make("Note deux", category: "Perso"), Make("Note trois", category: "travail") };
        Assert.Equal(["Note un", "Note trois"], SnippetSearch.Search(snippets, "note", category: "Travail").Select(match => match.Snippet.Title));
        Assert.Equal("Note un", SnippetSearch.Search(snippets, "note", favoritesOnly: true).Single().Snippet.Title);
    }
}

public class SnippetTextTests
{
    private static readonly DateTimeOffset Tuesday = new(2026, 12, 1, 8, 5, 0, TimeSpan.FromHours(1));

    [Fact]
    public void DatePlaceholdersAreReplacedInFrench() =>
        Assert.Equal("Le 01/12/2026 à 08:05 (mardi) — 01/12/2026 08:05",
            SnippetText.ExpandPlaceholders("Le {date} à {heure} ({jour}) — {date-heure}", Tuesday));

    [Fact]
    public void DoubledBracesAndUnknownNamesStayAsWritten() =>
        Assert.Equal("{date} {inconnu} {", SnippetText.ExpandPlaceholders("{{date}} {inconnu} {", Tuesday));

    [Fact]
    public void LineBreaksBecomeWindowsLineBreaks() =>
        Assert.Equal("a\r\nb\r\nc\r\nd", SnippetText.WindowsLineBreaks("a\nb\r\nc\rd"));
}

public class SnippetExchangeTests
{
    [Fact]
    public void ExportThenImportGivesTheSameSnippets()
    {
        var snippet = new Snippet
        {
            Id = Guid.NewGuid(), Title = "Signature", Content = "Cordialement,\nCamille", Keywords = ["mail"],
            Abbreviation = ";sig", Category = "Travail", IsFavorite = true, UseCount = 7, LastUsedAt = DateTimeOffset.Now,
        };
        var bytes = SnippetExchange.Export([snippet]);
        var json = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("lastUsedAt", json);
        Assert.Contains("\"useCount\": 0", json);

        var file = SnippetExchange.Parse(bytes);
        Assert.Null(file.Error);
        Assert.Equal(new SnippetDraft("Signature", "Cordialement,\nCamille", file.Drafts[0].Keywords, ";sig", "Travail", true), file.Drafts.Single());
        Assert.Equal(["mail"], file.Drafts[0].Keywords!);
    }

    [Fact]
    public void RaycastExportsAreRead()
    {
        var file = SnippetExchange.Parse(Encoding.UTF8.GetBytes("""
            [{"name":"Email","text":"moi@exemple.fr","keyword":"@@"},{"name":"Sans mot-clé","text":"bonjour"}]
            """));
        Assert.Null(file.Error);
        Assert.Equal(2, file.Drafts.Count);
        Assert.Equal(new SnippetDraft("Email", "moi@exemple.fr", file.Drafts[0].Keywords, "@@"), file.Drafts[0]);
        Assert.Null(file.Drafts[1].Abbreviation);
    }

    [Theory]
    [InlineData("pas du json", "pas un fichier JSON valide")]
    [InlineData("{\"autre\":1}", "ne contient pas d’extraits")]
    [InlineData("{\"version\":9,\"snippets\":[]}", "version plus récente")]
    [InlineData("[{\"titre\":\"x\"}]", "Aucun extrait lisible")]
    public void BadFilesAreExplained(string json, string message) =>
        Assert.Contains(message, SnippetExchange.Parse(Encoding.UTF8.GetBytes(json)).Error);

    [Fact]
    public void KeywordsAsOneStringAreSplit() =>
        Assert.Equal(["a", "b"], SnippetExchange.Parse(Encoding.UTF8.GetBytes("""[{"title":"t","content":"c","keywords":"a, b"}]""")).Drafts[0].Keywords!);

    [Fact]
    public void HugeFilesAreRefusedBeforeParsing() =>
        Assert.Contains("trop volumineux", SnippetExchange.Parse(new byte[SnippetExchange.MaxImportBytes + 1]).Error);
}
